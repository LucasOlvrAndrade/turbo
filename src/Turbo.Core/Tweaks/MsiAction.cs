using System.Management;
using System.Text.Json.Nodes;

namespace Turbo.Core.Tweaks;

/// <summary>
/// Liga o modo MSI (interrupções por mensagem) nas placas de vídeo presentes. Com MSI a placa não divide a linha de
/// interrupção com outros dispositivos, o que reduz o tempo em interrupções e DPC. Vale depois de reiniciar.
/// </summary>
/// <param name="devices">Chaves dos dispositivos no registro (HKLM\SYSTEM\CurrentControlSet\Enum\PCI\...). Trocável nos testes.</param>
public sealed class MsiAction(Func<IReadOnlyList<string>>? devices = null) : ITweakAction
{
    public const string EnumRoot = @"HKLM\SYSTEM\CurrentControlSet\Enum";
    public const string SubKey = @"Device Parameters\Interrupt Management\MessageSignaledInterruptProperties";

    private readonly Lazy<IReadOnlyList<string>> _devices = new(devices ?? PresentGpus);

    /// <summary>Placas de vídeo PCI presentes agora (as antigas que ficaram no registro não entram).</summary>
    public static IReadOnlyList<string> PresentGpus()
    {
        try
        {
            using var s = new ManagementObjectSearcher("SELECT PNPDeviceID FROM Win32_VideoController");
            return
            [
                .. s.Get().Cast<ManagementBaseObject>()
                    .Select(o => o["PNPDeviceID"] as string)
                    .Where(id => id is not null && id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase))
                    .Select(id => $@"{EnumRoot}\{id}"),
            ];
        }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { return []; }
    }

    private static string Key(string device) => $@"{device}\{SubKey}";

    public bool RequiresAdmin => true;

    public bool IsAvailable(TweakContext ctx) => _devices.Value.Count > 0;

    public bool IsActive(TweakContext ctx) =>
        _devices.Value.Count > 0 && _devices.Value.All(d => ctx.Registry.Read(Key(d), "MSISupported") is { Exists: true, Value: 1 });

    public JsonNode? Capture(TweakContext ctx) => new JsonArray(
    [
        .. _devices.Value.Select(d =>
        {
            var r = ctx.Registry.Read(Key(d), "MSISupported");
            return (JsonNode)new JsonObject { ["device"] = d, ["value"] = r.Exists && r.Value is int v ? v : null };
        }),
    ]);

    public void Apply(TweakContext ctx)
    {
        foreach (var d in _devices.Value) ctx.Registry.Write(Key(d), "MSISupported", RegKind.DWord, 1);
    }

    public void Revert(TweakContext ctx, JsonNode? backup)
    {
        // Sem backup, o MSI veio ligado pelo próprio driver: apagar o valor poderia deixar a placa pior do que estava.
        if (backup is not JsonArray saved)
            throw new InvalidOperationException("O modo MSI já vinha ligado pelo driver da placa de vídeo. Não há o que desfazer.");
        foreach (var o in saved.OfType<JsonObject>())
        {
            var device = o["device"]?.GetValue<string>();
            if (device is null) continue;
            if (o["value"] is JsonValue v && v.TryGetValue<int>(out var before)) ctx.Registry.Write(Key(device), "MSISupported", RegKind.DWord, before);
            else ctx.Registry.Delete(Key(device), "MSISupported");
        }
    }
}
