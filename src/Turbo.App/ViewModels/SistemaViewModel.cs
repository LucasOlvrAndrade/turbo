using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Apps;
using Turbo.Core.Cleanup;
using Turbo.Core.Hardware;
using Turbo.Core.Startup;
using Turbo.Core.Storage;

namespace Turbo.App.ViewModels;

public sealed partial class CleanItemViewModel(CleanScan scan, bool isAdmin, Action changed) : ObservableObject
{
    private static readonly Dictionary<string, Geometry> IconsById = new()
    {
        ["temp"] = Icons.Files, ["wintemp"] = Icons.Files, ["wu"] = Icons.Refresh, ["prefetch"] = Icons.Rocket,
        ["thumbs"] = Icons.Monitor, ["crash"] = Icons.Warn, ["shaders"] = Icons.Card, ["bin"] = Icons.Broom,
    };

    public CleanTarget Target { get; } = scan.Target;
    public long Bytes { get; } = scan.Bytes;
    public int Files { get; } = scan.Files;
    public string Label => Target.Label;
    public string Hint => Target.Hint;
    public string Size { get; } = Formatting.Bytes(scan.Bytes);
    public Geometry Icon { get; } = IconsById.GetValueOrDefault(scan.Target.Id, Icons.Files);
    public bool Locked { get; } = scan.Target.RequiresAdmin && !isAdmin;
    public bool Danger => Target.RecycleBin;
    public bool CanSelect => !Locked && Bytes > 0;

    [ObservableProperty] private bool _isSelected;
    partial void OnIsSelectedChanged(bool value) => changed();
}

public sealed partial class StartupItemViewModel(StartupEntry entry, bool isAdmin, SistemaViewModel owner) : ObservableObject
{
    public StartupEntry Entry { get; } = entry;
    public string Name { get; } = System.IO.Path.GetFileNameWithoutExtension(entry.Name) is { Length: > 0 } n && entry.Source is StartupSource.UserFolder or StartupSource.MachineFolder ? n : entry.Name;
    public string? Publisher => Entry.Publisher;
    public bool HasPublisher => !string.IsNullOrEmpty(Entry.Publisher);
    public bool IsUpdater => Entry.IsUpdater;
    public string Command => Entry.Command;
    public bool Locked { get; } = entry.RequiresAdmin && !isAdmin;
    public bool CanToggle => !Locked;
    public ImageSource? Icon { get; } = FileIcon.Get(entry.ExePath);
    public bool HasIcon => Icon is not null;
    public string Initial { get; } = entry.Name.Length > 0 ? entry.Name[..1].ToUpperInvariant() : "?";
    public string StateText => Enabled ? "Inicia com o Windows" : "Desligado";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    private bool _enabled = entry.Enabled;

    partial void OnEnabledChanged(bool value) => owner.ToggleStartup(this, value);
}

public sealed partial class AppItemViewModel(AppxApp app, Action changed) : ObservableObject
{
    public AppxApp App { get; } = app;
    public string Name => App.ShortName;
    public string Detail => App.Caution ?? App.Name;
    public bool Suggested => App.Suggested;
    public bool HasCaution => App.Caution is not null;
    public string Initial { get; } = app.ShortName.Length > 0 ? app.ShortName[..1].ToUpperInvariant() : "?";

    [ObservableProperty] private bool _isSelected;
    partial void OnIsSelectedChanged(bool value) => changed();
}

/// <summary>Tela Sistema: Limpeza, Inicialização e Apps do Windows em três abas.</summary>
public sealed partial class SistemaViewModel : PageViewModel
{
    private static readonly Dictionary<string, string> Subtitles = new()
    {
        ["limpeza"] = "Libere espaço apagando arquivos temporários e lixo acumulado do sistema",
        ["inicializacao"] = "Controle o que abre junto com o Windows. Desligar é seguro e reversível.",
        ["apps"] = "Remova aplicativos pré-instalados que você não usa. Todos podem ser reinstalados pela Microsoft Store.",
    };

