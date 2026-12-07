using Turbo.Core.Boost;
using Turbo.Core.Tweaks;
using Xunit;

namespace Turbo.Core.Tests;

public class WifiTweakTests : IDisposable
{
    private const string Wifi = WifiPowerAction.NetClass + @"\0003";
    private const string Ethernet = WifiPowerAction.NetClass + @"\0001";
    private readonly FakeRegistry _reg = new();
    private (int Ac, int Dc) _plan = (0, 2);
    private readonly FakeRunner _runner;
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"turbo-wifi-{Guid.NewGuid():N}.json");

    public WifiTweakTests()
    {
        // powercfg falso, com a saída real em português
        _runner = new FakeRunner((exe, args) =>
        {
            if (exe != "powercfg.exe") return (0, "");
            var parts = args.Split(' ');
            if (parts[0] == "/setacvalueindex") _plan.Ac = int.Parse(parts[^1]);
            if (parts[0] == "/setdcvalueindex") _plan.Dc = int.Parse(parts[^1]);
            return (0, $"""
                GUID do Esquema de Energia: 381b4222-f694-41f0-9685-ff5bb260df2e  (Equilibrado)
                  GUID de Subgrupos: 19cbb8fa-5279-450e-9fac-8a3d5fedd0c1  (Configurações de Adaptadores Sem Fio)
                    GUID de Configuração de Energia: 12bbebe6-58d6-4636-95bb-3217ef867c1a  (Modo de economia de energia)
                      Índice de Configurações Possíveis: 000
                      Nome Amigável de Configuração Possível: Desempenho Máximo
                    Índice de Configurações de Correntes Alternadas Atuais: 0x{_plan.Ac:x8}
                    Índice de Configurações de Correntes Contínuas Atuais: 0x{_plan.Dc:x8}
                """);
        });
        _reg.Write(Wifi, "*IfType", RegKind.DWord, 71);
        _reg.Write(Ethernet, "*IfType", RegKind.DWord, 6);
        _reg.Write(WifiPowerAction.NetClass + @"\Properties", "x", RegKind.DWord, 1); // subchave que não é placa
    }

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    private TweakContext Ctx => new(_reg, _runner);

    [Fact]
    public void Acha_so_as_placas_wifi()
    {
        Assert.Equal([Wifi], WifiPowerAction.Adapters(Ctx));
        Assert.True(new WifiPowerAction().IsAvailable(Ctx));
        Assert.False(new WifiPowerAction().IsAvailable(new TweakContext(new FakeRegistry(), _runner)));
    }

    [Fact]
    public void Aplica_e_desfaz_com_os_valores_anteriores()
    {
        var action = new WifiPowerAction();
        Assert.Equal((0, 2), WifiPowerAction.ReadPlan(Ctx));
        Assert.False(action.IsActive(Ctx));

        var backup = action.Capture(Ctx);
        action.Apply(Ctx);
        Assert.True(action.IsActive(Ctx));
        Assert.Equal((0, 0), _plan);
        Assert.Equal(24, _reg.Read(Wifi, "PnPCapabilities").Value);
        Assert.False(_reg.Read(Ethernet, "PnPCapabilities").Exists); // cabo não muda

        action.Revert(Ctx, backup);
        Assert.Equal((0, 2), _plan);
        Assert.False(_reg.Read(Wifi, "PnPCapabilities").Exists); // não existia antes
        Assert.Contains("powercfg.exe /setactive SCHEME_CURRENT", _runner.Calls);
    }

    [Fact]
    public void Valor_antigo_da_placa_volta()
    {
        _reg.Write(Wifi, "PnPCapabilities", RegKind.DWord, 8);
        var action = new WifiPowerAction();
        var backup = action.Capture(Ctx);
        action.Apply(Ctx);
        action.Revert(Ctx, backup);
        Assert.Equal(8, _reg.Read(Wifi, "PnPCapabilities").Value);
    }

    [Fact]
    public void Modo_jogo_pausa_e_religa_a_busca_de_redes()
    {
        var host = new FakeHost();
        var boost = new GameBoost(host, _runner, () => ["Wi-Fi"]);
        var state = BoostState.Load(_file);

        boost.Activate(new BoostOptions([], false, false, PauseWifiScan: true), state);
        Assert.Contains("netsh.exe wlan set autoconfig enabled=no interface=\"Wi-Fi\"", _runner.Calls);
        Assert.Equal(["Wi-Fi"], BoostState.Load(_file).PausedWifi); // salvo: volta mesmo se o Turbo fechar

        Assert.Empty(boost.Deactivate(state, reopen: false));
        Assert.Contains("netsh.exe wlan set autoconfig enabled=yes interface=\"Wi-Fi\"", _runner.Calls);
        Assert.Empty(state.PausedWifi);
    }

    [Fact]
    public void Busca_de_redes_comeca_desligada_e_exige_administrador()
    {
        var state = BoostState.Load(_file);
        Assert.False(state.PauseWifiScan);
        state.PauseWifiScan = true;
        Assert.True(GameBoost.SavedOptions(state, admin: true).PauseWifiScan);
        Assert.False(GameBoost.SavedOptions(state, admin: false).PauseWifiScan);
    }

    [Fact]
    public void Recusa_do_windows_vira_aviso_e_nao_fica_para_religar()
    {
        var runner = new FakeRunner((exe, _) => exe == "netsh.exe" ? (1, "") : (0, ""));
        var state = BoostState.Load(_file);
        var report = new GameBoost(new FakeHost(), runner, () => ["Wi-Fi"]).Activate(new BoostOptions([], false, false, true), state);
        Assert.Contains(report.Problems, p => p.Contains("busca de redes"));
        Assert.Empty(state.PausedWifi);
    }
}
