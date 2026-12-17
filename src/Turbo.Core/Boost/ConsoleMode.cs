using System.Text.Json;
using Turbo.Core.Memory;
using Turbo.Core.Storage;
using Turbo.Core.Tweaks;

namespace Turbo.Core.Boost;

/// <summary>Um app aberto, do ponto de vista do Modo Console.</summary>
/// <param name="Keep">Por que nunca é fechado; nulo quando o usuário pode escolher.</param>
/// <param name="Suggested">Vem marcado para fechar.</param>
public sealed record ConsoleApp(AppUsage App, string? Path, bool HasWindow, string? Keep, bool Suggested);

/// <summary>O que o Modo Console mudou, para desfazer (console.json). Vale inclusive se o Turbo fechar no meio.</summary>
public sealed class ConsoleState
{
    public sealed record ClosedApp(string Key, string Name, string? Path);

    public bool Active { get; set; }
    public bool ShellClosed { get; set; }
    public List<ClosedApp> Closed { get; set; } = [];
    public List<string> StoppedServices { get; set; } = [];
    /// <summary>RAM em uso ao entrar, para mostrar a diferença.</summary>
    public long Before { get; set; }

    /// <summary>Escolhas do usuário por app: verdadeiro fecha, falso mantém. Sem registro, vale a sugestão.</summary>
    public Dictionary<string, bool> Choices { get; set; } = [];
    public bool PauseServices { get; set; } = true;
    public bool Reopen { get; set; } = true;

    private string? _file;

    public static ConsoleState Load(string? file = null)
    {
        file ??= AppPaths.File("console.json");
        ConsoleState s;
        try { s = JsonSerializer.Deserialize<ConsoleState>(File.ReadAllText(file)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { s = new(); }
        s._file = file;
        return s;
    }

    public void Save() => File.WriteAllText(_file ??= AppPaths.File("console.json"), JsonSerializer.Serialize(this));
}

/// <summary>O que o Modo Console faz no Windows. Trocável nos testes.</summary>
public interface IConsoleSystem
{
    /// <summary>
    /// Pede para o app fechar. Quem continuar com janela aberta (perguntando se quer salvar, por exemplo) não é encerrado:
    /// devolve falso. Quem só ficou escondido, sem janela, é encerrado.
    /// </summary>
    bool Close(AppUsage app, int graceMs);
    bool ShellRunning();
    /// <summary>Fecha a área de trabalho (Explorer, Iniciar e pesquisa). Falso se ela continuar no ar.</summary>
    bool CloseShell();
    bool StartShell();
    /// <summary>Abre um programa como o usuário comum, sem herdar o administrador do Turbo.</summary>
    bool Start(string path);
}

/// <summary>
/// Modo Console: fecha os apps escolhidos e a área de trabalho do Windows, pausa serviços dispensáveis e deixa só os jogos.
/// Nada fica permanente: sair desfaz tudo, e reiniciar o PC traz o Windows normal.
/// </summary>
public sealed class ConsoleMode(IConsoleSystem system, ICommandRunner runner)
{
    private const string KeepLauncher = "Launcher: o jogo precisa dele";

    private static readonly HashSet<string> Launchers = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam", "steamwebhelper", "steamservice", "gameoverlayui", "epicgameslauncher", "epicwebhelper", "epiconlineservicesuserhelper",
        "riotclientservices", "riotclientux", "riotclientuxrender", "riotclientcrashhandler", "riot client", "leagueclient", "leagueclientux", "leagueclientuxrender",
        "battle.net", "battle.net helper", "agent", "eadesktop", "ealauncher", "eabackgroundservice", "ealocalhostsvc", "upc", "ubisoftconnect", "uplaywebcore",
        "galaxyclient", "galaxyclient helper", "galaxycommunication", "launcher", "rockstarservice", "socialclubhelper", "xboxpcapp", "gamingservices", "gamingservicesnet",
    };

    /// <summary>Serviços dispensáveis durante o jogo. Só são pausados: o tipo de início não muda.</summary>
    public static IReadOnlyList<BoostService> Services { get; } =
    [
        .. GameBoost.Services,
        new("Spooler", "Impressão", "A impressora volta ao sair do Modo Console."),
        new("DiagTrack", "Telemetria", "Envio de dados de uso à Microsoft."),
        new("MapsBroker", "Mapas baixados", "Usado só pelo aplicativo Mapas."),
    ];

    /// <summary>
    /// Separa os apps abertos entre os que podem ser fechados e os que ficam. Só vêm marcados os que têm janela
    /// ou que o Modo Jogo já fecha por padrão: um auxiliar sem janela pode ser do teclado, do som ou da placa de vídeo.
    /// </summary>
    public static IReadOnlyList<ConsoleApp> Classify(IEnumerable<AppUsage> apps, Func<int, string?> pathOf, Func<string, string?> companyOf,
        IReadOnlySet<int> windows, IReadOnlyCollection<string> games, string windowsDir)
    {
        var gameKeys = games.Select(g => g.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g[..^4] : g).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<ConsoleApp>();
        foreach (var app in apps.Where(a => !a.Protected))
        {
            var hasWindow = app.Processes.Any(p => windows.Contains(p.Pid));
            // o processo com janela é o principal; os outros são auxiliares
            var main = app.Processes.FirstOrDefault(p => windows.Contains(p.Pid)) ?? app.Processes[0];
            var path = pathOf(main.Pid);
            if (path is null || (path.StartsWith(windowsDir, StringComparison.OrdinalIgnoreCase) && !hasWindow)) continue; // peça do Windows
            var keep = gameKeys.Contains(app.Key) ? "Jogo aberto"
                : Launchers.Contains(app.Key) ? KeepLauncher
                : SmartMemory.IsRemoteOrRecorder(app.Key) ? "Acesso remoto ou gravação"
                : BackgroundServices.KeepReason(app.Key, app.Name, companyOf(path) ?? "", path, false);
            var known = GameBoost.Apps.FirstOrDefault(a => a.Exes.Contains(app.Key, StringComparer.OrdinalIgnoreCase));
            var voice = app.Key.Equals("discord", StringComparison.OrdinalIgnoreCase);
            list.Add(new(app, path, hasWindow, keep, keep is null && !voice && (hasWindow || known is { Default: true })));
        }
        return list;
    }

    private bool IsRunning(string service) => runner.Run("sc.exe", $"query \"{service}\"").Output.Split('\n')
        .Any(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"\b4\s+RUNNING"));

