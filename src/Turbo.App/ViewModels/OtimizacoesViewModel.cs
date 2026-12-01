using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Tweaks;

namespace Turbo.App.ViewModels;

public sealed partial class TweakCardViewModel(TweakStatus status, string categoryName, Geometry categoryIcon, bool isAdmin, OtimizacoesViewModel owner) : ObservableObject
{
    public Tweak Tweak { get; } = status.Tweak;
    public string Title => Tweak.Title;
    public string Description => Tweak.Description;
    public string CategoryName { get; } = categoryName.ToUpperInvariant();
    public Geometry CategoryIcon { get; } = categoryIcon;
    public bool Recommended => Tweak.Recommended;
    public bool Active { get; } = status.Active;
    public string StateText => Active ? "Ativo" : "Inativo";

    /// <summary>Bloqueado quando o alvo não existe neste Windows ou quando falta administrador.</summary>
    public bool Locked { get; } = !status.Available || (status.Tweak.RequiresAdmin && !isAdmin);
    public string LockText { get; } = status.Available ? "ADMIN" : "INDISPONÍVEL";
    public string LockTip { get; } = status.Available ? "Requer administrador" : "Não se aplica a este Windows";

    public bool ShowWarn => Tweak.Risk == Risk.Medium || Tweak.Reboot;
    public string WarnTip => string.Join(" · ", new[] { Tweak.Risk == Risk.Medium ? "Risco médio" : null, Tweak.Reboot ? "Requer reinício" : null }.Where(s => s is not null));
    public bool CanApply => !Active && !Locked;
    public bool CanRevert => Active && !Locked;
    public bool ShowRevert => Active;

    [RelayCommand] private Task Apply() => owner.ApplyOne(this);
    [RelayCommand] private Task Revert() => owner.RevertOne(this);
}

public sealed record TweakGroupViewModel(string Name, Geometry Icon, IReadOnlyList<TweakCardViewModel> Items);

public sealed partial class CategoryChip(string id, string name) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class OtimizacoesViewModel : PageViewModel
{
    private static readonly Dictionary<string, Geometry> CategoryIcons = new()
    {
        ["desempenho"] = Icons.Bolt, ["resposta"] = Icons.Rocket, ["rede"] = Icons.Refresh,
        ["visual"] = Icons.Monitor, ["privacidade"] = Icons.Shield, ["servicos"] = Icons.Grid,
    };

    private readonly IUi _ui;
    private readonly TweakEngine _engine;
    private IReadOnlyList<TweakStatus> _status = [];
    private string _category = "todas";

    public ObservableCollection<TweakGroupViewModel> Groups { get; } = [];
    public IReadOnlyList<CategoryChip> Chips { get; }
    public IReadOnlyList<TweakProfile> Profiles => Catalog.Profiles;

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _showFilter;
    [ObservableProperty] private bool _moreOpen;
    [ObservableProperty] private bool _loading = true;
    [ObservableProperty] private bool _empty;

    public OtimizacoesViewModel(IUi ui, TweakEngine engine)
    {
        _ui = ui;
        _engine = engine;
        Title = "Otimizações";
        Subtitle = $"Otimize seu sistema com {engine.Tweaks.Count} ajustes disponíveis";
        Icon = Icons.Bolt;
        Chips = [new CategoryChip("todas", "Todas") { IsSelected = true }, .. Catalog.Categories.Select(c => new CategoryChip(c.Id, c.Name))];
    }

    public override Task OnOpenAsync() => Reload();

    partial void OnSearchChanged(string value) => Rebuild();

    private async Task Reload()
    {
        _status = await Task.Run(_engine.GetStatus);
        Loading = false;
        Badge = $"{_status.Count} disponíveis · {_status.Count(s => s.Active)} ativos";
        Rebuild();
    }

