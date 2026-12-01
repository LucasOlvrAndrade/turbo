using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Turbo.Core.Startup;

public enum StartupSource { UserRegistry, MachineRegistry, UserFolder, MachineFolder }

public sealed record StartupEntry(StartupSource Source, string Name, string Command, string? ExePath, string? Publisher, bool Enabled)
{
    public bool RequiresAdmin => Source is StartupSource.MachineRegistry or StartupSource.MachineFolder;
    public bool IsUpdater => Regex.IsMatch(Name, "update|updater", RegexOptions.IgnoreCase);
}

/// <summary>
/// Programas que abrem com o Windows: chaves Run do registro e pastas Inicializar.
/// Ligar e desligar usa o mesmo mecanismo do Gerenciador de Tarefas (StartupApproved), então a entrada nunca é apagada.
/// </summary>
public static partial class StartupManager
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";

    [GeneratedRegex("^\\s*\"([^\"]+)\"|^\\s*(.+?\\.exe)", RegexOptions.IgnoreCase)]
    private static partial Regex ExeInCommand();

    private static RegistryKey Hive(StartupSource s) => s is StartupSource.UserRegistry or StartupSource.UserFolder ? Registry.CurrentUser : Registry.LocalMachine;
    private static string ApprovedSub(StartupSource s) => s is StartupSource.UserRegistry or StartupSource.MachineRegistry ? "Run" : "StartupFolder";

    private static string Folder(StartupSource s) => Environment.GetFolderPath(s == StartupSource.UserFolder ? Environment.SpecialFolder.Startup : Environment.SpecialFolder.CommonStartup);

    /// <summary>No valor do StartupApproved, primeiro byte par = ligado, ímpar = desligado.</summary>
    private static bool IsEnabled(StartupSource s, string name)
    {
        using var key = Hive(s).OpenSubKey($@"{Approved}\{ApprovedSub(s)}");
        return key?.GetValue(name) is not byte[] { Length: > 0 } data || data[0] % 2 == 0;
    }

    public static string? ExtractExe(string command)
    {
        var m = ExeInCommand().Match(command);
        if (!m.Success) return null;
        var path = Environment.ExpandEnvironmentVariables(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        return path;
    }

    private static string? Publisher(string? exe)
    {
        try { return exe is not null && File.Exists(exe) ? FileVersionInfo.GetVersionInfo(exe).CompanyName is { Length: > 0 } c ? c : null : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    public static IReadOnlyList<StartupEntry> List()
    {
        var list = new List<StartupEntry>();
        foreach (var source in new[] { StartupSource.UserRegistry, StartupSource.MachineRegistry })
        {
            using var key = Hive(source).OpenSubKey(Run);
            if (key is null) continue;
            foreach (var name in key.GetValueNames().Where(n => n.Length > 0))
            {
                var command = key.GetValue(name, "", RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
                var exe = ExtractExe(command);
                list.Add(new StartupEntry(source, name, command, exe, Publisher(exe), IsEnabled(source, name)));
            }
        }
        foreach (var source in new[] { StartupSource.UserFolder, StartupSource.MachineFolder })
        {
            var dir = Folder(source);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir).Where(f => !Path.GetFileName(f).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)))
            {
                var name = Path.GetFileName(file);
                list.Add(new StartupEntry(source, name, file, file, Publisher(file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? file : null), IsEnabled(source, name)));
            }
        }
        return list;
    }

    public static (bool Ok, string? Error) SetEnabled(StartupEntry entry, bool enabled)
    {
        try
        {
            using var key = Hive(entry.Source).CreateSubKey($@"{Approved}\{ApprovedSub(entry.Source)}", writable: true);
            var data = new byte[12];
            data[0] = (byte)(enabled ? 2 : 3);
            key.SetValue(entry.Name, data, RegistryValueKind.Binary);
            return (true, null);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return (false, "Esta entrada vale para todos os usuários: exige administrador.");
        }
    }
}
