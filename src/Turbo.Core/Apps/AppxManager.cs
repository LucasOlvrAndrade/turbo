using System.Text.Json;
using System.Text.RegularExpressions;
using Turbo.Core.Util;

namespace Turbo.Core.Apps;

public sealed record AppxApp(string Name, string FullName, bool Suggested, string? Caution)
{
    public string Title { get; init; } = AppxManager.Shorten(Name);
    public string? Description { get; init; }
    /// <summary>Verdadeiro para os apps que costumam vir com o Windows ou com o PC.</summary>
    public bool Known { get; init; }

    /// <summary>Nome da família: o nome do pacote mais o código do fabricante, a última parte do nome completo.</summary>
    public string Family => $"{Name}_{FullName[(FullName.LastIndexOf('_') + 1)..]}";
}

/// <summary>Aplicativos da Microsoft Store instalados para o usuário atual.</summary>
public static partial class AppxManager
{
    // Componentes do sistema, lojas, drivers, idiomas, codecs e integrações de programas comuns: nunca são oferecidos para remoção.
    [GeneratedRegex(@"^(Microsoft\.WindowsStore|Microsoft\.DesktopAppInstaller|Microsoft\.StorePurchaseApp|Microsoft\.SecHealthUI|Microsoft\.Windows\.(?!DevHome)|Microsoft\.UI\.|Microsoft\.VCLibs|Microsoft\.NET\.|Microsoft\.WindowsAppRuntime|MicrosoftWindows\.|Microsoft\.Winget|Microsoft\.AAD|windows\.|NVIDIACorp|AdvancedMicroDevices|AppUp\.Intel|RealtekSemiconductor"
        + @"|Microsoft\.LanguageExperiencePack|Microsoft\.\w+(Video|Image)Extensions?$|Microsoft\.WebMediaExtensions|Microsoft\.ApplicationCompatibilityEnhancements|Microsoft\.MicrosoftEdge|Microsoft\.VisualStudioCode|Microsoft\.OfficePushNotification|Microsoft\.Office\.ActionsServer|Microsoft\.OneDrive|aimgr$|.+\.ShellExtension$)", RegexOptions.IgnoreCase)]
    private static partial Regex Hidden();

    [GeneratedRegex(@"^Microsoft(Corporation(II)?|Windows)?\.")]
    private static partial Regex VendorPrefix();

    [GeneratedRegex(@"^[\w.\-~]+$")]
    private static partial Regex SafeName();

    [GeneratedRegex("xbox|gaming", RegexOptions.IgnoreCase)]
    private static partial Regex Gaming();

    public static string Shorten(string name) => VendorPrefix().Replace(name, "");

    /// <summary>Classifica os pacotes brutos. Separado da leitura para poder ser testado.</summary>
    public static IReadOnlyList<AppxApp> Classify(IEnumerable<(string Name, string FullName)> packages) =>
    [
        .. packages.Where(p => p.Name.Length > 0 && !Hidden().IsMatch(p.Name)).Select(p =>
            KnownApps.Find(p.Name) is { } k
                ? new AppxApp(p.Name, p.FullName, k.Suggested, k.Caution) { Title = k.Title, Description = k.Description, Known = true }
                : new AppxApp(p.Name, p.FullName, false, Gaming().IsMatch(p.Name) ? "Pode ser usado por jogos da Microsoft Store e do Game Pass" : null))
            .OrderByDescending(a => a.Suggested).ThenBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase),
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

    private const string KeptCopy = "TURBO-COPIA-MANTIDA";

    /// <summary>
    /// Remove o app e a cópia que o Windows guarda para instalar em contas novas, que faz o app voltar.
    /// Se só a cópia falhar, o app já saiu: avisa, mas não é erro.
    /// </summary>
    internal static string RemoveScript(AppxApp app, bool allUsers)
    {
        var name = Shell.Quote(app.Name);
        var remove = allUsers ? $"Get-AppxPackage -AllUsers -Name {name} | Remove-AppxPackage -AllUsers" : $"Remove-AppxPackage -Package {Shell.Quote(app.FullName)}";
        return $$"""
            $ErrorActionPreference='Stop'
            try {
                {{remove}}
                if (Get-AppxPackage -Name {{name}}) { throw 'O Windows manteve o aplicativo.' }
            } catch { [Console]::Error.WriteLine($_.Exception.Message); exit 1 }
            try {
                Get-AppxProvisionedPackage -Online | Where-Object { $_.DisplayName -eq {{name}} } | ForEach-Object { Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName | Out-Null }
            } catch { '{{KeptCopy}}' }
            exit 0
            """;
    }

    /// <param name="allUsers">Remove de todas as contas do PC, e não só da atual.</param>
    public static (bool Ok, string? Message) Remove(AppxApp app, bool allUsers)
    {
        if (!SafeName().IsMatch(app.FullName) || !SafeName().IsMatch(app.Name)) return (false, "Nome de pacote inválido.");
        var r = Shell.PowerShell(RemoveScript(app, allUsers), 180000);
        if (!r.Ok) return (false, r.Error.Split('\n').FirstOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "Falhou.");
        return (true, r.Output.Contains(KeptCopy) ? "pode voltar em contas novas" : null);
    }
}
