using System.Text.Json.Nodes;
using Turbo.Core.Tweaks;

namespace Turbo.Core.Net;

/// <summary>Um serviço de DNS público. Servidores IPv4, primário e secundário.</summary>
public sealed record DnsProvider(string Id, string Name, string Primary, string Secondary, string Hint)
{
    public string Servers => $"{Primary} · {Secondary}";
}

/// <summary>
/// Troca o DNS IPv4 de todas as conexões que têm endereço IP. O backup guarda, por conexão, os servidores
/// que estavam definidos à mão (ou nenhum, quando vinham do roteador), e a reversão volta exatamente a isso.
/// </summary>
public sealed class DnsAction(DnsProvider provider) : ITweakAction
{
    public const string TcpipRoot = @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
    public const string NetworkRoot = @"HKLM\SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}";

    public DnsProvider Provider => provider;
    public bool RequiresAdmin => true;

    private sealed record Adapter(string Guid, string Name, string Servers);

    private static bool HasIp(RegRead r) => r.Exists && r.Value switch
    {
        string s => s.Length > 0 && s != "0.0.0.0",
        string[] a => a.Any(x => x.Length > 0 && x != "0.0.0.0"),
        _ => false,
    };

    /// <summary>Servidores de uma lista do registro ("1.1.1.1,1.0.0.1" ou separados por espaço).</summary>
    public static IReadOnlyList<string> Split(string? list) =>
        (list ?? "").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Conexões com IP e com nome (o nome é o que o netsh usa para identificar a conexão).</summary>
    private static List<Adapter> Adapters(TweakContext ctx) =>
    [
        .. ctx.Registry.SubKeys(TcpipRoot)
            .Select(guid => (guid, path: $@"{TcpipRoot}\{guid}"))
            .Where(x => HasIp(ctx.Registry.Read(x.path, "DhcpIPAddress")) || HasIp(ctx.Registry.Read(x.path, "IPAddress")))
            .Select(x => new Adapter(x.guid,
                ctx.Registry.Read($@"{NetworkRoot}\{x.guid}\Connection", "Name").Value as string ?? "",
                ctx.Registry.Read(x.path, "NameServer").Value as string ?? ""))
            .Where(a => a.Name.Length > 0),
    ];

    public bool IsAvailable(TweakContext ctx) => Adapters(ctx).Count > 0;

    public bool IsActive(TweakContext ctx)
    {
        var list = Adapters(ctx);
        return list.Count > 0 && list.All(a => Split(a.Servers).SequenceEqual([provider.Primary, provider.Secondary]));
    }

    public JsonNode? Capture(TweakContext ctx) =>
        new JsonArray([.. Adapters(ctx).Select(a => (JsonNode)new JsonObject { ["guid"] = a.Guid, ["name"] = a.Name, ["servers"] = a.Servers })]);

    private static void Check((int Code, string Output) r, string name)
    {
        if (r.Code != 0) throw new InvalidOperationException($"O Windows recusou trocar o DNS da conexão \"{name}\".");
    }

    private static void SetStatic(TweakContext ctx, string name, IReadOnlyList<string> servers)
    {
        Check(ctx.Runner.Run("netsh.exe", $"interface ipv4 set dnsservers name=\"{name}\" source=static address={servers[0]} register=primary validate=no"), name);
        for (var i = 1; i < servers.Count; i++)
            Check(ctx.Runner.Run("netsh.exe", $"interface ipv4 add dnsservers name=\"{name}\" address={servers[i]} index={i + 1} validate=no"), name);
    }

    private static void SetAutomatic(TweakContext ctx, string name) =>
        Check(ctx.Runner.Run("netsh.exe", $"interface ipv4 set dnsservers name=\"{name}\" source=dhcp"), name);

    public void Apply(TweakContext ctx)
    {
        foreach (var a in Adapters(ctx)) SetStatic(ctx, a.Name, [provider.Primary, provider.Secondary]);
        ctx.Runner.Run("ipconfig.exe", "/flushdns");
    }

    public void Revert(TweakContext ctx, JsonNode? backup)
    {
        var saved = (backup as JsonArray)?.OfType<JsonObject>()
            .ToDictionary(o => o["guid"]?.GetValue<string>() ?? "", o => o["servers"]?.GetValue<string>() ?? "", StringComparer.OrdinalIgnoreCase) ?? [];
        foreach (var a in Adapters(ctx))
        {
            // Conexão sem backup (surgiu depois) ou que usava o roteador: volta para automático.
            var before = Split(saved.GetValueOrDefault(a.Guid));
            if (before.Count == 0) SetAutomatic(ctx, a.Name);
            else SetStatic(ctx, a.Name, before);
        }
        ctx.Runner.Run("ipconfig.exe", "/flushdns");
    }
}

public static class DnsProviders
{
    public const string Category = "dns";
    public const string Prefix = "dns-";

    public static IReadOnlyList<DnsProvider> All { get; } =
    [
        new("cloudflare", "Cloudflare", "1.1.1.1", "1.0.0.1", "Costuma ser o mais rápido no Brasil. Não guarda o seu IP."),
        new("google", "Google", "8.8.8.8", "8.8.4.4", "Estável e com servidores em São Paulo."),
        new("quad9", "Quad9", "9.9.9.9", "149.112.112.112", "Bloqueia domínios de golpes e malware conhecidos."),
        new("opendns", "OpenDNS (Cisco)", "208.67.222.222", "208.67.220.220", "Alternativa com filtro opcional pela conta da Cisco."),
    ];

    /// <summary>Um ajuste por serviço. Só um fica ativo por vez: trocar de serviço reverte o anterior antes.</summary>
    public static IReadOnlyList<Tweak> Tweaks { get; } =
    [
        .. All.Select(p => new Tweak(Prefix + p.Id, Category, $"DNS {p.Name}",
            $"Usa {p.Primary} e {p.Secondary} como DNS em todas as conexões com IP. Reverter devolve o DNS que cada conexão tinha antes.",
            new DnsAction(p))),
    ];
}
