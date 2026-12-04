using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Turbo.Core.Storage;
using Turbo.Core.Util;

namespace Turbo.Core.Bench;

/// <summary>Uma medição completa do sistema. Valores nulos = não foi possível medir naquela execução.</summary>
public sealed record BenchResult
{
    public DateTime At { get; init; }
    /// <summary>Ajustes do Turbo ativos no momento da medição.</summary>
    public List<string> Tweaks { get; init; } = [];
    public double? BootSeconds { get; init; }
    public double RamUsedGb { get; init; }
    public int Processes { get; init; }
    public int Threads { get; init; }
    public double IdleCpu { get; init; }
    public double DpcPercent { get; init; }
    public double TimerMs { get; init; }
    public double SleepAvgMs { get; init; }
    public double SleepP99Ms { get; init; }
    public double CpuSingle { get; init; }
    public double CpuMulti { get; init; }
    public double MemoryGbps { get; init; }
    public double? DiskWrite { get; init; }
    public double? DiskRead { get; init; }
}

/// <param name="Noise">Variação percentual normal entre duas medições iguais; diferenças menores contam como "igual".</param>
public sealed record BenchMetric(string Id, string Name, string Unit, bool HigherIsBetter, double Noise, Func<BenchResult, double?> Get, string Hint, string Format = "0.0");

public enum Verdict { Unknown, Same, Better, Worse }

public sealed record BenchDelta(BenchMetric Metric, double? Before, double? After, double? Percent, Verdict Verdict);

public sealed class BenchHistory
{
    public DateTime? Reference { get; set; }
    public List<BenchResult> Results { get; set; } = [];

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static string FilePath => AppPaths.File("bench.json");

    public static BenchHistory Load()
    {
        try { return JsonSerializer.Deserialize<BenchHistory>(File.ReadAllText(FilePath)) ?? new BenchHistory(); }
        catch (Exception e) when (e is IOException or JsonException) { return new BenchHistory(); }
    }

    public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));

    /// <summary>A referência escolhida; sem escolha, a medição mais antiga.</summary>
    public BenchResult? ReferenceResult => Results.FirstOrDefault(r => r.At == Reference) ?? Results.OrderBy(r => r.At).FirstOrDefault();

    public BenchResult? Latest => Results.OrderByDescending(r => r.At).FirstOrDefault();
}

/// <summary>
/// Teste de antes e depois: mede o que os ajustes do Turbo podem mexer (carga em repouso, latência do agendador,
/// temporizador, CPU, memória, disco e tempo de boot) e compara duas medições descontando a variação normal.
/// Não mede FPS: isso depende de um jogo rodando e fica nas sessões do Modo Jogo.
/// </summary>
public static partial class Benchmark
{
    public static IReadOnlyList<BenchMetric> Metrics { get; } =
    [
        new("boot", "Tempo de boot", "s", false, 8, r => r.BootSeconds, "Último boot registrado pelo Windows, do logo até a área de trabalho utilizável."),
        new("ram", "Memória em uso", "GB", false, 5, r => r.RamUsedGb, "RAM ocupada no momento da medição. Menos uso em repouso sobra mais para o jogo.", "0.00"),
        new("proc", "Processos", "", false, 4, r => r.Processes, "Quantidade de processos abertos.", "0"),
        new("threads", "Threads", "", false, 5, r => r.Threads, "Linhas de execução disputando a CPU.", "0"),
        new("idle", "CPU em repouso", "%", false, 30, r => r.IdleCpu, "Uso de CPU com o PC parado, durante 4 segundos. É o que o segundo plano tira do jogo."),
        new("dpc", "Tempo em interrupções e DPC", "%", false, 30, r => r.DpcPercent, "Parcela da CPU gasta atendendo drivers. Valor alto causa travadinhas e estalos de áudio.", "0.00"),
        new("timer", "Resolução do temporizador", "ms", false, 2, r => r.TimerMs, "Intervalo do relógio do sistema. Menor = esperas mais precisas.", "0.00"),
        new("sleep", "Espera de 1 ms (média)", "ms", false, 10, r => r.SleepAvgMs, "Quanto dura de verdade um pedido de espera de 1 ms.", "0.00"),
        new("sleep99", "Espera de 1 ms (pior 1%)", "ms", false, 25, r => r.SleepP99Ms, "As esperas mais atrasadas: mostra a irregularidade do agendador.", "0.00"),
        new("cpu1", "CPU, um núcleo", "pts", true, 3, r => r.CpuSingle, "Carga fixa de cálculo em uma thread. Sensível a plano de energia e limite de frequência.", "0"),
        new("cpuN", "CPU, todos os núcleos", "pts", true, 4, r => r.CpuMulti, "A mesma carga em todas as threads.", "0"),
        new("mem", "Velocidade da memória", "GB/s", true, 5, r => r.MemoryGbps, "Cópia de blocos grandes. Sobe com XMP ligado e memória em dual channel."),
        new("diskw", "Disco, gravação", "MB/s", true, 12, r => r.DiskWrite, "Gravação sequencial de 128 MB no disco do sistema, sem cache.", "0"),
        new("diskr", "Disco, leitura", "MB/s", true, 12, r => r.DiskRead, "Leitura sequencial dos mesmos 128 MB, sem cache.", "0"),
    ];

