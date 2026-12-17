using System.Runtime.InteropServices;
using System.Text.Json;
using Turbo.Core.Storage;

namespace Turbo.Core.Memory;

/// <summary>Escolhas da RAM Inteligente (smart-memory.json). As exceções são as mesmas da liberação automática.</summary>
public sealed class SmartMemorySettings
{
    /// <summary>Começa desligada: só age se o usuário ligar.</summary>
    public bool Enabled { get; set; }
    public int IdleMinutes { get; set; } = 5;

    private string? _file;

    public static SmartMemorySettings Load(string? file = null)
    {
        file ??= AppPaths.File("smart-memory.json");
        SmartMemorySettings s;
        try { s = JsonSerializer.Deserialize<SmartMemorySettings>(File.ReadAllText(file)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { s = new(); }
        s.IdleMinutes = Math.Clamp(s.IdleMinutes, 1, 24 * 60);
        s._file = file;
        return s;
    }

    public void Save() => File.WriteAllText(_file ??= AppPaths.File("smart-memory.json"), JsonSerializer.Serialize(this));
}

/// <summary>O que a RAM Inteligente faz nos processos. Trocável nos testes.</summary>
public interface INapHost
{
    /// <summary>Prioridade de memória atual (1 a 5; 5 é a normal), ou nulo se o Windows negar.</summary>
    int? GetPriority(int pid);
    bool SetPriority(int pid, int priority);
    void Trim(AppUsage app);
}

public sealed partial class WindowsNapHost : INapHost
{
    private const int QueryLimited = 0x1000, SetInformation = 0x0200, ProcessMemoryPriority = 0;

    [LibraryImport("kernel32.dll")] private static partial IntPtr OpenProcess(int access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int pid);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool CloseHandle(IntPtr handle);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetProcessInformation(IntPtr process, int infoClass, out int priority, int size);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetProcessInformation(IntPtr process, int infoClass, ref int priority, int size);

    public int? GetPriority(int pid)
    {
        var h = OpenProcess(QueryLimited, false, pid);
        if (h == IntPtr.Zero) return null;
        try { return GetProcessInformation(h, ProcessMemoryPriority, out var p, sizeof(int)) ? p : null; }
        finally { CloseHandle(h); }
    }

    public bool SetPriority(int pid, int priority)
    {
        var h = OpenProcess(SetInformation, false, pid);
        if (h == IntPtr.Zero) return false;
        try { return SetProcessInformation(h, ProcessMemoryPriority, ref priority, sizeof(int)); }
        finally { CloseHandle(h); }
    }

    public void Trim(AppUsage app) => AppMemory.Trim(app);
}

/// <summary>Um processo com a prioridade de memória baixada pelo Turbo, e a que ele tinha antes.</summary>
public sealed record LoweredProc(int Pid, long CreateTime, string Key, int Original);

/// <summary>Um app cochilando.</summary>
/// <param name="Before">RAM que ele usava ao cochilar.</param>
/// <param name="Now">RAM na última leitura.</param>
public sealed record NapInfo(string Key, string Name, long Before, long Now)
{
    public long Freed => Math.Max(0, Before - Now);
}

/// <summary>O que está acontecendo no PC agora, para decidir quem cochila.</summary>
public sealed record SmartContext(int ForegroundPid, IReadOnlySet<int> AudioPids, IReadOnlyCollection<string> Games, IReadOnlyCollection<string> Exceptions);

/// <summary>
/// RAM Inteligente: um app parado há alguns minutos "cochila". Ele continua aberto e rodando, mas devolve a RAM que não
/// está usando e passa a ser o primeiro a ceder memória (prioridade de memória baixa do Windows). Ao voltar para ele, acorda.
/// </summary>
public sealed class SmartMemory(INapHost host, string? file = null)
{
    public const int Normal = 5, Low = 2;
    /// <summary>Abaixo disto não vale a pena mexer.</summary>
    public const long MinBytes = 20L << 20;
    /// <summary>Uso de processador (0 a 100, todos os núcleos) que conta como "trabalhando".</summary>
    public const double BusyCpu = 2;
    private static readonly TimeSpan TrimAgain = TimeSpan.FromMinutes(10);

    /// <summary>Acesso remoto e gravação: lentidão aqui derruba a conexão ou estraga a gravação.</summary>
    private static readonly HashSet<string> AlwaysAwake = new(StringComparer.OrdinalIgnoreCase)
    {
        "teamviewer", "teamviewer_desktop", "tv_w32", "tv_x64", "anydesk", "rustdesk", "parsecd", "sunshine", "mstsc", "remoting_host", "obs64", "obs32",
    };

    public static bool IsRemoteOrRecorder(string name) => AlwaysAwake.Contains(name);

    private sealed class Nap(string name, long before, DateTime at)
    {
        public string Name { get; } = name;
        public long Before { get; } = before;
        public long Now { get; set; } = before;
        public long Floor { get; set; }
        public DateTime TrimmedAt { get; set; } = at;
    }

    private readonly object _gate = new();
    private readonly string _file = file ?? AppPaths.File("naps.json");
    private readonly Dictionary<string, DateTime> _lastUse = [];
    private readonly Dictionary<string, Nap> _naps = [];
    private readonly Dictionary<int, LoweredProc> _lowered = [];

    public IReadOnlyList<NapInfo> Naps
    {
        get { lock (_gate) return [.. _naps.Select(n => new NapInfo(n.Key, n.Value.Name, n.Value.Before, n.Value.Now)).OrderByDescending(n => n.Freed)]; }
    }

    /// <summary>Uma passada: acorda quem voltou a ser usado e faz cochilar quem está parado há <paramref name="idle"/>.</summary>
    public void Scan(IReadOnlyList<AppUsage> apps, SmartContext context, TimeSpan idle, DateTime now)
    {
        lock (_gate)
        {
            var skip = context.Exceptions.ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var g in context.Games) skip.Add(g.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g[..^4] : g);

            Forget(apps);
            foreach (var app in apps.Where(a => !a.Protected))
            {
                var inUse = skip.Contains(app.Key) || AlwaysAwake.Contains(app.Key) || app.Suspended || app.Cpu >= BusyCpu
                            || app.Processes.Any(p => p.Pid == context.ForegroundPid || context.AudioPids.Contains(p.Pid));
                if (inUse)
                {
                    _lastUse[app.Key] = now;
                    Wake(app.Key);
                    continue;
                }
                if (!_lastUse.TryGetValue(app.Key, out var last)) { _lastUse[app.Key] = now; continue; } // visto agora: começa a contar
                if (now - last < idle) continue;

                if (!_naps.TryGetValue(app.Key, out var nap))
                {
                    if (app.Memory < MinBytes) continue;
                    _naps[app.Key] = new Nap(app.Name, app.Memory, now);
                    Lower(app);
                    host.Trim(app);
                    continue;
                }
                nap.Now = app.Memory;
                if (nap.Floor == 0) nap.Floor = app.Memory;
                Lower(app); // processos que o app abriu depois (abas novas, por exemplo)
                if (now - nap.TrimmedAt < TrimAgain || app.Memory < MinBytes || app.Memory < nap.Floor * 1.5) continue;
                host.Trim(app);
                nap.TrimmedAt = now;
                nap.Floor = 0;
            }
            Save();
        }
    }

    /// <summary>Esquece o que fechou. Um PID reaproveitado por outro programa não pode ser tocado.</summary>
    private void Forget(IReadOnlyList<AppUsage> apps)
    {
        var keys = apps.Select(a => a.Key).ToHashSet();
        foreach (var k in _naps.Keys.Where(k => !keys.Contains(k)).ToList()) _naps.Remove(k);
        foreach (var k in _lastUse.Keys.Where(k => !keys.Contains(k)).ToList()) _lastUse.Remove(k);
        var alive = apps.SelectMany(a => a.Processes).ToDictionary(p => p.Pid, p => p.CreateTime);
        foreach (var l in _lowered.Values.Where(l => !alive.TryGetValue(l.Pid, out var created) || created != l.CreateTime).ToList()) _lowered.Remove(l.Pid);
    }

    private void Lower(AppUsage app)
    {
        foreach (var p in app.Processes.Where(p => !_lowered.ContainsKey(p.Pid)))
            if (host.GetPriority(p.Pid) is { } original && original > Low && host.SetPriority(p.Pid, Low))
                _lowered[p.Pid] = new(p.Pid, p.CreateTime, app.Key, original);
    }

    private void Wake(string key)
    {
        _naps.Remove(key);
        foreach (var l in _lowered.Values.Where(l => l.Key == key).ToList())
        {
            host.SetPriority(l.Pid, l.Original);
            _lowered.Remove(l.Pid);
        }
    }

    /// <summary>O app deste processo veio para a frente: acorda na hora, sem esperar a próxima passada.</summary>
    public bool WakeProcess(int pid, DateTime now)
    {
        lock (_gate)
        {
            if (!_lowered.TryGetValue(pid, out var l)) return false;
            _lastUse[l.Key] = now;
            Wake(l.Key);
            Save();
            return true;
        }
    }

    /// <summary>Devolve a prioridade normal a todos. Roda ao desligar a função e ao fechar o Turbo.</summary>
    public void WakeAll()
    {
        lock (_gate)
        {
            foreach (var key in _lowered.Values.Select(l => l.Key).Concat(_naps.Keys).Distinct().ToList()) Wake(key);
            _lastUse.Clear();
            Save();
        }
    }

    private string _saved = "[]";

    private void Save()
    {
        var json = JsonSerializer.Serialize(_lowered.Values.OrderBy(l => l.Pid));
        if (json == _saved) return;
        _saved = json;
        try
        {
            if (_lowered.Count == 0) File.Delete(_file);
            else File.WriteAllText(_file, json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _saved = ""; } // tenta de novo na próxima passada
    }

    /// <summary>Ao abrir o Turbo: se ele foi fechado à força com apps cochilando, devolve a prioridade que eles tinham.</summary>
    public static int Recover(INapHost host, IEnumerable<ProcInfo> procs, string? file = null)
    {
        file ??= AppPaths.File("naps.json");
        List<LoweredProc> list;
        try { list = JsonSerializer.Deserialize<List<LoweredProc>>(File.ReadAllText(file)) ?? []; }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return 0; }
        var alive = procs.ToDictionary(p => p.Pid, p => p.CreateTime);
        var done = list.Count(l => alive.TryGetValue(l.Pid, out var created) && created == l.CreateTime && host.SetPriority(l.Pid, l.Original));
        File.Delete(file);
        return done;
    }
}

/// <summary>Processos tocando ou gravando som agora (música, chamada de voz), pelas sessões de áudio do Windows.</summary>
public static class AudioSessions
{
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] private class DeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IMMDeviceCollection devices); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceCollection { [PreserveSig] int GetCount(out int count); [PreserveSig] int Item(int index, out IMMDevice device); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object instance); }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2 { void Skip1(); void Skip2(); [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator sessions); }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator { [PreserveSig] int GetCount(out int count); [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session); }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        [PreserveSig] int GetState(out int state);
        void Skip2(); void Skip3(); void Skip4(); void Skip5(); void Skip6(); void Skip7(); void Skip8(); void Skip9(); void Skip10(); void Skip11();
        [PreserveSig] int GetProcessId(out int pid);
    }

    /// <summary>Vazio se não houver som ou se o serviço de áudio não responder.</summary>
    public static IReadOnlySet<int> ActivePids()
    {
        const int all = 2, active = 1, inProc = 1;
        var pids = new HashSet<int>();
        try
        {
            var enumerator = (IMMDeviceEnumerator)new DeviceEnumerator();
            if (enumerator.EnumAudioEndpoints(all, active, out var devices) != 0 || devices.GetCount(out var count) != 0) return pids;
            for (var i = 0; i < count; i++)
            {
                var iid = typeof(IAudioSessionManager2).GUID;
                if (devices.Item(i, out var device) != 0 || device.Activate(ref iid, inProc, IntPtr.Zero, out var manager) != 0) continue;
                if (((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions) != 0 || sessions.GetCount(out var n) != 0) continue;
                for (var j = 0; j < n; j++)
                    if (sessions.GetSession(j, out var s) == 0 && s is IAudioSessionControl2 c && c.GetState(out var state) == 0 && state == active
                        && c.GetProcessId(out var pid) == 0 && pid != 0) pids.Add(pid);
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException) { }
        return pids;
    }
}
