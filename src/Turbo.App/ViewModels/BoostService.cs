using Turbo.Core.Boost;

namespace Turbo.App.ViewModels;

/// <summary>
/// Modo Jogo do app inteiro: um estado só (boost.json) para a tela e para o modo automático,
/// que ativa quando um jogo abre e desativa quando ele fecha, com o Turbo aberto ou minimizado.
/// </summary>
public sealed class BoostService
{
    private readonly IUi _ui;
    private readonly GameMonitor _games;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public GameBoost Boost { get; } = GameBoost.Windows();
    public BoostState State { get; } = BoostState.Load();

    /// <summary>O estado mudou (ativou, desativou ou terminou uma operação).</summary>
    public event Action? Changed;

    public BoostService(IUi ui, GameMonitor games)
    {
        _ui = ui;
        _games = games;
        games.Started += exe => _ = OnStarted(exe);
        games.Stopped += exe => _ = OnStopped(exe);
    }

    /// <summary>Precisa vigiar os jogos: automático ligado, ou ativado por um jogo que ainda não fechou.</summary>
    public bool NeedsWatch => State.AutoActivate || State.AutoGame is not null;

    public bool AutoActivate
    {
        get => State.AutoActivate;
        set { State.AutoActivate = value; State.Save(); }
    }

    private Action<string>? Progress(BusyScope? busy) => busy is null ? null : s => System.Windows.Application.Current.Dispatcher.BeginInvoke(() => busy.Set(s));

    public async Task<BoostReport> Activate(BoostOptions options, BusyScope? busy)
    {
        await _gate.WaitAsync();
        try { return await Task.Run(() => Boost.Activate(options, State, Progress(busy))); }
        finally { _gate.Release(); Changed?.Invoke(); }
    }

    public async Task<IReadOnlyList<string>> Deactivate(BusyScope? busy)
    {
        await _gate.WaitAsync();
        try { return await Task.Run(() => Boost.Deactivate(State, State.Reopen, Progress(busy))); }
        finally { _gate.Release(); Changed?.Invoke(); }
    }

    private async Task OnStarted(string exe)
    {
        if (!State.AutoActivate || State.Active) return;
        await _gate.WaitAsync();
        BoostReport? report;
        try { report = await Task.Run(() => Boost.OnGameStarted(exe, State, _ui.IsAdmin)); }
        finally { _gate.Release(); }
        if (report is null) return;
        Changed?.Invoke();
        _ui.Toast($"Modo Jogo ativado para {_games.Name(exe)}" + (report.Problems.Count > 0 ? ", com avisos: " + string.Join(" ", report.Problems) : "."), report.Problems.Count > 0);
    }

    private async Task OnStopped(string exe)
    {
        if (!State.Active || !string.Equals(State.AutoGame, exe, StringComparison.OrdinalIgnoreCase)) return;
        await _gate.WaitAsync();
        IReadOnlyList<string>? problems;
        try { problems = await Task.Run(() => Boost.OnGameStopped(exe, State)); }
        finally { _gate.Release(); }
        if (problems is null) return;
        Changed?.Invoke();
        _ui.Toast(problems.Count > 0 ? string.Join(" ", problems) : $"{_games.Name(exe)} fechou: Modo Jogo desativado.", problems.Count > 0);
    }

    /// <summary>
    /// Ao abrir o Turbo: se o automático tinha ativado por um jogo que já fechou (o Turbo estava fechado nesse meio-tempo),
    /// desfaz agora em vez de deixar os serviços pausados.
    /// </summary>
    public async Task RecoverAsync()
    {
        if (State is not { Active: true, AutoGame: { } exe }) return;
        if ((await Task.Run(_games.Running)).Contains(exe, StringComparer.OrdinalIgnoreCase)) return;
        await OnStopped(exe);
    }
}
