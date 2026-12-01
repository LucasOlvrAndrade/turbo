using System.Text.Json;
using System.Text.RegularExpressions;
using Turbo.Core.Util;

namespace Turbo.Core.Apps;

public sealed record AppxApp(string Name, string FullName, bool Suggested, string? Caution)
{
    /// <summary>Nome sem o prefixo do fabricante, para exibição.</summary>
    public string ShortName => AppxManager.Shorten(Name);
}

/// <summary>Aplicativos da Microsoft Store instalados para o usuário atual.</summary>
public static partial class AppxManager
{
    private static readonly HashSet<string> Bloat = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.BingSearch", "Microsoft.GetHelp", "Microsoft.Getstarted", "Microsoft.MicrosoftSolitaireCollection",
        "Microsoft.People", "Microsoft.WindowsFeedbackHub", "Microsoft.ZuneMusic", "Microsoft.ZuneVideo", "Microsoft.MicrosoftOfficeHub", "Microsoft.Todos",
        "Microsoft.PowerAutomateDesktop", "Clipchamp.Clipchamp", "MicrosoftTeams", "MSTeams", "Microsoft.549981C3F5F10", "Microsoft.WindowsMaps",
        "Microsoft.MixedReality.Portal", "Microsoft.SkypeApp", "Microsoft.YourPhone", "Microsoft.Copilot", "Microsoft.OutlookForWindows", "Microsoft.Windows.DevHome",
        "MicrosoftCorporationII.QuickAssist", "Microsoft.Microsoft3DViewer", "Microsoft.OneConnect", "Microsoft.Messaging", "Microsoft.WindowsCommunicationsApps",
        "MicrosoftCorporationII.MicrosoftFamily",
    };

    // Componentes do sistema, lojas e drivers: nunca são oferecidos para remoção.
    [GeneratedRegex(@"^(Microsoft\.WindowsStore|Microsoft\.DesktopAppInstaller|Microsoft\.StorePurchaseApp|Microsoft\.SecHealthUI|Microsoft\.Windows\.(?!DevHome)|Microsoft\.UI\.|Microsoft\.VCLibs|Microsoft\.NET\.|Microsoft\.WindowsAppRuntime|MicrosoftWindows\.|Microsoft\.Winget|Microsoft\.AAD|windows\.|NVIDIACorp|AdvancedMicroDevices|AppUp\.Intel|RealtekSemiconductor)", RegexOptions.IgnoreCase)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"^Microsoft(Corporation(II)?|Windows)?\.")]
    private static partial Regex VendorPrefix();

    [GeneratedRegex(@"^[\w.\-~]+$")]
    private static partial Regex SafeName();

    public static string Shorten(string name) => VendorPrefix().Replace(name, "");

    /// <summary>Classifica os pacotes brutos. Separado da leitura para poder ser testado.</summary>
    public static IReadOnlyList<AppxApp> Classify(IEnumerable<(string Name, string FullName)> packages) =>
    [
        .. packages.Where(p => p.Name.Length > 0 && !Hidden().IsMatch(p.Name))
            .Select(p => new AppxApp(p.Name, p.FullName, Bloat.Contains(p.Name), Regex.IsMatch(p.Name, "xbox|gaming", RegexOptions.IgnoreCase) ? "Usado por jogos da Microsoft Store / Game Pass" : null))
            .OrderByDescending(a => a.Suggested).ThenBy(a => a.ShortName, StringComparer.CurrentCultureIgnoreCase),
    ];

    public static IReadOnlyList<AppxApp> List()
    {
        var r = Shell.PowerShell("ConvertTo-Json @(Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -ne 'System' } | Select-Object Name,PackageFullName) -Compress", 90000);
        if (!r.Ok || r.Output.Length == 0) return [];
        try
        {
            using var doc = JsonDocument.Parse(r.Output);
            return Classify(doc.RootElement.EnumerateArray().Select(e => (e.GetProperty("Name").GetString() ?? "", e.GetProperty("PackageFullName").GetString() ?? "")));
        }
        catch (JsonException) { return []; }
    }

    public static (bool Ok, string? Error) Remove(string fullName)
    {
        if (!SafeName().IsMatch(fullName)) return (false, "Nome de pacote inválido.");
        var r = Shell.PowerShell($"$ErrorActionPreference='Stop'; Remove-AppxPackage -Package {Shell.Quote(fullName)}", 180000);
        return r.Ok ? (true, null) : (false, r.Error.Split('\n').FirstOrDefault()?.Trim() ?? "Falhou.");
    }
}
