using Turbo.Core.Drivers;
using Xunit;

namespace Turbo.Core.Tests;

public class DriverInventoryTests
{
    private static readonly MachineInfo Pc = DriverInventory.Machine("LENOVO", "10FLS3WR00", "ThinkCentre M900", "LENOVO 30D0");

    [Theory]
    [InlineData(@"PCI\VEN_10DE&DEV_2504", "NVIDIA")]
    [InlineData(@"PCI\VEN_8086&DEV_A123", "Intel")]
    [InlineData(@"USB\VID_046D&PID_C52B", "Logitech")]
    [InlineData(@"ACPI\INT3400", "Intel")]
    [InlineData(@"PCI\VEN_FFFF&DEV_0000", null)]
    public void Fabricante_sai_do_id_de_hardware(string id, string? maker) => Assert.Equal(maker, DriverInventory.HwVendor(id));

    [Fact]
    public void Versao_nvidia_vira_o_numero_divulgado() => Assert.Equal("560.94", DriverInventory.NvidiaVersion("32.0.15.6094"));

    [Fact]
    public void Driver_de_caixa_do_windows_fica_fora_e_video_generico_entra_como_generico()
    {
        Assert.Null(DriverInventory.Classify(new RawDriver(@"ACPI\PNP0C0A\1", "Bateria", "SYSTEM", "Microsoft", "10.0", null, null)));
        var gpu = DriverInventory.Classify(new RawDriver(@"PCI\VEN_10DE&DEV_2504\1", "Adaptador de Vídeo Básico da Microsoft", "DISPLAY", "Microsoft", "10.0", null, @"PCI\VEN_10DE&DEV_2504"));
        Assert.Equal(DriverState.Generic, gpu!.State);
        Assert.Equal("NVIDIA", gpu.Maker);
    }

    [Fact]
    public void Driver_de_video_com_mais_de_seis_meses_e_antigo()
    {
        var old = DriverInventory.Classify(new RawDriver(@"PCI\VEN_8086&DEV_1912\1", "Intel(R) HD Graphics 530", "DISPLAY", "Intel Corporation", "31.0.101.2111", DateTime.Now.AddYears(-2), @"PCI\VEN_8086&DEV_1912"));
        Assert.Equal(DriverState.Old, old!.State);
    }

    [Fact]
    public void Relatorio_inclui_dispositivo_sem_driver_e_agrupa_por_classe()
    {
        var report = DriverInventory.Build(
            [new RawDriver(@"PCI\VEN_10EC&DEV_8168\1", "Realtek PCIe GbE", "NET", "Realtek", "10.68.307.2023", DateTime.Now.AddMonths(-3), @"PCI\VEN_10EC&DEV_8168")],
            [new RawProblem(@"PCI\VEN_8086&DEV_A123\3", "Controlador de barramento SM", "", 28, @"PCI\VEN_8086&DEV_A123"), new RawProblem(@"ROOT\X\0", "Virtual", "", 28, null)],
            Pc);
        Assert.Equal(1, report.Count(DriverState.Missing));
        Assert.Equal(1, report.Count(DriverState.Ok));
        var smbus = report.Groups.Single(g => g.Id == "chipset").Devices.Single();
        Assert.Equal("Intel", smbus.Maker);
        Assert.NotNull(smbus.What);
        Assert.Equal("ThinkCentre M900 (10FLS3WR00)", report.Machine.Model);
        Assert.Equal("Lenovo", report.Machine.SupportName);
    }
}

public class DriverSourcesTests
{
    private static DriverDevice Device(DriverState state, string? version = "1.0.0.0") =>
        new(@"PCI\VEN_8086&DEV_A123\3", "Dispositivo", "SYSTEM", "Intel", "Intel", version, new DateTime(2020, 1, 1), @"PCI\VEN_8086&DEV_A123") { State = state };

