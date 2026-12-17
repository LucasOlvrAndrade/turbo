using Turbo.Core.Memory;
using Turbo.Core.Tweaks;
using Xunit;

namespace Turbo.Core.Tests;

public class RamBreakdownTests
{
    private static ProcInfo P(int pid, string name, int session, long mem) => new(pid, name, session, mem, mem * 2, 0, pid);

    [Fact]
    public void As_partes_somam_o_total_em_uso()
    {
        var procs = new[]
        {
            P(0, "Idle", 0, 999), P(1, "chrome", 1, 300), P(2, "svchost", 0, 50), P(3, "TeamViewer_Service", 0, 40),
            P(4, "Memory Compression", 0, 10), P(5, "Secure System", 0, 5), P(6, "dwm", 1, 30),
        };
        var b = RamBreakdown.Build(2000, 1000, 200, procs, 1, p => p.Name.StartsWith("TeamViewer"));

        Assert.Equal((300, 40, 85, 200, 20), (b.Apps, b.ThirdParty, b.Windows, b.Kernel, b.Compressed));
        Assert.Equal(b.InUse, b.Apps + b.ThirdParty + b.Windows + b.Kernel + b.Compressed + b.Rest);
        Assert.Equal(325, b.Background);
        Assert.Equal((1, 4), (b.AppProcesses, b.BackgroundProcesses));
        Assert.True(b.Virtualization);
    }

    [Fact]
    public void Le_a_memoria_deste_pc()
    {
        var b = RamBreakdown.Read(BackgroundServices.IsThirdParty);
        Assert.NotNull(b);
        Assert.InRange(b.Kernel, 50L << 20, b.InUse);
        Assert.True(b.Windows > 0 && b.InUse <= b.Total);
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\svc.exe\" -k run", @"C:\Program Files\App\svc.exe")]
    [InlineData(@"C:\Program Files\App\svc.exe -k run", @"C:\Program Files\App\svc.exe")]
    [InlineData(@"\??\C:\App\svc.exe", @"C:\App\svc.exe")]
    public void Separa_o_executavel_dos_argumentos(string image, string expected) => Assert.Equal(expected, BackgroundServices.ExecutableOf(image));

    [Fact]
    public void Nao_oferece_antivirus_anticheat_vpn_nem_driver()
    {
        static string? Keep(string name, string company, string path = @"C:\x.exe", bool ppl = false) => BackgroundServices.KeepReason(name, name, company, path, ppl);
        Assert.NotNull(Keep("vgc", "Riot Games, Inc."));
        Assert.NotNull(Keep("WireGuardManager", "WireGuard LLC"));
        Assert.NotNull(Keep("CloudflareWARP", "Cloudflare, Inc."));
        Assert.NotNull(Keep("OpenVPNService", "The OpenVPN Project"));
        Assert.NotNull(Keep("NVDisplay.ContainerLocalSystem", "NVIDIA Corporation"));
        Assert.NotNull(Keep("qualquer", "Fabricante", ppl: true));
        Assert.NotNull(Keep("qualquer", "Fabricante", @"C:\Windows\System32\DriverStore\FileRepository\a\b.exe"));
        Assert.Null(Keep("AdobeARMservice", "Adobe Inc."));
        Assert.Null(Keep("TeamViewer", "TeamViewer Germany GmbH"));
        Assert.Null(Keep("Preset Service", "Reset Labs")); // "eset" no meio da palavra não é o antivírus
    }

    [Fact]
    public void Lista_os_servicos_deste_pc_sem_os_da_microsoft() =>
        Assert.DoesNotContain(BackgroundServices.Read(new WindowsRegistry()), s => s.Company.Contains("Microsoft"));

    [Fact]
    public void Servico_vira_sob_demanda_e_volta_ao_automatico_atrasado()
    {
        const string key = @"HKLM\SYSTEM\CurrentControlSet\Services\Foo";
        var file = Path.Combine(Path.GetTempPath(), $"turbo-state-{Guid.NewGuid():N}.json");
        var reg = new FakeRegistry();
        reg.Write(key, "Start", RegKind.DWord, 2);
        reg.Write(key, "DelayedAutostart", RegKind.DWord, 1);
        var runner = new FakeRunner((_, args) =>
        {
            if (args.StartsWith("config")) reg.Write(key, "Start", RegKind.DWord, args.EndsWith("demand") ? 3 : 2);
            return (0, "");
        });
        var ctx = new TweakContext(reg, runner);
        try
        {
            var engine = new TweakEngine(ctx, new TweakStore(file), []);
            engine.Register([BackgroundServices.TweakFor("Foo", "Foo")]);
            Assert.True(engine.Apply("servico:Foo").Ok);
            Assert.Contains("sc.exe stop \"Foo\"", runner.Calls);

            // Turbo reaberto: o ajuste é recriado a partir do que está salvo
            var again = new TweakEngine(ctx, new TweakStore(file), []);
            again.Register(BackgroundServices.Restore(again.AppliedIds, reg));
            Assert.NotNull(Assert.Single(again.GetAllStatus()).AppliedAt);
            Assert.True(again.Revert("servico:Foo").Ok);
            Assert.Contains("sc.exe config \"Foo\" start= delayed-auto", runner.Calls);
            Assert.Empty(again.AppliedIds);
        }
        finally { File.Delete(file); }
    }
}
