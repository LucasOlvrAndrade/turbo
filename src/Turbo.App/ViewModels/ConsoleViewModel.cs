using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Boost;
using Turbo.Core.Games;
using Turbo.Core.Hardware;
using Turbo.Core.Memory;
using Turbo.Core.Tweaks;

namespace Turbo.App.ViewModels;

public sealed partial class ConsoleAppViewModel(ConsoleApp app, bool selected, ConsoleViewModel owner) : ObservableObject
{
    public ConsoleApp App { get; } = app;
    public string Name => App.App.Name;
    public string Detail => App.HasWindow ? "Com janela aberta" : "Em segundo plano, sem janela";
    public string Memory { get; } = Formatting.Bytes(app.App.Memory);
    public ImageSource? Icon { get; } = FileIcon.Get(app.Path);

    [ObservableProperty] private bool _selected = selected;
    partial void OnSelectedChanged(bool value) => owner.Remember(this, value);
}

public sealed partial class ConsoleGameViewModel(Game game, ConsoleViewModel owner)
{
    public string Name => game.Name;
    public string Source => game.Source;
    public ImageSource? Icon { get; } = FileIcon.Get(game.Exe);
    [RelayCommand] private void Play() => owner.Play(game);
}

public sealed partial class ConsoleWindowViewModel(OpenWindow window)
{
    public string Title => window.Title;
    [RelayCommand] private void Show() => WindowList.Show(window.Handle);
}

/// <summary>
/// Tela Modo Console e a tela cheia que fica no lugar da área de trabalho enquanto ele está ativo.
/// </summary>
public sealed partial class ConsoleViewModel : PageViewModel
{
    private readonly IUi _ui;
    private readonly GameMonitor _games;
    private readonly BoostService _boost;
    private readonly UserLauncher _launcher = new();
    private readonly ConsoleMode _mode;
    private readonly ConsoleState _state = ConsoleState.Load();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private ConsoleWindow? _window;
    private bool _mine;

    public ObservableCollection<ConsoleAppViewModel> Apps { get; } = [];
    public ObservableCollection<ConsoleGameViewModel> Games { get; } = [];
    public ObservableCollection<ConsoleWindowViewModel> Windows { get; } = [];

