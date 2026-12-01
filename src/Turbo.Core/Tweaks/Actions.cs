using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Turbo.Core.Tweaks;

/// <summary>O que um ajuste faz no sistema. O backup é o que <see cref="Capture"/> devolve antes de aplicar.</summary>
public interface ITweakAction
{
    bool RequiresAdmin { get; }
    /// <summary>Falso quando o alvo não existe neste Windows (um serviço ausente, por exemplo).</summary>
    bool IsAvailable(TweakContext ctx);
    bool IsActive(TweakContext ctx);
    JsonNode? Capture(TweakContext ctx);
    void Apply(TweakContext ctx);
    void Revert(TweakContext ctx, JsonNode? backup);
}

/// <param name="Default">Valor padrão do Windows; nulo quando o valor não existe por padrão.</param>
public sealed record RegValue(string Path, string Name, RegKind Kind, object Value, object? Default = null);

/// <summary>Define um ou mais valores de registro.</summary>
public sealed class RegistryAction(params RegValue[] values) : ITweakAction
{
    public IReadOnlyList<RegValue> Values { get; } = values;

    public bool RequiresAdmin => Values.Any(v => v.Path.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase));
    public bool IsAvailable(TweakContext ctx) => true;

    private static string Text(object? v) => v switch
    {
        null => "",
        int i => i.ToString(),
        long l => l.ToString(),
        uint u => unchecked((int)u).ToString(),
        _ => v.ToString() ?? "",
    };

    public bool IsActive(TweakContext ctx) => Values.All(v =>
    {
        var cur = ctx.Registry.Read(v.Path, v.Name);
        return cur.Exists && Text(cur.Value) == Text(v.Value);
    });

    public JsonNode? Capture(TweakContext ctx)
    {
        var arr = new JsonArray();
        foreach (var v in Values)
        {
            var cur = ctx.Registry.Read(v.Path, v.Name);
            if (cur.Exists && cur.Kind is RegKind.MultiString or RegKind.Other)
                throw new NotSupportedException($"O valor atual de {v.Name} tem um tipo que o Turbo não sabe restaurar.");
            arr.Add(new JsonObject { ["exists"] = cur.Exists, ["kind"] = cur.Exists ? cur.Kind.ToString() : null, ["value"] = cur.Exists ? Text(cur.Value) : null });
        }
        return arr;
    }

    public void Apply(TweakContext ctx)
    {
        foreach (var v in Values) ctx.Registry.Write(v.Path, v.Name, v.Kind, v.Value);
    }

    private static object Parse(RegKind kind, string text) => kind switch
    {
        RegKind.DWord => int.Parse(text),
        RegKind.QWord => long.Parse(text),
        _ => text,
    };

    public void Revert(TweakContext ctx, JsonNode? backup)
    {
        var saved = backup as JsonArray;
        for (var i = 0; i < Values.Count; i++)
        {
            var v = Values[i];
            if (saved is not null && i < saved.Count && saved[i] is JsonObject b)
            {
                // Volta exatamente ao que estava antes de aplicar.
                if (b["exists"]?.GetValue<bool>() == true && Enum.TryParse<RegKind>(b["kind"]?.GetValue<string>(), out var kind))
                    ctx.Registry.Write(v.Path, v.Name, kind, Parse(kind, b["value"]?.GetValue<string>() ?? ""));
                else
                    ctx.Registry.Delete(v.Path, v.Name);
            }
            else if (v.Default is null) ctx.Registry.Delete(v.Path, v.Name);
            else ctx.Registry.Write(v.Path, v.Name, v.Kind, v.Default);
        }
    }
}

/// <summary>Desativa um serviço do Windows. Tipos de inicialização: 2 automático, 3 manual, 4 desativado.</summary>
public sealed class ServiceAction(string service, int defaultStart) : ITweakAction
{
    private string Key => $@"HKLM\SYSTEM\CurrentControlSet\Services\{service}";
    private static string Mode(int start) => start switch { 2 => "auto", 3 => "demand", 4 => "disabled", _ => "demand" };

    public string Service => service;
    public bool RequiresAdmin => true;

    private int? Start(TweakContext ctx) => ctx.Registry.Read(Key, "Start") is { Exists: true, Value: int s } ? s : null;

    public bool IsAvailable(TweakContext ctx) => Start(ctx) is not null;
    public bool IsActive(TweakContext ctx) => Start(ctx) == 4;
    public JsonNode? Capture(TweakContext ctx) => JsonValue.Create(Start(ctx) ?? defaultStart);

    public void Apply(TweakContext ctx)
    {
        ctx.Runner.Run("sc.exe", $"stop \"{service}\"");
        var (code, _) = ctx.Runner.Run("sc.exe", $"config \"{service}\" start= disabled");
        if (code != 0) throw new UnauthorizedAccessException($"O Windows recusou alterar o serviço {service}.");
    }

    public void Revert(TweakContext ctx, JsonNode? backup)
    {
        var start = backup is JsonValue v && v.TryGetValue<int>(out var s) && s is 2 or 3 ? (backup as JsonValue)!.GetValue<int>() : defaultStart;
        var (code, _) = ctx.Runner.Run("sc.exe", $"config \"{service}\" start= {Mode(start)}");
        if (code != 0) throw new UnauthorizedAccessException($"O Windows recusou alterar o serviço {service}.");
        if (start == 2) ctx.Runner.Run("sc.exe", $"start \"{service}\"");
    }
}

