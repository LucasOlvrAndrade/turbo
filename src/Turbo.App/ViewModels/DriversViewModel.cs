using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Drivers;

namespace Turbo.App.ViewModels;

public sealed partial class DriverItemViewModel(DriverDevice device, DriversViewModel owner) : ObservableObject
{
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    public DriverDevice Device { get; } = device;

    /// <summary>Nome do componente; depois da pesquisa, o nome real de dispositivos que o Windows não reconheceu.</summary>
    [ObservableProperty] private string _name = device.Name;

    public string Line { get; } = string.Join("  ·  ", new[]
    {
        device.Maker ?? device.Provider,
        device.Friendly ?? device.Version,
        device.Months is null ? null : device.Date!.Value.ToString("MMM/yyyy", Br),
    }.Where(s => !string.IsNullOrEmpty(s)));

    public bool HasLine => Line.Length > 0;
    public string? Note { get; } = device.State == DriverState.Ok ? null : device.What ?? device.Note;
    public bool HasNote => Note is not null;
    public bool NeedsAttention => Device.State is DriverState.Missing or DriverState.Generic or DriverState.Old || Kind == "update";

    /// <summary>"missing", "generic", "old", "disabled", "ok" ou "update" (em dia, mas há versão mais nova).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText))]
    private string _kind = device.State.ToString().ToLowerInvariant();

    public string StateText => Kind switch
    {
        "missing" => "SEM DRIVER", "generic" => "GENÉRICO", "old" => "ANTIGO", "disabled" => "DESATIVADO", "update" => "ATUALIZAÇÃO", _ => "EM DIA",
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAction), nameof(ActionLabel), nameof(SourceLine), nameof(HasSourceLine))]
    private DriverSource? _source;

    public bool HasAction => Source?.Url is not null;
    public string ActionLabel => Source is { Direct: true } ? "Baixar" : "Abrir página";
    public string? SourceLine => Source is null ? null
        : Source.Kind == SourceKind.OemOnly ? Source.Title
        : string.Join("  ·  ", new[] { Source.Title, Source.Version, Source.Mb > 0 ? $"{Source.Mb:0.#} MB" : null }.Where(s => !string.IsNullOrEmpty(s)));
    public bool HasSourceLine => SourceLine is not null;

    [RelayCommand] private void Open() => owner.OpenUrl(Source?.Url);
}

public sealed record DriverGroupViewModel(string Name, Geometry Icon, IReadOnlyList<DriverItemViewModel> Items);

public sealed record DriverExtraViewModel(DriverSource Source, DriversViewModel Owner)
{
    public string Title => Source.Title;
    public string Line => string.Join("  ·  ", new[] { Source.Category, Source.Version, Source.Mb > 0 ? $"{Source.Mb:0.#} MB" : null }.Where(s => !string.IsNullOrEmpty(s)));
    public IRelayCommand OpenCommand => new RelayCommand(() => Owner.OpenUrl(Source.Url));
}

/// <summary>Tela Drivers: inventário de todos os componentes e pesquisa do driver oficial nos fabricantes.</summary>
public sealed partial class DriversViewModel : PageViewModel
{
    private static readonly Dictionary<string, Geometry> GroupIcons = new()
    {
        ["video"] = Icons.Card, ["chipset"] = Icons.Chip, ["audio"] = Icons.Play, ["rede"] = Icons.Grid, ["bluetooth"] = Icons.Grid,
        ["disco"] = Icons.Disk, ["usb"] = Icons.Bolt, ["perifericos"] = Icons.Monitor, ["outros"] = Icons.Files,
    };

    private readonly IUi _ui;
    private DriverReport? _report;
    private List<(string Id, string Name, List<DriverItemViewModel> Items)> _all = [];

    public ObservableCollection<DriverGroupViewModel> Groups { get; } = [];
    public ObservableCollection<DriverExtraViewModel> Extras { get; } = [];

    [ObservableProperty] private bool _loading = true;
    [ObservableProperty] private string _machine = "Lendo os componentes…";
    [ObservableProperty] private string _board = "";
    [ObservableProperty] private int _missing;
    [ObservableProperty] private int _generic;
    [ObservableProperty] private int _old;
    [ObservableProperty] private int _ok;
    [ObservableProperty] private bool _searching;
    [ObservableProperty] private string _searchLabel = "Pesquisar drivers oficiais";
    [ObservableProperty] private string _status = "A pesquisa consulta o fabricante do PC e de cada chip. Nada é baixado ou instalado sem você clicar.";
    [ObservableProperty] private bool _hasExtras;
    [ObservableProperty] private bool _empty;
    [ObservableProperty] private string? _supportName;
    [ObservableProperty] private string _filter = "todos";

