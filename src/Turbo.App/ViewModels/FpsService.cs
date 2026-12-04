using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Turbo.Core.Boost;
using Turbo.Core.Fps;
using Turbo.Core.Games;
using Turbo.Core.Tweaks;

namespace Turbo.App.ViewModels;

/// <summary>
/// Gravação de FPS do app inteiro: vive enquanto o Turbo estiver aberto, para o modo automático
/// funcionar com qualquer tela aberta ou com a janela minimizada.
/// </summary>
public sealed partial class FpsService : ObservableObject
{
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    private readonly IUi _ui;
    private readonly TweakEngine _engine;
    private readonly FpsRecorder _recorder = new();
    private readonly FpsAutoTrigger _trigger = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Dictionary<string, string> _games = new(StringComparer.OrdinalIgnoreCase); // exe → nome
    private int _ticks;
    private bool _auto;
    private bool _scanning;

    public FpsHistory History { get; } = FpsHistory.Load();

    /// <summary>Uma sessão nova foi salva ou apagada.</summary>
    public event Action? Changed;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Idle))] private bool _recording;
    [ObservableProperty] private string _status = "";

    public bool Idle => !Recording;

    public FpsService(IUi ui, TweakEngine engine)
    {
        _ui = ui;
        _engine = engine;
        _auto = History.Auto;
        _timer.Tick += (_, _) => _ = Tick();
        _timer.Start();
    }

    public bool Auto
    {
        get => _auto;
        set
        {
            if (!SetProperty(ref _auto, value)) return;
            History.Auto = value;
            History.Save();
        }
    }

    public bool HasGames => _games.Count > 0;

    /// <summary>Jogos conhecidos (da tela Jogos), por nome de executável.</summary>
    public void SetGames(IEnumerable<Game> games)
    {
        _games = games.Where(g => g.Exe is not null)
            .GroupBy(g => Path.GetFileName(g.Exe!), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
        OnPropertyChanged(nameof(HasGames));
    }

    private IReadOnlyList<string> RunningGames()
    {
        var names = Process.GetProcesses().Select(p =>
        {
            using (p)
                try { return p.ProcessName + ".exe"; }
                catch (InvalidOperationException) { return ""; } // terminou enquanto lia
        }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. _games.Keys.Where(names.Contains)];
    }

    private async Task Tick()
    {
        if (Recording && _recorder.Since is { } since)
        {
            var t = DateTime.Now - since;
            Status = $"Gravando {Name(_recorder.Exe)} · {(int)t.TotalMinutes}:{t.Seconds:00}";
        }
        // A cada 3 s, procura jogos abertos (só com o modo automático ligado).
        if (++_ticks % 3 != 0 || !Auto || _scanning || _games.Count == 0) return;
        _scanning = true;
        try
        {
            var running = await Task.Run(RunningGames);
            if (_trigger.Tick(running, Recording) is { } exe) _ = Record(exe, null, auto: true);
        }
        finally { _scanning = false; }
    }

    private string Name(string? exe) => exe is not null && _games.TryGetValue(exe, out var n) ? n : exe ?? "";

    /// <summary>Grava o primeiro jogo conhecido que estiver aberto. Devolve falso (com aviso) se nenhum estiver.</summary>
    public async Task<bool> RecordRunning(int seconds)
    {
        if (Recording) return false;
        var running = await Task.Run(RunningGames);
        if (running.Count == 0)
        {
            _ui.Toast(_games.Count == 0
                ? "Nenhum jogo encontrado na tela Jogos. O Turbo grava os jogos da Steam, Epic e Riot."
                : "Abra o jogo primeiro e entre numa partida; depois volte aqui e clique em Gravar.", true);
            return false;
        }
        _ = Record(running[0], seconds, auto: false);
        return true;
    }

    private async Task Record(string exe, int? seconds, bool auto)
    {
        if (Recording) return;
        try { _recorder.Start(exe, seconds); }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _ui.Toast($"Não foi possível gravar o FPS: {e.Message}", true);
            return;
        }
        Recording = true;
        Status = $"Gravando {Name(exe)}";
        if (!auto) _ui.Toast($"Gravando {Name(exe)} por {seconds} s. Volte para o jogo.");
        try { await _recorder.WaitAsync(); }
        finally { Recording = false; Status = ""; }
        await Finish(exe, auto);
    }

    public void Stop() => _recorder.Stop();

    private async Task Finish(string exe, bool auto)
    {
        var denied = _recorder.Denied;
        FpsStats? stats;
        try { stats = await Task.Run(_recorder.Collect); }
        catch (Exception e) when (e is IOException or InvalidDataException) { _ui.Toast($"A gravação não pôde ser lida: {e.Message}", true); return; }

        if (denied) { _ui.Toast("Gravar FPS exige abrir o Turbo como administrador.", true); return; }
        if (stats is null)
        {
            if (!auto) _ui.Toast($"{Name(exe)} quase não desenhou quadros (estava em menu, minimizado ou carregando). Grave de novo durante a partida.", true);
            return;
        }
        var (tweaks, boost) = await Task.Run(() =>
            (_engine.GetAllStatus().Where(s => s.Active).Select(s => s.Tweak.Id).ToList(), BoostState.Load().Active));
        History.Add(new FpsSession { Game = Name(exe), Exe = exe, At = DateTime.Now, Stats = stats, Tweaks = tweaks, Boost = boost, Auto = auto });
        History.Save();
        Changed?.Invoke();
        _ui.Toast($"FPS de {Name(exe)}: {stats.Average.ToString("0", Br)} médio, {stats.Low1.ToString("0", Br)} no 1% mais baixo.");
    }

    public void Delete(FpsSession s)
    {
        History.Sessions.RemoveAll(x => x.Id == s.Id);
        History.Save();
        Changed?.Invoke();
    }
}
