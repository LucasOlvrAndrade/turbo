using System.Runtime.InteropServices;
using System.Text;

namespace Turbo.Core.Net;

/// <summary>Uma rede Wi-Fi vista pela placa (da última varredura que o Windows fez).</summary>
public sealed record WifiNetwork(string Ssid, string Bssid, int Channel, WifiBand Band, int Rssi);

public enum WifiBand { Ghz24, Ghz5, Ghz6, Unknown }

/// <summary>A conexão Wi-Fi atual.</summary>
public sealed record WifiInfo(
    string Ssid, string Bssid, string Adapter, int SignalPercent, int? Rssi,
    int Channel, WifiBand Band, string Standard, int RxMbps, int TxMbps,
    IReadOnlyList<WifiNetwork> Neighbors)
{
    /// <summary>Redes de outros roteadores que disputam o mesmo canal (ou um canal sobreposto, em 2,4 GHz) com sinal relevante.</summary>
    public IReadOnlyList<WifiNetwork> Competing => Wifi.Competing(this);
}

/// <summary>Regras de Wi-Fi que não dependem do Windows: canais, bandas e congestionamento.</summary>
public static class Wifi
{
    /// <summary>Abaixo disso a rede vizinha mal interfere.</summary>
    public const int RelevantRssi = -82;

    public static WifiBand BandOf(int frequencyMHz) => frequencyMHz switch
    {
        >= 2400 and < 2500 => WifiBand.Ghz24,
        >= 5150 and < 5925 => WifiBand.Ghz5,
        >= 5925 and < 7125 => WifiBand.Ghz6,
        _ => WifiBand.Unknown,
    };

    public static int ChannelOf(int frequencyMHz) => BandOf(frequencyMHz) switch
    {
        WifiBand.Ghz24 => frequencyMHz == 2484 ? 14 : (frequencyMHz - 2407) / 5,
        WifiBand.Ghz5 => (frequencyMHz - 5000) / 5,
        WifiBand.Ghz6 => (frequencyMHz - 5950) / 5,
        _ => 0,
    };

    public static string BandText(WifiBand band) => band switch
    {
        WifiBand.Ghz24 => "2,4 GHz",
        WifiBand.Ghz5 => "5 GHz",
        WifiBand.Ghz6 => "6 GHz",
        _ => "?",
    };

    /// <summary>Em 2,4 GHz cada canal ocupa ~22 MHz: canais a menos de 5 de distância se atrapalham. Em 5 e 6 GHz, só o mesmo canal.</summary>
    public static bool Overlaps(WifiBand band, int a, int b) =>
        band == WifiBand.Ghz24 ? Math.Abs(a - b) < 5 : a == b;

    public static IReadOnlyList<WifiNetwork> Competing(WifiInfo info) =>
    [
        .. info.Neighbors
            .Where(n => n.Band == info.Band && n.Rssi >= RelevantRssi && Overlaps(info.Band, n.Channel, info.Channel))
            .Where(n => !string.Equals(n.Bssid, info.Bssid, StringComparison.OrdinalIgnoreCase))
            // o mesmo roteador anuncia várias redes (convidados, outra banda): conta o nome uma vez
            .Where(n => n.Ssid != info.Ssid)
            .GroupBy(n => n.Bssid[..Math.Min(14, n.Bssid.Length)], StringComparer.OrdinalIgnoreCase)
            .Select(g => g.MaxBy(n => n.Rssi)!),
    ];

    /// <summary>Canal com menos disputa. Em 2,4 GHz só 1, 6 e 11 (os que não se sobrepõem); em 5 GHz, os canais comuns sem radar primeiro.</summary>
    public static int BestChannel(WifiInfo info)
    {
        int[] candidates = info.Band switch
        {
            WifiBand.Ghz24 => [1, 6, 11],
            WifiBand.Ghz5 => [36, 40, 44, 48, 149, 153, 157, 161],
            _ => [info.Channel],
        };
        var others = info.Neighbors.Where(n => n.Band == info.Band && n.Rssi >= RelevantRssi && n.Ssid != info.Ssid).ToList();
        // peso maior para sinal forte: um vizinho a -50 dBm atrapalha mais que um a -80
        double Load(int ch) => others.Where(n => Overlaps(info.Band, n.Channel, ch)).Sum(n => Math.Clamp(n.Rssi + 95, 1, 50));
        return candidates.OrderBy(Load).ThenBy(ch => ch == info.Channel ? 0 : 1).First();
    }

    /// <summary>Lê a conexão Wi-Fi atual. Nulo quando não há placa Wi-Fi conectada (cabo, ou Wi-Fi desligado).</summary>
    public static WifiInfo? Current()
    {
        try { return WlanApi.Current(); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException) { return null; }
    }
}

