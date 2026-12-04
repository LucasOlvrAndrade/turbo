using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Turbo.Core.Boost;
using Turbo.Core.Fps;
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
    private readonly GameMonitor _games;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _auto;

    public FpsHistory History { get; } = FpsHistory.Load();

    /// <summary>Uma sessão nova foi salva ou apagada.</summary>
    public event Action? Changed;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Idle))] private bool _recording;
    [ObservableProperty] private string _status = "";

    public bool Idle => !Recording;

    public FpsService(IUi ui, TweakEngine engine, GameMonitor games)
    {
        _ui = ui;
        _engine = engine;
        _games = games;
        _auto = History.Auto;
        // Modo automático: um jogo abriu e nada está sendo gravado. Jogo aberto durante outra gravação não é gravado depois.
        games.Started += exe => { if (Auto && !Recording) _ = Record(exe, null, auto: true); };
        _timer.Tick += (_, _) =>
        {
            if (!Recording || _recorder.Since is not { } since) return;
            var t = DateTime.Now - since;
            Status = $"Gravando {Name(_recorder.Exe)} · {(int)t.TotalMinutes}:{t.Seconds:00}";
        };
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

    private string Name(string? exe) => _games.Name(exe);

    /// <summary>Grava o primeiro jogo conhecido que estiver aberto. Devolve falso (com aviso) se nenhum estiver.</summary>
    public async Task<bool> RecordRunning(int seconds)
    {
        if (Recording) return false;
        var running = await Task.Run(_games.Running);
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
