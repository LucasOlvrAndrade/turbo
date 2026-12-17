using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Turbo.App.ViewModels;

namespace Turbo.App;

public partial class App : Application
{
    private MainViewModel? _main;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Vigia do Modo Console: espera o Turbo principal fechar e, se foi à força, traz a área de trabalho de volta.
        if (int.TryParse(ArgValue(e.Args, "--console-guard"), out var parent))
        {
            ConsoleViewModel.Guard(parent);
            Environment.Exit(0); // sem passar por OnExit, que retomaria apps suspensos pelo Turbo principal
        }

        // Limpeza agendada: roda sem janela e encerra. Uso: Turbo.exe --clean temp,wu,crash
        if (ArgValue(e.Args, "--clean") is { } ids)
        {
            Turbo.Core.Cleanup.Cleaner.Clean(ids.Split(',', StringSplitOptions.RemoveEmptyEntries));
            var settings = Turbo.Core.Storage.Settings.Load();
            settings.LastClean = DateTime.Now;
            settings.Save();
            Shutdown(0);
            return;
        }

        // Argumentos de verificação: --page <id> abre numa tela; --shot <arquivo.png> salva uma captura e fecha.
        var page = ArgValue(e.Args, "--page");
        var shot = ArgValue(e.Args, "--shot");

        var vm = _main = new MainViewModel();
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
        // "debloat:ajustes" abre a tela Debloat na aba Ajustes.
        var parts = (page ?? "painel").Split(':', 2);
        vm.Navigate(parts[0]);
        if (parts.Length == 2) vm.Current?.OpenSection(parts[1]);

        if (shot is not null) _ = CaptureAndExitAsync(window, shot, ArgValue(e.Args, "--wait"), ArgValue(e.Args, "--scroll") == "end");
    }

    /// <summary>Fechar o Turbo retoma os apps suspensos na tela Memória.</summary>
    protected override void OnExit(ExitEventArgs e)
    {
        Turbo.Core.Memory.AppMemory.ResumeAll();
        _main?.SmartMemory.Stop();
        _main?.Console.UndoOnExit();
        base.OnExit(e);
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    private static string? ArgValue(string[] args, string name)
    {
        var i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    private async Task CaptureAndExitAsync(Window window, string file, string? waitMs, bool scrollToEnd)
    {
        await Task.Delay(int.TryParse(waitMs, out var ms) ? ms : 1500);
        // --scroll end: rola a tela até o fim, para capturar a parte de baixo de telas longas.
        if (scrollToEnd && Descendants<System.Windows.Controls.ScrollViewer>(window).MaxBy(v => v.ExtentHeight) is { } viewer)
        {
            viewer.ScrollToEnd();
            await Task.Delay(400);
        }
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
