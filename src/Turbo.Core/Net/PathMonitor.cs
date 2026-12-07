using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Turbo.Core.Net;

/// <summary>A saída para a internet: o roteador e a placa usada para chegar nele.</summary>
public sealed record Gateway(IPAddress Address, string Adapter, bool Wireless);

/// <summary>
/// Mede os três trechos ao mesmo tempo, durante o tempo pedido:
/// PC → roteador (ping a cada 250 ms), roteador → operadora (ping no primeiro equipamento público, a cada 500 ms)
/// e até o servidor (abertura de conexão TCP a cada 1 s, porque datacenters costumam ignorar ping).
/// Só lê: não muda nada no sistema.
/// </summary>
public sealed class PathMonitor
{
    private readonly object _lock = new();
    private readonly List<Sample> _local = [], _isp = [], _server = [];
    private readonly Stopwatch _clock = new();

    public Gateway? Gateway { get; private set; }
    public IPAddress? IspHop { get; private set; }
    public double Elapsed => _clock.Elapsed.TotalSeconds;

    public (Sample[] Local, Sample[] Isp, Sample[] Server) Snapshot()
    {
        lock (_lock) return ([.. _local], [.. _isp], [.. _server]);
    }

    /// <summary>Endereço reservado para redes internas (casa ou empresa), que não pertence à operadora.</summary>
    public static bool IsPrivate(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return true;
        var b = ip.GetAddressBytes();
        return b[0] == 10 || b[0] == 127 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    /// <summary>
    /// O roteador da conexão que o Windows usa para sair para a internet.
    /// Um socket UDP "conectado" a um IP público mostra qual endereço local a rota escolheria, sem enviar nada.
    /// </summary>
    public static Gateway? FindGateway()
    {
        try
        {
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect(IPAddress.Parse("1.1.1.1"), 53);
            var local = ((IPEndPoint)probe.LocalEndPoint!).Address;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                var props = n.GetIPProperties();
                if (!props.UnicastAddresses.Any(u => u.Address.Equals(local))) continue;
                var gw = props.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
                return gw is null ? null : new Gateway(gw, n.Description, n.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
            }
            return null;
        }
        catch (Exception e) when (e is SocketException or NetworkInformationException) { return null; }
    }

    /// <summary>
    /// Primeiro equipamento com endereço público no caminho (traceroute com TTL crescente).
    /// Endereços 100.64/10 (CGNAT) já são da operadora e contam.
    /// </summary>
    public static async Task<IPAddress?> FindIspHop(IPAddress target, int maxTtl = 8, CancellationToken ct = default)
    {
        using var ping = new Ping();
        var buffer = new byte[32];
        for (var ttl = 2; ttl <= maxTtl; ttl++)
        {
            ct.ThrowIfCancellationRequested();
            for (var attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    var r = await ping.SendPingAsync(target, TimeSpan.FromMilliseconds(1000), buffer, new PingOptions(ttl, true), ct);
                    if (r.Status is IPStatus.TtlExpired or IPStatus.Success && r.Address is { } a && !IsPrivate(a)) return a;
                    if (r.Status is IPStatus.TtlExpired or IPStatus.Success) break; // respondeu, mas ainda é rede interna
                }
                catch (PingException) { }
            }
        }
        return null;
    }

    public async Task Run(LatencyTarget server, TimeSpan duration, CancellationToken ct)
    {
        Gateway = FindGateway();
        IPAddress? serverIp = null;
        try { serverIp = (await Dns.GetHostAddressesAsync(server.Host, ct)).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork); }
        catch (SocketException) { }
        IspHop = await FindIspHop(IPAddress.Parse("1.1.1.1"), ct: ct);

        _clock.Restart();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stop.CancelAfter(duration);
        var loops = new List<Task>();
        if (Gateway is { } gw) loops.Add(PingLoop(gw.Address, _local, 250, stop.Token));
        if (IspHop is { } hop) loops.Add(PingLoop(hop, _isp, 500, stop.Token));
        if (serverIp is not null) loops.Add(TcpLoop(serverIp, server.Port, _server, 1000, stop.Token));
        await Task.WhenAll(loops);
        _clock.Stop();
        ct.ThrowIfCancellationRequested();
    }

    private void Add(List<Sample> list, Sample s)
    {
        lock (_lock) list.Add(s);
    }

    private async Task PingLoop(IPAddress ip, List<Sample> into, int everyMs, CancellationToken ct)
    {
        using var ping = new Ping();
        var buffer = new byte[32];
        while (!ct.IsCancellationRequested)
        {
            var at = Elapsed;
            var tick = Task.Delay(everyMs, CancellationToken.None);
            double? ms = null;
            try
            {
                var r = await ping.SendPingAsync(ip, TimeSpan.FromMilliseconds(1000), buffer, null, CancellationToken.None);
                // RoundtripTime do Windows tem resolução de 1 ms: 0 vira 0,5 para não sumir da média
                if (r.Status == IPStatus.Success) ms = r.RoundtripTime == 0 ? 0.5 : r.RoundtripTime;
            }
            catch (PingException) { }
            if (ct.IsCancellationRequested && ms is null) break; // fim do teste no meio de uma espera: não conta como perda
            Add(into, new Sample(at, ms));
            await tick;
        }
    }

    private async Task TcpLoop(IPAddress ip, int port, List<Sample> into, int everyMs, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var at = Elapsed;
            var tick = Task.Delay(everyMs, CancellationToken.None);
            double? ms = null;
            using (var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true })
            using (var timeout = new CancellationTokenSource(1500))
            {
                var sw = Stopwatch.StartNew();
                try
                {
                    await socket.ConnectAsync(ip, port, timeout.Token);
                    ms = sw.Elapsed.TotalMilliseconds;
                }
                catch (Exception e) when (e is OperationCanceledException or SocketException) { }
            }
            if (ct.IsCancellationRequested && ms is null) break;
            Add(into, new Sample(at, ms));
            await tick;
        }
    }
}
