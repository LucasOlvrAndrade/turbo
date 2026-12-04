using Turbo.Core.Net;
using Turbo.Core.Tweaks;
using Xunit;

namespace Turbo.Core.Tests;

public class NetTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"turbo-state-{Guid.NewGuid():N}.json");
    private readonly FakeRegistry _reg = new();
    private readonly FakeRunner _runner;

    private const string Wifi = "{AAAA}";
    private const string Cabo = "{BBBB}";
    private const string Desligada = "{CCCC}";

    public NetTests()
    {
        // O netsh falso grava no registro falso, como o de verdade faz.
        _runner = new FakeRunner((exe, args) =>
        {
            if (exe != "netsh.exe") return (0, "");
            var guid = args.Contains("\"Wi-Fi\"") ? Wifi : Cabo;
            var path = $@"{DnsAction.TcpipRoot}\{guid}";
            var addr = System.Text.RegularExpressions.Regex.Match(args, @"address=(\S+)").Groups[1].Value;
            if (args.Contains("source=dhcp")) _reg.Delete(path, "NameServer");
            else if (args.Contains("set dnsservers")) _reg.Write(path, "NameServer", RegKind.String, addr);
            else _reg.Write(path, "NameServer", RegKind.String, _reg.Read(path, "NameServer").Value + "," + addr);
            return (0, "");
        });
        Adapter(Wifi, "Wi-Fi", dhcp: "192.168.0.10");
        Adapter(Cabo, "Ethernet", ip: "10.0.0.5");
        _reg.Write($@"{DnsAction.TcpipRoot}\{Cabo}", "NameServer", RegKind.String, "10.0.0.1");
        Adapter(Desligada, "Bluetooth");
    }

    private void Adapter(string guid, string name, string? dhcp = null, string? ip = null)
    {
        var path = $@"{DnsAction.TcpipRoot}\{guid}";
        _reg.Write(path, "EnableDHCP", RegKind.DWord, dhcp is null ? 0 : 1);
        if (dhcp is not null) _reg.Write(path, "DhcpIPAddress", RegKind.String, dhcp);
        if (ip is not null) _reg.Write(path, "IPAddress", RegKind.MultiString, new[] { ip });
        _reg.Write($@"{DnsAction.NetworkRoot}\{guid}\Connection", "Name", RegKind.String, name);
    }

    private string? Servers(string guid) => _reg.Read($@"{DnsAction.TcpipRoot}\{guid}", "NameServer").Value as string;

    private TweakEngine Engine() => new(new TweakContext(_reg, _runner), new TweakStore(_file), DnsProviders.Tweaks);

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    [Fact]
    public void Trocar_o_dns_vale_para_todas_as_conexoes_com_ip()
    {
        var engine = Engine();
        Assert.True(engine.Apply("dns-cloudflare").Ok);

        Assert.Equal("1.1.1.1,1.0.0.1", Servers(Wifi));
        Assert.Equal("1.1.1.1,1.0.0.1", Servers(Cabo));
        Assert.Null(Servers(Desligada));
        Assert.DoesNotContain(_runner.Calls, c => c.Contains("Bluetooth"));
        Assert.Contains("ipconfig.exe /flushdns", _runner.Calls);
        Assert.True(engine.GetStatus().Single(s => s.Tweak.Id == "dns-cloudflare").Active);
        Assert.False(engine.GetStatus().Single(s => s.Tweak.Id == "dns-google").Active);
    }

    [Fact]
    public void Reverter_devolve_o_dns_de_cada_conexao()
    {
        var engine = Engine();
        engine.Apply("dns-google");
        Assert.True(engine.Revert("dns-google").Ok);

        Assert.Null(Servers(Wifi));              // vinha do roteador: volta para automático
        Assert.Equal("10.0.0.1", Servers(Cabo)); // estava definido à mão: volta ao mesmo servidor
        Assert.Contains(_runner.Calls, c => c.Contains("name=\"Wi-Fi\" source=dhcp"));
    }

    [Fact]
    public void Sem_conexao_com_ip_o_ajuste_fica_indisponivel()
    {
        var engine = new TweakEngine(new TweakContext(new FakeRegistry(), _runner), new TweakStore(_file), DnsProviders.Tweaks);
        Assert.All(engine.GetStatus(), s => Assert.False(s.Available));
        Assert.False(engine.Apply("dns-quad9").Ok);
    }

    [Fact]
    public void Netsh_recusando_vira_erro_explicado()
    {
        var engine = new TweakEngine(new TweakContext(_reg, new FakeRunner((_, _) => (1, ""))), new TweakStore(_file), DnsProviders.Tweaks);
        var r = engine.Apply("dns-cloudflare");
        Assert.False(r.Ok);
        Assert.Contains("recusou", r.Error);
    }

    [Theory]
    [InlineData("1.1.1.1,1.0.0.1", 2)]
    [InlineData("8.8.8.8 8.8.4.4", 2)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    public void Lista_de_servidores_aceita_virgula_e_espaco(string? list, int count) =>
        Assert.Equal(count, DnsAction.Split(list).Count);

    [Fact]
    public void Pergunta_de_dns_segue_o_protocolo()
    {
        var q = NetProbe.BuildQuery(0x1234, "steampowered.com");
        Assert.Equal(new byte[] { 0x12, 0x34, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 }, q[..12]);
        Assert.Equal(12, q[12]);
        Assert.Equal("steampowered", System.Text.Encoding.ASCII.GetString(q, 13, 12));
        Assert.Equal(new byte[] { 3, (byte)'c', (byte)'o', (byte)'m', 0, 0, 1, 0, 1 }, q[^9..]);
        Assert.Throws<ArgumentException>(() => NetProbe.BuildQuery(1, "a..b"));
    }

    [Fact]
    public void Resposta_so_vale_com_o_mesmo_id_e_sem_erro()
    {
        byte[] ok = [0x12, 0x34, 0x81, 0x80, 0, 1, 0, 1, 0, 0, 0, 0];
        Assert.True(NetProbe.IsAnswer(ok, 0x1234));
        Assert.False(NetProbe.IsAnswer(ok, 0x1235));
        byte[] nx = [0x12, 0x34, 0x81, 0x83, 0, 1, 0, 0, 0, 0, 0, 0];
        Assert.False(NetProbe.IsAnswer(nx, 0x1234));
        Assert.False(NetProbe.IsAnswer(ok[..8], 0x1234));
    }

    [Fact]
    public void Estatisticas_de_ping()
    {
        var r = new ProbeResult([20, 30, null, 24, 26]);
        Assert.Equal(25, r.Median);
        Assert.Equal((10 + 6 + 2) / 3.0, r.Jitter!.Value, 6);
        Assert.Equal(20, r.Loss);
        Assert.True(r.Reachable);

        var morto = new ProbeResult([null, null]);
        Assert.False(morto.Reachable);
        Assert.Null(morto.Median);
        Assert.Null(morto.Jitter);
        Assert.Equal(100, morto.Loss);
    }

    [Fact]
    public void Provedores_tem_ids_unicos_e_enderecos_validos()
    {
        Assert.Equal(DnsProviders.All.Count, DnsProviders.All.Select(p => p.Id).Distinct().Count());
        Assert.All(DnsProviders.All, p =>
        {
            Assert.True(System.Net.IPAddress.TryParse(p.Primary, out _));
            Assert.True(System.Net.IPAddress.TryParse(p.Secondary, out _));
        });
        Assert.All(DnsProviders.Tweaks, t => Assert.StartsWith(DnsProviders.Prefix, t.Id));
    }
}
