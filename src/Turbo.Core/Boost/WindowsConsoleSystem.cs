using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Turbo.Core.Memory;

namespace Turbo.Core.Boost;

/// <summary>Uma janela visível de outro programa.</summary>
public sealed record OpenWindow(IntPtr Handle, int Pid, string Title);

/// <summary>Janelas visíveis do usuário.</summary>
public static class WindowList
{
    private delegate bool EnumProc(IntPtr window, IntPtr param);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc callback, IntPtr param);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(IntPtr window, StringBuilder text, int max);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(IntPtr window, int attribute, out int value, int size);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);

    /// <summary>Janelas com título que apareceriam na barra de tarefas. Ignora as de ferramenta e as ocultas pelo Windows.</summary>
    public static IReadOnlyList<OpenWindow> Read()
    {
        var list = new List<OpenWindow>();
        EnumWindows((w, _) =>
        {
            if (!IsWindowVisible(w) || (GetWindowLongPtr(w, -20).ToInt64() & 0x80) != 0) return true; // WS_EX_TOOLWINDOW
            if (DwmGetWindowAttribute(w, 14, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
            var text = new StringBuilder(256);
            if (GetWindowTextW(w, text, text.Capacity) == 0) return true;
            GetWindowThreadProcessId(w, out var pid);
            list.Add(new(w, pid, text.ToString()));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static void Show(IntPtr window)
    {
        if (IsIconic(window)) ShowWindow(window, 9); // SW_RESTORE
        SetForegroundWindow(window);
    }
}

/// <summary>
/// Abre programas como o usuário comum. O Turbo roda como administrador, e o que ele abre herdaria isso.
/// Usa a identidade do Explorer, então precisa ser criado antes de a área de trabalho fechar.
/// </summary>
public sealed class UserLauncher : IDisposable
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size; public string? Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCount, YCount, Fill, Flags; public short Show, Reserved2; public IntPtr Reserved3, In, Out, Err;
    }

    [StructLayout(LayoutKind.Sequential)] private struct ProcessInfo { public IntPtr Process, Thread; public int Pid, Tid; }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool DuplicateTokenEx(IntPtr token, int access, IntPtr attributes, int level, int type, out IntPtr copy);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcessWithTokenW(IntPtr token, int logon, string? app, StringBuilder command, int flags, IntPtr environment, string? directory, ref StartupInfo startup, out ProcessInfo info);
    [DllImport("userenv.dll", SetLastError = true)] private static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, bool inherit);
    [DllImport("userenv.dll")] private static extern bool DestroyEnvironmentBlock(IntPtr environment);

    private IntPtr _token;

    /// <summary>Guarda a identidade do Explorer, se ele estiver aberto e ainda não tiver sido guardada.</summary>
    public bool Capture()
    {
        if (_token != IntPtr.Zero) return true;
        foreach (var p in ShellProcess.Mine("explorer"))
            using (p)
            {
                var h = OpenProcess(0x1000, false, p.Id);
                if (h == IntPtr.Zero) continue;
                try
                {
                    if (!OpenProcessToken(h, 0x2, out var token)) continue; // TOKEN_DUPLICATE
                    try
                    {
                        const int access = 0x1 | 0x2 | 0x8 | 0x80 | 0x100; // atribuir, duplicar, consultar, ajustar padrão e sessão
                        if (DuplicateTokenEx(token, access, IntPtr.Zero, 2, 1, out _token)) return true;
                    }
                    finally { CloseHandle(token); }
                }
                finally { CloseHandle(h); }
            }
        return false;
    }

    public bool Start(string file, string args = "")
    {
        if (Capture())
        {
            var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
            var dir = Path.GetDirectoryName(file);
            var hasEnvironment = CreateEnvironmentBlock(out var environment, _token, false);
            try
            {
                if (CreateProcessWithTokenW(_token, 1, null, new StringBuilder($"\"{file}\" {args}".TrimEnd()), 0x400, hasEnvironment ? environment : IntPtr.Zero,
                        Directory.Exists(dir) ? dir : null, ref startup, out var info))
                {
                    CloseHandle(info.Process);
                    CloseHandle(info.Thread);
                    return true;
                }
            }
            finally { if (hasEnvironment) DestroyEnvironmentBlock(environment); }
        }
        return false;
    }

    /// <summary>Abre um endereço (steam://, com.epicgames.launcher://) pelo programa registrado para ele.</summary>
    public bool OpenUri(string uri) => Start(Path.Combine(Environment.SystemDirectory, "rundll32.exe"), $"url.dll,FileProtocolHandler {uri}");

    public void Dispose()
    {
        if (_token != IntPtr.Zero) CloseHandle(_token);
        _token = IntPtr.Zero;
    }
}

internal static class ShellProcess
{
    public static IReadOnlyList<Process> Mine(string name)
    {
        using var me = Process.GetCurrentProcess();
        var list = new List<Process>();
        foreach (var p in Process.GetProcessesByName(name))
            if (p.SessionId == me.SessionId) list.Add(p); else p.Dispose();
        return list;
    }
}

public sealed class WindowsConsoleSystem(UserLauncher launcher) : IConsoleSystem
{
    [DllImport("user32.dll")] private static extern bool PostMessageW(IntPtr window, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowW(string? className, string? title);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateProcess(IntPtr process, int exitCode);

    /// <summary>Peças da área de trabalho que só fazem sentido com ela. O Windows as reabre junto com o Explorer.</summary>
    private static readonly string[] ShellParts = ["StartMenuExperienceHost", "SearchHost", "SearchApp", "Widgets", "WidgetService"];

    public bool Close(AppUsage app, int graceMs)
    {
        var pids = app.Processes.Select(p => p.Pid).ToHashSet();
        foreach (var w in WindowList.Read().Where(w => pids.Contains(w.Pid))) PostMessageW(w.Handle, 0x10, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE

        // só os mesmos processos (PID + hora de criação)
        List<ProcInfo> Left()
        {
            var alive = AppMemory.Snapshot().ToDictionary(p => p.Pid, p => p.CreateTime);
            return [.. app.Processes.Where(p => alive.TryGetValue(p.Pid, out var created) && created == p.CreateTime)];
        }

        var until = DateTime.UtcNow.AddMilliseconds(graceMs);
        while (DateTime.UtcNow < until && Left().Count > 0) Thread.Sleep(250);
        var left = Left();
        if (left.Count == 0) return true;
        if (WindowList.Read().Any(w => left.Any(p => p.Pid == w.Pid))) return false; // ainda mostra algo ao usuário: não força
        foreach (var l in left) Kill(l.Pid);
        Thread.Sleep(300);
        return Left().Count == 0;
    }

    private static void Kill(int pid)
    {
        try { using var p = Process.GetProcessById(pid); p.Kill(); p.WaitForExit(2000); }
        catch (Exception e) when (e is ArgumentException or Win32Exception or InvalidOperationException) { } // já fechou, ou o Windows negou
    }

    public bool ShellRunning() => FindWindowW("Shell_TrayWnd", null) != IntPtr.Zero;

    private bool WaitShell(bool running, int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            if (ShellRunning() == running) return true;
            Thread.Sleep(200);
        }
        return ShellRunning() == running;
    }

    public bool CloseShell()
    {
        launcher.Capture();
        var tray = FindWindowW("Shell_TrayWnd", null);
        // O mesmo que "Sair do Explorer" (Ctrl+Shift+botão direito na barra de tarefas): ele encerra sozinho e não é reaberto.
        if (tray != IntPtr.Zero) PostMessageW(tray, 0x5B4, IntPtr.Zero, IntPtr.Zero);
        if (!WaitShell(false, 5000))
        {
            // Código de saída 1, como o taskkill: com outros códigos o Windows entende que o Explorer travou e o reabre.
            foreach (var p in ShellProcess.Mine("explorer"))
                using (p)
                    try { TerminateProcess(p.Handle, 1); }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
            WaitShell(false, 3000);
        }
        Thread.Sleep(1500); // tempo de o Windows tentar reabrir, se for o caso
        if (ShellRunning()) return false;
        foreach (var name in ShellParts)
            foreach (var p in ShellProcess.Mine(name))
                using (p)
                    try { p.Kill(); }
                    catch (Exception e) when (e is Win32Exception or InvalidOperationException) { }
        return true;
    }

    public bool StartShell()
    {
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        // Pode ter sobrado um Explorer sem barra de tarefas (uma janela de pasta): com ele aberto, o novo não vira a área de trabalho.
        foreach (var p in ShellProcess.Mine("explorer")) using (p) Kill(p.Id);
        if (launcher.Start(explorer) && WaitShell(true, 10000)) return true;
        try { using var _ = Process.Start(new ProcessStartInfo(explorer) { UseShellExecute = false }); }
        catch (Win32Exception) { return false; }
        return WaitShell(true, 10000);
    }

    public bool Start(string path) => launcher.Start(path);
}