    /// <param name="beforeShell">Chamado logo antes de fechar a área de trabalho (para ligar o vigia). Falso cancela esse passo.</param>
    public IReadOnlyList<string> Enter(IReadOnlyList<ConsoleApp> close, ConsoleState state, Func<bool> beforeShell, Action<string>? progress = null)
    {
        var problems = new List<string>();
        state.Active = true;
        state.ShellClosed = false;
        state.Closed.Clear();
        state.StoppedServices.Clear();
        state.Save();

        foreach (var a in close.Where(a => a.Keep is null))
        {
            progress?.Invoke($"Fechando {a.App.Name}");
            if (!system.Close(a.App, 5000)) { problems.Add($"{a.App.Name} ficou aberto: pode estar esperando você salvar algo."); continue; }
            state.Closed.Add(new(a.App.Key, a.App.Name, a.Path));
            state.Save();
        }

        if (state.PauseServices)
            foreach (var s in Services.Where(s => IsRunning(s.Name)))
            {
                progress?.Invoke($"Pausando {s.Title}");
                state.StoppedServices.Add(s.Name); // antes de parar: se algo falhar no meio, ele ainda é religado
                state.Save();
                runner.Run("sc.exe", $"stop \"{s.Name}\"");
            }

        progress?.Invoke("Fechando a área de trabalho");
        if (!beforeShell()) problems.Add("A área de trabalho ficou aberta: não foi possível ligar o vigia que a traz de volta.");
        else
        {
            state.ShellClosed = true;
            state.Save();
            if (!system.CloseShell()) problems.Add("O Windows manteve a área de trabalho aberta.");
        }
        return problems;
    }

    /// <summary>Desfaz tudo. A área de trabalho volta primeiro. Também serve para recuperar depois de um fechamento à força.</summary>
    public IReadOnlyList<string> Exit(ConsoleState state, bool reopen, Action<string>? progress = null)
    {
        var problems = new List<string>();
        if (state.ShellClosed && !system.ShellRunning())
        {
            progress?.Invoke("Trazendo a área de trabalho de volta");
            if (!system.StartShell()) problems.Add("A área de trabalho não voltou: aperte Ctrl+Shift+Esc, clique em Executar nova tarefa e digite explorer.");
        }
        foreach (var s in state.StoppedServices)
        {
            progress?.Invoke($"Religando {Services.FirstOrDefault(x => x.Name == s)?.Title ?? s}");
            if (!IsRunning(s) && runner.Run("sc.exe", $"start \"{s}\"").Code != 0 && !IsRunning(s))
                problems.Add($"O serviço {s} não voltou sozinho; ele volta ao reiniciar o PC.");
        }
        if (reopen)
            foreach (var a in state.Closed)
            {
                // apps da Store não abrem pelo executável
                if (a.Path is null || a.Path.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase)) { problems.Add($"Abra {a.Name} pelo menu Iniciar."); continue; }
                progress?.Invoke($"Abrindo {a.Name}");
                if (!system.Start(a.Path)) problems.Add($"Não foi possível reabrir {a.Name}.");
            }
        state.Active = false;
        state.ShellClosed = false;
        state.Closed.Clear();
        state.StoppedServices.Clear();
        state.Save();
        return problems;
    }
}
