using System.Management;

namespace Turbo.Core.Tweaks;

/// <summary>Cria um ponto de restauração do Windows antes de alterações em lote. Exige administrador.</summary>
public static class RestorePoint
{
    public static (bool Ok, string? Error) Create(string description = "Turbo")
    {
        try
        {
            using var restore = new ManagementClass(@"\\.\root\default", "SystemRestore", new ObjectGetOptions());
            var drive = Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\";
            restore.InvokeMethod("Enable", [drive]);
            // 12 = MODIFY_SETTINGS, 100 = BEGIN_SYSTEM_CHANGE
            var code = Convert.ToInt32(restore.InvokeMethod("CreateRestorePoint", [description, 12, 100]));
            return code == 0 ? (true, null) : (false, $"O Windows recusou criar o ponto de restauração (código {code}).");
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return (false, "Não foi possível criar o ponto de restauração: " + e.Message);
        }
    }
}
