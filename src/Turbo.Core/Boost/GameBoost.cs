using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Turbo.Core.Storage;
using Turbo.Core.Tweaks;

namespace Turbo.Core.Boost;

/// <summary>Um programa que pode ser fechado durante a partida. <paramref name="Exes"/> são nomes de processo, sem ".exe".</summary>
public sealed record BoostApp(string Id, string Name, string Group, string[] Exes, bool Default);

/// <summary>Um serviço do Windows pausado durante a partida e religado ao sair.</summary>
public sealed record BoostService(string Name, string Title, string Hint);

/// <summary>Processo em execução, como o Modo Jogo enxerga.</summary>
public sealed record RunningProcess(int Id, string Name, long Memory, string? Path, bool HasWindow);

/// <summary>Acesso aos processos. Trocável nos testes.</summary>
public interface IProcessHost
{
    IReadOnlyList<RunningProcess> List();
    /// <summary>Pede para fechar (como clicar no X) e encerra o que sobrar depois de <paramref name="graceMs"/>.</summary>
    void Close(IReadOnlyList<RunningProcess> processes, int graceMs);
    bool Start(string path);
}

/// <summary>O que o Modo Jogo mudou, para desfazer. Fica em boost.json até a desativação, inclusive se o Turbo fechar no meio.</summary>
public sealed class BoostState
{
    public bool Active { get; set; }
    public DateTime? Since { get; set; }
    public List<ClosedApp> Closed { get; set; } = [];
    public List<string> StoppedServices { get; set; } = [];
    /// <summary>Placas Wi-Fi com a busca de redes pausada (nomes das conexões, como "Wi-Fi").</summary>
    public List<string> PausedWifi { get; set; } = [];
    public long FreedBytes { get; set; }

    /// <summary>Escolhas da tela, lembradas entre usos. Nulo = a seleção padrão de <see cref="GameBoost.Apps"/>.</summary>
    public List<string>? Apps { get; set; }
    public bool PauseServices { get; set; } = true;
    public bool PurgeStandby { get; set; }
    /// <summary>Pausar a busca de redes do Wi-Fi durante a partida. Começa desligado.</summary>
    public bool PauseWifiScan { get; set; }
    /// <summary>Reabrir os programas fechados ao desativar.</summary>
    public bool Reopen { get; set; } = true;
    /// <summary>Modo automático: começa desligado e só age se o usuário ligar.</summary>
    public bool AutoActivate { get; set; }
    /// <summary>Jogo que ativou o Modo Jogo sozinho; nulo quando foi ativado à mão (aí o automático não desativa).</summary>
    public string? AutoGame { get; set; }

    public sealed record ClosedApp(string Id, string Name, string? Path);

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Arquivo de onde veio e para onde volta (campo, não entra no JSON). Os testes usam um arquivo temporário.</summary>
    private string? _file;

    public static BoostState Load(string? file = null)
    {
        file ??= AppPaths.File("boost.json");
        BoostState state;
        try { state = JsonSerializer.Deserialize<BoostState>(File.ReadAllText(file)) ?? new BoostState(); }
        catch (Exception e) when (e is IOException or JsonException) { state = new BoostState(); }
        state._file = file;
        return state;
    }

    public void Save() => File.WriteAllText(_file ??= AppPaths.File("boost.json"), JsonSerializer.Serialize(this, Options));
}

/// <summary>O que pedir ao ativar.</summary>
public sealed record BoostOptions(IReadOnlyCollection<string> Apps, bool PauseServices, bool PurgeStandby, bool PauseWifiScan = false);

public sealed record BoostReport(int AppsClosed, int ServicesPaused, long FreedBytes, IReadOnlyList<string> Problems);

/// <summary>
/// Modo Jogo: antes da partida, fecha programas em segundo plano escolhidos, pausa serviços que baixam e indexam
/// e libera a memória em espera. Ao desativar, religa os serviços e pode reabrir os programas.
/// Nada fica permanente: o resto do sistema é responsabilidade das Otimizações.
/// </summary>
public sealed partial class GameBoost(IProcessHost host, ICommandRunner runner, Func<IReadOnlyList<string>>? wifiInterfaces = null)
{
    public static GameBoost Windows() => new(new WindowsProcessHost(), new ProcessRunner());

    /// <summary>Conexões Wi-Fi ativas agora, pelo nome que o netsh usa ("Wi-Fi", "Wi-Fi 2").</summary>
    public static IReadOnlyList<string> ConnectedWifi()
    {
        try
        {
            return
            [
                .. System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.NetworkInterfaceType == System.Net.NetworkInformation.NetworkInterfaceType.Wireless80211
                                && n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
                    .Select(n => n.Name),
            ];
        }
        catch (System.Net.NetworkInformation.NetworkInformationException) { return []; }
    }

