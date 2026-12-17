using System.Security;
using System.Text.Json;
using System.Text.Json.Nodes;
using Turbo.Core.Storage;

namespace Turbo.Core.Tweaks;

public enum Risk { Low, Medium }

public sealed record TweakCategory(string Id, string Name, string Hint);

public sealed record Tweak(string Id, string Category, string Title, string Description, ITweakAction Action,
    Risk Risk = Risk.Low, bool Reboot = false, bool Relog = false)
{
    /// <summary>Recomendado = faz parte do perfil Competitivo e é de risco baixo. Definido pelo catálogo.</summary>
    public bool Recommended { get; init; }
    public bool RequiresAdmin => Action.RequiresAdmin;
}

public sealed record TweakProfile(string Id, string Name, string Tag, string Description, IReadOnlyList<string> Tweaks);

public sealed record TweakStatus(Tweak Tweak, bool Active, bool Available, DateTime? AppliedAt);

public sealed record TweakResult(bool Ok, string? Error = null, bool Already = false)
{
    public static readonly TweakResult Success = new(true);
    public static TweakResult Fail(string error) => new(false, error);
}

/// <summary>Ajustes aplicados pelo Turbo e o valor que cada um tinha antes. Fica em state.json.</summary>
public sealed class TweakStore(string? file = null)
{
    private readonly string _file = file ?? AppPaths.File("state.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public sealed class Entry
    {
        public DateTime At { get; set; }
        public JsonNode? Backup { get; set; }
    }

    private Dictionary<string, Entry>? _applied;

    private Dictionary<string, Entry> Applied
    {
        get
        {
            if (_applied is not null) return _applied;
            try { _applied = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(_file)) ?? []; }
            catch (Exception e) when (e is IOException or JsonException) { _applied = []; }
            return _applied;
        }
    }

    public IReadOnlyList<string> Ids => [.. Applied.Keys];

    public Entry? Get(string id) => Applied.GetValueOrDefault(id);

    public void Set(string id, JsonNode? backup)
    {
        Applied[id] = new Entry { At = DateTime.Now, Backup = backup };
        Save();
    }

    public void Remove(string id)
    {
        if (Applied.Remove(id)) Save();
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        File.WriteAllText(_file, JsonSerializer.Serialize(Applied, Options));
    }
}

/// <summary>Lê o estado dos ajustes, aplica guardando o valor anterior e reverte.</summary>
public sealed class TweakEngine(TweakContext context, TweakStore store, IReadOnlyList<Tweak>? tweaks = null)
{
    public IReadOnlyList<Tweak> Tweaks { get; } = tweaks ?? Catalog.Tweaks;

    /// <summary>Ajustes criados em tempo de execução (perfis por jogo). Entram em aplicar, reverter e Backups, mas não no catálogo.</summary>
    private readonly Dictionary<string, Tweak> _extra = [];

    public void Register(IEnumerable<Tweak> extra)
    {
        lock (_extra)
            foreach (var t in extra) _extra[t.Id] = t;
    }

    /// <summary>Ids de tudo o que está aplicado com backup, mesmo do que ainda não foi registrado.</summary>
    public IReadOnlyList<string> AppliedIds => store.Ids;

    private Tweak? Find(string id)
    {
        if (Tweaks.FirstOrDefault(x => x.Id == id) is { } t) return t;
        lock (_extra) return _extra.GetValueOrDefault(id);
    }

    /// <summary>Estado do catálogo mais os ajustes registrados em tempo de execução.</summary>
    public IReadOnlyList<TweakStatus> GetAllStatus()
    {
        Tweak[] extra;
        lock (_extra) extra = [.. _extra.Values];
        return [.. Tweaks.Select(Status), .. extra.Select(Status)];
    }

    private static string Explain(Exception e) => e switch
    {
        UnauthorizedAccessException or SecurityException => "O Windows negou a alteração. Este ajuste exige administrador.",
        _ => e.Message,
    };

    public IReadOnlyList<TweakStatus> GetStatus() => Tweaks.Select(Status).ToList();

    public TweakStatus Status(Tweak t)
    {
        bool active = false, available = true;
        try
        {
            available = t.Action.IsAvailable(context);
            active = available && t.Action.IsActive(context);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException or InvalidOperationException)
        {
            // Sem permissão de leitura: o ajuste aparece como inativo.
        }
        return new TweakStatus(t, active, available, active ? store.Get(t.Id)?.At : null);
    }

    public TweakResult Apply(string id)
    {
        var t = Find(id);
        if (t is null) return TweakResult.Fail("Ajuste desconhecido.");
        try
        {
            if (!t.Action.IsAvailable(context)) return TweakResult.Fail("Este ajuste não se aplica a este Windows.");
            // Já ativo: não toca no backup, para não trocar o valor original pelo valor do próprio ajuste.
            if (t.Action.IsActive(context)) return new TweakResult(true, Already: true);
            var backup = t.Action.Capture(context);
            t.Action.Apply(context);
            if (!t.Action.IsActive(context)) return TweakResult.Fail("O Windows não aceitou a alteração.");
            store.Set(id, backup);
            return TweakResult.Success;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException or InvalidOperationException or NotSupportedException)
        {
            return TweakResult.Fail(Explain(e));
        }
    }

    public TweakResult Revert(string id)
    {
        var t = Find(id);
        if (t is null) return TweakResult.Fail("Ajuste desconhecido.");
        try
        {
            t.Action.Revert(context, store.Get(id)?.Backup);
            if (t.Action.IsActive(context)) return TweakResult.Fail("Não foi possível reverter.");
            store.Remove(id);
            return TweakResult.Success;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or SecurityException or IOException or InvalidOperationException or NotSupportedException)
        {
            return TweakResult.Fail(Explain(e));
        }
    }
}
