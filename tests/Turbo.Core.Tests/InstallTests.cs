using System.Xml.Linq;
using Turbo.Core.Install;
using Xunit;

namespace Turbo.Core.Tests;

public class UnattendTests
{
    private static readonly XNamespace Ns = "urn:schemas-microsoft-com:unattend";

    [Theory]
    [InlineData("Lucas", true)]
    [InlineData("Jogador 1", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("nome/invalido", false)]
    [InlineData("a<b>", false)]
    [InlineData("Administrator", false)]
    [InlineData("nome-com-mais-de-vinte-caracteres", false)]
    public void Nome_de_conta_e_validado(string name, bool ok) => Assert.Equal(ok, Unattend.ValidateAccount(name) is null);

    [Fact]
    public void Arquivo_de_respostas_nunca_define_disco_nem_particao()
    {
        var xml = Unattend.Build(new InstallOptions("Lucas", "pro", "abnt2", BypassRequirements: true, TimeZone: "E. South America Standard Time"));
        var doc = XDocument.Parse(xml);
        // A escolha do disco tem de continuar na tela do instalador.
        string[] forbidden = ["DiskConfiguration", "ImageInstall", "InstallTo", "WipeDisk", "CreatePartitions", "ModifyPartitions"];
        Assert.DoesNotContain(doc.Descendants(), e => forbidden.Contains(e.Name.LocalName));
        Assert.DoesNotContain("diskpart", xml, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("format ", xml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Arquivo_de_respostas_traz_idioma_conta_e_opcoes()
    {
        var doc = XDocument.Parse(Unattend.Build(new InstallOptions("Jogador & Cia", "pro", "us-intl", BypassRequirements: true, MinimalPrivacy: true, TimeZone: "E. South America Standard Time")));
        Assert.Equal("Jogador & Cia", doc.Descendants(Ns + "LocalAccount").Single().Element(Ns + "Name")!.Value);
        Assert.Equal("Administrators", doc.Descendants(Ns + "Group").Single().Value);
        Assert.All(doc.Descendants(Ns + "UILanguage"), e => Assert.Equal("pt-BR", e.Value));
        Assert.All(doc.Descendants(Ns + "InputLocale"), e => Assert.Equal("0409:00020409", e.Value));
        Assert.Equal("VK7JG-NPHTM-C97JM-9MPGT-3V66T", doc.Descendants(Ns + "Key").Single().Value);
        Assert.Equal("3", doc.Descendants(Ns + "ProtectYourPC").Single().Value);
        Assert.Equal("E. South America Standard Time", doc.Descendants(Ns + "TimeZone").Single().Value);
        Assert.Equal(4, doc.Descendants(Ns + "Path").Count(p => p.Value.Contains("LabConfig")));
        Assert.Equal(["windowsPE", "specialize", "oobeSystem"], doc.Descendants(Ns + "settings").Select(s => s.Attribute("pass")!.Value));
    }

    [Fact]
    public void Sem_edicao_e_sem_bypass_nao_ha_chave_nem_labconfig()
    {
        var xml = Unattend.Build(new InstallOptions("Lucas"));
        Assert.DoesNotContain("ProductKey", xml);
        Assert.DoesNotContain("LabConfig", xml);
        Assert.Contains("BypassNRO", xml);
        Assert.Throws<ArgumentException>(() => Unattend.Build(new InstallOptions("a/b")));
    }
}

public class UsbWriterTests
{
    private static readonly UsbDisk Stick = new(2, "Kingston DataTraveler", 31_000_000_000, "USBSTOR\\ABC'123", false, false, "E");

    [Theory]
    [InlineData("Win11_24H2_BrazilianPortuguese_x64.iso", "Windows 11")]
    [InlineData("Win10_22H2_BrazilianPortuguese_x64v1.iso", "Windows 10")]
    [InlineData("windows-11.iso", "Windows 11")]
    [InlineData("ubuntu-24.04.iso", "Windows")]
    public void Versao_sai_do_nome_do_arquivo(string name, string version) => Assert.Equal(version, UsbWriter.VersionOf(name));

    [Fact]
    public void Lista_de_discos_aceita_um_objeto_ou_uma_lista()
    {
        const string one = """{"Number":2,"Name":"Kingston ","Size":31000000000,"Id":"X1","Boot":false,"System":false,"Letters":"E"}""";
        Assert.Equal("Kingston", UsbWriter.ParseDisks(one).Single().Name);
        Assert.Equal(2, UsbWriter.ParseDisks($"[{one},{one.Replace("\"Number\":2", "\"Number\":3")}]").Count);
        Assert.Empty(UsbWriter.ParseDisks(""));
        Assert.Empty(UsbWriter.ParseDisks("erro qualquer"));
        Assert.Empty(UsbWriter.ParseDisks("""{"Number":2}"""));
    }

    [Fact]
    public void Disco_do_sistema_pequeno_ou_sem_identificacao_e_recusado()
    {
        Assert.Null(UsbWriter.WhyNot(Stick, 5_800_000_000));
        Assert.NotNull(UsbWriter.WhyNot(Stick with { IsSystem = true }, 0));
        Assert.NotNull(UsbWriter.WhyNot(Stick with { IsBoot = true }, 0));
        Assert.NotNull(UsbWriter.WhyNot(Stick with { UniqueId = "" }, 0));
        Assert.NotNull(UsbWriter.WhyNot(Stick with { Bytes = 4_000_000_000 }, 0));
        Assert.NotNull(UsbWriter.WhyNot(Stick with { Bytes = 8_000_000_000 }, 7_900_000_000));
    }

    [Fact]
    public void Script_de_formatacao_reconfere_o_pendrive_antes_de_apagar()
    {
        var script = UsbWriter.PrepareScript(Stick);
        var guard = script.IndexOf("throw", StringComparison.Ordinal);
        var clear = script.IndexOf("Clear-Disk", StringComparison.Ordinal);
        Assert.True(guard > 0 && guard < clear, "a conferência tem de vir antes de apagar");
        Assert.Contains("$d.BusType -ne 'USB'", script);
        Assert.Contains("$d.IsBoot", script);
        Assert.Contains("$d.IsSystem", script);
        Assert.Contains("'USBSTOR\\ABC''123'", script); // identificação entre aspas, com a aspa interna dobrada
        Assert.Contains("[long]$d.Size -ne 31000000000", script);
        // Todo comando que altera disco aponta para o número do pendrive escolhido, nunca para outro.
        foreach (var line in script.Split('\n').Where(l => l.Contains("Clear-Disk") || l.Contains("Initialize-Disk") || l.Contains("New-Partition")))
            Assert.Matches(@"-(Number|DiskNumber) 2\b", line);
        Assert.DoesNotContain("-Number 0", script);
    }

    [Fact]
    public void Isos_pequenas_demais_sao_ignoradas()
    {
        var dir = Path.Combine(Path.GetTempPath(), "turbo-iso-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Win11_incompleta.iso"), "x");
        try { Assert.Empty(UsbWriter.FindIsos([dir, Path.Combine(dir, "nao-existe")])); }
        finally { Directory.Delete(dir, true); }
    }
}