    public static IReadOnlyList<BoostApp> Apps { get; } =
    [
        new("chrome", "Google Chrome", "Navegadores", ["chrome"], false),
        new("edge", "Microsoft Edge", "Navegadores", ["msedge"], true),
        new("firefox", "Firefox", "Navegadores", ["firefox"], false),
        new("opera", "Opera / Opera GX", "Navegadores", ["opera"], false),
        new("brave", "Brave", "Navegadores", ["brave"], false),
        new("onedrive", "OneDrive", "Sincronização", ["OneDrive"], true),
        new("dropbox", "Dropbox", "Sincronização", ["Dropbox"], true),
        new("gdrive", "Google Drive", "Sincronização", ["GoogleDriveFS"], true),
        new("teams", "Microsoft Teams", "Comunicação", ["ms-teams", "Teams"], true),
        new("skype", "Skype", "Comunicação", ["Skype"], true),
        new("whatsapp", "WhatsApp", "Comunicação", ["WhatsApp", "WhatsApp.Root"], false),
        new("telegram", "Telegram", "Comunicação", ["Telegram"], false),
        new("slack", "Slack", "Comunicação", ["slack"], true),
        new("spotify", "Spotify", "Música", ["Spotify"], false),
        new("adobe", "Adobe Creative Cloud", "Atualizadores", ["Creative Cloud", "CCXProcess", "CCLibrary", "AdobeIPCBroker", "Adobe Desktop Service"], true),
        new("widgets", "Widgets do Windows", "Atualizadores", ["Widgets", "WidgetService"], true),
        new("phonelink", "Vincular ao Celular", "Atualizadores", ["PhoneExperienceHost"], true),
    ];

    public static IReadOnlyList<BoostService> Services { get; } =
    [
        new("wuauserv", "Windows Update", "Não baixa nem instala atualizações durante a partida."),
        new("DoSvc", "Otimização de Entrega", "Não envia nem recebe atualizações de outros PCs."),
        new("WSearch", "Indexação da busca", "Para de ler o disco para montar o índice de pesquisa."),
    ];

    /// <summary>Programas da lista que estão abertos agora, com a memória que ocupam.</summary>
    public IReadOnlyList<(BoostApp App, long Memory, int Count)> Running()
    {
        var procs = host.List();
        return
        [
            .. Apps.Select(a => (a, list: procs.Where(p => a.Exes.Contains(p.Name, StringComparer.OrdinalIgnoreCase)).ToList()))
                .Where(x => x.list.Count > 0)
                .Select(x => (x.a, x.list.Sum(p => p.Memory), x.list.Count)),
        ];
    }

    [GeneratedRegex(@"\b4\s+RUNNING", RegexOptions.IgnoreCase)]
    private static partial Regex RunningState();

    private bool IsRunning(string service) => RunningState().IsMatch(runner.Run("sc.exe", $"query \"{service}\"").Output);

    public BoostReport Activate(BoostOptions options, BoostState state, Action<string>? progress = null)
    {
        var problems = new List<string>();
        state.Active = true;
        state.AutoGame = null; // ativação à mão; o automático marca o jogo logo depois
        state.Since = DateTime.Now;
        state.Closed.Clear();
        state.StoppedServices.Clear();
        state.PausedWifi.Clear();
        state.FreedBytes = 0;
        state.Save();

        var procs = host.List();
        foreach (var app in Apps.Where(a => options.Apps.Contains(a.Id)))
        {
            var mine = procs.Where(p => app.Exes.Contains(p.Name, StringComparer.OrdinalIgnoreCase)).ToList();
            if (mine.Count == 0) continue;
            progress?.Invoke($"Fechando {app.Name}");
            // O caminho para reabrir é o do processo com janela (o principal); os outros são auxiliares.
            var path = (mine.FirstOrDefault(p => p.HasWindow && p.Path is not null) ?? mine.FirstOrDefault(p => p.Path is not null))?.Path;
            host.Close(mine, 4000);
            var left = host.List().Where(p => mine.Any(m => m.Id == p.Id)).ToList();
            if (left.Count > 0) problems.Add($"{app.Name} não fechou por completo.");
            state.Closed.Add(new BoostState.ClosedApp(app.Id, app.Name, path));
            state.FreedBytes += mine.Where(m => left.All(l => l.Id != m.Id)).Sum(m => m.Memory);
            state.Save();
        }

        if (options.PauseServices)
            foreach (var s in Services)
            {
                if (!IsRunning(s.Name)) continue;
                progress?.Invoke($"Pausando {s.Title}");
                runner.Run("sc.exe", $"stop \"{s.Name}\"");
                if (IsRunning(s.Name)) problems.Add($"O Windows não deixou pausar {s.Title}.");
                // Guarda mesmo se recusou: religar um serviço que já está rodando não faz mal.
                state.StoppedServices.Add(s.Name);
                state.Save();
            }

        if (options.PauseWifiScan)
            foreach (var name in (wifiInterfaces ?? ConnectedWifi)())
            {
                progress?.Invoke("Pausando a busca de redes do Wi-Fi");
                // Sem a configuração automática, a placa fica na rede atual e para de procurar outras a cada minuto.
                if (runner.Run("netsh.exe", $"wlan set autoconfig enabled=no interface=\"{name}\"").Code != 0)
                {
                    problems.Add($"O Windows não deixou pausar a busca de redes em {name}.");
                    continue;
                }
                state.PausedWifi.Add(name);
                state.Save();
            }

        if (options.PurgeStandby)
        {
            progress?.Invoke("Liberando memória em espera");
            var freed = StandbyMemory.Purge();
            if (freed is null) problems.Add("Não foi possível liberar a memória em espera (exige administrador).");
            else state.FreedBytes += freed.Value;
        }

        state.Save();
        return new BoostReport(state.Closed.Count, state.StoppedServices.Count, state.FreedBytes, problems);
    }