    public static BenchDelta Delta(BenchMetric m, BenchResult? before, BenchResult? after)
    {
        var (a, b) = (before is null ? null : m.Get(before), after is null ? null : m.Get(after));
        if (a is null || b is null) return new BenchDelta(m, a, b, null, Verdict.Unknown);
        // Sem base de comparação percentual (0 → algo): só é "igual" se também for 0.
        if (a.Value == 0) return new BenchDelta(m, a, b, null, b.Value == 0 ? Verdict.Same : m.HigherIsBetter ? Verdict.Better : Verdict.Worse);
        var pct = 100.0 * (b.Value - a.Value) / Math.Abs(a.Value);
        var verdict = Math.Abs(pct) < m.Noise ? Verdict.Same : (pct > 0) == m.HigherIsBetter ? Verdict.Better : Verdict.Worse;
        return new BenchDelta(m, a, b, pct, verdict);
    }

    public static IReadOnlyList<BenchDelta> Compare(BenchResult? before, BenchResult? after) => [.. Metrics.Select(m => Delta(m, before, after))];

    public static double Percentile(IReadOnlyList<double> values, double p)
    {
        if (values.Count == 0) return 0;
        var sorted = values.Order().ToArray();
        return sorted[Math.Clamp((int)Math.Ceiling(p / 100.0 * sorted.Length) - 1, 0, sorted.Length - 1)];
    }

    [GeneratedRegex("Name=['\"]BootTime['\"]>(\\d+)<")]
    private static partial Regex BootTimeField();

    /// <summary>Tempo de boot em segundos, do XML do evento 100 de Diagnostics-Performance.</summary>
    public static double? ParseBootSeconds(string xml) =>
        BootTimeField().Match(xml) is { Success: true } m && long.TryParse(m.Groups[1].Value, out var ms) && ms > 0 ? ms / 1000.0 : null;

    private static double? ReadBootSeconds()
    {
        // O log só é legível como administrador; sem isso a métrica fica vazia.
        var r = Shell.Run(Path.Combine(Environment.SystemDirectory, "wevtutil.exe"),
            "qe Microsoft-Windows-Diagnostics-Performance/Operational \"/q:*[System[(EventID=100)]]\" /c:1 /rd:true /f:xml", 15000);
        return r.Ok ? ParseBootSeconds(r.Output) : null;
    }

    // ---------- leituras do sistema ----------

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessorTimes
    {
        public long Idle, Kernel, User, Dpc, Interrupt;
        public uint InterruptCount;
    }

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtQuerySystemInformation(int infoClass, void* buffer, int length, out int returned);

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryTimerResolution(out uint min, out uint max, out uint current);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    /// <summary>Soma dos tempos de todos os processadores lógicos, em unidades de 100 ns.</summary>
    private static unsafe (long Idle, long Total, long Dpc) CpuTimes()
    {
        var n = Environment.ProcessorCount;
        var buffer = stackalloc ProcessorTimes[n];
        // 8 = SystemProcessorPerformanceInformation
        if (NtQuerySystemInformation(8, buffer, n * sizeof(ProcessorTimes), out var got) != 0) return (0, 0, 0);
        long idle = 0, total = 0, dpc = 0;
        for (var i = 0; i < got / sizeof(ProcessorTimes); i++)
        {
            idle += buffer[i].Idle;
            total += buffer[i].Kernel + buffer[i].User; // o tempo de kernel já inclui o ocioso
            dpc += buffer[i].Dpc + buffer[i].Interrupt;
        }
        return (idle, total, dpc);
    }

    public static double TimerResolutionMs() => NtQueryTimerResolution(out _, out _, out var cur) == 0 ? cur / 10000.0 : 0;

    private static (double Avg, double P99) MeasureSleep(int samples)
    {
        var list = new List<double>(samples);
        for (var i = 0; i < samples; i++)
        {
            var t = Stopwatch.GetTimestamp();
            Thread.Sleep(1);
            list.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
        }
        return (list.Average(), Percentile(list, 99));
    }

    /// <summary>Carga fixa de inteiros. Devolve milhões de iterações por segundo.</summary>
    private static double CpuWork(TimeSpan duration)
    {
        const int chunk = 2_000_000;
        ulong x = 0x9E3779B97F4A7C15, acc = 0;
        long done = 0;
        var start = Stopwatch.GetTimestamp();
        do
        {
            for (var i = 0; i < chunk; i++)
            {
                x ^= x << 13; x ^= x >> 7; x ^= x << 17;
                acc += (x & 1) == 0 ? x * 31 : x >> 3;
            }
            done += chunk;
        } while (Stopwatch.GetElapsedTime(start) < duration);
        GC.KeepAlive(acc);
        return done / Stopwatch.GetElapsedTime(start).TotalSeconds / 1e6;
    }

