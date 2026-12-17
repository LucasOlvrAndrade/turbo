using System.Diagnostics;
using Turbo.Core.Memory;
using Xunit;

namespace Turbo.Core.Tests;

public class MemoryTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"turbo-suspended-{Guid.NewGuid():N}.json");

    public MemoryTests() => SuspendedStore.FileOverride = _file;

    public void Dispose()
    {
        SuspendedStore.FileOverride = null;
        File.Delete(_file);
    }

    private static ProcInfo P(int pid, string name, int session = 1, long mem = 100) => new(pid, name, session, mem, mem * 2, 0, pid);

    [Fact]
    public void Junta_por_executavel_e_separa_o_windows()
    {
        var procs = new[]
        {
            P(10, "chrome", mem: 300), P(11, "chrome", mem: 200), P(12, "Discord", mem: 400),
            P(13, "svchost", mem: 50), P(14, "Spotify", session: 0, mem: 70), P(0, "Idle"),
        };
        var apps = AppMemory.Group(procs, 1, _ => 1.5, n => n == "chrome" ? "Google Chrome" : null, new HashSet<string> { "discord" });

        Assert.Equal(["chrome", "discord", ""], apps.Select(a => a.Key));
        var chrome = apps[0];
        Assert.Equal("Google Chrome", chrome.Name);
        Assert.Equal(500, chrome.Memory);
        Assert.Equal(2, chrome.Count);
        Assert.Equal(3.0, chrome.Cpu);
        Assert.True(apps[1].Suspended);
        Assert.Equal("Discord", apps[1].Name);
        // svchost (protegido) e o processo de outra sessão viram a linha do Windows, sem ações
        var windows = apps[2];
        Assert.True(windows.Protected);
        Assert.Equal(120, windows.Memory);
    }

    [Fact]
    public void Protege_o_windows_os_anticheats_e_o_turbo()
    {
        Assert.True(AppMemory.IsProtected("explorer"));
        Assert.True(AppMemory.IsProtected("vgc"));
        Assert.True(AppMemory.IsProtected("EasyAntiCheat"));
        Assert.True(AppMemory.IsProtected(Process.GetCurrentProcess().ProcessName));
        Assert.False(AppMemory.IsProtected("chrome"));
    }

    [Fact]
    public void Calcula_o_uso_de_processador()
    {
        // 1 s de processador em 1 s de relógio, com 4 núcleos = 25%
        Assert.Equal(25, AppMemory.CpuPercent(0, TimeSpan.TicksPerSecond, TimeSpan.FromSeconds(1), 4), 3);
        Assert.Equal(0, AppMemory.CpuPercent(500, 100, TimeSpan.FromSeconds(1), 4)); // processo trocado
        Assert.Equal(100, AppMemory.CpuPercent(0, TimeSpan.TicksPerSecond * 10, TimeSpan.FromSeconds(1), 4));
    }

    [Fact]
    public void Le_a_lista_de_processos_do_sistema()
    {
        var me = Process.GetCurrentProcess();
        var list = AppMemory.Snapshot();
        var mine = Assert.Single(list, p => p.Pid == me.Id);
        Assert.Equal(me.ProcessName, mine.Name);
        Assert.Equal(me.SessionId, mine.Session);
        Assert.True(mine.PrivateWorkingSet > 0);
        Assert.True(mine.WorkingSet >= mine.PrivateWorkingSet);
        Assert.Equal(me.StartTime.ToUniversalTime(), DateTime.FromFileTimeUtc(mine.CreateTime), TimeSpan.FromSeconds(1));
        Assert.NotNull(AppMemory.Overview(list));
    }

    [Fact]
    public void Suspende_e_retoma_um_processo_de_verdade()
    {
        using var child = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        try
        {
            Thread.Sleep(300);
            var app = AppMemory.Group(AppMemory.Snapshot().Where(p => p.Pid == child.Id), child.SessionId, _ => 0, _ => null, new HashSet<string>()).Single();
            Assert.Equal(1, AppMemory.Suspend(app));
            Assert.Contains("ping", AppMemory.SuspendedKeys());
            child.Refresh();
            Assert.All(child.Threads.Cast<ProcessThread>(), t => Assert.Equal(ThreadWaitReason.Suspended, t.WaitReason));

            Assert.Equal(1, AppMemory.ResumeAll());
            Assert.Empty(AppMemory.SuspendedKeys());
            child.Refresh();
            Assert.Contains(child.Threads.Cast<ProcessThread>(), t => t.ThreadState != System.Diagnostics.ThreadState.Wait || t.WaitReason != ThreadWaitReason.Suspended);
        }
        finally { child.Kill(); }
    }

    [Fact]
    public void Nao_retoma_pid_reaproveitado()
    {
        SuspendedStore.Add([new SuspendedProc(Process.GetCurrentProcess().Id, 12345, "outro")]);
        Assert.Equal(0, AppMemory.ResumeAll()); // hora de criação não bate: não é o mesmo processo
        Assert.Empty(SuspendedStore.Load());
    }

    private static IReadOnlyList<string> TargetKeys(AutoMemorySettings settings, int foreground = 0, params string[] games)
    {
        var procs = new[] { P(10, "chrome"), P(11, "chrome"), P(12, "Discord"), P(13, "svchost"), P(14, "vgc"), P(15, "cs2"), P(16, "Spotify") };
        var apps = AppMemory.Group(procs, 1, _ => 0, _ => null, new HashSet<string> { "spotify" });
        return [.. AutoMemory.Targets(apps, settings, foreground, games).Select(a => a.Key).Order()];
    }

    [Fact]
    public void Liberacao_automatica_pega_tudo_menos_excecoes_protegidos_e_suspensos()
    {
        Assert.Equal(["chrome", "cs2", "discord"], TargetKeys(new AutoMemorySettings()));
        Assert.Equal(["chrome", "cs2"], TargetKeys(new AutoMemorySettings { Exceptions = { ["discord"] = "Discord" } }));
    }

    [Fact]
    public void Liberacao_automatica_pula_jogo_aberto_e_app_em_uso_so_se_pedido()
    {
        Assert.Equal(["discord"], TargetKeys(new AutoMemorySettings(), foreground: 11, "CS2.exe"));
        Assert.Equal(["chrome", "cs2", "discord"], TargetKeys(new AutoMemorySettings { SkipActive = false }, foreground: 11, "CS2.exe"));
    }

    [Fact]
    public void Escolhas_da_liberacao_automatica_sobrevivem_a_reabrir_e_comecam_desligadas()
    {
        var file = Path.Combine(Path.GetTempPath(), $"turbo-auto-{Guid.NewGuid():N}.json");
        try
        {
            var s = AutoMemorySettings.Load(file);
            Assert.False(s.Enabled);
            (s.Enabled, s.Minutes) = (true, 45);
            s.Exceptions["discord"] = "Discord";
            s.Save();

            var again = AutoMemorySettings.Load(file);
            Assert.True(again.Enabled);
            Assert.Equal(45, again.Minutes);
            Assert.Equal("Discord", again.Exceptions["discord"]);

            File.WriteAllText(file, """{"Minutes":0,"Exceptions":null}""");
            Assert.Equal(1, AutoMemorySettings.Load(file).Minutes);
            Assert.Empty(AutoMemorySettings.Load(file).Exceptions);
        }
        finally { File.Delete(file); }
    }
}
