using System.Text.Json.Nodes;
using Turbo.Core.Tweaks;

namespace Turbo.Core.Debloat;

/// <summary>Compilação do Windows (22000 em diante é Windows 11).</summary>
public static class WindowsBuild
{
    public const int Windows11 = 22000;
    private const string Key = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion";

    /// <summary>Zero quando não deu para ler.</summary>
    public static int Read(TweakContext ctx) =>
        ctx.Registry.Read(Key, "CurrentBuildNumber") is { Exists: true, Value: string s } && int.TryParse(s, out var n) ? n : 0;

    public static string Describe(int build) => build == 0 ? "Windows" : $"Windows {(build >= Windows11 ? 11 : 10)} · build {build}";
}

/// <summary>Limita um ajuste às versões do Windows em que ele existe.</summary>
public sealed class VersionedAction(ITweakAction inner, int min = 0, int max = int.MaxValue) : ITweakAction
{
    public ITweakAction Inner => inner;
    public bool RequiresAdmin => inner.RequiresAdmin;

    public bool IsAvailable(TweakContext ctx)
    {
        var build = WindowsBuild.Read(ctx);
        return build >= min && build <= max && inner.IsAvailable(ctx);
    }

    public bool IsActive(TweakContext ctx) => inner.IsActive(ctx);
    public JsonNode? Capture(TweakContext ctx) => inner.Capture(ctx);
    public void Apply(TweakContext ctx) => inner.Apply(ctx);
    public void Revert(TweakContext ctx, JsonNode? backup) => inner.Revert(ctx, backup);
}

/// <summary>
/// Menu de contexto completo no Windows 11. Uma entrada vazia na conta do usuário esconde o menu novo.
/// Para desfazer é preciso apagar a chave: só apagar o valor deixaria o menu antigo no lugar.
/// </summary>
public sealed class ClassicMenuAction : ITweakAction
{
    internal const string Key = @"HKCU\Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}";
    private const string Server = Key + @"\InprocServer32";

    public bool RequiresAdmin => false;
    public bool IsAvailable(TweakContext ctx) => true;
    public bool IsActive(TweakContext ctx) => ctx.Registry.Read(Server, "") is { Exists: true, Value: "" };
    public JsonNode? Capture(TweakContext ctx) => null;
    public void Apply(TweakContext ctx) => ctx.Registry.Write(Server, "", RegKind.String, "");
    public void Revert(TweakContext ctx, JsonNode? backup) => ctx.Registry.DeleteTree(Key);
}
