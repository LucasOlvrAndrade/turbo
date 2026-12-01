using System.Windows;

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
                    Controls.Motion.Reveal(PageHeader, fromY: 10, ms: 320);
                };
        };
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
