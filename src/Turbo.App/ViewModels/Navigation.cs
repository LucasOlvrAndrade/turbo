using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Turbo.App.ViewModels;

/// <summary>Linha da barra lateral: um título de grupo ou um item que abre uma tela.</summary>
public abstract class NavEntry : ObservableObject;

public sealed class NavHeader(string title) : NavEntry
{
    public string Title { get; } = title;
}

public sealed partial class NavItem(string id, string title, Geometry icon, Func<PageViewModel> create) : NavEntry
{
    public string Id { get; } = id;
    public string Title { get; } = title;
    public Geometry Icon { get; } = icon;

    /// <summary>Foto no lugar do ícone de traço (caminho do recurso). Nulo na maioria das telas.</summary>
    public string? Picture { get; init; }

    private PageViewModel? _page;

    /// <summary>A tela é criada na primeira visita e reaproveitada depois.</summary>
    public PageViewModel Page => _page ??= create();

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>Base de todas as telas.</summary>
public abstract partial class PageViewModel : ObservableObject
{
    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _subtitle = "";

    /// <summary>Texto do selo à direita do cabeçalho (contagens, estado).</summary>
    [ObservableProperty]
    private string? _badge;

    public Geometry? Icon { get; protected init; }

    /// <summary>Foto no lugar do ícone do cabeçalho (caminho do recurso). Nulo na maioria das telas.</summary>
    public string? Picture { get; protected init; }

    /// <summary>O Painel desenha o próprio topo; as outras telas usam o cabeçalho padrão.</summary>
    public virtual bool ShowHeader => true;

    /// <summary>Chamado toda vez que a tela é aberta.</summary>
    public virtual Task OnOpenAsync() => Task.CompletedTask;

    /// <summary>Abre uma subseção da tela (uma aba, por exemplo). Usado pela verificação por captura.</summary>
    public virtual void OpenSection(string section) { }

    /// <summary>Chamado ao sair da tela (para parar temporizadores, por exemplo).</summary>
    public virtual void OnClose() { }
}

/// <summary>Tela ainda não implementada nesta etapa.</summary>
public sealed class PlaceholderPageViewModel : PageViewModel
{
    public PlaceholderPageViewModel(string title, string subtitle, Geometry icon, string stage)
    {
        Title = title;
        Subtitle = subtitle;
        Icon = icon;
        Stage = stage;
    }

    public string Stage { get; }
}
