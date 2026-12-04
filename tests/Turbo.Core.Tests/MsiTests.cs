using Turbo.Core.Tweaks;
using Xunit;

namespace Turbo.Core.Tests;

public class MsiTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"turbo-state-{Guid.NewGuid():N}.json");
    private readonly FakeRegistry _reg = new();

    private const string Nvidia = $@"{MsiAction.EnumRoot}\PCI\VEN_10DE&DEV_2484\4&1";
    private const string Intel = $@"{MsiAction.EnumRoot}\PCI\VEN_8086&DEV_1912\3&2";

    private static Tweak Msi(params string[] devices) => new("gpu-msi", "resposta", "MSI", "d", new MsiAction(() => devices), Risk.Medium, Reboot: true);

    private TweakEngine Engine(params string[] devices) => new(new TweakContext(_reg, new FakeRunner()), new TweakStore(_file), [Msi(devices)]);

    private RegRead Value(string device) => _reg.Read($@"{device}\{MsiAction.SubKey}", "MSISupported");

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    [Fact]
    public void Liga_em_todas_as_placas_e_volta_ao_que_estava()
    {
        _reg.Write($@"{Nvidia}\{MsiAction.SubKey}", "MSISupported", RegKind.DWord, 0);
        var engine = Engine(Nvidia, Intel);
        Assert.False(engine.GetStatus()[0].Active);

        Assert.True(engine.Apply("gpu-msi").Ok);
        Assert.Equal(1, Value(Nvidia).Value);
        Assert.Equal(1, Value(Intel).Value);

        Assert.True(engine.Revert("gpu-msi").Ok);
        Assert.Equal(0, Value(Nvidia).Value);   // estava 0: volta a 0
        Assert.False(Value(Intel).Exists);      // não existia: é apagado
    }

    [Fact]
    public void Ligado_pelo_driver_nao_e_desfeito()
    {
        _reg.Write($@"{Intel}\{MsiAction.SubKey}", "MSISupported", RegKind.DWord, 1);
        var engine = Engine(Intel);
        Assert.True(engine.GetStatus()[0].Active);
        Assert.True(engine.Apply("gpu-msi").Already);

        var r = engine.Revert("gpu-msi");
        Assert.False(r.Ok);
        Assert.Contains("driver", r.Error);
        Assert.Equal(1, Value(Intel).Value);
    }

    [Fact]
    public void Sem_placa_pci_fica_indisponivel()
    {
        var engine = Engine();
        Assert.False(engine.GetStatus()[0].Available);
        Assert.False(engine.Apply("gpu-msi").Ok);
    }

    [Fact]
    public void Esta_no_catalogo_como_risco_medio_com_reinicio()
    {
        var t = Catalog.Tweaks.Single(t => t.Id == "gpu-msi");
        Assert.Equal(Risk.Medium, t.Risk);
        Assert.True(t.Reboot);
        Assert.True(t.RequiresAdmin);
        Assert.False(t.Recommended);
    }
}
