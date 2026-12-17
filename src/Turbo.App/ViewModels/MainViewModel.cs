using System.Collections.ObjectModel;
using System.Security.Principal;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Tweaks;

namespace Turbo.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IUi
{
    public ObservableCollection<NavEntry> Entries { get; } = [];
    public ToastList Toasts { get; } = [];

    [ObservableProperty]
    private PageViewModel? _current;

    [ObservableProperty]
    private DialogViewModel? _dialog;

    public bool IsAdmin { get; } = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public string AdminLabel => IsAdmin ? "Administrador" : "Usuário padrão";

    /// <summary>Um único motor de ajustes para todas as telas.</summary>
    public TweakEngine Engine { get; } = new(TweakContext.Windows(), new TweakStore());

    /// <summary>Gravação de FPS (manual e automática), ativa enquanto o Turbo estiver aberto.</summary>
    public FpsService Fps { get; }

    /// <summary>Jogos abertos e fechados, para os modos automáticos.</summary>
    public GameMonitor Games { get; } = new();

    /// <summary>Modo Jogo (manual e automático), ativo enquanto o Turbo estiver aberto.</summary>
    public BoostService Boost { get; }

    /// <summary>Liberação automática de memória, ativa enquanto o Turbo estiver aberto.</summary>
    public AutoMemoryService AutoMemory { get; }

    /// <summary>RAM Inteligente, ativa enquanto o Turbo estiver aberto.</summary>
    public SmartMemoryService SmartMemory { get; }

    /// <summary>Modo Console. Criado já na abertura, para desfazer o que um fechamento à força tenha deixado.</summary>
    public ConsoleViewModel Console { get; }

    public MainViewModel()
    {
        Fps = new FpsService(this, Engine, Games);
        // apps suspensos na tela Memória só ficam assim com o Turbo aberto: se ele foi fechado à força, retoma
        _ = Task.Run(Turbo.Core.Memory.AppMemory.ResumeAll);
        Boost = new BoostService(this, Games);
        AutoMemory = new AutoMemoryService(this, Games);
        SmartMemory = new SmartMemoryService(this, Games, AutoMemory);
        Console = new ConsoleViewModel(this, Games, Boost);
        Games.Needed = () => Fps.Auto || Boost.NeedsWatch;
        Entries.Add(new NavHeader("GERAL"));
        Entries.Add(new NavItem("painel", "Painel", Icons.Home, () => new PainelViewModel(this, Engine)));
        Entries.Add(new NavHeader("DESEMPENHO"));
        Entries.Add(new NavItem("otimizacoes", "Otimizações", Icons.Bolt, () => new OtimizacoesViewModel(this, Engine)));
        Entries.Add(new NavItem("debloat", DebloatViewModel.Name, Icons.Broom, () => new DebloatViewModel(this, Engine)) { Picture = DebloatViewModel.Photo });
        Entries.Add(new NavItem("modojogo", "Modo Jogo", Icons.Rocket, () => new ModoJogoViewModel(this, Boost)));
        Entries.Add(new NavItem("console", "Modo Console", Icons.Play, () => Console));
        Entries.Add(new NavItem("memoria", "Memória", Icons.Ram, () => new MemoriaViewModel(this, AutoMemory, SmartMemory)));
        Entries.Add(new NavItem("ramwindows", "RAM do Windows", Icons.Pulse, () => new RamWindowsViewModel(this, Engine)));
        Entries.Add(new NavItem("jogos", "Jogos", Icons.Gamepad, () => new JogosViewModel(this, Engine)));
        Entries.Add(new NavItem("rede", "Rede", Icons.Globe, () => new RedeViewModel(this, Engine)));
        Entries.Add(new NavItem("conexao", "Conexão", Icons.Wifi, () => new ConexaoViewModel(this, Engine, Boost)));
        Entries.Add(new NavItem("medicao", "Medição", Icons.Gauge, () => new MedicaoViewModel(this, Engine, Fps)));
        Entries.Add(new NavItem("bios", "BIOS", Icons.Chip, () => new BiosViewModel(this)));
        Entries.Add(new NavItem("sistema", "Sistema", Icons.Monitor, () => new SistemaViewModel(this)));
        Entries.Add(new NavHeader("SEGURANÇA"));
        Entries.Add(new NavItem("backups", "Backups", Icons.History, () => new BackupsViewModel(this, Engine)));
        Entries.Add(new NavHeader("FERRAMENTAS"));
        Entries.Add(new NavItem("essenciais", "Apps Essenciais", Icons.Download, () => new EssenciaisViewModel(this)));
        Entries.Add(new NavItem("drivers", "Drivers", Icons.Card, () => new DriversViewModel(this)));
        Entries.Add(new NavItem("formatar", "Formatar Windows", Icons.Windows, () => new FormatarViewModel(this)));

        // O DNS também passa pelo motor, para ter backup e aparecer em Backups.
        Engine.Register(Turbo.Core.Net.DnsProviders.Tweaks);
        Engine.Register(Turbo.Core.Debloat.DebloatCatalog.Tweaks);
        Engine.Register(Turbo.Core.Memory.BackgroundServices.Restore(Engine.AppliedIds, new WindowsRegistry()));

        // Os ajustes por jogo precisam existir no motor desde o início, para aparecerem em Backups antes de a tela Jogos ser aberta.
        // Os modos automáticos (FPS e Modo Jogo) usam a mesma lista de jogos.
        _ = Task.Run(() =>
        {
            var games = Turbo.Core.Games.GameLibrary.Detect();
            Engine.Register(games.SelectMany(Turbo.Core.Games.GameLibrary.Tweaks));
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                Games.SetGames(games);
                _ = Boost.RecoverAsync();
            });
        });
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

    // ----- IUi -----
    public async Task<bool> Confirm(string title, string text, string ok = "Continuar", bool danger = false)
    {
        var dialog = new DialogViewModel { Title = title, Text = text, OkLabel = ok, Danger = danger };
        Dialog = dialog;
        var result = await dialog.Result;
        if (ReferenceEquals(Dialog, dialog)) Dialog = null;
        return result;
    }

    public void Toast(string message, bool bad = false) => Toasts.Show(message, bad);

    public BusyScope Busy(string title)
    {
        var dialog = new DialogViewModel { Title = title, IsBusy = true };
        Dialog = dialog;
        return new BusyScope(dialog, () => { if (ReferenceEquals(Dialog, dialog)) Dialog = null; });
    }
}
