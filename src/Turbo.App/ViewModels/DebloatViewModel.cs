using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Apps;
using Turbo.Core.Debloat;
using Turbo.Core.Tweaks;

namespace Turbo.App.ViewModels;

public sealed partial class AppItemViewModel(AppxApp app, Action changed) : ObservableObject
{
    public AppxApp App { get; } = app;
    public string Name => App.Title;
    public string Detail => App.Description ?? (App.Name == App.Title ? "Aplicativo instalado" : App.Name);
    public string Tip => App.Caution is null ? App.Name : $"{App.Caution}\n{App.Name}";
    public bool HasCaution => App.Caution is not null;
    public string Initial { get; } = app.Title.Length > 0 ? app.Title[..1].ToUpperInvariant() : "?";

    [ObservableProperty] private bool _isSelected;
    partial void OnIsSelectedChanged(bool value) => changed();
}

public sealed partial class RemovedAppViewModel(RemovedApp app, IUi ui)
{
    public string Name => app.Title;
    public string When { get; } = $"Removido em {app.At:dd/MM/yyyy HH:mm}";

    [RelayCommand]
    private void Reinstall()
    {
        try { Process.Start(new ProcessStartInfo(app.StoreLink) { UseShellExecute = true }); }
        catch (Win32Exception) { ui.Toast("Não foi possível abrir a Microsoft Store.", true); }
    }
}

public sealed partial class DebloatTweakViewModel(TweakStatus status, bool isAdmin, DebloatViewModel owner) : ObservableObject
{
    private bool _silent;

    public Tweak Tweak { get; } = status.Tweak;
    public string Title => Tweak.Title;
    public string Description => Tweak.Description;
    public bool Recommended => Tweak.Recommended;
    public bool Locked { get; } = status.Tweak.RequiresAdmin && !isAdmin;
    public bool CanToggle => !Locked;
    public bool ShowWarn => Tweak.Risk == Risk.Medium || Tweak.Reboot;
    public string WarnTip => string.Join(" · ", new[] { Tweak.Risk == Risk.Medium ? "Leia a descrição antes" : null, Tweak.Reboot ? "Requer reinício" : null }.Where(s => s is not null));

    [ObservableProperty] private bool _enabled = status.Active;

    partial void OnEnabledChanged(bool value)
    {
        if (!_silent) _ = owner.Toggle(this, value);
    }

    /// <summary>Mostra o estado lido do Windows, sem disparar a alteração.</summary>
    public void Sync(bool active)
    {
        _silent = true;
        Enabled = active;
        _silent = false;
    }
}

public sealed record DebloatGroupViewModel(string Name, Geometry Icon, IReadOnlyList<DebloatTweakViewModel> Items);

/// <summary>Tela Debloat: remove apps pré-instalados e desliga anúncios, IA e rastreamento do Windows 10 e 11.</summary>
public sealed partial class DebloatViewModel : PageViewModel
{
    private static readonly Dictionary<string, Geometry> CategoryIcons = new()
    {
        ["anuncios"] = Icons.Warn, ["ia"] = Icons.Chip, ["rastreamento"] = Icons.Shield,
        ["barra"] = Icons.Windows, ["explorador"] = Icons.Files, ["edge"] = Icons.Globe,
    };

    public const string Name = "DEBLOAT 1155 DO ET";
    public const string Photo = "pack://application:,,,/Assets/debloat.png";

