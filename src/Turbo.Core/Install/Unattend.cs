using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Turbo.Core.Install;

/// <param name="Edition">"" deixa a escolha da edição para a tela do instalador; "home" ou "pro" usam a chave genérica de instalação.</param>
public sealed record InstallOptions(string AccountName, string Edition = "", string Keyboard = "abnt2", bool BypassRequirements = false, bool MinimalPrivacy = true, string? TimeZone = null);

/// <summary>
/// Gera o autounattend.xml que acompanha o pendrive: idioma, teclado, conta local e telas de privacidade.
/// De propósito NÃO define disco nem partição: a escolha de onde instalar continua na tela do instalador do Windows.
/// </summary>
public static partial class Unattend
{
    private static readonly XNamespace Ns = "urn:schemas-microsoft-com:unattend";
    private static readonly XNamespace Wcm = "http://schemas.microsoft.com/WMIConfig/2002/State";

    // Chaves genéricas de instalação publicadas pela Microsoft: escolhem a edição, não ativam o Windows.
    private static readonly Dictionary<string, string> GenericKeys = new() { ["home"] = "YTMG3-N6DKC-DKB77-7M9GH-8HVX7", ["pro"] = "VK7JG-NPHTM-C97JM-9MPGT-3V66T" };

    private static readonly Dictionary<string, string> Keyboards = new() { ["abnt2"] = "0416:00010416", ["abnt"] = "0416:00000416", ["us-intl"] = "0409:00020409" };

    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
        { "administrator", "administrador", "guest", "convidado", "defaultaccount", "system", "none", "con", "prn", "aux", "nul" };

    [GeneratedRegex("""^[^"/\\\[\]:;|=,+*?<>@\x00-\x1F]{1,20}$""")]
    private static partial Regex ValidName();

    /// <summary>Devolve o motivo de o nome de conta ser inválido, ou nulo quando serve.</summary>
    public static string? ValidateAccount(string? name)
    {
        var n = (name ?? "").Trim();
        if (n.Length == 0) return "Informe o nome da conta.";
        if (!ValidName().IsMatch(n)) return "Use até 20 caracteres, sem \" / \\ [ ] : ; | = , + * ? < > @.";
        if (n.EndsWith('.') || Reserved.Contains(n)) return "Este nome é reservado pelo Windows.";
        return null;
    }

    private static XElement Component(string name, params object[] content) => new(Ns + "component",
        new XAttribute("name", name), new XAttribute("processorArchitecture", "amd64"), new XAttribute("publicKeyToken", "31bf3856ad364e35"),
        new XAttribute("language", "neutral"), new XAttribute("versionScope", "nonSxS"), content);

    private static XElement Run(int order, string command) => new(Ns + "RunSynchronousCommand", new XAttribute(Wcm + "action", "add"),
        new XElement(Ns + "Order", order), new XElement(Ns + "Path", command));

    private static object[] Locale(string keyboard) =>
    [
        new XElement(Ns + "InputLocale", keyboard), new XElement(Ns + "SystemLocale", "pt-BR"),
        new XElement(Ns + "UILanguage", "pt-BR"), new XElement(Ns + "UserLocale", "pt-BR"),
    ];

    public static string Build(InstallOptions o)
    {
        if (ValidateAccount(o.AccountName) is { } problem) throw new ArgumentException(problem, nameof(o));
        var account = o.AccountName.Trim();
        var keyboard = Keyboards.GetValueOrDefault(o.Keyboard, Keyboards["abnt2"]);

        var userData = new XElement(Ns + "UserData", new XElement(Ns + "AcceptEula", "true"));
        if (GenericKeys.TryGetValue(o.Edition, out var key))
            userData.Add(new XElement(Ns + "ProductKey", new XElement(Ns + "Key", key), new XElement(Ns + "WillShowUI", "OnError")));
        var setup = Component("Microsoft-Windows-Setup", userData);
        if (o.BypassRequirements)
        {
            // Mesmo mecanismo que a Microsoft documenta para laboratório: o instalador pula as checagens de TPM, Secure Boot, RAM e CPU.
            string[] checks = ["BypassTPMCheck", "BypassSecureBootCheck", "BypassRAMCheck", "BypassCPUCheck"];
            setup.Add(new XElement(Ns + "RunSynchronous", checks.Select((c, i) => Run(i + 1, $@"reg add HKLM\SYSTEM\Setup\LabConfig /v {c} /t REG_DWORD /d 1 /f"))));
        }

        var doc = new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XElement(Ns + "unattend", new XAttribute(XNamespace.Xmlns + "wcm", Wcm),
                new XElement(Ns + "settings", new XAttribute("pass", "windowsPE"),
                    Component("Microsoft-Windows-International-Core-WinPE", new XElement(Ns + "SetupUILanguage", new XElement(Ns + "UILanguage", "pt-BR")), Locale(keyboard)),
                    setup),
                new XElement(Ns + "settings", new XAttribute("pass", "specialize"),
                    Component("Microsoft-Windows-Deployment", new XElement(Ns + "RunSynchronous",
                        // Permite concluir a instalação sem internet e sem conta Microsoft.
                        Run(1, @"reg add HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\OOBE /v BypassNRO /t REG_DWORD /d 1 /f")))),
                new XElement(Ns + "settings", new XAttribute("pass", "oobeSystem"),
                    Component("Microsoft-Windows-International-Core", Locale(keyboard)),
                    Component("Microsoft-Windows-Shell-Setup",
                        new XElement(Ns + "TimeZone", o.TimeZone ?? TimeZoneInfo.Local.Id),
                        new XElement(Ns + "OOBE",
                            new XElement(Ns + "HideEULAPage", "true"),
                            new XElement(Ns + "HideOnlineAccountScreens", "true"),
                            new XElement(Ns + "HideWirelessSetupInOOBE", "true"),
                            new XElement(Ns + "ProtectYourPC", o.MinimalPrivacy ? "3" : "1")),
                        new XElement(Ns + "UserAccounts", new XElement(Ns + "LocalAccounts",
                            new XElement(Ns + "LocalAccount", new XAttribute(Wcm + "action", "add"),
                                new XElement(Ns + "Name", account), new XElement(Ns + "DisplayName", account), new XElement(Ns + "Group", "Administrators"),
                                // Sem senha: o arquivo fica legível no pendrive, então a senha é criada depois, no próprio Windows.
                                new XElement(Ns + "Password", new XElement(Ns + "Value", ""), new XElement(Ns + "PlainText", "true")))))))));
        return doc.Declaration + Environment.NewLine + doc.ToString();
    }
}
