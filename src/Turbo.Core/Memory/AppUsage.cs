using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Turbo.Core.Boost;
using Turbo.Core.Storage;

namespace Turbo.Core.Memory;

/// <summary>Um processo lido da lista do sistema (a mesma do Gerenciador de Tarefas), sem abrir o processo.</summary>
public sealed record ProcInfo(int Pid, string Name, int Session, long PrivateWorkingSet, long WorkingSet, long CpuTicks, long CreateTime);

/// <summary>Uma aplicação: os processos com o mesmo executável somados (o Chrome com todas as abas, por exemplo).</summary>
public sealed record AppUsage(string Key, string Name, IReadOnlyList<ProcInfo> Processes, long Memory, double Cpu, bool Protected, bool Suspended)
{
    public int Count => Processes.Count;
}

/// <summary>Visão geral da RAM.</summary>
public sealed record MemoryOverview(long Total, long InUse, long Compressed, long Standby, long Modified, long Free, long CommitUsed, long CommitLimit);

/// <summary>
/// Uso de memória e processador de cada aplicação, e as ações sobre elas:
/// liberar memória (o Windows tira da RAM o que o app não está usando agora) e suspender (congela o app e tira a memória dele da RAM).
/// </summary>
public static partial class AppMemory
{
    /// <summary>
    /// Nunca suspensos nem esvaziados: peças do Windows sem as quais a área de trabalho, o som ou a rede param,
    /// antivírus, anti-cheats (mexer neles pode render banimento) e o próprio Turbo.
    /// </summary>
    private static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "secure system", "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso",
        "svchost", "dwm", "fontdrvhost", "memory compression", "audiodg", "sihost", "ctfmon", "explorer", "userinit",
        "shellexperiencehost", "startmenuexperiencehost", "searchhost", "searchapp", "textinputhost", "runtimebroker",
        "taskhostw", "conhost", "dllhost", "lockapp", "applicationframehost", "wudfhost", "spoolsv", "dashost", "smartscreen",
        "msmpeng", "nissrv", "mpdefendercoreservice", "securityhealthservice", "securityhealthsystray", "sgrmbroker",
        "vgc", "vgtray", "vgk", "easyanticheat", "easyanticheat_eos", "beservice", "beservice_x64", "faceit", "faceitclient",
        "faceitservice", "eaanticheat.gameservice", "gameguard", "ricochet", "atvi-randgrid_sr",
        "wireguard", "warp-svc", "turbo",
    };

    public static bool IsProtected(string name) => ProtectedNames.Contains(name) || name.Equals(Process.GetCurrentProcess().ProcessName, StringComparison.OrdinalIgnoreCase);

    // ---------- leitura ----------

    private const int SystemProcessInformation = 5;
    [LibraryImport("ntdll.dll")] private static partial int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returned);

    /// <summary>
    /// Todos os processos, pela lista do sistema (SYSTEM_PROCESS_INFORMATION). Não abre nenhum processo,
    /// então não esbarra em anti-cheat de jogo aberto. Layout de 64 bits.
    /// </summary>
    public static IReadOnlyList<ProcInfo> Snapshot()
    {
        var size = 1 << 20;
        while (true)
        {
            var buf = Marshal.AllocHGlobal(size);
            try
            {
                var status = NtQuerySystemInformation(SystemProcessInformation, buf, size, out var needed);
                if (status == unchecked((int)0xC0000004)) { size = Math.Max(size * 2, needed + (1 << 16)); continue; } // buffer pequeno
                if (status != 0) return [];
                return Parse(buf);
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
    }

    private static List<ProcInfo> Parse(IntPtr buf)
    {
        var list = new List<ProcInfo>();
        var offset = 0;
        while (true)
        {
            var p = buf + offset;
            var next = Marshal.ReadInt32(p, 0);
            var privateWs = Marshal.ReadInt64(p, 8);
            var create = Marshal.ReadInt64(p, 32);
            var cpu = Marshal.ReadInt64(p, 40) + Marshal.ReadInt64(p, 48);
            var nameLen = (ushort)Marshal.ReadInt16(p, 56);
            var namePtr = Marshal.ReadIntPtr(p, 64);
            var pid = (int)Marshal.ReadIntPtr(p, 80);
            var session = Marshal.ReadInt32(p, 100);
            var ws = Marshal.ReadInt64(p, 144);
            var name = namePtr == IntPtr.Zero ? (pid == 0 ? "Idle" : "") : Marshal.PtrToStringUni(namePtr, nameLen / 2);
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name[..^4];
            list.Add(new ProcInfo(pid, name, session, privateWs, ws, cpu, create));
            if (next == 0) break;
            offset += next;
        }
        return list;
    }

    /// <summary>
    /// Junta os processos por executável. Processos protegidos e os de outras sessões (serviços do Windows)
    /// viram uma linha só, sem ações. <paramref name="cpu"/> dá o uso de processador de cada processo (0 a 100).
    /// </summary>
    public static IReadOnlyList<AppUsage> Group(IEnumerable<ProcInfo> procs, int session, Func<ProcInfo, double> cpu,
        Func<string, string?> describe, IReadOnlySet<string> suspended)
    {
        var apps = new List<AppUsage>();
        var system = new List<ProcInfo>();
        foreach (var g in procs.Where(p => p.Pid > 0).GroupBy(p => p.Session == session && !IsProtected(p.Name) ? p.Name.ToLowerInvariant() : ""))
        {
            if (g.Key == "") { system.AddRange(g); continue; }
            var list = g.ToList();
            apps.Add(new AppUsage(g.Key, describe(list[0].Name) ?? list[0].Name, list, list.Sum(p => p.PrivateWorkingSet),
                list.Sum(cpu), false, suspended.Contains(g.Key)));
        }
        if (system.Count > 0)
            apps.Add(new AppUsage("", "Windows e serviços em segundo plano", system, system.Sum(p => p.PrivateWorkingSet), system.Sum(cpu), true, false));
        return [.. apps.OrderByDescending(a => a.Memory)];
    }

    /// <summary>Uso de processador entre duas leituras, de 0 a 100 (100 = todos os núcleos ocupados).</summary>
    public static double CpuPercent(long ticksBefore, long ticksNow, TimeSpan elapsed, int cores) =>
        elapsed <= TimeSpan.Zero || ticksNow < ticksBefore ? 0 : Math.Min(100, 100.0 * (ticksNow - ticksBefore) / (elapsed.Ticks * cores));

    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInformation
    {
        public int Size;
        public nuint CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public int HandleCount, ProcessCount, ThreadCount;
    }

    [DllImport("psapi.dll", SetLastError = true)] private static extern bool GetPerformanceInfo(ref PerformanceInformation info, int size);

    public static MemoryOverview? Overview(IEnumerable<ProcInfo> procs)
    {
        var info = new PerformanceInformation { Size = Marshal.SizeOf<PerformanceInformation>() };
        if (!GetPerformanceInfo(ref info, info.Size)) return null;
        long page = (long)info.PageSize;
        var total = (long)info.PhysicalTotal * page;
        var available = (long)info.PhysicalAvailable * page;
        var lists = StandbyMemory.Lists();
        var compressed = procs.FirstOrDefault(p => p.Name.Equals("Memory Compression", StringComparison.OrdinalIgnoreCase))?.WorkingSet ?? 0;
        return new MemoryOverview(total, total - available, compressed, lists?.Standby ?? 0, lists?.Modified ?? 0,
            lists?.Free ?? available, (long)info.CommitTotal * page, (long)info.CommitLimit * page);
    }

    // ---------- nomes ----------

    private const int QueryLimited = 0x1000, SetQuota = 0x0100, SuspendResume = 0x0800;
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", EntryPoint = "K32EmptyWorkingSet", SetLastError = true)] private static extern bool EmptyWorkingSet(IntPtr process);
    [DllImport("ntdll.dll")] private static extern int NtSuspendProcess(IntPtr process);
    [DllImport("ntdll.dll")] private static extern int NtResumeProcess(IntPtr process);

    /// <summary>Caminho do executável (com acesso mínimo, o mesmo que o Gerenciador de Tarefas usa).</summary>
    public static string? ImagePath(int pid)
    {
        var h = OpenProcess(QueryLimited, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            var size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally { CloseHandle(h); }
    }

    /// <summary>Nome amigável do app ("Google Chrome"), pela descrição do executável.</summary>
    public static string? Describe(string? path)
    {
        if (path is null) return null;
        try
        {
            var d = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            return string.IsNullOrEmpty(d) ? null : d;
        }
        catch (Exception e) when (e is FileNotFoundException or IOException or ArgumentException) { return null; }
    }

    // ---------- ações ----------

    private static bool With(int pid, int access, Func<IntPtr, bool> action)
    {
        var h = OpenProcess(access, false, pid);
        if (h == IntPtr.Zero) return false;
        try { return action(h); }
        finally { CloseHandle(h); }
    }

    /// <summary>
    /// Tira da RAM as páginas que o app não está usando agora. O app continua rodando; o que ele voltar a usar
    /// volta para a RAM (do cache, ou do disco se o cache já foi reaproveitado). Devolve quantos processos aceitaram.
    /// </summary>
    public static int Trim(AppUsage app) => app.Protected ? 0 : app.Processes.Count(p => With(p.Pid, QueryLimited | SetQuota, EmptyWorkingSet));

    /// <summary>Devolve a RAM que o próprio Turbo não está usando.</summary>
    public static void TrimSelf()
    {
        using var me = Process.GetCurrentProcess();
        EmptyWorkingSet(me.Handle);
    }

    /// <summary>Congela o app (nenhum processador) e tira a memória dele da RAM. Devolve quantos processos foram suspensos.</summary>
    public static int Suspend(AppUsage app)
    {
        if (app.Protected) return 0;
        var done = new List<SuspendedProc>();
        foreach (var p in app.Processes)
            if (With(p.Pid, SuspendResume, h => NtSuspendProcess(h) == 0))
            {
                done.Add(new(p.Pid, p.CreateTime, app.Key));
                With(p.Pid, QueryLimited | SetQuota, EmptyWorkingSet);
            }
        if (done.Count > 0) SuspendedStore.Add(done);
        return done.Count;
    }

    /// <summary>Descongela os processos do app que o Turbo suspendeu.</summary>
    public static int Resume(string key)
    {
        var mine = SuspendedStore.Load().Where(s => s.Key == key).ToList();
        var resumed = ResumeEach(mine);
        SuspendedStore.Remove(mine);
        return resumed;
    }

    /// <summary>
    /// Descongela tudo o que o Turbo suspendeu. Roda ao fechar o Turbo e ao abrir (caso ele tenha sido fechado à força):
    /// um app suspenso só fica assim enquanto o Turbo estiver aberto.
    /// </summary>
    public static int ResumeAll()
    {
        var all = SuspendedStore.Load();
        if (all.Count == 0) return 0;
        var resumed = ResumeEach(all);
        SuspendedStore.Remove(all);
        return resumed;
    }

    private static int ResumeEach(IEnumerable<SuspendedProc> list)
    {
        // só o mesmo processo (PID + hora de criação): um PID reaproveitado por outro programa não é tocado
        var alive = Snapshot().ToDictionary(p => p.Pid, p => p.CreateTime);
        return list.Count(s => alive.TryGetValue(s.Pid, out var created) && created == s.CreateTime
                               && With(s.Pid, SuspendResume, h => NtResumeProcess(h) == 0));
    }

    /// <summary>Chaves dos apps suspensos pelo Turbo.</summary>
    public static IReadOnlySet<string> SuspendedKeys() => SuspendedStore.Load().Select(s => s.Key).ToHashSet();
}

public sealed record SuspendedProc(int Pid, long CreateTime, string Key);

/// <summary>Lista do que o Turbo suspendeu (suspended.json), para retomar mesmo depois de um fechamento à força.</summary>
public static class SuspendedStore
{
    private static readonly object Gate = new();
    public static string? FileOverride { get; set; }
    private static string FilePath => FileOverride ?? AppPaths.File("suspended.json");

    public static List<SuspendedProc> Load()
    {
        lock (Gate)
        {
            try { return JsonSerializer.Deserialize<List<SuspendedProc>>(File.ReadAllText(FilePath)) ?? []; }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return []; }
        }
    }

    private static void Save(List<SuspendedProc> list)
    {
        lock (Gate)
        {
            if (list.Count == 0) { try { File.Delete(FilePath); } catch (IOException) { } return; }
            File.WriteAllText(FilePath, JsonSerializer.Serialize(list));
        }
    }

    public static void Add(IEnumerable<SuspendedProc> items)
    {
        lock (Gate) Save([.. Load().Concat(items).DistinctBy(s => (s.Pid, s.CreateTime))]);
    }

    public static void Remove(IEnumerable<SuspendedProc> items)
    {
        lock (Gate)
        {
            var gone = items.Select(s => (s.Pid, s.CreateTime)).ToHashSet();
            Save([.. Load().Where(s => !gone.Contains((s.Pid, s.CreateTime)))]);
        }
    }
}
