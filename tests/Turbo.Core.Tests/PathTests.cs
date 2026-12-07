using System.Net;
using System.Runtime.InteropServices;
using Turbo.Core.Net;
using Xunit;

namespace Turbo.Core.Tests;

public class PathTests
{
    /// <summary>Série de medidas a cada <paramref name="step"/> segundos, com picos e perdas onde pedido.</summary>
    private static List<Sample> Series(int count, double ms, double step = 0.25, Func<double, double?>? at = null) =>
        [.. Enumerable.Range(0, count).Select(i => i * step).Select(t => new Sample(t, at is null ? ms : at(t)))];

    private static WifiInfo Wifi(int signal = 90, WifiBand band = WifiBand.Ghz5, int channel = 36, params WifiNetwork[] neighbors) =>
        new("Casa", "aa:bb:cc:dd:ee:01", "Intel Wi-Fi", signal, -50, channel, band, "Wi-Fi 6 (802.11ax)", 866, 866, neighbors);

    [Fact]
    public void Estatisticas_do_trecho()
    {
        var s = SegmentStats.From(Series(100, 3, at: t => t == 10 ? 80 : t == 20 ? null : 3));
        Assert.Equal(3, s.Median);
        Assert.Equal(1, s.Loss);
        Assert.Equal([10, 20], s.Spikes);
        Assert.True(s.Bad); // 1% de perda já atrapalha
        Assert.Equal(SegmentStats.Empty, SegmentStats.From([]));
    }

    [Fact]
    public void Pico_longo_conta_como_um_evento()
    {
        // 1,5 s de picos seguidos e outro 5 s depois: dois eventos
        var s = SegmentStats.From(Series(200, 4, at: t => t is >= 10 and < 11.5 || t == 16 ? 120 : 4));
        Assert.Equal([10, 16], s.Spikes);
        Assert.Equal(0, s.Loss);
    }

    [Fact]
    public void Picos_a_cada_minuto_sao_a_busca_de_redes()
    {
        Assert.True(PathDiagnosis.IsPeriodic([12, 72.5, 131, 192]));
        Assert.False(PathDiagnosis.IsPeriodic([12, 72])); // dois eventos não bastam
        Assert.False(PathDiagnosis.IsPeriodic([5, 9, 30, 31, 100])); // irregular
    }

    [Fact]
    public void Culpa_o_wifi_quando_o_roteador_ja_falha()
    {
        var local = SegmentStats.From(Series(720, 3, at: t => t % 60 is >= 20 and < 20.5 ? 250 : 3));
        var good = SegmentStats.From(Series(180, 18, 1));
        var d = PathDiagnosis.Diagnose(local, good, good, "São Paulo", Wifi(signal: 40, band: WifiBand.Ghz24, channel: 6), cable: false);

        Assert.Equal(Verdict.Local, d.Verdict);
        Assert.Contains("Wi-Fi", d.Title);
        Assert.True(d.Periodic);
        Assert.Contains(d.Tips, t => t.Contains("busca automática de redes"));
        Assert.Contains(d.Tips, t => t.Contains("Sinal fraco (40%"));
        Assert.Contains(d.Tips, t => t.Contains("2,4 GHz"));
    }

    [Fact]
    public void Culpa_a_operadora_so_quando_o_problema_segue_ate_o_servidor()
    {
        var local = SegmentStats.From(Series(400, 2));
        var isp = SegmentStats.From(Series(200, 9, 0.5, t => t % 10 == 0 ? null : 9));
        var server = SegmentStats.From(Series(100, 20, 1, t => t % 10 == 0 ? null : 20));
        Assert.Equal(Verdict.Isp, PathDiagnosis.Diagnose(local, isp, server, "São Paulo", null, cable: true).Verdict);

        // roteador da operadora que ignora ping de vez em quando, com o servidor perfeito: não é problema
        var fine = SegmentStats.From(Series(100, 20, 1));
        Assert.Equal(Verdict.Ok, PathDiagnosis.Diagnose(local, isp, fine, "São Paulo", null, cable: true).Verdict);
    }

    [Fact]
    public void Culpa_a_rota_quando_so_o_servidor_falha()
    {
        var local = SegmentStats.From(Series(400, 2));
        var isp = SegmentStats.From(Series(200, 9, 0.5));
        var server = SegmentStats.From(Series(100, 140, 1, t => t % 20 == 0 ? null : 140));
        var d = PathDiagnosis.Diagnose(local, isp, server, "Virgínia, EUA", null, cable: false);
        Assert.Equal(Verdict.Route, d.Verdict);
        Assert.Contains("Virgínia, EUA", d.Title);
    }