    [Theory]
    [InlineData("31.0.101.2111", "31.0.101.2125", -1)]
    [InlineData("10.1.2", "10.1", 1)]
    [InlineData("2.0", "2.0.0.0", 0)]
    [InlineData("abc", "1.0", null)]
    [InlineData(null, "1.0", null)]
    public void Compara_versoes_pontilhadas(string? a, string? b, int? expected) => Assert.Equal(expected, DriverSources.CompareVersions(a, b));

    [Theory]
    [InlineData("https://download.lenovo.com/pccbbs/x.exe", true)]
    [InlineData("https://us.download.nvidia.com/Windows/560.94/a.exe", true)]
    [InlineData("http://download.lenovo.com/x.exe", false)]
    [InlineData("https://lenovo.com.evil.example/x.exe", false)]
    [InlineData("https://evil-lenovo.com/x.exe", false)]
    [InlineData("https://user@intel.com/x", false)]
    [InlineData("file:///C:/Windows/System32/cmd.exe", false)]
    [InlineData(null, false)]
    public void So_abre_links_https_de_fabricantes_conhecidos(string? url, bool allowed) => Assert.Equal(allowed, DriverSources.IsAllowed(url));

    [Fact]
    public void Base_pci_da_nome_ao_dispositivo()
    {
        var db = DriverSources.ParsePci("# comentário\n8086  Intel Corporation\n\ta123  Sunrise Point-H SMBus\n\t\t17aa 30d0  Subsistema\n10de  NVIDIA Corporation\n\t2504  GA106 [GeForce RTX 3060]\nC 00  Unclassified device\n\t00  Non-VGA\n");
        var name = DriverSources.LookupPci(db, @"PCI\VEN_8086&DEV_A123&SUBSYS_30D017AA\3&11583659");
        Assert.Equal(new PciName("Intel", "Sunrise Point-H SMBus"), name);
        Assert.Null(DriverSources.LookupPci(db, @"USB\VID_046D&PID_C52B"));
        Assert.Equal(2, db.Count);
    }

    [Fact]
    public void Pacote_lenovo_e_lido_do_xml()
    {
        const string xml = """
            <?xml version="1.0"?><Package id="x" name="chipset" version="10.1.1.44">
            <Title><Desc id="EN">Intel Chipset Device Software - 10 [64]</Desc></Title><ReleaseDate>2017-06-27</ReleaseDate>
            <Files><Installer><File><Name>m7chp04us17.exe</Name><Size>4194304</Size></File></Installer></Files>
            <DetectInstall><_PnPID><![CDATA[PCI\VEN_8086&DEV_A123]]></_PnPID><_PnPID>PCI\VEN_8086&amp;DEV_A131</_PnPID></DetectInstall></Package>
            """;
        var p = DriverSources.ParseLenovoPackage(xml, "https://download.lenovo.com/pccbbs/thinkcentre_drivers/m7chp04us17_2_.xml", "Chipset");
        Assert.NotNull(p);
        Assert.Equal("Intel Chipset Device Software", p.Title);
        Assert.Equal("10.1.1.44", p.Version);
        Assert.Equal(new DateTime(2017, 6, 27), p.Date);
        Assert.Equal("https://download.lenovo.com/pccbbs/thinkcentre_drivers/m7chp04us17.exe", p.Url);
        Assert.Equal(4.0, p.Mb);
        Assert.Equal([@"PCI\VEN_8086&DEV_A123", @"PCI\VEN_8086&DEV_A131"], p.PnpIds);
    }

    [Fact]
    public void Catalogo_lenovo_so_aceita_enderecos_da_lenovo()
    {
        var entries = DriverSources.ParseLenovoCatalog("<packages><package><location>https://download.lenovo.com/a.xml</location><category>Chipset</category></package><package><location>https://outro.example/b.xml</location><category>X</category></package></packages>");
        Assert.Equal([("https://download.lenovo.com/a.xml", "Chipset")], entries);
    }

