using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Turbo.Core.Boost;
using Turbo.Core.Storage;

namespace Turbo.Core.Memory;

/// <summary>Escolhas da liberação automática de memória. Ficam em auto-memory.json.</summary>
public sealed class AutoMemorySettings
{
    public const int MinMinutes = 1, MaxMinutes = 24 * 60;

    /// <summary>Começa desligada: só age se o usuário ligar.</summary>
    public bool Enabled { get; set; }
    public int Minutes { get; set; } = 30;
    /// <summary>Esvaziar também o cache de arquivos do Windows.</summary>
    public bool PurgeCache { get; set; }
    /// <summary>Não mexer no app em primeiro plano nem nos jogos abertos.</summary>
    public bool SkipActive { get; set; } = true;
    /// <summary>Apps que nunca são afetados: chave do executável (como em <see cref="AppUsage.Key"/>) e nome para mostrar.</summary>
    public Dictionary<string, string> Exceptions { get; set; } = [];

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private string? _file;

    public static AutoMemorySettings Load(string? file = null)
    {
        file ??= AppPaths.File("auto-memory.json");
        AutoMemorySettings s;
        try { s = JsonSerializer.Deserialize<AutoMemorySettings>(File.ReadAllText(file)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { s = new(); }
        s.Minutes = Math.Clamp(s.Minutes, MinMinutes, MaxMinutes);
        s.Exceptions ??= [];
        s._file = file;
        return s;
    }

    /// <summary>Cópia para usar fora da tela: mudar as escolhas no meio de uma liberação não mexe no que está sendo lido.</summary>
    public AutoMemorySettings Copy() => new()
    {
        Enabled = Enabled, Minutes = Minutes, PurgeCache = PurgeCache, SkipActive = SkipActive, Exceptions = new(Exceptions),
    };

    public void Save() => File.WriteAllText(_file ??= AppPaths.File("auto-memory.json"), JsonSerializer.Serialize(this, Options));
}

/// <param name="Apps">Apps que tiveram a memória liberada.</param>
/// <param name="CacheFailed">Verdadeiro quando o cache foi pedido e o Windows recusou.</param>
public sealed record AutoMemoryResult(int Apps, long Freed, bool CacheFailed);

/// <summary>Libera a memória de todos os apps de uma vez, menos as exceções.</summary>
public static partial class AutoMemory
{
    [LibraryImport("user32.dll")] private static partial IntPtr GetForegroundWindow();
    [LibraryImport("user32.dll")] private static partial uint GetWindowThreadProcessId(IntPtr window, out int pid);

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial IntPtr FindWindowExW(IntPtr parent, IntPtr after, string className, string? title);

    /// <summary>Processo da janela em primeiro plano, ou zero.</summary>
    public static int ForegroundPid()
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return 0;
        // Apps da Store aparecem dentro de uma moldura do Windows: o app é a janela de dentro.
        var inner = FindWindowExW(window, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null);
        _ = GetWindowThreadProcessId(inner == IntPtr.Zero ? window : inner, out var pid);
        return pid;
    }

    /// <summary>
    /// Os apps que serão afetados. Ficam de fora as peças do Windows, antivírus e anti-cheats (sempre), os suspensos
    /// (já estão fora da RAM), as exceções e, se pedido, o app em primeiro plano e os jogos abertos.
    /// </summary>
    /// <param name="games">Executáveis de jogos abertos, com ou sem ".exe".</param>
    public static IReadOnlyList<AppUsage> Targets(IEnumerable<AppUsage> apps, AutoMemorySettings settings, int foregroundPid, IEnumerable<string> games)
    {
        var skip = settings.Exceptions.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (settings.SkipActive)
            foreach (var g in games) skip.Add(g.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? g[..^4] : g);
        return
        [
            .. apps.Where(a => !a.Protected && !a.Suspended && !skip.Contains(a.Key)
                               && !(settings.SkipActive && foregroundPid != 0 && a.Processes.Any(p => p.Pid == foregroundPid))),
        ];
    }

    public static AutoMemoryResult Run(AutoMemorySettings settings, IEnumerable<string> games)
    {
        using var me = Process.GetCurrentProcess();
        var apps = AppMemory.Group(AppMemory.Snapshot(), me.SessionId, _ => 0, _ => null, AppMemory.SuspendedKeys());
        var done = Targets(apps, settings, ForegroundPid(), games).Where(a => AppMemory.Trim(a) > 0).ToList();

        Thread.Sleep(400);
        var now = AppMemory.Snapshot().ToDictionary(p => (p.Pid, p.CreateTime), p => p.PrivateWorkingSet);
        // Só conta processos que continuam abertos: um que fechou nesse meio-tempo não foi mérito da liberação.
        var freed = done.SelectMany(a => a.Processes).Sum(p => now.TryGetValue((p.Pid, p.CreateTime), out var left) ? Math.Max(0, p.PrivateWorkingSet - left) : 0);

        var cacheFailed = settings.PurgeCache && StandbyMemory.Purge() is null;
        return new AutoMemoryResult(done.Count, freed, cacheFailed);
    }
}
