using System.Runtime.InteropServices;
using System.Text.Json;
using Turbo.Core.Storage;

namespace Turbo.Core.Memory;

/// <summary>
/// Para onde vai a RAM em uso. As partes somam o total em uso; <see cref="Rest"/> é o que sobra por diferença
/// (memória compartilhada entre programas, cache do sistema em uso, tabelas de páginas e proteção por virtualização).
/// </summary>
public sealed record RamBreakdown(long Total, long InUse, long Apps, long ThirdParty, long Windows, long Kernel, long Compressed, long Rest,
    int AppProcesses, int BackgroundProcesses, bool Virtualization)
{
    /// <summary>O que ocupa RAM sem você ter aberto nada: serviços, processos do Windows, núcleo e drivers.</summary>
    public long Background => ThirdParty + Windows + Kernel;

    /// <param name="thirdParty">Diz se um processo em segundo plano é de outro fabricante (não do Windows).</param>
    public static RamBreakdown Build(long total, long inUse, long kernel, IEnumerable<ProcInfo> procs, int session, Func<ProcInfo, bool> thirdParty)
    {
        long apps = 0, third = 0, windows = 0, compressed = 0;
        int appCount = 0, background = 0;
        var vbs = false;
        foreach (var p in procs.Where(p => p.Pid > 0))
        {
            if (p.Name.Equals("Memory Compression", StringComparison.OrdinalIgnoreCase)) { compressed += p.WorkingSet; continue; }
            if (p.Name.Equals("Secure System", StringComparison.OrdinalIgnoreCase)) vbs = true;
            if (p.Session == session && !AppMemory.IsProtected(p.Name)) { apps += p.PrivateWorkingSet; appCount++; continue; }
            background++;
            if (thirdParty(p)) third += p.PrivateWorkingSet; else windows += p.PrivateWorkingSet;
        }
        var rest = Math.Max(0, inUse - apps - third - windows - compressed - kernel);
        return new(total, inUse, apps, third, windows, kernel, compressed, rest, appCount, background, vbs);
    }

    public static RamBreakdown? Read(Func<ProcInfo, bool> thirdParty)
    {
        var procs = AppMemory.Snapshot();
        if (AppMemory.Overview(procs) is not { } o) return null;
        return Build(o.Total, o.InUse, KernelMemory.Resident(), procs, System.Diagnostics.Process.GetCurrentProcess().SessionId, thirdParty);
    }
}

/// <summary>RAM ocupada pelo núcleo do Windows e pelos drivers.</summary>
public static partial class KernelMemory
{
    private const int SystemPerformanceInformation = 2;
    [LibraryImport("ntdll.dll")] private static partial int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returned);

    /// <summary>
    /// Só o que está na RAM: memória não paginável + parte residente da paginável, dos drivers e do código do núcleo.
    /// (GetPerformanceInfo dá o tamanho da memória paginável inteira, incluindo o que já foi para o disco.)
    /// </summary>
    public static long Resident()
    {
        const int size = 1024;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (NtQuerySystemInformation(SystemPerformanceInformation, buf, size, out var returned) != 0 || returned < 176) return 0;
            long At(int offset) => (uint)Marshal.ReadInt32(buf, offset);
            var pages = At(116) + At(140) + At(168) + At(172); // não paginável, código, paginável residente, drivers residentes
            return pages * Environment.SystemPageSize;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }
}

/// <summary>Medição de "antes", para mostrar quanto a limpeza rendeu depois de reiniciar (ram-antes.json).</summary>
public sealed record RamBaseline(DateTime At, long Background, int Processes)
{
    public static RamBaseline? Load(string? file = null)
    {
        try { return JsonSerializer.Deserialize<RamBaseline>(File.ReadAllText(file ?? AppPaths.File("ram-antes.json"))); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    public void Save(string? file = null) => File.WriteAllText(file ?? AppPaths.File("ram-antes.json"), JsonSerializer.Serialize(this));
}
