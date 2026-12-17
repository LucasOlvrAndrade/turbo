using Turbo.Core.Boost;
using Turbo.Core.Games;
using Turbo.Core.Memory;
using Xunit;

namespace Turbo.Core.Tests;

public class ConsoleModeTests : IDisposable
{
    private sealed class FakeSystem : IConsoleSystem
    {
        public bool Shell = true;
        public readonly HashSet<string> Refuses = [];
        public readonly List<string> Log = [];
        public bool Close(AppUsage app, int graceMs) { Log.Add($"fecha {app.Key}"); return !Refuses.Contains(app.Key); }
        public bool ShellRunning() => Shell;
        public bool CloseShell() { Log.Add("fecha shell"); Shell = false; return true; }
        public bool StartShell() { Log.Add("abre shell"); Shell = true; return true; }
        public bool Start(string path) { Log.Add($"abre {path}"); return true; }
    }

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"turbo-console-{Guid.NewGuid():N}.json");
    private readonly FakeSystem _system = new();
    private readonly HashSet<string> _running = ["WSearch", "Spooler"];

    public void Dispose() => File.Delete(_file);

    private FakeRunner Runner() => new((_, args) =>
    {
        var name = args.Split('"')[1];
        if (args.StartsWith("stop")) _running.Remove(name);
        if (args.StartsWith("start")) _running.Add(name);
        return (0, _running.Contains(name) ? "STATE : 4  RUNNING" : "STATE : 1  STOPPED");
    });

    private static AppUsage App(string key, int pid) => new(key, key, [new ProcInfo(pid, key, 1, 100, 100, 0, pid)], 100, 0, false, false);
    private static ConsoleApp Closable(string key, int pid, string path) => new(App(key, pid), path, true, null, true);

    [Fact]
    public void Entra_e_sai_desfazendo_tudo()
    {
        var state = ConsoleState.Load(_file);
        var mode = new ConsoleMode(_system, Runner());
        _system.Refuses.Add("word");
        var problems = mode.Enter([Closable("chrome", 1, @"C:\c.exe"), Closable("word", 2, @"C:\w.exe")], state, () => { _system.Log.Add("vigia"); return true; });

        Assert.Contains("word", Assert.Single(problems));
        Assert.Equal(["fecha chrome", "fecha word", "vigia", "fecha shell"], _system.Log); // o vigia entra antes de a área de trabalho sair
        Assert.Empty(_running);

        // o Turbo caiu: o estado salvo basta para desfazer
        _system.Log.Clear();
        var saved = ConsoleState.Load(_file);
        Assert.True(saved is { Active: true, ShellClosed: true });
        Assert.Empty(mode.Exit(saved, reopen: true));
        Assert.Equal(["abre shell", @"abre C:\c.exe"], _system.Log); // o que não fechou não é reaberto
        Assert.Equal(["Spooler", "WSearch"], _running.Order());
        Assert.False(ConsoleState.Load(_file).Active);
    }

    [Fact]
    public void Sem_vigia_nao_fecha_a_area_de_trabalho()
    {
        var state = ConsoleState.Load(_file);
        var problems = new ConsoleMode(_system, Runner()).Enter([], state, () => false);
        Assert.Single(problems);
        Assert.True(_system.Shell);
        Assert.False(state.ShellClosed);
    }

    [Fact]
    public void Depois_de_reiniciar_o_pc_nao_abre_outra_area_de_trabalho()
    {
        var state = ConsoleState.Load(_file);
        (state.Active, state.ShellClosed) = (true, true);
        new ConsoleMode(_system, Runner()).Exit(state, reopen: false);
        Assert.DoesNotContain("abre shell", _system.Log);
    }

    [Fact]
    public void Separa_o_que_fecha_do_que_fica()
    {
        var paths = new Dictionary<int, string>
        {
            [1] = @"C:\Google\chrome.exe", [2] = @"C:\Steam\steam.exe", [3] = @"C:\Discord\discord.exe", [4] = @"C:\Logi\lghub.exe",
            [5] = @"C:\Jogos\cs2.exe", [6] = @"C:\TV\teamviewer.exe", [7] = @"C:\Windows\System32\peca.exe", [8] = @"C:\MS\onedrive.exe", [9] = @"C:\NV\nvapp.exe",
        };
        AppUsage[] apps = [App("chrome", 1), App("steam", 2), App("discord", 3), App("lghub", 4), App("cs2", 5), App("teamviewer", 6), App("peca", 7), App("onedrive", 8), App("nvapp", 9)];
        var list = ConsoleMode.Classify(apps, p => paths[p], p => p.Contains("NV") ? "NVIDIA Corporation" : "X", new HashSet<int> { 1, 2, 3, 5, 6, 9 }, ["cs2.exe"], @"C:\Windows")
            .ToDictionary(a => a.App.Key);

        Assert.Equal(["chrome", "onedrive"], list.Values.Where(a => a.Suggested).Select(a => a.App.Key).Order());
        Assert.Equal(["cs2", "nvapp", "steam", "teamviewer"], list.Values.Where(a => a.Keep is not null).Select(a => a.App.Key).Order());
        Assert.True(list["discord"] is { Keep: null, Suggested: false }); // conversa: o usuário decide
        Assert.True(list["lghub"] is { Keep: null, Suggested: false });   // sem janela: pode ser do teclado
        Assert.DoesNotContain("peca", list.Keys);
    }

    [Fact]
    public void Monta_como_abrir_cada_jogo()
    {
        Assert.Equal("steam://rungameid/730", GameLibrary.SteamLaunch("730")!.File);
        Assert.Null(GameLibrary.SteamLaunch("730 & calc"));
        Assert.Equal("com.epicgames.launcher://apps/Fortnite?action=launch&silent=true", GameLibrary.EpicLaunch("""{"AppName":"Fortnite"}""")!.File);
        Assert.Null(GameLibrary.EpicLaunch("""{"DisplayName":"x"}"""));
    }
}
