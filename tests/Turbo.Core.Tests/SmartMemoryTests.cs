using System.Diagnostics;
using Turbo.Core.Memory;
using Xunit;

namespace Turbo.Core.Tests;

public class SmartMemoryTests : IDisposable
{
    private sealed class FakeHost : INapHost
    {
        public readonly Dictionary<int, int> Priority = [];
        public readonly List<string> Trimmed = [];
        public int? GetPriority(int pid) => Priority.GetValueOrDefault(pid, 5);
        public bool SetPriority(int pid, int priority) { Priority[pid] = priority; return true; }
        public void Trim(AppUsage app) => Trimmed.Add(app.Key);
    }

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"turbo-naps-{Guid.NewGuid():N}.json");
    private readonly FakeHost _host = new();
    private static readonly DateTime T0 = new(2026, 1, 1, 12, 0, 0);
    private static readonly TimeSpan Idle = TimeSpan.FromMinutes(5);

    public void Dispose() => File.Delete(_file);

    private static AppUsage App(string key, int pid, long mb = 300, double cpu = 0) =>
        new(key, key, [new ProcInfo(pid, key, 1, mb << 20, mb << 20, 0, pid)], mb << 20, cpu, false, false);

    private static SmartContext Now(int foreground = 0, int[]? audio = null, string[]? games = null, string[]? exceptions = null) =>
        new(foreground, (audio ?? []).ToHashSet(), games ?? [], exceptions ?? []);

    [Fact]
    public void So_cochila_quem_esta_parado_ha_tempo_e_acorda_ao_voltar()
    {
        var smart = new SmartMemory(_host, _file);
        AppUsage[] apps = [App("chrome", 10), App("editor", 11)];
        smart.Scan(apps, Now(foreground: 11), Idle, T0);
        smart.Scan(apps, Now(foreground: 11), Idle, T0.AddMinutes(4));
        Assert.Empty(smart.Naps);

        smart.Scan(apps, Now(foreground: 11), Idle, T0.AddMinutes(5));
        Assert.Equal("chrome", Assert.Single(smart.Naps).Key);
        Assert.Equal(["chrome"], _host.Trimmed);
        Assert.Equal(SmartMemory.Low, _host.Priority[10]);

        smart.Scan([App("chrome", 10, mb: 90), apps[1]], Now(foreground: 11), Idle, T0.AddMinutes(6));
        Assert.Equal(210L << 20, smart.Naps[0].Freed);

        Assert.True(smart.WakeProcess(10, T0.AddMinutes(7)));
        Assert.Empty(smart.Naps);
        Assert.Equal(SmartMemory.Normal, _host.Priority[10]);
        Assert.False(File.Exists(_file));
        // a contagem recomeça
        smart.Scan(apps, Now(foreground: 11), Idle, T0.AddMinutes(11));
        Assert.Empty(smart.Naps);
    }

    [Fact]
    public void Nao_mexe_em_jogo_excecao_som_trabalho_pesado_nem_acesso_remoto()
    {
        var smart = new SmartMemory(_host, _file);
        AppUsage[] apps =
        [
            App("cs2", 1), App("slack", 2), App("spotify", 3), App("render", 4, cpu: 30), App("teamviewer", 5), App("pequeno", 6, mb: 5),
            App("", 7) with { Protected = true }, App("congelado", 8) with { Suspended = true },
        ];
        var now = Now(audio: [3], games: ["CS2.exe"], exceptions: ["slack"]);
        smart.Scan(apps, now, Idle, T0);
        smart.Scan(apps, now, Idle, T0.AddHours(1));
        Assert.Empty(smart.Naps);
        Assert.Empty(_host.Trimmed);
        Assert.Empty(_host.Priority);
    }

    [Fact]
    public void Libera_de_novo_so_quando_o_app_volta_a_encher()
    {
        var smart = new SmartMemory(_host, _file);
        void At(int minute, long mb) => smart.Scan([App("chrome", 10, mb)], Now(), Idle, T0.AddMinutes(minute));
        At(0, 300); At(5, 300); At(6, 100); At(20, 120);
        Assert.Single(_host.Trimmed);
        At(21, 200);
        Assert.Equal(2, _host.Trimmed.Count);
        At(22, 200);
        Assert.Equal(2, _host.Trimmed.Count);
    }

    [Fact]
    public void Turbo_fechado_a_forca_devolve_a_prioridade_so_ao_mesmo_processo()
    {
        var smart = new SmartMemory(_host, _file);
        AppUsage[] apps = [App("chrome", 10), App("editor", 11)];
        smart.Scan(apps, Now(), Idle, T0);
        smart.Scan(apps, Now(), Idle, T0.AddMinutes(5));
        Assert.True(File.Exists(_file));

        // o 10 continua o mesmo; o 11 foi reaproveitado por outro programa
        ProcInfo[] alive = [new(10, "chrome", 1, 0, 0, 0, 10), new(11, "outro", 1, 0, 0, 0, 999)];
        Assert.Equal(1, SmartMemory.Recover(_host, alive, _file));
        Assert.Equal((SmartMemory.Normal, SmartMemory.Low), (_host.Priority[10], _host.Priority[11]));
        Assert.False(File.Exists(_file));
    }

    [Fact]
    public void Muda_a_prioridade_de_um_processo_de_verdade()
    {
        using var child = Process.Start(new ProcessStartInfo("ping.exe", "-n 60 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true })!;
        try
        {
            var host = new WindowsNapHost();
            Assert.Equal(SmartMemory.Normal, host.GetPriority(child.Id));
            Assert.True(host.SetPriority(child.Id, SmartMemory.Low));
            Assert.Equal(SmartMemory.Low, host.GetPriority(child.Id));
            Assert.True(host.SetPriority(child.Id, SmartMemory.Normal));
            Assert.Equal(SmartMemory.Normal, host.GetPriority(child.Id));
        }
        finally { child.Kill(); }
    }

    [Fact]
    public void Le_as_sessoes_de_audio_sem_falhar() => Assert.NotNull(AudioSessions.ActivePids());
}