    /// <summary>As escolhas salvas da tela, como opções de ativação. Sem administrador, só fecha programas.</summary>
    public static BoostOptions SavedOptions(BoostState state, bool admin) => new(
        state.Apps ?? [.. Apps.Where(a => a.Default).Select(a => a.Id)],
        state.PauseServices && admin,
        state.PurgeStandby && admin,
        state.PauseWifiScan && admin);

    /// <summary>
    /// Modo automático, quando um jogo abre: ativa com as escolhas salvas, se o automático estiver ligado
    /// e o Modo Jogo ainda não estiver ativo. Devolve nulo quando não fez nada.
    /// </summary>
    public BoostReport? OnGameStarted(string exe, BoostState state, bool admin, Action<string>? progress = null)
    {
        if (!state.AutoActivate || state.Active) return null;
        var report = Activate(SavedOptions(state, admin), state, progress);
        state.AutoGame = exe;
        state.Save();
        return report;
    }

    /// <summary>
    /// Modo automático, quando um jogo fecha: desativa só se foi esse jogo que ativou.
    /// Ativado à mão, fica ativo até o usuário desativar. Devolve nulo quando não fez nada.
    /// </summary>
    public IReadOnlyList<string>? OnGameStopped(string exe, BoostState state, Action<string>? progress = null)
    {
        if (!state.Active || !string.Equals(state.AutoGame, exe, StringComparison.OrdinalIgnoreCase)) return null;
        return Deactivate(state, state.Reopen, progress);
    }

    /// <summary>Religa os serviços pausados e, se pedido, reabre os programas fechados.</summary>
    public IReadOnlyList<string> Deactivate(BoostState state, bool reopen, Action<string>? progress = null)
    {
        var problems = new List<string>();
        foreach (var name in state.PausedWifi)
        {
            progress?.Invoke("Religando a busca de redes do Wi-Fi");
            if (runner.Run("netsh.exe", $"wlan set autoconfig enabled=yes interface=\"{name}\"").Code != 0)
                problems.Add($"A busca de redes do Wi-Fi não voltou em {name}: sem ela, o PC não reconecta sozinho se a rede cair. Rode \"netsh wlan set autoconfig enabled=yes interface=\"{name}\"\" como administrador ou reinicie o PC.");
        }
        foreach (var s in state.StoppedServices)
        {
            progress?.Invoke($"Religando {Services.FirstOrDefault(x => x.Name == s)?.Title ?? s}");
            if (!IsRunning(s) && runner.Run("sc.exe", $"start \"{s}\"").Code != 0 && !IsRunning(s))
                problems.Add($"O serviço {s} não voltou sozinho; o Windows o liga quando precisar.");
        }
        if (reopen)
            foreach (var app in state.Closed.Where(a => a.Path is not null))
            {
                progress?.Invoke($"Abrindo {app.Name}");
                if (!host.Start(app.Path!)) problems.Add($"Não foi possível reabrir {app.Name}.");
            }
        state.Active = false;
        state.AutoGame = null;
        state.Since = null;
        state.Closed.Clear();
        state.StoppedServices.Clear();
        state.PausedWifi.Clear();
        state.FreedBytes = 0;
        state.Save();
        return problems;
    }
}

