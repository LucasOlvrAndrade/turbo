using Turbo.Core.Boost;
using Xunit;

namespace Turbo.Core.Tests;

internal sealed class FakeHost : IProcessHost
{
    public readonly List<RunningProcess> Processes = [];
    public readonly List<string> Started = [];
    /// <summary>Processos que se recusam a fechar.</summary>
    public readonly HashSet<int> Stubborn = [];
    public bool StartFails;

    public IReadOnlyList<RunningProcess> List() => [.. Processes];

    public void Close(IReadOnlyList<RunningProcess> processes, int graceMs) =>
        Processes.RemoveAll(p => processes.Any(x => x.Id == p.Id) && !Stubborn.Contains(p.Id));

    public bool Start(string path)
    {
        if (StartFails) return false;
        Started.Add(path);
        return true;
    }
}

public class BoostTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"turbo-boost-{Guid.NewGuid():N}.json");
    private readonly FakeHost _host = new();
    private readonly HashSet<string> _running = ["wuauserv", "WSearch"];
    private readonly FakeRunner _runner;

    public BoostTests()
    {
        // sc.exe falso: "query" responde pelo conjunto _running; "stop" e "start" mexem nele.
        _runner = new FakeRunner((exe, args) =>
        {
            var name = args.Split('"')[1];
            if (args.StartsWith("query")) return (0, _running.Contains(name) ? "        ESTADO             : 4  RUNNING" : "        ESTADO             : 1  STOPPED");
            if (args.StartsWith("stop")) _running.Remove(name);
            if (args.StartsWith("start")) _running.Add(name);
            return (0, "");
        });
        _host.Processes.AddRange(
        [
            new(10, "chrome", 400_000_000, @"C:\Chrome\chrome.exe", true),
            new(11, "chrome", 200_000_000, @"C:\Chrome\chrome.exe", false),
            new(20, "OneDrive", 80_000_000, @"C:\OneDrive\OneDrive.exe", false),
            new(30, "Discord", 300_000_000, @"C:\Discord\Discord.exe", true),
            new(40, "steam", 150_000_000, @"C:\Steam\steam.exe", true),
        ]);
    }

    private GameBoost Boost() => new(_host, _runner);
    private BoostState State() => BoostState.Load(_file);

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    [Fact]
    public void Lista_so_o_que_esta_aberto_e_nunca_discord_ou_launchers()
    {
        var running = Boost().Running();
        Assert.Equal(["chrome", "onedrive"], running.Select(r => r.App.Id).Order());
        var chrome = running.Single(r => r.App.Id == "chrome");
        Assert.Equal(600_000_000, chrome.Memory);
        Assert.Equal(2, chrome.Count);
        Assert.DoesNotContain(GameBoost.Apps, a => a.Exes.Any(e => e is "Discord" or "steam" or "EpicGamesLauncher" or "RiotClientServices"));
    }

    [Fact]
    public void Ativar_fecha_os_escolhidos_pausa_servicos_e_guarda_para_desfazer()
    {
        var state = State();
        var report = Boost().Activate(new BoostOptions(["chrome", "onedrive", "spotify"], PauseServices: true, PurgeStandby: false), state);

        Assert.Equal(["Discord", "steam"], _host.Processes.Select(p => p.Name));
        Assert.Equal(2, report.AppsClosed);
        Assert.Equal(680_000_000, report.FreedBytes);
        Assert.Empty(report.Problems);
        Assert.Empty(_running);
        Assert.Equal(["wuauserv", "WSearch"], state.StoppedServices); // DoSvc não estava rodando: não entra

        var saved = State();
        Assert.True(saved.Active);
        Assert.Equal(@"C:\Chrome\chrome.exe", saved.Closed.Single(c => c.Id == "chrome").Path);
    }

    [Fact]
    public void Desativar_religa_servicos_e_reabre_programas()
    {
        var state = State();
        Boost().Activate(new BoostOptions(["chrome", "onedrive"], true, false), state);

        var problems = Boost().Deactivate(state, reopen: true);

        Assert.Empty(problems);
        Assert.Equal(["WSearch", "wuauserv"], _running.Order());
        Assert.Equal([@"C:\Chrome\chrome.exe", @"C:\OneDrive\OneDrive.exe"], _host.Started);
        var saved = State();
        Assert.False(saved.Active);
        Assert.Empty(saved.Closed);
        Assert.Empty(saved.StoppedServices);
    }

    [Fact]
    public void Sem_reabrir_so_religa_os_servicos()
    {
        var state = State();
        Boost().Activate(new BoostOptions(["chrome"], true, false), state);
        Boost().Deactivate(state, reopen: false);
        Assert.Empty(_host.Started);
        Assert.Contains("wuauserv", _running);
    }

    [Fact]
    public void Programa_que_nao_fecha_vira_aviso_e_nao_conta_memoria()
    {
        _host.Stubborn.Add(11);
        var report = Boost().Activate(new BoostOptions(["chrome"], false, false), State());
        Assert.Contains(report.Problems, p => p.Contains("Google Chrome"));
        Assert.Equal(400_000_000, report.FreedBytes);
        Assert.NotEmpty(_running); // serviços intocados sem a opção
    }

    [Fact]
    public void Falha_ao_reabrir_vira_aviso()
    {
        var state = State();
        Boost().Activate(new BoostOptions(["onedrive"], false, false), state);
        _host.StartFails = true;
        Assert.Contains(Boost().Deactivate(state, true), p => p.Contains("OneDrive"));
    }

    [Fact]
    public void Automatico_comeca_desligado_e_nao_faz_nada()
    {
        var state = State();
        Assert.False(state.AutoActivate);
        Assert.Null(Boost().OnGameStarted("cs2.exe", state, admin: true));
        Assert.False(state.Active);
        Assert.Equal(5, _host.Processes.Count);
    }

    [Fact]
    public void Automatico_ativa_quando_o_jogo_abre_e_desativa_quando_fecha()
    {
        var state = State();
        state.AutoActivate = true;
        state.Apps = ["chrome"];

        var report = Boost().OnGameStarted("cs2.exe", state, admin: true);
        Assert.NotNull(report);
        Assert.True(state.Active);
        Assert.Equal("cs2.exe", State().AutoGame);           // salvo: sobrevive se o Turbo fechar
        Assert.DoesNotContain(_host.Processes, p => p.Name == "chrome");
        Assert.Empty(_running);                              // serviços pausados (com administrador)

        Assert.Null(Boost().OnGameStarted("dota2.exe", state, true)); // já ativo: outro jogo não reativa
        Assert.Null(Boost().OnGameStopped("dota2.exe", state));       // nem desativa
        Assert.True(state.Active);

        Assert.NotNull(Boost().OnGameStopped("CS2.exe", state));
        Assert.False(state.Active);
        Assert.Null(state.AutoGame);
        Assert.Contains(@"C:\Chrome\chrome.exe", _host.Started);     // reabriu (padrão)
        Assert.Contains("wuauserv", _running);
    }

    [Fact]
    public void Sem_administrador_o_automatico_so_fecha_programas()
    {
        var state = State();
        state.AutoActivate = true;
        state.Apps = ["onedrive"];
        Boost().OnGameStarted("cs2.exe", state, admin: false);
        Assert.True(state.Active);
        Assert.Equal(2, _running.Count);
    }

    [Fact]
    public void Ativado_a_mao_o_automatico_nao_desativa()
    {
        var state = State();
        state.AutoActivate = true;
        Boost().Activate(new BoostOptions(["chrome"], false, false), state);
        Assert.Null(state.AutoGame);
        Assert.Null(Boost().OnGameStarted("cs2.exe", state, true));
        Assert.Null(Boost().OnGameStopped("cs2.exe", state));
        Assert.True(state.Active);
    }

    [Fact]
    public void Nao_reabrir_e_respeitado_no_automatico()
    {
        var state = State();
        state.AutoActivate = true;
        state.Reopen = false;
        state.Apps = ["chrome"];
        Boost().OnGameStarted("cs2.exe", state, false);
        Boost().OnGameStopped("cs2.exe", state);
        Assert.Empty(_host.Started);
    }

    [Fact]
    public void Ids_unicos()
    {
        Assert.Equal(GameBoost.Apps.Count, GameBoost.Apps.Select(a => a.Id).Distinct().Count());
        Assert.Equal(GameBoost.Services.Count, GameBoost.Services.Select(s => s.Name).Distinct().Count());
    }
}

public class PrivilegeTests
{
    [Fact]
    public void Permissao_que_a_conta_tem_e_ativada_de_verdade()
    {
        // Toda conta tem esta permissão, então não depende de administrador. Usa o mesmo caminho da limpeza do cache.
        Assert.True(StandbyMemory.EnablePrivilege("SeIncreaseWorkingSetPrivilege"));
    }

    [Fact]
    public void Permissao_inexistente_e_recusada() => Assert.False(StandbyMemory.EnablePrivilege("SeTurboNaoExiste"));
}
