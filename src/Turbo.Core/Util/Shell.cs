using System.Diagnostics;
using System.Text;

namespace Turbo.Core.Util;

public sealed record ShellResult(int Code, string Output, string Error)
{
    public bool Ok => Code == 0;
}

/// <summary>Execução de programas do sistema e de scripts PowerShell fixos, sem janela.</summary>
public static class Shell
{
    public static ShellResult Run(string exe, string args, int timeoutMs = 120000, Action<string>? onLine = null)
    {
        var psi = new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        try
        {
            using var p = new Process { StartInfo = psi };
            var output = new StringBuilder();
            var error = new StringBuilder();
            p.OutputDataReceived += (_, e) => { if (e.Data is null) return; output.AppendLine(e.Data); onLine?.Invoke(e.Data); };
            p.ErrorDataReceived += (_, e) => { if (e.Data is null) return; error.AppendLine(e.Data); };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            if (!p.WaitForExit(timeoutMs))
            {
                p.Kill(entireProcessTree: true);
                return new ShellResult(-1, output.ToString(), "Tempo esgotado.");
            }
            p.WaitForExit();
            return new ShellResult(p.ExitCode, output.ToString().Trim(), error.ToString().Trim());
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return new ShellResult(-2, "", e.Message);
        }
    }

    /// <summary>Roda um script PowerShell. O texto vai codificado, sem passar por interpretação de aspas.</summary>
    public static ShellResult PowerShell(string script, int timeoutMs = 120000)
    {
        const string prelude = "$ProgressPreference='SilentlyContinue';[Console]::OutputEncoding=[Text.Encoding]::UTF8;";
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(prelude + script));
        return Run("powershell.exe", $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}", timeoutMs);
    }

    /// <summary>Aspas simples do PowerShell, com as aspas internas dobradas.</summary>
    public static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
}