public sealed class WindowsProcessHost : IProcessHost
{
    public IReadOnlyList<RunningProcess> List()
    {
        var me = Environment.ProcessId;
        var list = new List<RunningProcess>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                if (p.Id == me || p.SessionId == 0) continue;
                try
                {
                    string? path = null;
                    try { path = p.MainModule?.FileName; } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
                    list.Add(new RunningProcess(p.Id, p.ProcessName, p.WorkingSet64, path, p.MainWindowHandle != IntPtr.Zero));
                }
                catch (InvalidOperationException) { /* terminou enquanto lia */ }
            }
        }
        return list;
    }

    public void Close(IReadOnlyList<RunningProcess> processes, int graceMs)
    {
        var handles = processes.Select(p => { try { return Process.GetProcessById(p.Id); } catch (ArgumentException) { return null; } }).OfType<Process>().ToList();
        try
        {
            foreach (var p in handles.Where(p => !p.HasExited && p.MainWindowHandle != IntPtr.Zero)) p.CloseMainWindow();
            var until = DateTime.UtcNow.AddMilliseconds(graceMs);
            while (DateTime.UtcNow < until && handles.Any(p => !p.HasExited)) Thread.Sleep(200);
            foreach (var p in handles.Where(p => !p.HasExited))
                try { p.Kill(); } catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
            foreach (var p in handles) p.WaitForExit(2000);
        }
        finally
        {
            foreach (var p in handles) p.Dispose();
        }
    }

    public bool Start(string path)
    {
        try { using var _ = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); return true; }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or FileNotFoundException) { return false; }
    }
}

/// <summary>Esvazia a lista de memória em espera (o mesmo que o RAMMap faz). Exige administrador.</summary>
public static partial class StandbyMemory
{
    private const int SystemMemoryListInformation = 80;
    private const int MemoryPurgeStandbyList = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryListInfo
    {
        public nuint Zero, Free, Modified, ModifiedNoWrite, Bad;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public nuint[] StandbyByPriority;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)] public nuint[] RepurposedByPriority;
        public nuint ModifiedPageFile;
    }

    // Pack = 4: no Windows o LUID vem logo depois da contagem, sem os 4 bytes de alinhamento que o .NET colocaria antes de um long.
    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TokenPrivilege { public int Count; public long Luid; public int Attributes; }

    [DllImport("ntdll.dll")] private static extern int NtSetSystemInformation(int infoClass, ref int info, int length);
    [DllImport("ntdll.dll")] private static extern int NtQuerySystemInformation(int infoClass, out MemoryListInfo info, int length, out int returned);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern bool LookupPrivilegeValue(string? system, string name, out long luid);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivilege state, int length, IntPtr previous, IntPtr returned);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    internal static bool EnablePrivilege(string name = "SeProfileSingleProcessPrivilege")
    {
        if (!OpenProcessToken(Process.GetCurrentProcess().Handle, 0x20 | 0x8, out var token)) return false;
        try
        {
            if (!LookupPrivilegeValue(null, name, out var luid)) return false;
            var tp = new TokenPrivilege { Count = 1, Luid = luid, Attributes = 2 };
            return AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero) && Marshal.GetLastWin32Error() == 0;
        }
        finally { CloseHandle(token); }
    }

    /// <summary>Tamanho das listas de páginas: cache em espera, modificada (a gravar no disco) e livre.</summary>
    public static (long Standby, long Modified, long Free)? Lists()
    {
        try
        {
            if (NtQuerySystemInformation(SystemMemoryListInformation, out var info, Marshal.SizeOf<MemoryListInfo>(), out _) != 0) return null;
            long page = Environment.SystemPageSize;
            return ((long)info.StandbyByPriority.Aggregate(0UL, (s, x) => s + x) * page,
                (long)(info.Modified + info.ModifiedNoWrite) * page,
                (long)(info.Free + info.Zero) * page);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { return null; }
    }

    private static long? StandbyBytes()
    {
        if (NtQuerySystemInformation(SystemMemoryListInformation, out var info, Marshal.SizeOf<MemoryListInfo>(), out _) != 0) return null;
        return (long)info.StandbyByPriority.Aggregate(0UL, (s, x) => s + x) * Environment.SystemPageSize;
    }

    /// <summary>Bytes liberados, ou nulo se o Windows recusou.</summary>
    public static long? Purge()
    {
        try
        {
            if (!EnablePrivilege()) return null;
            var before = StandbyBytes();
            var cmd = MemoryPurgeStandbyList;
            if (NtSetSystemInformation(SystemMemoryListInformation, ref cmd, sizeof(int)) != 0) return null;
            var after = StandbyBytes();
            return before is { } b && after is { } a ? Math.Max(0, b - a) : 0;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or Win32Exception) { return null; }
    }
}
