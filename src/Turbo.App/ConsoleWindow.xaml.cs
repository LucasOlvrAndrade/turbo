using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Turbo.App.ViewModels;

namespace Turbo.App;

/// <summary>Tela cheia do Modo Console, no lugar da área de trabalho.</summary>
public partial class ConsoleWindow : Window
{
    private const int HotKey = 1;
    private bool _real;

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, int modifiers, int key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);

    public ConsoleWindow() => InitializeComponent();

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle)?.AddHook(Hook);
        RegisterHotKey(handle, HotKey, 0x1 | 0x2, 0x24); // Ctrl+Alt+Home
    }

    private IntPtr Hook(IntPtr window, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message != 0x312 || w.ToInt32() != HotKey) return IntPtr.Zero;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Maximized;
        Activate();
        handled = true;
        return IntPtr.Zero;
    }

    /// <summary>Alt+F4 aqui significa sair do Modo Console, com tudo desfeito, e não só fechar a janela.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_real) return;
        e.Cancel = true;
        if (DataContext is ConsoleViewModel vm) vm.LeaveCommand.Execute(null);
    }

    public void CloseForReal()
    {
        _real = true;
        UnregisterHotKey(new WindowInteropHelper(this).Handle, HotKey);
        Close();
    }
}