    [Fact]
    public void Tudo_estavel()
    {
        var d = PathDiagnosis.Diagnose(SegmentStats.From(Series(400, 2)), SegmentStats.From(Series(200, 9, 0.5)), SegmentStats.From(Series(100, 20, 1)), "São Paulo", null, true);
        Assert.Equal(Verdict.Ok, d.Verdict);
        Assert.Empty(d.Tips);
        Assert.Contains("2,0 ms", d.Detail);
    }

    [Fact]
    public void Canais_e_bandas()
    {
        Assert.Equal((WifiBand.Ghz24, 1), (Turbo.Core.Net.Wifi.BandOf(2412), Turbo.Core.Net.Wifi.ChannelOf(2412)));
        Assert.Equal(14, Turbo.Core.Net.Wifi.ChannelOf(2484));
        Assert.Equal((WifiBand.Ghz5, 36), (Turbo.Core.Net.Wifi.BandOf(5180), Turbo.Core.Net.Wifi.ChannelOf(5180)));
        Assert.Equal((WifiBand.Ghz6, 1), (Turbo.Core.Net.Wifi.BandOf(5955), Turbo.Core.Net.Wifi.ChannelOf(5955)));
        Assert.True(Turbo.Core.Net.Wifi.Overlaps(WifiBand.Ghz24, 6, 9));
        Assert.False(Turbo.Core.Net.Wifi.Overlaps(WifiBand.Ghz24, 1, 6));
        Assert.False(Turbo.Core.Net.Wifi.Overlaps(WifiBand.Ghz5, 36, 40));
    }

    [Fact]
    public void Vizinhos_no_mesmo_canal_e_canal_sugerido()
    {
        var info = Wifi(band: WifiBand.Ghz24, channel: 6, neighbors:
        [
            new("Vizinho1", "11:00:00:00:00:01", 6, WifiBand.Ghz24, -55),
            new("Vizinho1-Visitante", "11:00:00:00:00:02", 6, WifiBand.Ghz24, -55), // mesmo roteador
            new("Vizinho2", "22:00:00:00:00:01", 7, WifiBand.Ghz24, -60),
            new("Vizinho3", "33:00:00:00:00:01", 4, WifiBand.Ghz24, -70),
            new("Longe", "44:00:00:00:00:01", 6, WifiBand.Ghz24, -90),           // fraco demais
            new("Vizinho5", "55:00:00:00:00:01", 11, WifiBand.Ghz24, -75),
            new("Casa", "aa:bb:cc:dd:ee:01", 6, WifiBand.Ghz24, -50),           // a própria rede
        ]);
        Assert.Equal(["Vizinho1", "Vizinho2", "Vizinho3"], info.Competing.Select(n => n.Ssid).Order());
        Assert.Equal(1, Turbo.Core.Net.Wifi.BestChannel(info));
        Assert.Contains(PathDiagnosis.WifiTips(info), t => t.Contains("troque para o canal 1"));
    }

    [Fact]
    public void Enderecos_privados_nao_sao_da_operadora()
    {
        Assert.True(PathMonitor.IsPrivate(IPAddress.Parse("192.168.0.1")));
        Assert.True(PathMonitor.IsPrivate(IPAddress.Parse("10.20.0.1")));
        Assert.True(PathMonitor.IsPrivate(IPAddress.Parse("172.20.1.1")));
        Assert.False(PathMonitor.IsPrivate(IPAddress.Parse("100.64.10.1"))); // CGNAT: já é a operadora
        Assert.False(PathMonitor.IsPrivate(IPAddress.Parse("189.1.2.3")));
    }

    [Fact]
    public void Estruturas_do_windows_tem_o_tamanho_certo()
    {
        Assert.Equal(532, Marshal.SizeOf<WlanApi.InterfaceInfo>());
        Assert.Equal(604, Marshal.SizeOf<WlanApi.ConnectionAttributes>()); // 4 + 4 + 512 + 68 (associação) + 16 (segurança)
        Assert.Equal(360, Marshal.SizeOf<WlanApi.BssEntry>());
    }
}