    private void Rebuild()
    {
        var q = Search.Trim();
        Groups.Clear();
        foreach (var cat in Catalog.Categories.Where(c => _category == "todas" || c.Id == _category))
        {
            var icon = CategoryIcons.GetValueOrDefault(cat.Id, Icons.Bolt);
            var items = _status.Where(s => s.Tweak.Category == cat.Id)
                .Where(s => q.Length == 0 || s.Tweak.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase) || s.Tweak.Description.Contains(q, StringComparison.CurrentCultureIgnoreCase))
                .Select(s => new TweakCardViewModel(s, cat.Name, icon, _ui.IsAdmin, this)).ToList();
            if (items.Count > 0) Groups.Add(new TweakGroupViewModel(cat.Name.ToUpperInvariant(), icon, items));
        }
        Empty = !Loading && Groups.Count == 0;
    }

    [RelayCommand]
    private void SelectCategory(CategoryChip chip)
    {
        _category = chip.Id;
        foreach (var c in Chips) c.IsSelected = ReferenceEquals(c, chip);
        Rebuild();
    }

    [RelayCommand] private void ToggleFilter() => ShowFilter = !ShowFilter;

    private static string After(Tweak t) => t.Reboot ? " — reinicie para valer" : t.Relog ? " — saia e entre na conta para valer" : "";

    internal async Task ApplyOne(TweakCardViewModel card)
    {
        var t = card.Tweak;
        if (t.Risk == Risk.Medium && !await _ui.Confirm(t.Title, $"{t.Description}\n\nAjuste de risco médio: o resultado depende do seu hardware. Dá para reverter pelo botão do cartão.", "Ativar")) return;
        var r = await Task.Run(() => _engine.Apply(t.Id));
        _ui.Toast(r.Ok ? $"Ativado: {t.Title}{After(t)}" : r.Error ?? "Falhou.", !r.Ok);
        await Reload();
    }

    internal async Task RevertOne(TweakCardViewModel card)
    {
        var t = card.Tweak;
        var r = await Task.Run(() => _engine.Revert(t.Id));
        _ui.Toast(r.Ok ? $"Revertido: {t.Title}{After(t)}" : r.Error ?? "Falhou.", !r.Ok);
        await Reload();
    }

    private bool Usable(TweakStatus s) => s.Available && (_ui.IsAdmin || !s.Tweak.RequiresAdmin);

    private IReadOnlyList<Tweak> Pending(IEnumerable<string> ids)
    {
        var wanted = ids.ToHashSet();
        return _status.Where(s => wanted.Contains(s.Tweak.Id) && !s.Active && Usable(s)).Select(s => s.Tweak).ToList();
    }

    private async Task Batch(IReadOnlyList<Tweak> tweaks, bool apply, string title, string text)
    {
        MoreOpen = false;
        if (tweaks.Count == 0)
        {
            _ui.Toast(apply ? "Todos esses ajustes já estão ativos (ou exigem administrador)." : "Nenhum ajuste ativo para reverter.");
            return;
        }
        if (!await _ui.Confirm(title, text.Replace("{n}", tweaks.Count.ToString()), apply ? "Aplicar" : "Reverter", danger: !apply)) return;

        if (apply && _ui.IsAdmin)
        {
            (bool Ok, string? Error) rp;
            using (_ui.Busy("Criando ponto de restauração")) rp = await Task.Run(() => RestorePoint.Create());
            if (!rp.Ok && !await _ui.Confirm("Ponto de restauração falhou", $"{rp.Error}\n\nContinuar mesmo assim?")) return;
        }

        var failed = new List<string>();
        using (var busy = _ui.Busy(apply ? "Aplicando ajustes" : "Revertendo ajustes"))
        {
            for (var i = 0; i < tweaks.Count; i++)
            {
                var t = tweaks[i];
                busy.Set($"{i + 1} de {tweaks.Count} — {t.Title}");
                var r = await Task.Run(() => apply ? _engine.Apply(t.Id) : _engine.Revert(t.Id));
                if (!r.Ok) failed.Add(t.Title);
            }
        }
        var done = tweaks.Count - failed.Count;
        _ui.Toast($"{done} de {tweaks.Count} {(apply ? "aplicados" : "revertidos")}.{(failed.Count > 0 ? $" Falharam: {string.Join("; ", failed)}" : "")}", failed.Count > 0);
        await Reload();
    }

    private string RestoreNote => _ui.IsAdmin ? " Um ponto de restauração é criado antes." : "";

    [RelayCommand]
    private Task ActivateRecommended() => Batch(Pending(_status.Where(s => s.Tweak.Recommended).Select(s => s.Tweak.Id)), true,
        "Ativar recomendadas", "Serão aplicados {n} ajustes recomendados (risco baixo)." + RestoreNote);

    [RelayCommand]
    private Task ApplyProfile(TweakProfile profile) => Batch(Pending(profile.Tweaks), true,
        $"Perfil {profile.Name}", $"{profile.Description}\n\nSerão aplicados {{n}} ajustes." + RestoreNote);

    [RelayCommand]
    private Task RevertAll() => Batch(_status.Where(s => s.Active && Usable(s)).Select(s => s.Tweak).ToList(), false,
        "Reverter tudo", "Reverter {n} ajustes para o valor que estava antes?");
}
