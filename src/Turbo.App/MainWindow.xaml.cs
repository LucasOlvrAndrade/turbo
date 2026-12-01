using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Turbo.App;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        StateChanged += (_, _) => Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        // Troca de tela: o conteúdo novo sobe e aparece, para deixar claro que a página mudou.
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is System.ComponentModel.INotifyPropertyChanged vm)
                vm.PropertyChanged += (_, p) =>
                {
                    if (p.PropertyName != nameof(ViewModels.MainViewModel.Current)) return;
                    Controls.Motion.Reveal(PageHost);
                    Controls.Motion.Reveal(PageHeader, fromY: 0, ms: 150);
                };
        };
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        // Cantos arredondados do Windows 11 (33 = preferência de canto, 2 = arredondado). No Windows 10 é ignorado.
        var round = 2;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, sizeof(int));
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