    [ObservableProperty] private bool _noApps;
    [ObservableProperty] private bool _noGames;
    [ObservableProperty] private string _kept = "";
    [ObservableProperty] private string _selection = "";
    [ObservableProperty] private string _ram = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Ready))] private bool _working;

    public bool Ready => !Working;

    public bool PauseServices { get => _state.PauseServices; set { _state.PauseServices = value; _state.Save(); } }
    public bool Reopen { get => _state.Reopen; set { _state.Reopen = value; _state.Save(); } }

    public ConsoleViewModel(IUi ui, GameMonitor games, BoostService boost)
    {
        _ui = ui;
        _games = games;
        _boost = boost;
        _mode = new ConsoleMode(new WindowsConsoleSystem(_launcher), new ProcessRunner());
        Title = "Modo Console";
        Subtitle = "O PC vira um videogame: só os jogos na tela e o máximo de RAM para eles";
        Icon = Icons.Gamepad;
        _timer.Tick += async (_, _) => await Watch();
        if (_state.Active) _ = Task.Run(RecoverOnStart);
    }

    public override Task OnOpenAsync() => Load();

    private IReadOnlyList<ConsoleApp> Read()
    {
        using var me = Process.GetCurrentProcess();
        var snap = AppMemory.Snapshot();
        var paths = new Dictionary<string, string?>();
        var apps = AppMemory.Group(snap, me.SessionId, _ => 0,
            name => snap.FirstOrDefault(p => p.Name == name) is { } p ? AppMemory.Describe(AppMemory.ImagePath(p.Pid)) : null, AppMemory.SuspendedKeys());
        return ConsoleMode.Classify(apps, AppMemory.ImagePath, BackgroundServices.CompanyOf, WindowList.Read().Select(w => w.Pid).ToHashSet(),
            _games.Running(), Environment.GetFolderPath(Environment.SpecialFolder.Windows));
    }

    [RelayCommand]
    private async Task Load()
    {
        var list = await Task.Run(Read);
        Apps.Clear();
        foreach (var a in list.Where(a => a.Keep is null).OrderByDescending(a => a.App.Memory))
            Apps.Add(new(a, _state.Choices.GetValueOrDefault(a.App.Key, a.Suggested), this));
        NoApps = Apps.Count == 0;
        var kept = list.Where(a => a.Keep is not null).Select(a => a.App.Name).Distinct().ToList();
        Kept = "Sempre ficam abertos: launchers, antivírus, anti-cheat, drivers e acesso remoto" + (kept.Count > 0 ? $" (agora: {string.Join(", ", kept)})." : ".");
        LoadGames();
        Count();
    }

    private void LoadGames()
    {
        Games.Clear();
        foreach (var g in _games.Games) Games.Add(new(g, this));
        NoGames = Games.Count == 0;
    }

    internal void Remember(ConsoleAppViewModel app, bool close)
    {
        _state.Choices[app.App.App.Key] = close;
        _state.Save();
        Count();
    }

    private void Count()
    {
        var chosen = Apps.Where(a => a.Selected).ToList();
        Selection = chosen.Count == 0 ? "Nenhum app será fechado." : $"{(chosen.Count == 1 ? "1 app será fechado" : $"{chosen.Count} apps serão fechados")}, usando {Formatting.Bytes(chosen.Sum(a => a.App.App.Memory))}.";
    }

    private static long InUse() => AppMemory.Overview(AppMemory.Snapshot())?.InUse ?? 0;

    [RelayCommand]
    private async Task Enter()
    {
        if (Working || _state.Active) return;
        if (!_ui.IsAdmin) { _ui.Toast("Abra o Turbo como administrador para usar o Modo Console.", true); return; }
        if (_boost.State.Active) { _ui.Toast("Desative o Modo Jogo antes: os dois mexem nos mesmos serviços.", true); return; }
        if (AppMemory.SuspendedKeys().Count > 0) { _ui.Toast("Retome os apps suspensos na tela Memória antes de entrar.", true); return; }
        await Load(); // a lista pode ter mudado desde que a tela abriu
        var close = Apps.Where(a => a.Selected).Select(a => a.App).ToList();
        if (!await _ui.Confirm("Entrar no Modo Console",
                (close.Count > 0 ? "Vão fechar: " + string.Join(", ", close.Select(a => a.App.Name)) + ".\n\n" : "") +
                "Salve seu trabalho antes. A barra de tarefas e o menu Iniciar somem até você sair; Ctrl+Alt+Home traz esta tela de volta durante o jogo.\n\n" +
                "Se você está neste PC por acesso remoto, espere para usar quando estiver na frente dele. Se algo der errado, reiniciar o PC traz tudo de volta.", "Entrar", danger: true)) return;

        Working = true;
        _mine = true;
        Message = "";
        Windows.Clear();
        _window = new ConsoleWindow { DataContext = this };
        _window.Show();
        var problems = await Task.Run(() =>
        {
            _state.Before = InUse();
            var p = _mode.Enter(close, _state, StartGuard, s => Post(() => Message = s + "…"));
            // O que ficou devolve a RAM que não está usando.
            AutoMemory.Run(new AutoMemorySettings(), _games.Running());
            return p;
        });
        Application.Current.MainWindow?.Hide();
        Working = false;
        Message = string.Join(" ", problems);
        _window.Activate();
        _timer.Start();
        await Watch();
    }

    private static void Post(Action action) => Application.Current.Dispatcher.BeginInvoke(action);

    /// <summary>O vigia é outro processo do Turbo: se este fechar à força, ele traz a área de trabalho de volta.</summary>
    private static bool StartGuard()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, $"--console-guard {Environment.ProcessId}") { UseShellExecute = false });
            return p is not null && !p.WaitForExit(1000);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }

    /// <summary>Corpo do processo vigia.</summary>
    public static void Guard(int parent)
    {
        AppMemory.TrimSelf();
        try
        {
            using var p = Process.GetProcessById(parent);
            while (!p.WaitForExit(2000))
                if (!ConsoleState.Load().Active) return; // saiu normalmente
        }
        catch (ArgumentException) { } // já tinha fechado
        var state = ConsoleState.Load();
        if (!state.Active) return;
        using var launcher = new UserLauncher();
        new ConsoleMode(new WindowsConsoleSystem(launcher), new ProcessRunner()).Exit(state, reopen: false);
    }

    private async Task Watch()
    {
        var (used, windows) = await Task.Run(() => (InUse(), WindowList.Read()));
        Ram = $"{Formatting.Bytes(_state.Before)} antes → {Formatting.Bytes(used)} agora";
        Windows.Clear();
        foreach (var w in windows.Where(w => w.Pid != Environment.ProcessId)) Windows.Add(new(w));
    }

    internal void Play(Game game)
    {
        // Sem a identidade do usuário comum, é melhor não abrir do que abrir o jogo como administrador.
        var ok = game.Launch is { } l ? l.IsUri ? _launcher.OpenUri(l.File) : _launcher.Start(l.File, l.Args)
            : game.Exe is not null && _launcher.Start(game.Exe);
        Message = ok ? $"Abrindo {game.Name}… Pode demorar enquanto o launcher carrega." : $"Não foi possível abrir {game.Name}. Abra pelo launcher, em Janelas abertas.";
    }

    [RelayCommand]
    private void TaskManager()
    {
        try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "taskmgr.exe")) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { Message = "Não foi possível abrir o Gerenciador de Tarefas."; }
    }

    [RelayCommand]
    private async Task Leave()
    {
        if (Working || !_state.Active) return;
        Working = true;
        _timer.Stop();
        Message = "Voltando ao Windows…";
        var after = await Task.Run(InUse);
        var before = _state.Before;
        var problems = await Task.Run(() => _mode.Exit(_state, _state.Reopen, s => Post(() => Message = s + "…")));
        Working = false;
        Application.Current.MainWindow?.Show();
        Application.Current.MainWindow?.Activate();
        _window?.CloseForReal();
        _window = null;
        _ui.Toast(problems.Count > 0 ? string.Join(" ", problems) : $"De volta ao Windows. O Modo Console estava usando {Formatting.Bytes(after)}, contra {Formatting.Bytes(before)} antes.", problems.Count > 0);
        await Load();
    }

    /// <summary>Ao fechar o Turbo com o Modo Console ativo: traz o Windows de volta antes de sair.</summary>
    public void UndoOnExit()
    {
        if (_mine && _state.Active) _mode.Exit(_state, reopen: false);
    }

    private static bool Alone()
    {
        using var me = Process.GetCurrentProcess();
        var all = Process.GetProcessesByName(me.ProcessName);
        foreach (var p in all) p.Dispose();
        return all.Length == 1;
    }

    /// <summary>
    /// Ao abrir: desfaz o que um fechamento à força deixou. Se houver outro Turbo aberto (o dono do Modo Console ou o vigia),
    /// é ele quem desfaz; este só espera.
    /// </summary>
    private void RecoverOnStart()
    {
        while (ConsoleState.Load() is { Active: true } saved)
        {
            if (Alone()) { _mode.Exit(saved, reopen: false); break; }
            Thread.Sleep(2000);
        }
        _state.Active = false;
    }
}
