using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Turbo.Core.Tweaks;

namespace Turbo.Core.Memory;

/// <summary>Um serviço de outro fabricante (não do Windows).</summary>
/// <param name="Keep">Motivo para não mexer (antivírus, anti-cheat, VPN, driver); nulo quando pode virar sob demanda.</param>
public sealed record BackgroundService(string Name, string Display, string Company, string Path, int Pid, bool Running, int Start, string? Keep);

/// <summary>Serviços de outros programas que ficam na RAM o tempo todo, e quais deles podem ligar só quando preciso.</summary>
public static class BackgroundServices
{
    public const string Prefix = "servico:";
    private const string Root = @"HKLM\SYSTEM\CurrentControlSet\Services";

    private static readonly (string Reason, string[] Words)[] KeepRules =
    [
        ("Anti-cheat: mexer nele pode impedir o jogo de abrir", ["vgc", "vgk", "easyanticheat", "easy anti-cheat", "battleye", "beservice", "faceit", "anticheat", "anti-cheat", "gameguard", "ricochet"]),
        ("Antivírus: protege o PC", ["avast", "avg ", "avira", "kaspersky", "bitdefender", "eset", "mcafee", "norton", "symantec", "malwarebytes", "sophos", "crowdstrike", "sentinelone", "trend micro", "panda security", "f-secure", "webroot"]),
        ("VPN ou rede: a conexão depende dele", ["wireguard", "warp", "vpn", "tailscale", "zerotier", "fortinet", "forticlient", "globalprotect", "palo alto", "anyconnect", "hamachi", "radmin", "npcap"]),
        ("Driver: o hardware depende dele", ["nvidia", "advanced micro devices", "amd ", "intel", "realtek", "qualcomm", "mediatek", "synaptics", "elan ", "dolby", "killer"]),
    ];

