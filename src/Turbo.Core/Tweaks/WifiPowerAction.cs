using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Turbo.Core.Tweaks;

/// <summary>
/// Tira a economia de energia da placa Wi-Fi em dois lugares:
/// o plano de energia atual ("Configurações do adaptador sem fio" em desempenho máximo, na tomada e na bateria)
/// e a opção do Gerenciador de Dispositivos "permitir que o computador desligue este dispositivo" (PnPCapabilities = 24).
/// A placa economizando energia "cochila" entre pacotes, e cada despertar vira atraso ou pico de ping.
/// </summary>
public sealed partial class WifiPowerAction : ITweakAction
{
    public const string Subgroup = "19cbb8fa-5279-450e-9fac-8a3d5fedd0c1";
    public const string Setting = "12bbebe6-58d6-4636-95bb-3217ef867c1a";
    /// <summary>Classe "Adaptadores de rede" no registro; cada subchave numerada é uma placa.</summary>
    public const string NetClass = @"HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";
    /// <summary>Desliga a economia de energia controlada pelo Windows (bits 0x08 e 0x10).</summary>
    public const int NoPowerSaving = 24;
    private const int IfTypeWifi = 71;

    [GeneratedRegex(@"0x([0-9a-f]{8})", RegexOptions.IgnoreCase)]
    private static partial Regex Hex();

    public bool RequiresAdmin => true;

    /// <summary>Só aparece em PCs com placa Wi-Fi.</summary>
    public bool IsAvailable(TweakContext ctx) => Adapters(ctx).Count > 0;

    /// <summary>Placas Wi-Fi físicas (tipo de interface 71), pela chave de cada uma na classe de rede.</summary>
    public static IReadOnlyList<string> Adapters(TweakContext ctx) =>
    [
        .. ctx.Registry.SubKeys(NetClass)
            .Where(k => k.Length == 4 && k.All(char.IsDigit))
            .Select(k => $@"{NetClass}\{k}")
            .Where(p => Number(ctx.Registry.Read(p, "*IfType")) == IfTypeWifi),
    ];

    private static int? Number(RegRead r) => r is { Exists: true, Value: int i } ? i
        : r is { Exists: true, Value: string s } && int.TryParse(s, out var n) ? n : null;

    /// <summary>Índices atuais na tomada (AC) e na bateria (DC): na saída do powercfg são os dois últimos números 0x.</summary>
    public static (int Ac, int Dc)? ReadPlan(TweakContext ctx)
    {
        var r = ctx.Runner.Run("powercfg.exe", $"/query SCHEME_CURRENT {Subgroup} {Setting}");
        if (r.Code != 0) return null;
        var m = Hex().Matches(r.Output);
        if (m.Count < 2) return null;
        return (Convert.ToInt32(m[^2].Groups[1].Value, 16), Convert.ToInt32(m[^1].Groups[1].Value, 16));
    }

    public bool IsActive(TweakContext ctx) =>
        ReadPlan(ctx) is (0, 0) && Adapters(ctx).All(p => Number(ctx.Registry.Read(p, "PnPCapabilities")) == NoPowerSaving);

    public JsonNode? Capture(TweakContext ctx)
    {
        var plan = ReadPlan(ctx);
        var adapters = new JsonObject();
        foreach (var p in Adapters(ctx))
            adapters[p] = Number(ctx.Registry.Read(p, "PnPCapabilities")) is { } v ? JsonValue.Create(v) : null;
        return new JsonObject { ["ac"] = plan?.Ac, ["dc"] = plan?.Dc, ["adapters"] = adapters };
    }

    private static void SetPlan(TweakContext ctx, int ac, int dc)
    {
        ctx.Runner.Run("powercfg.exe", $"/setacvalueindex SCHEME_CURRENT {Subgroup} {Setting} {ac}");
        ctx.Runner.Run("powercfg.exe", $"/setdcvalueindex SCHEME_CURRENT {Subgroup} {Setting} {dc}");
        ctx.Runner.Run("powercfg.exe", "/setactive SCHEME_CURRENT");
    }

    public void Apply(TweakContext ctx)
    {
        SetPlan(ctx, 0, 0);
        foreach (var p in Adapters(ctx)) ctx.Registry.Write(p, "PnPCapabilities", RegKind.DWord, NoPowerSaving);
    }

    public void Revert(TweakContext ctx, JsonNode? backup)
    {
        // Sem backup, volta ao padrão do Windows: desempenho máximo na tomada, economia média na bateria.
        var ac = backup?["ac"]?.GetValue<int>() ?? 0;
        var dc = backup?["dc"]?.GetValue<int>() ?? 2;
        SetPlan(ctx, ac, dc);
        var saved = backup?["adapters"] as JsonObject;
        foreach (var p in Adapters(ctx))
        {
            if (saved?[p] is JsonValue v && v.TryGetValue<int>(out var old)) ctx.Registry.Write(p, "PnPCapabilities", RegKind.DWord, old);
            else ctx.Registry.Delete(p, "PnPCapabilities");
        }
    }
}
