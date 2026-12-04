using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace Turbo.Core.Net;

/// <summary>Tempos de várias tentativas. Nulo nas tentativas que não responderam.</summary>
public sealed record ProbeResult(IReadOnlyList<double?> Samples)
{
    private IReadOnlyList<double> Ok => [.. Samples.Where(s => s is not null).Select(s => s!.Value)];

    public bool Reachable => Ok.Count > 0;

    /// <summary>Mediana: o tempo típico, sem deixar um pico isolado distorcer.</summary>
    public double? Median
    {
        get
        {
            var s = Ok.Order().ToList();
            if (s.Count == 0) return null;
            return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
        }
    }

    /// <summary>Variação (jitter): diferença média entre tentativas seguidas que responderam.</summary>
    public double? Jitter
    {
        get
        {
            var s = Ok;
            if (s.Count < 2) return null;
            return s.Zip(s.Skip(1), (a, b) => Math.Abs(b - a)).Average();
        }
    }

    /// <summary>Perda: parcela das tentativas sem resposta, de 0 a 100.</summary>
    public double Loss => Samples.Count == 0 ? 100 : 100.0 * Samples.Count(s => s is null) / Samples.Count;
}

/// <summary>Um destino do teste de latência.</summary>
public sealed record LatencyTarget(string Id, string Name, string Detail, string Host, int Port = 443);

/// <summary>
/// Testes de rede que só leem: tempo de resposta de servidores DNS e latência até datacenters de jogos.
/// A latência é o tempo de abrir uma conexão TCP (um vai e volta), porque muitos servidores ignoram ping (ICMP).
/// </summary>
public static class NetProbe
{
    public static IReadOnlyList<LatencyTarget> Targets { get; } =
    [
        new("sp", "São Paulo", "AWS sa-east-1 · região de quase todos os servidores brasileiros", "dynamodb.sa-east-1.amazonaws.com"),
        new("va", "Virgínia, EUA", "AWS us-east-1 · servidores NA East", "dynamodb.us-east-1.amazonaws.com"),
        new("or", "Oregon, EUA", "AWS us-west-2 · servidores NA West", "dynamodb.us-west-2.amazonaws.com"),
        new("fr", "Frankfurt, Alemanha", "AWS eu-central-1 · servidores europeus", "dynamodb.eu-central-1.amazonaws.com"),
    ];

    /// <summary>Domínios conhecidos: estão no cache de qualquer DNS grande, então o teste mede a distância até o servidor.</summary>
    public static IReadOnlyList<string> Domains { get; } =
        ["google.com", "youtube.com", "steampowered.com", "riotgames.com", "epicgames.com", "discord.com", "twitch.tv", "microsoft.com"];

    /// <summary>Pergunta de DNS do tipo A, no formato do protocolo (RFC 1035).</summary>
    public static byte[] BuildQuery(ushort id, string domain)
    {
        var bytes = new List<byte> { (byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in domain.TrimEnd('.').Split('.'))
        {
            var b = Encoding.ASCII.GetBytes(label);
            if (b.Length is 0 or > 63) throw new ArgumentException($"Domínio inválido: {domain}");
            bytes.Add((byte)b.Length);
            bytes.AddRange(b);
        }
        bytes.AddRange([0, 0, 1, 0, 1]);
        return [.. bytes];
    }

    /// <summary>Verdadeiro quando a resposta é para a pergunta enviada e veio sem erro.</summary>
    public static bool IsAnswer(ReadOnlySpan<byte> response, ushort id) =>
        response.Length >= 12 && response[0] == (byte)(id >> 8) && response[1] == (byte)id
        && (response[2] & 0x80) != 0 && (response[3] & 0x0F) == 0;

    public static async Task<double?> QueryDns(IPAddress server, string domain, int timeoutMs = 1000)
    {
        var id = (ushort)Random.Shared.Next(1, ushort.MaxValue);
        using var udp = new UdpClient(server.AddressFamily);
        using var cts = new CancellationTokenSource(timeoutMs);
        try
        {
            var query = BuildQuery(id, domain);
            var sw = Stopwatch.StartNew();
            await udp.SendAsync(query, new IPEndPoint(server, 53), cts.Token);
            while (true)
            {
                var r = await udp.ReceiveAsync(cts.Token);
                if (IsAnswer(r.Buffer, id)) return sw.Elapsed.TotalMilliseconds;
            }
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException) { return null; }
    }

    /// <summary>Uma consulta por domínio, uma de cada vez, para não somar fila ao tempo.</summary>
    public static async Task<ProbeResult> TestDns(IPAddress server)
    {
        var samples = new List<double?>();
        foreach (var d in Domains) samples.Add(await QueryDns(server, d));
        return new ProbeResult(samples);
    }

    public static async Task<ProbeResult> TestLatency(LatencyTarget target, int attempts = 6, int timeoutMs = 2000)
    {
        IPAddress? ip;
        try { ip = (await Dns.GetHostAddressesAsync(target.Host)).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork); }
        catch (SocketException) { ip = null; }
        if (ip is null) return new ProbeResult([.. Enumerable.Repeat<double?>(null, attempts)]);

        var samples = new List<double?>();
        for (var i = 0; i < attempts; i++)
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            using var cts = new CancellationTokenSource(timeoutMs);
            var sw = Stopwatch.StartNew();
            try
            {
                await socket.ConnectAsync(ip, target.Port, cts.Token);
                samples.Add(sw.Elapsed.TotalMilliseconds);
            }
            catch (Exception e) when (e is OperationCanceledException or SocketException) { samples.Add(null); }
            await Task.Delay(150);
        }
        return new ProbeResult(samples);
    }

    /// <summary>Servidores DNS IPv4 que as conexões ativas usam agora (do roteador ou definidos à mão).</summary>
    public static IReadOnlyList<IPAddress> CurrentDnsServers()
    {
        try
        {
            return
            [
                .. NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                    .SelectMany(n => n.GetIPProperties().DnsAddresses)
                    .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                    .Distinct(),
            ];
        }
        catch (NetworkInformationException) { return []; }
    }
}