    public bool HasSupport => SupportName is not null;
    partial void OnSupportNameChanged(string? value) => OnPropertyChanged(nameof(HasSupport));

    public DriversViewModel(IUi ui)
    {
        _ui = ui;
        Title = "Drivers";
        Subtitle = "Todos os componentes do PC e o driver oficial de cada um";
        Icon = Icons.Card;
    }

    public override async Task OnOpenAsync()
    {
        if (_report is not null) return;
        await Load();
    }

    public override void OpenSection(string section)
    {
        if (section == "buscar") _ = LoadThenSearch();
    }

    private async Task LoadThenSearch()
    {
        while (Loading) await Task.Delay(100);
        await Search();
    }

    [RelayCommand]
    private async Task Load()
    {
        Loading = true;
        var report = await Task.Run(DriverInventory.Read);
        _report = report;
        _all = [.. report.Groups.Select(g => (g.Id, g.Name, g.Devices.Select(d => new DriverItemViewModel(d, this)).ToList()))];
        Machine = report.Machine.Model.Length > 0 ? report.Machine.Model : "Este computador";
        Board = report.Machine.Board;
        SupportName = report.Machine.SupportName;
        Extras.Clear();
        HasExtras = false;
        SearchLabel = "Pesquisar drivers oficiais";
        Loading = false;
        Rebuild();
    }

    private void Rebuild()
    {
        Groups.Clear();
        foreach (var (id, name, items) in _all)
        {
            var shown = Filter == "atencao" ? items.Where(i => i.NeedsAttention).ToList() : items;
            if (shown.Count > 0) Groups.Add(new DriverGroupViewModel(name.ToUpperInvariant(), GroupIcons.GetValueOrDefault(id, Icons.Chip), shown));
        }
        var every = _all.SelectMany(g => g.Items).ToList();
        Missing = every.Count(i => i.Kind == "missing");
        Generic = every.Count(i => i.Kind == "generic");
        Old = every.Count(i => i.Kind is "old" or "update");
        Ok = every.Count(i => i.Kind is "ok" or "disabled");
        Empty = !Loading && Groups.Count == 0;
        Badge = Loading ? null : $"{every.Count} componentes · {Missing + Generic + Old} pedem atenção";
    }

    [RelayCommand]
    private void SetFilter(string filter)
    {
        Filter = filter;
        Rebuild();
    }

    [RelayCommand]
    private async Task Search()
    {
        if (_report is null || Searching) return;
        Searching = true;
        SearchLabel = "Pesquisando…";
        Status = "Consultando o catálogo do fabricante do PC e as páginas oficiais de cada chip…";
        try
        {
            var report = _report;
            var result = await Task.Run(() => DriverSources.Search(report, Environment.OSVersion.Version.Build));
            foreach (var item in _all.SelectMany(g => g.Items))
            {
                item.Source = result.Best.GetValueOrDefault(item.Device.Id);
                if (item.Device.State == DriverState.Ok && item.Source is { Newer: true }) item.Kind = "update";
                // Dispositivo que o Windows não reconheceu ganha o nome real pela base de IDs PCI.
                if (item.Device.State == DriverState.Missing && result.Names.GetValueOrDefault(item.Device.Id) is { Device: { } real })
                    item.Name = $"{real} ({item.Device.Name})";
            }
            Extras.Clear();
            foreach (var e in result.Extras.OrderBy(e => e.Category).ThenBy(e => e.Title)) Extras.Add(new DriverExtraViewModel(e, this));
            HasExtras = Extras.Count > 0;
            var downloads = result.Best.Values.Count(s => s.Direct);
            var pages = result.Best.Count - downloads;
            Status = result.Best.Count == 0
                ? "Nenhum driver mais novo encontrado nas fontes oficiais."
                : $"{downloads} download(s) direto(s) e {pages} página(s) oficial(is) encontrados.";
            if (result.Notes.Count > 0) Status += " " + string.Join(" ", result.Notes);
            SearchLabel = "Pesquisar de novo";
            Rebuild();
        }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or System.IO.IOException)
        {
            Status = "Não foi possível consultar as fontes. Verifique a internet e tente de novo.";
            SearchLabel = "Tentar de novo";
            _ui.Toast(Status, true);
        }
        finally { Searching = false; }
    }

    [RelayCommand]
    private void OpenSupport() => OpenUrl(_report?.Machine.SupportUrl);

    /// <summary>Abre o link no navegador padrão, apenas se for de um fabricante conhecido.</summary>
    internal void OpenUrl(string? url)
    {
        if (!DriverSources.IsAllowed(url))
        {
            _ui.Toast("Link fora da lista de fabricantes confiáveis: não foi aberto.", true);
            return;
        }
        try { Process.Start(new ProcessStartInfo(url!) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { _ui.Toast("Não foi possível abrir o navegador.", true); }
    }
}