    private readonly IUi _ui;
    private readonly Settings _settings = Settings.Load();
    private bool _suppressToggle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLimpeza), nameof(IsInicializacao), nameof(IsApps))]
    private string _tab = "limpeza";

    public bool IsLimpeza => Tab == "limpeza";
    public bool IsInicializacao => Tab == "inicializacao";
    public bool IsApps => Tab == "apps";
    public bool IsAdmin => _ui.IsAdmin;

    // ----- limpeza -----
    public ObservableCollection<CleanItemViewModel> CleanItems { get; } = [];
    [ObservableProperty] private bool _cleanLoading = true;
    [ObservableProperty] private string _recoverable = "–";
    [ObservableProperty] private string _filesFound = "–";
    [ObservableProperty] private string _lastClean = "nunca";
    [ObservableProperty] private string _selectionTitle = "Nenhum item selecionado";
    [ObservableProperty] private string _selectionHint = "Marque o que quer limpar, ou limpe tudo de uma vez";
    [ObservableProperty] private string _cleanLabel = "Limpar Tudo";
    [ObservableProperty] private string _schedule = "off";

    // ----- inicialização -----
    public ObservableCollection<StartupItemViewModel> StartupItems { get; } = [];
    [ObservableProperty] private bool _startupLoading = true;
    [ObservableProperty] private string _startupHeadline = "";
    [ObservableProperty] private string _startupSort = "estado";

    // ----- apps -----
    public ObservableCollection<AppItemViewModel> SuggestedApps { get; } = [];
    public ObservableCollection<AppItemViewModel> OtherApps { get; } = [];
    [ObservableProperty] private bool _appsLoading = true;
    [ObservableProperty] private bool _hasSuggested;
    [ObservableProperty] private string _appsInfo = "";
    [ObservableProperty] private bool _canRemove;

    public SistemaViewModel(IUi ui)
    {
        _ui = ui;
        Title = "Sistema";
        Icon = Icons.Monitor;
        Subtitle = Subtitles[Tab];
        Schedule = _settings.CleanSchedule;
        if (_settings.LastClean is { } d) LastClean = d.ToString("dd/MM/yyyy, HH:mm");
    }

    public override Task OnOpenAsync() => LoadTab();

    public override void OpenSection(string section)
    {
        if (Subtitles.ContainsKey(section)) _ = SelectTab(section);
    }

    [RelayCommand]
    private Task SelectTab(string tab)
    {
        Tab = tab;
        Subtitle = Subtitles[tab];
        Badge = null;
        return LoadTab();
    }

    private Task LoadTab() => Tab switch
    {
        "inicializacao" => LoadStartup(),
        "apps" => LoadApps(),
        _ => LoadClean(),
    };

    // ================= limpeza =================
    private async Task LoadClean()
    {
        CleanLoading = CleanItems.Count == 0;
        var scans = await Task.Run(Cleaner.ScanAll);
        CleanItems.Clear();
        foreach (var s in scans) CleanItems.Add(new CleanItemViewModel(s, _ui.IsAdmin, UpdateCleanSelection));
        CleanLoading = false;
        Recoverable = Formatting.Bytes(CleanItems.Where(i => !i.Locked).Sum(i => i.Bytes));
        FilesFound = CleanItems.Sum(i => i.Files).ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR"));
        UpdateCleanSelection();
    }

    private void UpdateCleanSelection()
    {
        var sel = CleanItems.Where(i => i.IsSelected).ToList();
        SelectionTitle = sel.Count == 0 ? "Nenhum item selecionado" : $"{sel.Count} item(ns) selecionado(s) · {Formatting.Bytes(sel.Sum(i => i.Bytes))}";
        SelectionHint = sel.Count == 0 ? "Marque o que quer limpar, ou limpe tudo de uma vez" : "Arquivos em uso são pulados automaticamente.";
        CleanLabel = sel.Count == 0 ? "Limpar Tudo" : "Limpar selecionados";
    }

    [RelayCommand]
    private async Task Clean()
    {
        var chosen = CleanItems.Where(i => i.IsSelected).ToList();
        // "Limpar Tudo" não inclui a Lixeira: ela só entra se for marcada.
        if (chosen.Count == 0) chosen = CleanItems.Where(i => i.CanSelect && !i.Danger).ToList();
        if (chosen.Count == 0) { _ui.Toast("Nada para limpar."); return; }
        if (chosen.Any(i => i.Danger) && !await _ui.Confirm("Esvaziar a lixeira", "A seleção inclui a Lixeira: os arquivos dela serão apagados em definitivo.", "Limpar", danger: true)) return;

        long freed;
        var ids = chosen.Select(i => i.Target.Id).ToList();
        using (_ui.Busy("Limpando")) freed = await Task.Run(() => Cleaner.Clean(ids));
        _settings.LastClean = DateTime.Now;
        _settings.Save();
        LastClean = _settings.LastClean.Value.ToString("dd/MM/yyyy, HH:mm");
        _ui.Toast($"{Formatting.Bytes(freed)} liberados.");
        await LoadClean();
    }

    [RelayCommand]
    private async Task SetSchedule(string frequency)
    {
        var ids = Cleaner.Targets.Where(t => t.DefaultOn && !t.RecycleBin).Select(t => t.Id).ToList();
        var (ok, error) = await Task.Run(() => Cleaner.Schedule(frequency, ids, Environment.ProcessPath ?? ""));
        if (!ok)
        {
            _ui.Toast(error ?? "Falhou.", true);
            OnPropertyChanged(nameof(Schedule)); // devolve a seleção ao valor que continua valendo
            return;
        }
        Schedule = frequency;
        _settings.CleanSchedule = frequency;
        _settings.CleanScheduleItems = ids;
        _settings.Save();
        _ui.Toast(frequency == "off" ? "Limpeza automática desligada." : $"Limpeza automática {(frequency == "daily" ? "diária" : "semanal")} às 12:00.");
    }

    // ================= inicialização =================
    private async Task LoadStartup()
    {
        StartupLoading = StartupItems.Count == 0;
        var entries = await Task.Run(StartupManager.List);
        _suppressToggle = true;
        StartupItems.Clear();
        var ordered = StartupSort == "estado" ? entries.OrderByDescending(e => e.Enabled).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase) : entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase);
        foreach (var e in ordered) StartupItems.Add(new StartupItemViewModel(e, _ui.IsAdmin, this));
        _suppressToggle = false;
        StartupLoading = false;
        var on = entries.Count(e => e.Enabled);
        StartupHeadline = $"{on} programa(s) abrem junto com o Windows";
        if (IsInicializacao) Badge = $"{entries.Count} programas · {on} ativos";
    }

    [RelayCommand]
    private Task SortStartup(string by)
    {
        StartupSort = by;
        return LoadStartup();
    }

    internal async void ToggleStartup(StartupItemViewModel item, bool enabled)
    {
        if (_suppressToggle) return;
        var (ok, error) = await Task.Run(() => StartupManager.SetEnabled(item.Entry, enabled));
        if (!ok) _ui.Toast(error ?? "Falhou.", true);
        await LoadStartup();
    }

    // ================= apps do Windows =================
    private async Task LoadApps()
    {
        AppsLoading = SuggestedApps.Count + OtherApps.Count == 0;
        var apps = await Task.Run(AppxManager.List);
        SuggestedApps.Clear();
        OtherApps.Clear();
        foreach (var a in apps) (a.Suggested ? SuggestedApps : OtherApps).Add(new AppItemViewModel(a, UpdateAppSelection));
        AppsLoading = false;
        HasSuggested = SuggestedApps.Count > 0;
        if (IsApps) Badge = $"{apps.Count} apps · {SuggestedApps.Count} dispensáveis";
        UpdateAppSelection();
    }

    private IEnumerable<AppItemViewModel> AllApps => SuggestedApps.Concat(OtherApps);

    private void UpdateAppSelection()
    {
        var n = AllApps.Count(a => a.IsSelected);
        CanRemove = n > 0;
        AppsInfo = n > 0 ? $"{n} selecionado(s)" : "Marque os aplicativos que quer remover do seu usuário.";
    }

    [RelayCommand]
    private void MarkSuggested()
    {
        foreach (var a in SuggestedApps) a.IsSelected = true;
    }

    [RelayCommand]
    private async Task RemoveApps()
    {
        var chosen = AllApps.Where(a => a.IsSelected).ToList();
        if (chosen.Count == 0 || !await _ui.Confirm("Remover aplicativos", $"Remover {chosen.Count} aplicativo(s) do seu usuário?", "Remover", danger: true)) return;
        var failed = new List<string>();
        using (var busy = _ui.Busy("Removendo aplicativos"))
        {
            for (var i = 0; i < chosen.Count; i++)
            {
                busy.Set($"{i + 1} de {chosen.Count} — {chosen[i].Name}");
                var full = chosen[i].App.FullName;
                var (ok, error) = await Task.Run(() => AppxManager.Remove(full));
                if (!ok) failed.Add($"{chosen[i].Name}: {error}");
            }
        }
        _ui.Toast($"{chosen.Count - failed.Count} removido(s).{(failed.Count > 0 ? $" Falhou: {failed[0]}" : "")}", failed.Count > 0);
        await LoadApps();
    }
}
