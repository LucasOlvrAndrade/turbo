using System.Collections.ObjectModel;
using System.Security.Principal;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;

namespace Turbo.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    public ObservableCollection<NavEntry> Entries { get; } = [];

    [ObservableProperty]
    private PageViewModel? _current;

    public bool IsAdmin { get; } = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public string AdminLabel => IsAdmin ? "Administrador" : "Usuário padrão";

    public MainViewModel()
    {
        static PageViewModel Soon(string title, string subtitle, System.Windows.Media.Geometry icon, string stage) =>
            new PlaceholderPageViewModel(title, subtitle, icon, stage);

        Entries.Add(new NavHeader("GERAL"));
        Entries.Add(new NavItem("painel", "Painel", Icons.Home, () => Soon("Painel", "Uso em tempo real e resumo do computador", Icons.Home, "Etapa 2")));
        Entries.Add(new NavHeader("DESEMPENHO"));
        Entries.Add(new NavItem("otimizacoes", "Otimizações", Icons.Bolt, () => Soon("Otimizações", "Otimize seu sistema com os ajustes disponíveis", Icons.Bolt, "Etapa 3")));
        Entries.Add(new NavItem("jogos", "Jogos", Icons.Gamepad, () => Soon("Jogos", "Perfis prontos para cada jogo instalado", Icons.Gamepad, "Etapa 9")));
        Entries.Add(new NavItem("bios", "BIOS", Icons.Chip, () => Soon("BIOS", "Análise do hardware e passo a passo do que ajustar", Icons.Chip, "Etapa 8")));
        Entries.Add(new NavItem("sistema", "Sistema", Icons.Monitor, () => Soon("Sistema", "Limpeza, inicialização e aplicativos do Windows", Icons.Monitor, "Etapa 5")));
        Entries.Add(new NavHeader("SEGURANÇA"));
        Entries.Add(new NavItem("backups", "Backups", Icons.History, () => Soon("Backups", "Tudo o que o Turbo alterou e como voltar atrás", Icons.History, "Etapa 4")));
        Entries.Add(new NavHeader("FERRAMENTAS"));
        Entries.Add(new NavItem("essenciais", "Apps Essenciais", Icons.Download, () => Soon("Apps Essenciais", "Instale seus aplicativos essenciais em poucos cliques", Icons.Download, "Etapa 6")));
        Entries.Add(new NavItem("drivers", "Drivers", Icons.Card, () => Soon("Drivers", "Todos os componentes do PC e o driver oficial de cada um", Icons.Card, "Etapa 7")));
        Entries.Add(new NavItem("formatar", "Formatar Windows", Icons.Windows, () => Soon("Formatar Windows", "Grava o pendrive e instala o Windows já configurado", Icons.Windows, "Etapa 10")));
    }

    [RelayCommand]
    private void Open(NavItem item)
    {
        if (ReferenceEquals(Current, item.Page)) return;
        Current?.OnClose();
        foreach (var n in Entries.OfType<NavItem>()) n.IsSelected = ReferenceEquals(n, item);
        Current = item.Page;
        _ = Current.OnOpenAsync();
    }

    public void Navigate(string id)
    {
        var item = Entries.OfType<NavItem>().FirstOrDefault(n => n.Id == id) ?? Entries.OfType<NavItem>().First();
        Open(item);
    }
}
