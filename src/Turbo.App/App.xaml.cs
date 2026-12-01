using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Turbo.App.ViewModels;

namespace Turbo.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Argumentos de verificação: --page <id> abre numa tela; --shot <arquivo.png> salva uma captura e fecha.
        var page = ArgValue(e.Args, "--page");
        var shot = ArgValue(e.Args, "--shot");

        var vm = new MainViewModel();
        var window = new MainWindow { DataContext = vm };
        if (shot is not null)
        {
            // Fora da área visível: a janela de teste não deve receber cliques.
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = -4000;
            window.Top = -4000;
            window.ShowInTaskbar = false;
            window.ShowActivated = false;
        }
        window.Show();
        vm.Navigate(page ?? "painel");

        if (shot is not null) _ = CaptureAndExitAsync(window, shot, ArgValue(e.Args, "--wait"));
    }

    private static string? ArgValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private async Task CaptureAndExitAsync(Window window, string file, string? waitMs)
    {
        await Task.Delay(int.TryParse(waitMs, out var ms) ? ms : 1500);
        var root = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(root);
        var bmp = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        await using (var fs = File.Create(file)) enc.Save(fs);
        Shutdown(0);
    }
}