/// <summary>Cria e ativa uma cópia do plano de energia "Desempenho Máximo".</summary>
public sealed partial class PowerPlanAction : ITweakAction
{
    public const string TurboPlan = "7a11b0b0-5c1e-4d2a-9f00-0000000a11ce";
    private const string Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    private const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

    [GeneratedRegex("[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}", RegexOptions.IgnoreCase)]
    private static partial Regex Guid();

    public bool RequiresAdmin => true;
    public bool IsAvailable(TweakContext ctx) => true;

    private static string? Active(TweakContext ctx)
    {
        var m = Guid().Match(ctx.Runner.Run("powercfg.exe", "/getactivescheme").Output);
        return m.Success ? m.Value.ToLowerInvariant() : null;
    }

    public bool IsActive(TweakContext ctx) => Active(ctx) == TurboPlan;
    public JsonNode? Capture(TweakContext ctx) => JsonValue.Create(Active(ctx));

    public void Apply(TweakContext ctx)
    {
        if (!ctx.Runner.Run("powercfg.exe", "/list").Output.Contains(TurboPlan, StringComparison.OrdinalIgnoreCase))
        {
            ctx.Runner.Run("powercfg.exe", $"-duplicatescheme {Ultimate} {TurboPlan}");
            ctx.Runner.Run("powercfg.exe", $"-changename {TurboPlan} \"Turbo\" \"Desempenho maximo para jogos\"");
        }
        if (ctx.Runner.Run("powercfg.exe", $"-setactive {TurboPlan}").Code != 0)
            throw new InvalidOperationException("Não foi possível ativar o plano de energia.");
    }

    public void Revert(TweakContext ctx, JsonNode? backup)
    {
        var previous = backup is JsonValue v && v.TryGetValue<string>(out var s) && Guid().IsMatch(s) && s != TurboPlan ? s : Balanced;
        ctx.Runner.Run("powercfg.exe", $"-setactive {previous}");
        ctx.Runner.Run("powercfg.exe", $"-delete {TurboPlan}");
    }
}

/// <summary>Uma opção booleana do carregador de boot (bcdedit).</summary>
public sealed class BcdAction(string option) : ITweakAction
{
    public bool RequiresAdmin => true;
    public bool IsAvailable(TweakContext ctx) => true;

    public bool IsActive(TweakContext ctx) =>
        Regex.IsMatch(ctx.Runner.Run("bcdedit.exe", "/enum {current}").Output, $@"{Regex.Escape(option)}\s+Yes", RegexOptions.IgnoreCase);

    public JsonNode? Capture(TweakContext ctx) => null;

    public void Apply(TweakContext ctx)
    {
        if (ctx.Runner.Run("bcdedit.exe", $"/set {option} yes").Code != 0)
            throw new UnauthorizedAccessException("O bcdedit recusou a alteração.");
    }

    public void Revert(TweakContext ctx, JsonNode? backup) => ctx.Runner.Run("bcdedit.exe", $"/deletevalue {option}");
}

/// <summary>Desativa o algoritmo de Nagle nas interfaces de rede que têm endereço IP.</summary>
public sealed class NagleAction : ITweakAction
{
    private const string Root = @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";

    public bool RequiresAdmin => true;
    public bool IsAvailable(TweakContext ctx) => true;

    private static bool HasIp(RegRead r) => r.Exists && r.Value switch
    {
        string s => s.Length > 0 && s != "0.0.0.0",
        string[] a => a.Any(x => x.Length > 0 && x != "0.0.0.0"),
        _ => false,
    };

    private static IEnumerable<string> Interfaces(TweakContext ctx) => ctx.Registry.SubKeys(Root)
        .Select(k => $@"{Root}\{k}")
        .Where(p => HasIp(ctx.Registry.Read(p, "DhcpIPAddress")) || HasIp(ctx.Registry.Read(p, "IPAddress")));

    public bool IsActive(TweakContext ctx)
    {
        var list = Interfaces(ctx).ToList();
        return list.Count > 0 && list.All(p => ctx.Registry.Read(p, "TcpAckFrequency") is { Exists: true, Value: 1 } && ctx.Registry.Read(p, "TCPNoDelay") is { Exists: true, Value: 1 });
    }

    public JsonNode? Capture(TweakContext ctx) => null;

    public void Apply(TweakContext ctx)
    {
        foreach (var p in Interfaces(ctx))
        {
            ctx.Registry.Write(p, "TcpAckFrequency", RegKind.DWord, 1);
            ctx.Registry.Write(p, "TCPNoDelay", RegKind.DWord, 1);
        }
    }

    public void Revert(TweakContext ctx, JsonNode? backup)
    {
        foreach (var k in ctx.Registry.SubKeys(Root))
        {
            ctx.Registry.Delete($@"{Root}\{k}", "TcpAckFrequency");
            ctx.Registry.Delete($@"{Root}\{k}", "TCPNoDelay");
        }
    }
}