    private static double CpuWorkAllThreads(TimeSpan duration)
    {
        var scores = new double[Environment.ProcessorCount];
        var threads = scores.Select((_, i) => new Thread(() => scores[i] = CpuWork(duration)) { IsBackground = true }).ToArray();
        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();
        return scores.Sum();
    }

    private static double MemorySpeed(TimeSpan duration)
    {
        const int size = 64 * 1024 * 1024;
        var (a, b) = (new byte[size], new byte[size]);
        Random.Shared.NextBytes(a.AsSpan(0, 4096));
        Buffer.BlockCopy(a, 0, b, 0, size); // primeira passada só traz as páginas para a RAM
        long copied = 0;
        var start = Stopwatch.GetTimestamp();
        do
        {
            Buffer.BlockCopy(a, 0, b, 0, size);
            Buffer.BlockCopy(b, 0, a, 0, size);
            copied += 2L * size;
        } while (Stopwatch.GetElapsedTime(start) < duration);
        return copied / Stopwatch.GetElapsedTime(start).TotalSeconds / 1e9;
    }

    /// <summary>Gravação e leitura sequencial sem cache do Windows, em MB/s. Nulo se não houver espaço ou acesso.</summary>
    private static unsafe (double? Write, double? Read) DiskSpeed(string dir, int megabytes)
    {
        const int block = 1024 * 1024;
        const FileOptions noBuffering = (FileOptions)0x20000000;
        var file = Path.Combine(dir, "turbo-bench.tmp");
        var buffer = (byte*)NativeMemory.AlignedAlloc(block, 4096);
        try
        {
            if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))!).AvailableFreeSpace < megabytes * 8L * block) return (null, null);
            var span = new Span<byte>(buffer, block);
            Random.Shared.NextBytes(span);

            var start = Stopwatch.GetTimestamp();
            using (var h = File.OpenHandle(file, FileMode.Create, FileAccess.Write, FileShare.None, FileOptions.WriteThrough | noBuffering))
                for (var i = 0; i < megabytes; i++) RandomAccess.Write(h, span, (long)i * block);
            var write = megabytes / Stopwatch.GetElapsedTime(start).TotalSeconds;

            start = Stopwatch.GetTimestamp();
            using (var h = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.None, noBuffering))
                for (var i = 0; i < megabytes; i++) RandomAccess.Read(h, span, (long)i * block);
            var read = megabytes / Stopwatch.GetElapsedTime(start).TotalSeconds;
            return (write, read);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return (null, null);
        }
        finally
        {
            NativeMemory.AlignedFree(buffer);
            try { File.Delete(file); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* fica para a próxima medição sobrescrever */ }
        }
    }

    /// <summary>Roda a medição completa (cerca de 20 segundos). Não altera nada no sistema.</summary>
    public static BenchResult Run(IEnumerable<string> activeTweaks, Action<string>? progress = null)
    {
        progress?.Invoke("Contando processos e memória");
        int processes = 0, threads = 0;
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                processes++;
                try { threads += p.Threads.Count; } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { /* processo encerrou */ }
            }
        }
        var mem = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        GlobalMemoryStatusEx(ref mem);

        progress?.Invoke("Medindo a CPU em repouso");
        var t0 = CpuTimes();
        Thread.Sleep(4000);
        var t1 = CpuTimes();
        var total = Math.Max(1, t1.Total - t0.Total);
        var idleCpu = Math.Clamp(100.0 * (total - (t1.Idle - t0.Idle)) / total, 0, 100);
        var dpc = Math.Clamp(100.0 * (t1.Dpc - t0.Dpc) / total, 0, 100);

        progress?.Invoke("Medindo o temporizador");
        var timer = TimerResolutionMs();
        var (sleepAvg, sleepP99) = MeasureSleep(400);

        progress?.Invoke("Testando a CPU");
        var single = CpuWork(TimeSpan.FromSeconds(2));
        var multi = CpuWorkAllThreads(TimeSpan.FromSeconds(2));

        progress?.Invoke("Testando a memória");
        var memory = MemorySpeed(TimeSpan.FromSeconds(1.5));

        progress?.Invoke("Testando o disco");
        var (write, read) = DiskSpeed(AppPaths.Root, 128);

        progress?.Invoke("Lendo o tempo de boot");
        return new BenchResult
        {
            At = DateTime.Now, Tweaks = [.. activeTweaks.Order()], BootSeconds = ReadBootSeconds(),
            RamUsedGb = (mem.TotalPhys - mem.AvailPhys) / 1073741824.0, Processes = processes, Threads = threads,
            IdleCpu = idleCpu, DpcPercent = dpc, TimerMs = timer, SleepAvgMs = sleepAvg, SleepP99Ms = sleepP99,
            CpuSingle = single, CpuMulti = multi, MemoryGbps = memory, DiskWrite = write, DiskRead = read,
        };
    }
}
