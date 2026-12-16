using System.ComponentModel;
using System.Diagnostics;

namespace Turbo.Core.Debloat;

/// <summary>Reinicia o Explorador de Arquivos, que também desenha a barra de tarefas e o menu Iniciar.</summary>
public static class ExplorerShell
{
    private static Process[] Mine()
    {
        using var me = Process.GetCurrentProcess();
        return [.. Process.GetProcessesByName("explorer").Where(p => p.SessionId == me.SessionId)];
    }

    public static (bool Ok, string? Error) Restart()
    {
        try
        {
            foreach (var p in Mine())
                using (p)
                {
                    p.Kill();
                    p.WaitForExit(5000);
                }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException)
        {
            return (false, "Não foi possível reiniciar o Explorador: " + e.Message);
        }

        // O próprio Windows reabre a barra de tarefas. Só abre aqui se isso não acontecer.
        for (var i = 0; i < 20; i++)
        {
            Thread.Sleep(250);
            if (Mine().Length > 0) return (true, null);
        }
        try
        {
            Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = true });
            return (true, null);
        }
        catch (Win32Exception e) { return (false, "O Explorador não voltou sozinho: " + e.Message); }
    }
}