    private readonly IUi _ui;
    private readonly TweakEngine _engine;
    private readonly RemovedApps _history = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsApps), nameof(IsAjustes))]
    private string _tab = "apps";

    public bool IsApps => Tab == "apps";
    public bool IsAjustes => Tab == "ajustes";

    // ----- aplicativos -----
    public ObservableCollection<AppItemViewModel> SuggestedApps { get; } = [];
    public ObservableCollection<AppItemViewModel> OptionalApps { get; } = [];
    public ObservableCollection<AppItemViewModel> OtherApps { get; } = [];
    public ObservableCollection<RemovedAppViewModel> Removed { get; } = [];
    [ObservableProperty] private bool _appsLoading = true;
    [ObservableProperty] private bool _hasSuggested;
    [ObservableProperty] private bool _noSuggested;
    [ObservableProperty] private bool _hasOptional;
    [ObservableProperty] private bool _hasOther;
    [ObservableProperty] private bool _hasRemoved;
    [ObservableProperty] private string _appsInfo = "";
    [ObservableProperty] private bool _canRemove;
    [ObservableProperty] private bool _allUsers;

    // ----- ajustes -----
    public ObservableCollection<DebloatGroupViewModel> Groups { get; } = [];
    [ObservableProperty] private bool _tweaksLoading = true;

    /// <summary>Alguma mudança feita nesta sessão só aparece depois de reiniciar o Explorador.</summary>
    [ObservableProperty] private bool _explorerPending;

    private IEnumerable<AppItemViewModel> AllApps => SuggestedApps.Concat(OptionalApps).Concat(OtherApps);
    private IEnumerable<DebloatTweakViewModel> AllTweaks => Groups.SelectMany(g => g.Items);

    public DebloatViewModel(IUi ui, TweakEngine engine)
    {
        _ui = ui;
        _engine = engine;
        Title = Name;
        Picture = Photo;
        Subtitle = "Tire do Windows os apps, anúncios e recursos que você não pediu";
        Icon = Icons.Broom;
    }

    public override Task OnOpenAsync() => Task.WhenAll(LoadApps(), LoadTweaks());

    public override void OpenSection(string section)
    {
        if (section is "apps" or "ajustes") Tab = section;
    }

    [RelayCommand] private void SelectTab(string tab) => Tab = tab;

    // ================= aplicativos =================
    private async Task LoadApps()
    {
        AppsLoading = !AllApps.Any();
        var (apps, removed) = await Task.Run(() => (AppxManager.List(), _history.Load()));
        SuggestedApps.Clear();
        OptionalApps.Clear();
        OtherApps.Clear();
        foreach (var a in apps) (a.Suggested ? SuggestedApps : a.Known ? OptionalApps : OtherApps).Add(new AppItemViewModel(a, UpdateSelection));
        Removed.Clear();
        // Quem já foi reinstalado sai da lista.
        foreach (var r in removed.Where(r => apps.All(a => a.Name != r.Name)).OrderByDescending(r => r.At)) Removed.Add(new RemovedAppViewModel(r, _ui));
        AppsLoading = false;
        HasSuggested = SuggestedApps.Count > 0;
        NoSuggested = !HasSuggested;
        HasOptional = OptionalApps.Count > 0;
        HasOther = OtherApps.Count > 0;
        HasRemoved = Removed.Count > 0;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        var n = AllApps.Count(a => a.IsSelected);
        CanRemove = n > 0;
        AppsInfo = n > 0 ? $"{n} selecionado(s)" : "Marque o que quer remover";
    }

    [RelayCommand]
    private void MarkSuggested()
    {
        foreach (var a in SuggestedApps) a.IsSelected = true;
    }

    private static string Names(IEnumerable<AppItemViewModel> apps) => string.Join(", ", apps.Select(a => a.Name));

    [RelayCommand]
    private async Task RemoveApps()
    {
        var chosen = AllApps.Where(a => a.IsSelected).ToList();
        if (chosen.Count == 0) return;
        var cautions = chosen.Where(a => a.HasCaution).Select(a => $"• {a.Name}: {a.App.Caution}").ToList();
        var text = $"{Names(chosen)}\n\nSerão removidos {(AllUsers ? "de todas as contas deste PC" : "da sua conta")}. Os dados guardados dentro deles também são apagados."
            + (cautions.Count > 0 ? $"\n\nAtenção:\n{string.Join("\n", cautions)}" : "");
        if (!await _ui.Confirm($"Remover {chosen.Count} aplicativo(s)", text, "Remover", danger: true)) return;
        var (done, problem) = await RemoveAll(chosen);
        _ui.Toast($"{done} de {chosen.Count} removido(s).{(problem is null ? "" : $" {problem}")}", done < chosen.Count);
        await LoadApps();
    }

    private async Task<(int Done, string? Problem)> RemoveAll(IReadOnlyList<AppItemViewModel> apps)
    {
        var done = 0;
        string? error = null, warning = null;
        var everyone = AllUsers;
        using var busy = _ui.Busy("Removendo aplicativos");
        for (var i = 0; i < apps.Count; i++)
        {
            busy.Set($"{i + 1} de {apps.Count} — {apps[i].Name}");
            var app = apps[i].App;
            var (ok, message) = await Task.Run(() =>
            {
                var r = AppxManager.Remove(app, everyone);
                if (r.Ok) _history.Add(app);
                return r;
            });
            if (!ok) error ??= $"Falhou: {app.Title}: {message}";
            else
            {
                done++;
                if (message is not null) warning ??= $"{app.Title} {message}.";
            }
        }
        return (done, error ?? warning);
    }

    // ================= ajustes =================
    private async Task LoadTweaks()
    {
        var (status, build) = await Task.Run(() => (DebloatCatalog.All.Select(_engine.Status).ToList(), WindowsBuild.Read(TweakContext.Windows())));
        Badge = WindowsBuild.Describe(build);
        if (Groups.Count == 0)
        {
            foreach (var cat in DebloatCatalog.Categories)
            {
                // O que não existe nesta versão do Windows nem aparece.
                var items = status.Where(s => s.Available && s.Tweak.Category == cat.Id).Select(s => new DebloatTweakViewModel(s, _ui.IsAdmin, this)).ToList();
                if (items.Count > 0) Groups.Add(new DebloatGroupViewModel(cat.Name.ToUpperInvariant(), CategoryIcons.GetValueOrDefault(cat.Id, Icons.Broom), items));
            }
        }
        else
        {
            // Atualiza no lugar, para a tela não perder a posição da rolagem.
            var active = status.ToDictionary(s => s.Tweak.Id, s => s.Active);
            foreach (var t in AllTweaks) t.Sync(active.GetValueOrDefault(t.Tweak.Id));
        }
        TweaksLoading = false;
    }

    internal async Task Toggle(DebloatTweakViewModel row, bool on)
    {
        var t = row.Tweak;
        if (on && t.Risk == Risk.Medium && !await _ui.Confirm(t.Title, t.Description, "Ativar"))
        {
            row.Sync(false);
            return;
        }
        var r = await Task.Run(() => on ? _engine.Apply(t.Id) : _engine.Revert(t.Id));
        if (r.Ok)
        {
            if (DebloatCatalog.NeedsExplorer(t)) ExplorerPending = true;
            _ui.Toast($"{(on ? "Ativado" : "Revertido")}: {t.Title}{(t.Reboot ? " — reinicie o PC para valer" : "")}");
        }
        else _ui.Toast(r.Error ?? "Falhou.", true);
        await LoadTweaks();
    }

    [RelayCommand]
    private async Task RestartExplorer()
    {
        if (!await _ui.Confirm("Reiniciar o Explorador", "A barra de tarefas some por alguns segundos e as janelas de pastas abertas são fechadas. Seus programas continuam abertos.", "Reiniciar")) return;
        var (ok, error) = await Task.Run(ExplorerShell.Restart);
        if (ok) ExplorerPending = false;
        _ui.Toast(ok ? "Explorador reiniciado." : error ?? "Falhou.", !ok);
    }

    // ================= tudo de uma vez =================
    [RelayCommand]
    private async Task Recommended()
    {
        if (AppsLoading || TweaksLoading) { _ui.Toast("Ainda lendo o estado do Windows. Tente de novo em instantes."); return; }
        var apps = SuggestedApps.ToList();
        var tweaks = AllTweaks.Where(t => t.Recommended && !t.Enabled && t.CanToggle).ToList();
        if (apps.Count + tweaks.Count == 0) { _ui.Toast("Nada a fazer: o debloat recomendado já está aplicado."); return; }

        var text = string.Join("\n\n", new[]
        {
            apps.Count > 0 ? $"Aplicativos que serão removidos {(AllUsers ? "de todas as contas" : "da sua conta")} ({apps.Count}): {Names(apps)}." : null,
            tweaks.Count > 0 ? $"Ajustes que serão ativados: {tweaks.Count}. Dá para reverter cada um aqui ou em Backups." : null,
            _ui.IsAdmin ? "Um ponto de restauração é criado antes. Para ter um aplicativo de volta, use a lista de removidos." : null,
        }.Where(s => s is not null));
        if (!await _ui.Confirm("Debloat recomendado", text, "Aplicar", danger: apps.Count > 0)) return;

        if (_ui.IsAdmin)
        {
            (bool Ok, string? Error) rp;
            using (_ui.Busy("Criando ponto de restauração")) rp = await Task.Run(() => RestorePoint.Create("Turbo - antes do debloat"));
            if (!rp.Ok && !await _ui.Confirm("Ponto de restauração falhou", $"{rp.Error}\n\nContinuar mesmo assim?")) return;
        }

        var failed = new List<string>();
        using (var busy = _ui.Busy("Aplicando ajustes"))
        {
            for (var i = 0; i < tweaks.Count; i++)
            {
                var t = tweaks[i].Tweak;
                busy.Set($"{i + 1} de {tweaks.Count} — {t.Title}");
                var r = await Task.Run(() => _engine.Apply(t.Id));
                if (!r.Ok) failed.Add(t.Title);
                else if (DebloatCatalog.NeedsExplorer(t)) ExplorerPending = true;
            }
        }
        var (done, problem) = apps.Count > 0 ? await RemoveAll(apps) : (0, null);

        var summary = new List<string>();
        if (apps.Count > 0) summary.Add($"{done} de {apps.Count} apps removidos.");
        if (tweaks.Count > 0) summary.Add($"{tweaks.Count - failed.Count} de {tweaks.Count} ajustes ativados.");
        if (failed.Count > 0) summary.Add($"Falharam: {string.Join("; ", failed)}.");
        if (problem is not null) summary.Add(problem);
        _ui.Toast(string.Join(" ", summary), failed.Count > 0 || done < apps.Count);
        await OnOpenAsync();
    }
}
