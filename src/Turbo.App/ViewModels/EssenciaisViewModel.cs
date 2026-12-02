using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Apps;

namespace Turbo.App.ViewModels;

public sealed partial class EssentialItemViewModel(EssentialApp app, IUi ui) : ObservableObject
{
    public EssentialApp App { get; } = app;
    public string Name => App.Name;
    public string Initial { get; } = app.Name.TrimStart('.')[..1].ToUpperInvariant();

    [ObservableProperty] private string _line = app.Description;
    [ObservableProperty] private string _button = "Instalar";
    [ObservableProperty] private bool _canInstall = true;

    [RelayCommand]
    private async Task Install()
    {
        CanInstall = false;
        Button = "Instalando…";
        Line = "Preparando o instalador…";
        var dispatcher = Application.Current.Dispatcher;
        var (ok, already, error) = await Task.Run(() => Essentials.Install(App.Id, text => dispatcher.BeginInvoke(() => Line = text)));
        if (ok)
        {
            Button = "Instalado";
            Line = already ? "Já estava instalado e atualizado." : "Instalação concluída.";
        }
        else
        {
            Button = "Tentar de novo";
            CanInstall = true;
            Line = error ?? "Falhou.";
            ui.Toast($"{Name}: {Line}", true);
        }
    }
}

public sealed record EssentialGroupViewModel(string Name, Geometry Icon, IReadOnlyList<EssentialItemViewModel> Items);

public sealed partial class EssenciaisViewModel : PageViewModel
{
    private static readonly Dictionary<string, Geometry> GroupIcons = new()
    {
        ["Jogos"] = Icons.Gamepad, ["Comunicação"] = Icons.Grid, ["Navegadores"] = Icons.Search,
        ["Dependências"] = Icons.Files, ["Monitoramento"] = Icons.Chip, ["Utilitários"] = Icons.Download,
    };

    // Os itens vivem enquanto o app estiver aberto, para o estado "Instalado" não sumir ao trocar de tela.
    private readonly List<EssentialItemViewModel> _all;

    public ObservableCollection<EssentialGroupViewModel> Groups { get; } = [];

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _empty;

    public EssenciaisViewModel(IUi ui)
    {
        Title = "Apps Essenciais";
        Subtitle = "Instale seus aplicativos essenciais em poucos cliques.";
        Icon = Icons.Download;
        _all = [.. Essentials.Apps.Select(a => new EssentialItemViewModel(a, ui))];
        Badge = $"{_all.Count} apps no catálogo";
        Rebuild();
    }

    partial void OnSearchChanged(string value) => Rebuild();

    private void Rebuild()
    {
        var q = Search.Trim();
        Groups.Clear();
        foreach (var g in _all.GroupBy(i => i.App.Group))
        {
            var items = g.Where(i => q.Length == 0 || i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || i.App.Description.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
            if (items.Count > 0) Groups.Add(new EssentialGroupViewModel(g.Key.ToUpperInvariant(), GroupIcons.GetValueOrDefault(g.Key, Icons.Download), items));
        }
        Empty = Groups.Count == 0;
    }
}
