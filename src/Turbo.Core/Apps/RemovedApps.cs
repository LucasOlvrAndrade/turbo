using System.Text.Json;
using Turbo.Core.Storage;

namespace Turbo.Core.Apps;

/// <param name="Family">Nome da família do pacote, que abre a página do app na Microsoft Store.</param>
public sealed record RemovedApp(string Name, string Title, string Family, DateTime At)
{
    public string StoreLink => $"ms-windows-store://pdp/?PFN={Family}";
}

/// <summary>Apps que o Turbo removeu, para poder reinstalar. Fica em removed-apps.json.</summary>
public sealed class RemovedApps(string? file = null)
{
    private readonly string _file = file ?? AppPaths.File("removed-apps.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public IReadOnlyList<RemovedApp> Load()
    {
        try { return JsonSerializer.Deserialize<List<RemovedApp>>(File.ReadAllText(_file)) ?? []; }
        catch (Exception e) when (e is IOException or JsonException) { return []; }
    }

    public void Add(AppxApp app)
    {
        List<RemovedApp> list = [.. Load().Where(r => !r.Name.Equals(app.Name, StringComparison.OrdinalIgnoreCase)), new(app.Name, app.Title, app.Family, DateTime.Now)];
        File.WriteAllText(_file, JsonSerializer.Serialize(list, Options));
    }
}