    [Fact]
    public void Pacote_casa_com_o_componente_e_compara_a_versao()
    {
        var missing = Device(DriverState.Missing, null);
        var current = Device(DriverState.Ok, "10.1.1.44") with { Id = @"PCI\VEN_8086&DEV_A131\1", HardwareId = null };
        var found = new Dictionary<string, List<DriverSource>>();
        var extras = new List<DriverSource>();
        DriverSources.MatchPackages([missing, current],
        [
            new LenovoPackage("Chipset", "10.1.1.44", null, "Chipset", [@"PCI\VEN_8086&DEV_A123", @"PCI\VEN_8086&DEV_A131"], "https://download.lenovo.com/c.exe", 4),
            new LenovoPackage("BIOS", "1.0", null, "BIOS", ["NADA"], "https://download.lenovo.com/b.exe", 9),
        ], found, extras);
        Assert.True(found[missing.Id].Single().Newer);
        Assert.False(found[current.Id].Single().Newer);
        Assert.Equal("BIOS", extras.Single().Title);
        // Em dia e sem versão mais nova: nenhuma fonte é sugerida.
        Assert.Null(DriverSources.Pick(current, found[current.Id]));
        Assert.NotNull(DriverSources.Pick(missing, found[missing.Id]));
    }

    [Fact]
    public void Escolhe_download_direto_mais_novo_e_cai_para_a_pagina_oficial()
    {
        var page = new DriverSource(SourceKind.Page, "Intel", "Página", "https://www.intel.com/x", false);
        var same = new DriverSource(SourceKind.Oem, "Lenovo", "Igual", "https://download.lenovo.com/a.exe", true) { Newer = false };
        var newer = new DriverSource(SourceKind.Oem, "Lenovo", "Novo", "https://download.lenovo.com/b.exe", true) { Newer = true };
        Assert.Equal(newer, DriverSources.Pick(Device(DriverState.Old), [page, same, newer]));
        Assert.Equal(page, DriverSources.Pick(Device(DriverState.Old), [same, page]));
        Assert.Equal(newer, DriverSources.Pick(Device(DriverState.Ok), [page, newer]));
        Assert.Null(DriverSources.Pick(Device(DriverState.Ok), [page, same]));
        Assert.Null(DriverSources.Pick(Device(DriverState.Disabled), [page, newer]));
    }

    [Fact]
    public void Pagina_oficial_depende_do_fabricante_e_do_tipo()
    {
        Assert.Contains("776137", DriverSources.PageFor("Intel", "DISPLAY", "Intel(R) UHD Graphics 630")!.Url);
        // Gerações fora das páginas fixas caem no assistente da Intel, que detecta o driver certo.
        Assert.EndsWith("detect.html", DriverSources.PageFor("Intel", "DISPLAY", "Intel(R) HD Graphics 530")!.Url);
        Assert.Contains("19347", DriverSources.PageFor("Intel", "SYSTEM", "SMBus")!.Url);
        Assert.Contains("cate_id=593", DriverSources.PageFor("Realtek", "MEDIA", "Realtek Audio")!.Url);
        Assert.Null(DriverSources.PageFor("Qualcomm Atheros", "NET", "QCA9377"));
        Assert.Null(DriverSources.PageFor("", "NET", "x"));
    }

    [Fact]
    public void Produto_nvidia_prefere_o_nome_exato()
    {
        var products = DriverSources.ParseNvidiaProducts("<LookupValue ParentID=\"120\"><Name>GeForce RTX 3060</Name><Value>929</Value></LookupValue><LookupValue ParentID=\"120\"><Name>GeForce RTX 3060 Ti</Name><Value>930</Value></LookupValue>");
        Assert.Equal("930", DriverSources.MatchNvidia(products, "NVIDIA GeForce RTX 3060 Ti")!.Pfid);
        Assert.Equal("929", DriverSources.MatchNvidia(products, "NVIDIA GeForce RTX 3060")!.Pfid);
        Assert.Null(DriverSources.MatchNvidia(products, "Intel HD Graphics"));
    }
}