    /// <summary>Por que o serviço deve ficar como está, ou nulo se pode passar para sob demanda.</summary>
    public static string? KeepReason(string name, string display, string company, string path, bool protectedProcess)
    {
        if (protectedProcess) return "Antivírus: protege o PC";
        // começo de palavra: "intel" não pode casar com o meio de outro nome
        var text = $" {name} | {display} | {company} ";
        foreach (var (reason, words) in KeepRules)
            if (words.Any(w => StartsAWord(text, w))) return reason;
        return path.Contains(@"\DriverStore\", StringComparison.OrdinalIgnoreCase) || path.Contains(@"\System32\drivers\", StringComparison.OrdinalIgnoreCase)
            ? "Driver: o hardware depende dele" : null;
    }

    private static bool StartsAWord(string text, string word)
    {
        for (var i = text.IndexOf(word, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(word, i + 1, StringComparison.OrdinalIgnoreCase))
            // "OpenVPN", "NordVPN", "CloudflareWARP": uma maiúscula também começa palavra
            if (i == 0 || !char.IsLetter(text[i - 1]) || (char.IsUpper(text[i]) && char.IsLower(text[i - 1]))) return true;
        return false;
    }

    /// <summary>Tira o executável da linha de comando de um serviço, com ou sem aspas.</summary>
    public static string ExecutableOf(string imagePath)
    {
        var s = Environment.ExpandEnvironmentVariables(imagePath.Trim());
        if (s.StartsWith(@"\??\", StringComparison.Ordinal)) s = s[4..];
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            return end > 0 ? s[1..end] : s.Trim('"');
        }
        var exe = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return exe >= 0 ? s[..(exe + 4)] : s;
    }

    private static readonly Dictionary<string, string?> Companies = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Fabricante gravado no executável, ou nulo se não der para ler.</summary>
    public static string? CompanyOf(string path)
    {
        lock (Companies) if (Companies.TryGetValue(path, out var known)) return known;
        string? company = null;
        try { company = FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim(); }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException) { }
        if (company?.Length == 0) company = null;
        lock (Companies) Companies[path] = company;
        return company;
    }

    private static bool IsMicrosoft(string company) => company.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);

    /// <summary>Processo em segundo plano de outro fabricante. Sem leitura possível, conta como Windows.</summary>
    public static bool IsThirdParty(ProcInfo p)
    {
        // svchost são muitos e sempre do Windows: não precisa abrir
        if (p.Name.Equals("svchost", StringComparison.OrdinalIgnoreCase)) return false;
        return AppMemory.ImagePath(p.Pid) is { } path && CompanyOf(path) is { } c && !IsMicrosoft(c);
    }

    /// <summary>Serviços de outros fabricantes. Os da Microsoft e os sem fabricante identificado ficam de fora.</summary>
    public static IReadOnlyList<BackgroundService> Read(IRegistry registry)
    {
        var list = new List<BackgroundService>();
        foreach (var (name, display, running, pid) in Enumerate())
        {
            var key = $@"{Root}\{name}";
            if (registry.Read(key, "ImagePath") is not { Exists: true, Value: string image }) continue;
            if (registry.Read(key, "Start") is not { Exists: true, Value: int start }) continue;
            var path = ExecutableOf(image);
            if (path.EndsWith(@"\svchost.exe", StringComparison.OrdinalIgnoreCase)) continue;
            if (CompanyOf(path) is not { } company || IsMicrosoft(company)) continue;
            var shielded = registry.Read(key, "LaunchProtected") is { Exists: true, Value: int level } && level > 0;
            list.Add(new(name, display, company, path, pid, running, start, KeepReason(name, display, company, path, shielded)));
        }
        return list;
    }

    public static string IdOf(string service) => Prefix + service;

    /// <summary>O ajuste que deixa o serviço sob demanda. Passa pelo motor, então tem backup e aparece em Backups.</summary>
    public static Tweak TweakFor(string service, string display) => new(IdOf(service), "servicos", $"{display}: ligar só quando preciso",
        "O serviço deixa de ligar junto com o Windows.", new ServiceOnDemandAction(service));

    /// <summary>Recria os ajustes já aplicados ao abrir o Turbo, para Backups conseguir desfazer.</summary>
    public static IEnumerable<Tweak> Restore(IEnumerable<string> appliedIds, IRegistry registry) =>
        appliedIds.Where(id => id.StartsWith(Prefix, StringComparison.Ordinal)).Select(id =>
        {
            var name = id[Prefix.Length..];
            var display = registry.Read($@"{Root}\{name}", "DisplayName") is { Exists: true, Value: string d } && !d.StartsWith('@') ? d : name;
            return TweakFor(name, display);
        });

    // ---------- lista de serviços do Windows ----------

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenSCManagerW(string? machine, string? database, int access);
    [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool EnumServicesStatusExW(IntPtr manager, int level, int type, int state, IntPtr buffer, int size, out int needed, out int count, ref int resume, string? group);

    private static List<(string Name, string Display, bool Running, int Pid)> Enumerate()
    {
        const int win32 = 0x30, all = 3, entry = 56; // ENUM_SERVICE_STATUS_PROCESS em 64 bits
        var manager = OpenSCManagerW(null, null, 0x4);
        if (manager == IntPtr.Zero) throw new Win32Exception();
        var list = new List<(string, string, bool, int)>();
        const int size = 256 * 1024; // máximo aceito por chamada
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            var resume = 0;
            while (true)
            {
                var done = EnumServicesStatusExW(manager, 0, win32, all, buf, size, out _, out var count, ref resume, null);
                if (!done && Marshal.GetLastWin32Error() != 234) throw new Win32Exception(); // 234 = há mais
                for (var i = 0; i < count; i++)
                {
                    var p = buf + i * entry;
                    list.Add((Marshal.PtrToStringUni(Marshal.ReadIntPtr(p))!, Marshal.PtrToStringUni(Marshal.ReadIntPtr(p, 8)) ?? "",
                        Marshal.ReadInt32(p, 20) == 4, Marshal.ReadInt32(p, 44)));
                }
                if (done || count == 0) return list;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
            CloseServiceHandle(manager);
        }
    }
}

/// <summary>
/// Passa um serviço de automático para manual e o para. Diferente de desativar: o programa dono ainda consegue ligá-lo quando precisa.
/// </summary>
public sealed class ServiceOnDemandAction(string service) : ITweakAction
{
    private string Key => $@"HKLM\SYSTEM\CurrentControlSet\Services\{service}";

    public bool RequiresAdmin => true;

    private int? Start(TweakContext ctx) => ctx.Registry.Read(Key, "Start") is { Exists: true, Value: int s } ? s : null;

    public bool IsAvailable(TweakContext ctx) => !service.Contains('"') && Start(ctx) is not null;
    public bool IsActive(TweakContext ctx) => Start(ctx) == 3;

    public JsonNode? Capture(TweakContext ctx) => new JsonObject
    {
        ["start"] = Start(ctx) ?? 2,
        ["delayed"] = ctx.Registry.Read(Key, "DelayedAutostart") is { Exists: true, Value: 1 },
    };

    private void Config(TweakContext ctx, string mode)
    {
        if (ctx.Runner.Run("sc.exe", $"config \"{service}\" start= {mode}").Code != 0)
            throw new UnauthorizedAccessException($"O Windows recusou alterar o serviço {service}.");
    }

    public void Apply(TweakContext ctx)
    {
        Config(ctx, "demand");
        ctx.Runner.Run("sc.exe", $"stop \"{service}\""); // se não parar agora, não liga mais no próximo início
    }

    public void Revert(TweakContext ctx, JsonNode? backup)
    {
        var start = backup?["start"]?.GetValue<int>() ?? 2;
        var delayed = backup?["delayed"]?.GetValue<bool>() ?? false;
        Config(ctx, start == 4 ? "disabled" : delayed ? "delayed-auto" : "auto");
        if (start != 4) ctx.Runner.Run("sc.exe", $"start \"{service}\"");
    }
}
