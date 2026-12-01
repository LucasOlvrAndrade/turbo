namespace Turbo.Core.Storage;

/// <summary>Pastas de dados do Turbo em %APPDATA%\Turbo.</summary>
public static class AppPaths
{
    /// <summary>Permite apontar os dados para outra pasta (usado nos testes).</summary>
    public static string? Override { get; set; }

    public static string Root
    {
        get
        {
            var dir = Override ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Turbo");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string File(string name) => Path.Combine(Root, name);
}