/// <summary>Native Wifi (wlanapi.dll): só leitura, sem pedir varredura nova (uma varredura causa o próprio pico de ping).</summary>
internal static class WlanApi
{
    private const int ClientVersion = 2;
    private const int OpcodeCurrentConnection = 7;
    private const int OpcodeChannelNumber = 8;
    private const int StateConnected = 1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct InterfaceInfo
    {
        public Guid Guid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Description;
        public int State;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Dot11Ssid
    {
        public uint Length;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Bytes;
        public readonly string Text => Bytes is null ? "" : Encoding.UTF8.GetString(Bytes, 0, (int)Math.Min(Length, 32u));
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct AssociationAttributes
    {
        public Dot11Ssid Ssid;
        public int BssType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public byte[] Bssid;
        public int PhyType;
        public uint PhyIndex;
        public uint SignalQuality;
        public uint RxRateKbps;
        public uint TxRateKbps;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct SecurityAttributes
    {
        public int SecurityEnabled;
        public int OneXEnabled;
        public int AuthAlgorithm;
        public int CipherAlgorithm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct ConnectionAttributes
    {
        public int State;
        public int Mode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Profile;
        public AssociationAttributes Association;
        public SecurityAttributes Security;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BssEntry
    {
        public Dot11Ssid Ssid;
        public uint PhyId;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)] public byte[] Bssid;
        public int BssType;
        public int PhyType;
        public int Rssi;
        public uint LinkQuality;
        public byte InRegDomain;
        public ushort BeaconPeriod;
        public ulong Timestamp;
        public ulong HostTimestamp;
        public ushort Capability;
        public uint CenterFrequencyKhz;
        public uint RateSetLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 126)] public ushort[] Rates;
        public uint IeOffset;
        public uint IeSize;
    }

    [DllImport("wlanapi.dll")] private static extern int WlanOpenHandle(int clientVersion, IntPtr reserved, out int negotiated, out IntPtr handle);
    [DllImport("wlanapi.dll")] private static extern int WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanEnumInterfaces(IntPtr handle, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern int WlanQueryInterface(IntPtr handle, ref Guid iface, int opcode, IntPtr reserved, out int size, out IntPtr data, IntPtr opcodeValueType);
    [DllImport("wlanapi.dll")] private static extern int WlanGetNetworkBssList(IntPtr handle, ref Guid iface, IntPtr ssid, int bssType, bool securityEnabled, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);

    internal static string Mac(byte[]? b) => b is null ? "" : string.Join(":", b.Select(x => x.ToString("x2")));

    internal static string Standard(int phyType) => phyType switch
    {
        4 => "802.11a",
        5 => "802.11b",
        6 => "802.11g",
        7 => "Wi-Fi 4 (802.11n)",
        8 => "Wi-Fi 5 (802.11ac)",
        10 => "Wi-Fi 6 (802.11ax)",
        11 => "Wi-Fi 7 (802.11be)",
        _ => "Wi-Fi",
    };

    public static WifiInfo? Current()
    {
        // sem o serviço de Wi-Fi (PC só com cabo) o Windows responde erro aqui
        if (WlanOpenHandle(ClientVersion, IntPtr.Zero, out _, out var handle) != 0) return null;
        try
        {
            if (WlanEnumInterfaces(handle, IntPtr.Zero, out var list) != 0) return null;
            try
            {
                var count = Marshal.ReadInt32(list);
                var size = Marshal.SizeOf<InterfaceInfo>();
                for (var i = 0; i < count; i++)
                {
                    var iface = Marshal.PtrToStructure<InterfaceInfo>(list + 8 + i * size);
                    if (iface.State != StateConnected) continue;
                    return Read(handle, iface);
                }
                return null;
            }
            finally { WlanFreeMemory(list); }
        }
        finally { WlanCloseHandle(handle, IntPtr.Zero); }
    }

    private static WifiInfo? Read(IntPtr handle, InterfaceInfo iface)
    {
        var guid = iface.Guid;
        if (WlanQueryInterface(handle, ref guid, OpcodeCurrentConnection, IntPtr.Zero, out _, out var data, IntPtr.Zero) != 0) return null;
        ConnectionAttributes conn;
        try { conn = Marshal.PtrToStructure<ConnectionAttributes>(data); }
        finally { WlanFreeMemory(data); }

        var channel = 0;
        if (WlanQueryInterface(handle, ref guid, OpcodeChannelNumber, IntPtr.Zero, out _, out var ch, IntPtr.Zero) == 0)
        {
            channel = Marshal.ReadInt32(ch);
            WlanFreeMemory(ch);
        }

        var neighbors = new List<WifiNetwork>();
        var bss = Mac(conn.Association.Bssid);
        int? rssi = null;
        var band = WifiBand.Unknown;
        if (WlanGetNetworkBssList(handle, ref guid, IntPtr.Zero, 3 /* qualquer tipo */, false, IntPtr.Zero, out var bssList) == 0)
        {
            try
            {
                var n = Marshal.ReadInt32(bssList, 4);
                var size = Marshal.SizeOf<BssEntry>();
                for (var i = 0; i < n; i++)
                {
                    var e = Marshal.PtrToStructure<BssEntry>(bssList + 8 + i * size);
                    var mhz = (int)(e.CenterFrequencyKhz / 1000);
                    var net = new WifiNetwork(e.Ssid.Text, Mac(e.Bssid), Wifi.ChannelOf(mhz), Wifi.BandOf(mhz), e.Rssi);
                    if (string.Equals(net.Bssid, bss, StringComparison.OrdinalIgnoreCase))
                    {
                        rssi = e.Rssi;
                        band = net.Band;
                        if (channel == 0) channel = net.Channel;
                    }
                    neighbors.Add(net);
                }
            }
            finally { WlanFreeMemory(bssList); }
        }
        if (band == WifiBand.Unknown && channel > 0) band = channel <= 14 ? WifiBand.Ghz24 : WifiBand.Ghz5;

        var a = conn.Association;
        return new WifiInfo(a.Ssid.Text, bss, iface.Description, (int)a.SignalQuality, rssi, channel, band,
            Standard(a.PhyType), (int)(a.RxRateKbps / 1000), (int)(a.TxRateKbps / 1000), neighbors);
    }
}
