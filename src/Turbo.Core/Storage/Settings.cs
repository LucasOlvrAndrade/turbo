using System.Text.Json;

namespace Turbo.Core.Storage;

/// <summary>Preferências do usuário, em settings.json.</summary>
public sealed class Settings
{
    public DateTime? LastClean { get; set; }
    /// <summary>"off", "daily" ou "weekly".</summary>
    public string CleanSchedule { get; set; } = "off";
    public List<string> CleanScheduleItems { get; set; } = [];
    /// <summary>Itens do passo a passo de BIOS que o usuário marcou como feitos.</summary>
    public List<string> BiosDone { get; set; } = [];
    /// <summary>Estado de cada verificação de BIOS na análise anterior, para apontar o que mudou.</summary>
    public Dictionary<string, string> BiosSnapshot { get; set; } = [];

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static string FilePath => AppPaths.File("settings.json");

    public static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings(); }
        catch (Exception e) when (e is IOException or JsonException) { return new Settings(); }
    }

    public void Save() => File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
}
