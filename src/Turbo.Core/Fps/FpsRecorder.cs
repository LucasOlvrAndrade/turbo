using System.Diagnostics;
using System.Text.Json;
using Turbo.Core.Storage;

namespace Turbo.Core.Fps;

/// <summary>Uma partida gravada.</summary>
public sealed record FpsSession
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required string Game { get; init; }
    public required string Exe { get; init; }
    public DateTime At { get; init; }
    public required FpsStats Stats { get; init; }
    /// <summary>Ajustes do Turbo ativos durante a gravação.</summary>
    public List<string> Tweaks { get; init; } = [];
    public bool Boost { get; init; }
    /// <summary>Gravada sozinha, pelo modo automático.</summary>
    public bool Auto { get; init; }
}

/// <summary>Sessões gravadas e a escolha do modo automático. Fica em fps.json.</summary>
public sealed class FpsHistory
{
    public const int Max = 200;

    /// <summary>Modo automático: começa desligado e só grava se o usuário ligar.</summary>
    public bool Auto { get; set; }
    public List<FpsSession> Sessions { get; set; } = [];

    private string? _file;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static FpsHistory Load(string? file = null)
    {
        file ??= AppPaths.File("fps.json");
        FpsHistory h;
        try { h = JsonSerializer.Deserialize<FpsHistory>(File.ReadAllText(file)) ?? new FpsHistory(); }
        catch (Exception e) when (e is IOException or JsonException) { h = new FpsHistory(); }
        h._file = file;
        return h;
    }

    public void Save() => File.WriteAllText(_file ??= AppPaths.File("fps.json"), JsonSerializer.Serialize(this, Options));

    public void Add(FpsSession s)
    {
        Sessions.Add(s);
        if (Sessions.Count > Max) Sessions.RemoveRange(0, Sessions.Count - Max);
    }

    /// <summary>A gravação anterior do mesmo jogo, para comparar.</summary>
    public FpsSession? Previous(FpsSession s) =>
        Sessions.Where(x => x.At < s.At && string.Equals(x.Exe, s.Exe, StringComparison.OrdinalIgnoreCase)).MaxBy(x => x.At);
}

/// <summary>Decide quando o modo automático começa a gravar. Separado do relógio para poder ser testado.</summary>
public sealed class FpsAutoTrigger
{
    private readonly HashSet<string> _seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Recebe os jogos conhecidos que estão abertos agora e devolve o que acabou de abrir (ou nulo).
    /// Um jogo só dispara de novo depois de fechar, para não gravar duas vezes a mesma partida.
    /// </summary>
    public string? Tick(IReadOnlyCollection<string> runningGameExes, bool recording)
    {
        _seen.IntersectWith(runningGameExes);
        string? start = null;
        foreach (var exe in runningGameExes)
        {
            if (_seen.Contains(exe)) continue;
            if (!recording && start is null) start = exe;
            _seen.Add(exe);
        }
        return start;
    }
}

/// <summary>
/// Grava o FPS de um jogo com o PresentMon da Intel. O PresentMon lê os eventos de apresentação de quadros do
/// próprio Windows (ETW): não injeta nada no jogo, então não há o que um anti-cheat estranhar. Exige administrador.
/// </summary>
public sealed class FpsRecorder
{
    public const string Session = "TurboFps";

    public static string ToolPath => Path.Combine(AppContext.BaseDirectory, "presentmon", "PresentMon.exe");
    public static bool Available => File.Exists(ToolPath);

    private Process? _process;
    private string? _csv;

    public string? Exe { get; private set; }
    public DateTime? Since { get; private set; }
    public bool Recording => _process is { HasExited: false };

    /// <summary>Começa a gravar. Sem <paramref name="seconds"/>, grava até o jogo fechar ou <see cref="Stop"/>.</summary>
    public void Start(string exe, int? seconds)
    {
        if (Recording) throw new InvalidOperationException("Já existe uma gravação em andamento.");
        if (!Available) throw new FileNotFoundException("O PresentMon não está na pasta do Turbo. Reinstale o Turbo.");
        var dir = Path.Combine(AppPaths.Root, "fps");
        Directory.CreateDirectory(dir);
        _csv = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        var args = $"--process_name \"{exe}\" --output_file \"{_csv}\" --no_console_stats --session_name {Session} --stop_existing_session --terminate_on_proc_exit";
        if (seconds is { } s) args += $" --timed {s} --terminate_after_timed";
        Denied = false;
        var psi = new ProcessStartInfo(ToolPath, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        _process = Process.Start(psi) ?? throw new InvalidOperationException("Não foi possível iniciar o PresentMon.");
        _process.OutputDataReceived += (_, _) => { };
        _process.ErrorDataReceived += (_, e) => { if (e.Data?.Contains("access denied", StringComparison.OrdinalIgnoreCase) == true) Denied = true; };
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
        Exe = exe;
        Since = DateTime.Now;
    }

    /// <summary>O Windows recusou a gravação: falta administrador.</summary>
    public bool Denied { get; private set; }

    /// <summary>Espera a gravação terminar sozinha (tempo esgotado ou jogo fechado).</summary>
    public async Task WaitAsync(CancellationToken token = default)
    {
        if (_process is { } p) await p.WaitForExitAsync(token);
    }

    /// <summary>Encerra a gravação pedindo ao próprio PresentMon que feche a sessão, para o arquivo sair completo.</summary>
    public void Stop()
    {
        if (_process is not { HasExited: false } p) return;
        try
        {
            using var stopper = Process.Start(new ProcessStartInfo(ToolPath, $"--session_name {Session} --terminate_existing_session") { UseShellExecute = false, CreateNoWindow = true });
            stopper?.WaitForExit(5000);
            if (!p.WaitForExit(5000)) p.Kill();
        }
        catch (InvalidOperationException) { /* já terminou */ }
    }

    /// <summary>Lê o arquivo da gravação que terminou, apaga e devolve o resumo (nulo se o jogo quase não desenhou quadros).</summary>
    public FpsStats? Collect()
    {
        if (Recording) throw new InvalidOperationException("A gravação ainda está em andamento.");
        var csv = _csv;
        var exe = Exe;
        _process?.Dispose();
        _process = null;
        _csv = null;
        if (csv is null || !File.Exists(csv)) return null;
        try { return FpsStats.From(PresentMonCsv.FrameTimes(File.ReadLines(csv), exe)); }
        finally { try { File.Delete(csv); } catch (IOException) { } }
    }
}
