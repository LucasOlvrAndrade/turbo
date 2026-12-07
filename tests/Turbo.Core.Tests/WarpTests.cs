using Turbo.Core.Net;
using Xunit;

namespace Turbo.Core.Tests;

public class WarpTests
{
    /// <summary>warp-cli falso: guarda o estado, o cadastro e o modo.</summary>
    private sealed class FakeWarp
    {
        public bool Registered = true, Connected;
        public string Mode = "warp";
        public readonly List<string> Calls = [];
        public readonly string Cli = typeof(WarpTests).Assembly.Location; // um arquivo que existe

        public FakeRunner Runner => new((exe, args) =>
        {
            Calls.Add(args);
            var cmd = args.Replace("--accept-tos ", "");
            return cmd switch
            {
                "--json status" => (0, Registered ? "{\"status\": \"" + (Connected ? "Connected" : "Disconnected") + "\", \"reason\": \"Manual\"}" : """{"status": "Unable", "reason": "Registration Missing due to: Daemon Startup"}"""),
                "--json settings" => (0, "{\"settings\": {\"operation_mode\": \"" + Mode + "\"}}"),
                "connect" when Registered => Set(() => Connected = true),
                "connect" => (1, ""),
                "disconnect" => Set(() => Connected = false),
                "registration new" => Set(() => Registered = true, "Success"),
                _ => (0, ""),
            };
        });

        private static (int, string) Set(Action a, string output = "Success")
        {
            a();
            return (0, output);
        }
    }

    private static ProbeResult P(double? median, double loss = 0, double jitter = 1)
    {
        if (median is null) return new([null, null, null, null]);
        var samples = new List<double?> { median - jitter / 2, median + jitter / 2, median - jitter / 2, median + jitter / 2 };
        var lost = (int)Math.Round(loss / 100 * 20);
        var list = Enumerable.Range(0, 20).Select(i => i < lost ? null : samples[i % 4]).ToList();
        return new(list);
    }

    [Fact]
    public void Le_o_estado_do_json()
    {
        Assert.Equal(WarpState.Connected, Warp.ParseStatus("""{"status": "Connected"}"""));
        Assert.Equal(WarpState.Disconnected, Warp.ParseStatus("""{"status": "Disconnected", "reason": "Manual"}"""));
        Assert.Equal(WarpState.Unknown, Warp.ParseStatus("lixo"));
        Assert.True(Warp.MissingRegistration("Status update: Unable\nReason: Registration Missing due to: Daemon Startup"));
        Assert.Equal(WarpState.NotInstalled, new Warp(new FakeRunner(), @"C:\nao\existe\warp-cli.exe").Status());
    }

    [Fact]
    public void Comparar_volta_ao_desligado()
    {
        var fake = new FakeWarp();
        var warp = new Warp(fake.Runner, fake.Cli);
        var round = 0;
        var (result, error) = warp.Compare(() => ++round == 1 ? P(140) : P(118));

        Assert.Null(error);
        Assert.Equal(22, result!.Gain!.Value, 3);
        Assert.False(fake.Connected); // o Turbo não deixa o WARP ligado por conta própria
        Assert.Equal(RouteChoice.Warp, Warp.Choose(result));
    }

    [Fact]
    public void Comparar_mede_a_rota_normal_com_o_warp_desligado_e_religa_depois()
    {
        var fake = new FakeWarp { Connected = true };
        var warp = new Warp(fake.Runner, fake.Cli);
        var states = new List<bool>();
        warp.Compare(() => { states.Add(fake.Connected); return P(30); });
        Assert.Equal([false, true], states);
        Assert.True(fake.Connected); // estava ligado: continua ligado
    }

    [Fact]
    public void Primeira_vez_cadastra_antes_de_ligar()
    {
        var fake = new FakeWarp { Registered = false };
        Assert.Null(new Warp(fake.Runner, fake.Cli).Connect());
        Assert.Contains("--accept-tos registration new", fake.Calls);
        Assert.True(fake.Connected);
    }

    [Fact]
    public void Modo_so_dns_nao_serve_para_rota()
    {
        var fake = new FakeWarp { Mode = "doh" };
        Assert.Contains("só muda o DNS", new Warp(fake.Runner, fake.Cli).Connect());
        Assert.True(Warp.TunnelMode("warp+doh"));
        Assert.False(Warp.TunnelMode("proxy"));
    }

    [Fact]
    public void Escolha_da_rota()
    {
        Assert.Equal(RouteChoice.Warp, Warp.Choose(new(P(140), P(120))));            // 20 ms mais rápido
        Assert.Equal(RouteChoice.Tie, Warp.Choose(new(P(20), P(22))));               // diferença que não se sente
        Assert.Equal(RouteChoice.Direct, Warp.Choose(new(P(20), P(35))));            // WARP piora
        Assert.Equal(RouteChoice.Warp, Warp.Choose(new(P(140, loss: 10), P(142))));  // mesma velocidade, sem perda
        Assert.Equal(RouteChoice.Direct, Warp.Choose(new(P(140), P(130, loss: 15)))); // mais rápido, mas perdendo pacotes
        Assert.Equal(RouteChoice.Failed, Warp.Choose(new(P(null), P(null))));
    }
}
