using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Turbo.Core.Hardware;

public sealed record MetricsSample(int Cpu, int? Gpu, int Ram, long RamUsed, long RamTotal, int? Disk, long DiskUsed, long DiskTotal, string DiskDrive, TimeSpan Uptime);

/// <summary>Leituras ao vivo de uso de CPU, GPU, memória e disco do sistema.</summary>
public sealed partial class SystemMetrics : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    private ulong _prevIdle, _prevTotal;
    private readonly Dictionary<string, PerformanceCounter> _gpu = [];
    private bool _gpuBroken;
    private int _gpuTick;

    public SystemMetrics() => ReadCpu();

    public MetricsSample Read()
    {
        var mem = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        GlobalMemoryStatusEx(ref mem);
        var ramTotal = (long)mem.TotalPhys;
        var ramUsed = ramTotal - (long)mem.AvailPhys;

        var drive = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
        long diskTotal = 0, diskUsed = 0;
        int? disk = null;
        try
        {
            var d = new DriveInfo(drive);
            diskTotal = d.TotalSize;
            diskUsed = d.TotalSize - d.AvailableFreeSpace;
            disk = (int)Math.Round(100.0 * diskUsed / diskTotal);
        }
        catch (IOException) { /* unidade indisponível */ }

        return new MetricsSample(ReadCpu(), ReadGpu(), ramTotal > 0 ? (int)Math.Round(100.0 * ramUsed / ramTotal) : 0, ramUsed, ramTotal,
            disk, diskUsed, diskTotal, drive, TimeSpan.FromMilliseconds(Environment.TickCount64));
    }

    private int ReadCpu()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        // O tempo de kernel já inclui o ocioso.
        var total = (ulong)(kernel + user);
        var usage = Formatting.CpuUsage(_prevIdle, _prevTotal, (ulong)idle, total);
        (_prevIdle, _prevTotal) = ((ulong)idle, total);
        return usage;
    }

    /// <summary>Soma o uso do motor 3D de todos os processos (contador "GPU Engine" do Windows).</summary>
    private int? ReadGpu()
    {
        if (_gpuBroken) return null;
        try
        {
            if (_gpuTick++ % 6 == 0) RefreshGpuCounters();
            if (_gpu.Count == 0) return 0;
            float sum = 0;
            foreach (var (name, counter) in _gpu.ToArray())
            {
                try { sum += counter.NextValue(); }
                catch (InvalidOperationException) { counter.Dispose(); _gpu.Remove(name); } // processo encerrou
            }
            return Math.Clamp((int)Math.Round(sum), 0, 100);
        }
        catch (Exception e) when (e is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            _gpuBroken = true;
            return null;
        }
    }

    private void RefreshGpuCounters()
    {
        if (!PerformanceCounterCategory.Exists("GPU Engine")) { _gpuBroken = true; return; }
        var live = new PerformanceCounterCategory("GPU Engine").GetInstanceNames().Where(n => n.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase)).ToHashSet();
        foreach (var gone in _gpu.Keys.Where(k => !live.Contains(k)).ToArray())
        {
            _gpu[gone].Dispose();
            _gpu.Remove(gone);
        }
        foreach (var name in live.Where(n => !_gpu.ContainsKey(n)))
        {
            var c = new PerformanceCounter("GPU Engine", "Utilization Percentage", name, readOnly: true);
            try { c.NextValue(); } catch (InvalidOperationException) { c.Dispose(); continue; } // primeira leitura só inicializa
            _gpu[name] = c;
        }
    }

    public void Dispose()
    {
        foreach (var c in _gpu.Values) c.Dispose();
        _gpu.Clear();
    }
}
