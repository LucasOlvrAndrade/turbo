using Turbo.Core.Bios;
using Xunit;

namespace Turbo.Core.Tests;

public class BiosAnalyzerTests
{
    private static readonly BiosFacts Gamer = new("AuthenticAMD", "Micro-Star International Co., Ltd.", "Micro-Star International Co., Ltd.", "DDR4", 3200, 3200, 2,
        true, true, true, 0, true, "A.80", DateTime.Now.AddYears(-1), true);

    private static readonly BiosFacts Office = new("GenuineIntel", "LENOVO", "LENOVO", "DDR4", 2133, 2133, 1,
        false, null, false, 0, true, "FWKT86A", new DateTime(2018, 1, 1), false);

    private static CheckState State(BiosFacts f, string id) => BiosAnalyzer.Analyze(f).Single(c => c.Id == id).State;

    [Fact]
    public void Pc_bem_configurado_passa_em_tudo() => Assert.All(BiosAnalyzer.Analyze(Gamer), c => Assert.Equal(CheckState.Good, c.State));

    [Fact]
    public void Memoria_abaixo_do_que_o_pente_suporta_acusa_xmp_desligado()
    {
        Assert.Equal(CheckState.Bad, State(Gamer with { MemorySpeed = 2133 }, "xmp"));
        // Velocidade padrão sem saber o que o pente suporta: apenas um aviso, não um erro.
        Assert.Equal(CheckState.Warn, State(Office, "xmp"));
        Assert.Equal(CheckState.Good, State(Gamer with { MemoryType = "DDR5", MemorySpeed = 6000, RatedSpeed = 6000 }, "xmp"));
        Assert.Equal(CheckState.Unknown, State(Gamer with { MemorySpeed = 0 }, "xmp"));
    }

    [Fact]
    public void Um_pente_so_e_boot_legacy_sao_apontados()
    {
        Assert.Equal(CheckState.Bad, State(Office, "dual"));
        Assert.Equal(CheckState.Warn, State(Office, "uefi"));
        Assert.Equal(CheckState.Warn, State(Office, "secureboot"));
        Assert.Equal(CheckState.Warn, State(Office, "tpm"));
        Assert.Equal(CheckState.Warn, State(Office, "update"));
        Assert.Equal(CheckState.Warn, State(Gamer with { Vbs = 2 }, "vbs"));
    }

    [Fact]
    public void Fabricante_define_a_tecla_e_o_caminho_do_menu()
    {
        Assert.Equal("msi", BiosAnalyzer.Vendor(Gamer).Key);
        Assert.Equal("lenovo", BiosAnalyzer.Vendor(Office).Key);
        Assert.Equal("generic", BiosAnalyzer.Vendor(Office with { Maker = "Desconhecida", BoardMaker = "" }).Key);
        Assert.Equal("hp", BiosAnalyzer.Vendor(Office with { Maker = "HP", BoardMaker = "HP" }).Key);
        var guide = BiosAnalyzer.Guide(Gamer);
        Assert.Equal("MSI", guide.Vendor);
        Assert.Contains("A-XMP", guide.Steps.Single(s => s.Id == "xmp").Path);
        Assert.True(guide.Steps.Single(s => s.Id == "xmp").AlreadyOk);
        Assert.Contains(guide.Steps, s => s.Id == "rebar");
    }

    [Fact]
    public void Em_boot_legacy_o_guia_avisa_para_nao_desligar_o_csm()
    {
        var guide = BiosAnalyzer.Guide(Office);
        var csm = guide.Steps.Single(s => s.Id == "csm");
        Assert.Equal("Avançado", csm.Level);
        Assert.Contains("deixa de iniciar", csm.Caution);
        Assert.False(csm.AlreadyOk);
        // Computador de marca sem placa dedicada: sem passos de vídeo, e o XMP explica que a opção não existe.
        Assert.DoesNotContain(guide.Steps, s => s.Id is "rebar" or "gpu");
        Assert.Contains("marca", guide.Steps.Single(s => s.Id == "xmp").Path);
        Assert.Equal(guide.Steps.Count, guide.Steps.Select(s => s.Id).Distinct().Count());
    }

    [Fact]
    public void Diferenca_entre_analises_lista_so_o_que_mudou()
    {
        var before = BiosAnalyzer.Snapshot(BiosAnalyzer.Analyze(Gamer with { MemorySpeed = 2133 }));
        var diff = BiosAnalyzer.Diff(before, BiosAnalyzer.Analyze(Gamer));
        Assert.Equal(["Perfil de memória (XMP/EXPO): 2133 MHz → 3200 MHz"], diff);
        Assert.Empty(BiosAnalyzer.Diff(new Dictionary<string, string>(), BiosAnalyzer.Analyze(Gamer)));
    }
}
