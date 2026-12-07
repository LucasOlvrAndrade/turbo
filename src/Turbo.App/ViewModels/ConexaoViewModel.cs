using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Net;
using Turbo.Core.Tweaks;

namespace Turbo.App.ViewModels;

/// <summary>Um trecho do caminho na tela: números, cor e gráfico.</summary>
public sealed partial class SegmentViewModel(string title, string empty) : ObservableObject
{
    public string Title { get; } = title;

    [ObservableProperty] private string _address = "";
    [ObservableProperty] private string _median = "—";
    [ObservableProperty] private string _jitter = "—";
    [ObservableProperty] private string _loss = "—";
    [ObservableProperty] private string _spikes = "—";
    /// <summary>"good", "ok", "bad" ou "unknown".</summary>
    [ObservableProperty] private string _kind = "unknown";
    [ObservableProperty] private IReadOnlyList<Sample>? _samples;
    [ObservableProperty] private string? _note;

    public SegmentStats Stats { get; private set; } = SegmentStats.Empty;

    public void Reset(string address)
    {
        Address = address;
        Samples = [];
        Stats = SegmentStats.Empty;
        Median = Jitter = Loss = Spikes = "—";
        Kind = "unknown";
        Note = null;
    }

    /// <summary>Trecho que não pôde ser medido (sem roteador, sem resposta da operadora...).</summary>
    public void Missing() => Note = empty;

    public void Set(IReadOnlyList<Sample> samples)
    {
        Samples = samples;
        Stats = SegmentStats.From(samples);
        if (Stats.Count == 0) return;
        Median = Stats.Median is null ? "sem resposta" : Ms.Text(Stats.Median);
        Jitter = Ms.Text(Stats.Jitter);
        Loss = Stats.Loss.ToString(Stats.Loss is > 0 and < 10 ? "0.#" : "0", CultureInfo.GetCultureInfo("pt-BR")) + "%";
        Spikes = Stats.Spikes.Count.ToString(CultureInfo.InvariantCulture);
        Kind = Stats.Median is null || Stats.Bad ? "bad" : Stats.Shaky ? "ok" : "good";
    }
}

/// <summary>Tela Conexão: descobre em que trecho (Wi-Fi, operadora ou rota) está o problema da conexão.</summary>
public sealed partial class ConexaoViewModel : PageViewModel
{
    private const string PowerTweak = "wifi-energia";
    private readonly IUi _ui;
    private readonly TweakEngine _engine;
    private readonly BoostService _boost;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private PathMonitor? _monitor;
    private CancellationTokenSource? _cts;

    public IReadOnlyList<LatencyTarget> Regions { get; } = NetProbe.Targets;
    public SegmentViewModel Local { get; } = new("PC → ROTEADOR", "Nenhum roteador encontrado: o PC está conectado?");
    public SegmentViewModel Isp { get; } = new("ROTEADOR → OPERADORA", "O primeiro equipamento da operadora não respondeu. Alguns ignoram ping; o trecho até o servidor ainda vale.");
    public SegmentViewModel Server { get; } = new("ATÉ O SERVIDOR", "O servidor não respondeu: confira se o PC está conectado à internet.");
    public ObservableCollection<string> Tips { get; } = [];

    [ObservableProperty] private LatencyTarget _region = NetProbe.Targets[0];
    [ObservableProperty] private int _seconds = 180;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Idle))] private bool _running;
    [ObservableProperty] private string _progress = "";
    [ObservableProperty] private double _progressValue;

    [ObservableProperty] private bool _hasWifi;
    [ObservableProperty] private bool _cable;
    [ObservableProperty] private string _connectionTitle = "";
    [ObservableProperty] private string _connectionDetail = "";
    [ObservableProperty] private string _signal = "";
    [ObservableProperty] private string _signalKind = "unknown";
    [ObservableProperty] private string _channel = "";
    [ObservableProperty] private string _speed = "";
    [ObservableProperty] private string _neighbors = "";
    [ObservableProperty] private string _neighborsKind = "unknown";

    /// <summary>"good", "ok" ou "bad"; nulo enquanto não há diagnóstico.</summary>
    [ObservableProperty] private string? _verdictKind;
    [ObservableProperty] private string _verdictTitle = "";
    [ObservableProperty] private string _verdictDetail = "";

    private readonly Warp _warp = Warp.Windows();

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(WarpMissing), nameof(WarpReady))] private bool _warpInstalled;
    [ObservableProperty] private bool _warpOn;
    [ObservableProperty] private bool _warpBusy;
    [ObservableProperty] private string _warpStatus = "";
    [ObservableProperty] private bool _hasComparison;
    [ObservableProperty] private string _directPing = "—";
    [ObservableProperty] private string _directDetail = "";
    [ObservableProperty] private string _warpPing = "—";
    [ObservableProperty] private string _warpDetail = "";
    /// <summary>"direct", "warp" ou "tie": destaca a linha vencedora.</summary>
    [ObservableProperty] private string _winner = "";
    [ObservableProperty] private string _routeAdvice = "";

    public bool WarpMissing => !WarpInstalled;
    public bool WarpReady => WarpInstalled;

    [ObservableProperty] private bool _hasWifiAdapter;
    [ObservableProperty] private bool _powerOn;
    [ObservableProperty] private bool _scanPauseOn;

    public bool Idle => !Running;
    public bool IsAdmin => _ui.IsAdmin;

    public ConexaoViewModel(IUi ui, TweakEngine engine, BoostService boost)
    {
        _ui = ui;
        _engine = engine;
        _boost = boost;
        boost.Changed += () => ScanPauseOn = boost.State.PauseWifiScan;
        Title = "Conexão";
        Subtitle = "Descobre se o problema é o Wi-Fi, a operadora ou a rota até o jogo";
        Icon = Icons.Wifi;
        _timer.Tick += (_, _) => Pull();
    }

    public override async Task OnOpenAsync()
    {
        ScanPauseOn = _boost.State.PauseWifiScan;
        // em paralelo: o warp-cli demora uns segundos na primeira chamada
        await Task.WhenAll(Running ? Task.CompletedTask : ReadConnection(), ReadTweaks(), ReadWarp());
    }

    private async Task ReadWarp()
    {
        var state = await Task.Run(_warp.Status);
        WarpInstalled = state != WarpState.NotInstalled;
        WarpOn = state is WarpState.Connected or WarpState.Connecting;
        WarpStatus = state switch
        {
            WarpState.NotInstalled => "Não instalado.",
            WarpState.Connected => "Ligado: todo o tráfego do PC passa pela Cloudflare.",
            WarpState.Connecting => "Conectando…",
            WarpState.Disconnected => "Desligado: o tráfego segue pela rota normal da operadora.",
            _ => "Estado desconhecido. Abra o aplicativo do WARP para conferir.",
        };
    }

    [RelayCommand]
    private async Task InstallWarp()
    {
        if (WarpBusy) return;
        if (!await _ui.Confirm("Instalar o Cloudflare WARP",
                "O WARP é gratuito e instalado pelo winget, do repositório oficial. Ele fica desligado até você ligar ou comparar as rotas aqui. O Windows vai pedir permissão de administrador.", "Instalar"))
            return;
        WarpBusy = true;
        try
        {
            using (_ui.Busy("Instalando o Cloudflare WARP"))
            {
                var (ok, _, error) = await Task.Run(() => Turbo.Core.Apps.Essentials.Install(Warp.WingetId));
                _ui.Toast(ok ? "Cloudflare WARP instalado. Ele está desligado." : error ?? "Não foi possível instalar o WARP.", !ok);
            }
            await ReadWarp();
        }
        finally { WarpBusy = false; }
    }

    [RelayCommand]
    private async Task CompareRoutes()
    {
        if (WarpBusy || Running) return;
        if (!await _ui.Confirm("Comparar rotas",
                $"Mede {Region.Name} pela rota normal e depois pelo WARP (uns 20 segundos). Durante a medida pelo WARP, todo o tráfego do PC passa pela Cloudflare: se houver uma VPN de trabalho ligada, desligue antes. No fim o WARP volta ao estado de antes.", "Comparar"))
            return;
        WarpBusy = true;
        HasComparison = false;
        var region = Region;
        try
        {
            (RouteComparison? Result, string? Error) outcome;
            using (var busy = _ui.Busy("Comparando rotas"))
                outcome = await Task.Run(() => _warp.Compare(
                    () => NetProbe.TestLatency(region, attempts: 15).GetAwaiter().GetResult(),
                    s => System.Windows.Application.Current.Dispatcher.BeginInvoke(() => busy.Set(s))));
            if (outcome.Error is { } e) { _ui.Toast(e, true); return; }
            ShowComparison(outcome.Result!, region);
        }
        finally
        {
            WarpBusy = false;
            await ReadWarp();
        }
    }

    private void ShowComparison(RouteComparison c, LatencyTarget region)
    {
        static string Detail(ProbeResult r) => r.Reachable ? $"variação {Ms.Text(r.Jitter)} · perda {r.Loss:0}%" : "sem resposta";
        DirectPing = c.Direct.Reachable ? Ms.Text(c.Direct.Median) : "—";
        DirectDetail = Detail(c.Direct);
        WarpPing = c.Warp.Reachable ? Ms.Text(c.Warp.Median) : "—";
        WarpDetail = Detail(c.Warp);
        var choice = Warp.Choose(c);
        Winner = choice switch { RouteChoice.Warp => "warp", RouteChoice.Direct => "direct", _ => "tie" };
        RouteAdvice = choice switch
        {
            RouteChoice.Warp when c.Gain >= 5 => $"O WARP chegou em {region.Name} {Ms.Text(c.Gain)} mais rápido. Vale ligar durante a partida e desligar depois.",
            RouteChoice.Warp => $"O WARP chegou em {region.Name} mais estável (menos perda ou variação). Vale ligar durante a partida e desligar depois.",
            RouteChoice.Direct => $"A rota normal da operadora até {region.Name} é melhor que a do WARP agora. Deixe o WARP desligado.",
            RouteChoice.Tie => $"As duas rotas até {region.Name} ficaram praticamente iguais: o WARP não ajuda aqui. Deixe desligado.",
            _ => "Nenhuma das duas rotas respondeu. Confira a conexão e tente de novo.",
        };
        RouteAdvice += " As rotas mudam com o horário: compare de novo se o ping piorar.";
        HasComparison = true;
    }

    [RelayCommand]
    private async Task ToggleWarp()
    {
        if (WarpBusy) return;
        var on = WarpOn;
        if (!on && !await _ui.Confirm("Ligar o WARP",
                "Enquanto o WARP estiver ligado, todo o tráfego do PC passa pela Cloudflare (jogo, Discord, downloads). Desligue uma VPN de trabalho antes. Para voltar ao normal, é só desligar aqui.", "Ligar"))
            return;
        WarpBusy = true;
        try
        {
            string? error = null;
            using (_ui.Busy(on ? "Desligando o WARP" : "Ligando o WARP"))
                await Task.Run(() => { if (on) _warp.Disconnect(); else error = _warp.Connect(); });
            _ui.Toast(error ?? (on ? "WARP desligado: rota normal da operadora." : "WARP ligado."), error is not null);
        }
        finally
        {
            WarpBusy = false;
            await ReadWarp();
        }
    }

    private async Task ReadTweaks()
    {
        var status = await Task.Run(() => _engine.GetAllStatus().FirstOrDefault(s => s.Tweak.Id == PowerTweak));
        HasWifiAdapter = status?.Available == true;
        PowerOn = status?.Active == true;
    }

    [RelayCommand]
    private async Task TogglePower()
    {
        if (!_ui.IsAdmin) { _ui.Toast("Este ajuste exige abrir o Turbo como administrador.", true); return; }
        var on = PowerOn;
        var r = await Task.Run(() => on ? _engine.Revert(PowerTweak) : _engine.Apply(PowerTweak));
        _ui.Toast(r.Ok ? on ? "Economia de energia do Wi-Fi restaurada." : "Wi-Fi sem economia de energia. Reinicie o PC para valer por completo." : r.Error ?? "Não foi possível aplicar.", !r.Ok);
        await ReadTweaks();
    }

    [RelayCommand] private void OpenBoost() => _ui.Navigate("modojogo");

    public override void OpenSection(string section)
    {
        // verificação por captura: "testar" roda o teste curto
        if (section == "testar") { Seconds = 30; _ = Start(); }
    }

    [RelayCommand] private void SetSeconds(string s) => Seconds = int.Parse(s, CultureInfo.InvariantCulture);
    [RelayCommand] private void SetRegion(string id) => Region = Regions.First(r => r.Id == id);

    [RelayCommand]
    private async Task ReadConnection()
    {
        var (gw, wifi) = await Task.Run(() => (PathMonitor.FindGateway(), Wifi.Current()));
        HasWifi = wifi is not null && gw?.Wireless != false;
        Cable = gw is { Wireless: false };
        if (gw is null)
        {
            ConnectionTitle = "Sem conexão";
            ConnectionDetail = "Nenhuma conexão com a internet foi encontrada.";
            Badge = null;
            return;
        }
        if (Cable)
        {
            ConnectionTitle = "Conectado por cabo";
            ConnectionDetail = $"{gw.Adapter} · roteador {gw.Address}. No cabo, o trecho até o roteador quase nunca é o problema.";
            Badge = "CABO";
            return;
        }
        if (wifi is null)
        {
            ConnectionTitle = "Wi-Fi";
            ConnectionDetail = $"{gw.Adapter} · roteador {gw.Address}. Não foi possível ler os detalhes do Wi-Fi.";
            Badge = "WI-FI";
            return;
        }

        ConnectionTitle = string.IsNullOrEmpty(wifi.Ssid) ? "Wi-Fi" : wifi.Ssid;
        ConnectionDetail = $"{wifi.Adapter} · {wifi.Standard} · roteador {gw.Address}";
        Signal = $"{wifi.SignalPercent}%" + (wifi.Rssi is { } r ? $" · {r} dBm" : "");
        SignalKind = wifi.SignalPercent switch { >= 75 => "good", >= 55 => "ok", _ => "bad" };
        Channel = $"{Wifi.BandText(wifi.Band)} · canal {wifi.Channel}";
        Speed = wifi.RxMbps > 0 ? $"{wifi.RxMbps} Mbps" : "—";
        var competing = wifi.Competing.Count;
        Neighbors = competing switch { 0 => "nenhuma", 1 => "1 rede", _ => $"{competing} redes" };
        NeighborsKind = competing switch { 0 => "good", < 3 => "ok", _ => "bad" };
        Badge = $"WI-FI {Wifi.BandText(wifi.Band)}";
    }

    [RelayCommand]
    private async Task Start()
    {
        if (Running) return;
        Running = true;
        VerdictKind = null;
        Tips.Clear();
        Local.Reset("");
        Isp.Reset("");
        Server.Reset(Region.Name);
        Progress = "Procurando o roteador e a operadora…";
        ProgressValue = 0;

        _monitor = new PathMonitor();
        _cts = new CancellationTokenSource();
        var region = Region;
        var duration = TimeSpan.FromSeconds(Seconds);
        var cancelled = false;
        try
        {
            await ReadConnection();
            var run = Task.Run(() => _monitor.Run(region, duration, _cts.Token));
            _timer.Start();
            await run;
        }
        catch (OperationCanceledException) { cancelled = true; }
        finally
        {
            _timer.Stop();
            Pull();
            Running = false;
            Progress = "";
        }

        if (cancelled) { _ui.Toast("Diagnóstico interrompido."); return; }
        if (Local.Stats.Count == 0) Local.Missing();
        if (Isp.Stats.Count == 0) Isp.Missing();
        if (Server.Stats.Count == 0) Server.Missing();
        await ReadConnection();
        Conclude(region);
        _ui.Toast("Diagnóstico concluído.");
    }

    [RelayCommand] private void Stop() => _cts?.Cancel();

    /// <summary>Lê as medidas acumuladas até agora e atualiza os trechos e o progresso.</summary>
    private void Pull()
    {
        if (_monitor is not { } m) return;
        var (local, isp, server) = m.Snapshot();
        if (m.Gateway is { } gw) Local.Address = $"{gw.Address} · {(gw.Wireless ? "Wi-Fi" : "cabo")}";
        if (m.IspHop is { } hop) Isp.Address = hop.ToString();
        Local.Set(local);
        Isp.Set(isp);
        Server.Set(server);
        if (!Running) return;
        var left = Math.Max(0, Seconds - m.Elapsed);
        ProgressValue = Math.Clamp(m.Elapsed / Seconds, 0, 1);
        Progress = m.Elapsed < 0.1 ? "Procurando o roteador e a operadora…" : $"Medindo os três trechos · {(int)left / 60}:{(int)left % 60:00} restantes";
    }

    private void Conclude(LatencyTarget region)
    {
        var d = PathDiagnosis.Diagnose(Local.Stats, Isp.Stats, Server.Stats, region.Name, HasWifi ? Wifi.Current() : null, Cable);
        VerdictKind = d.Verdict switch { Verdict.Ok => "good", Verdict.Shaky => "ok", _ => "bad" };
        VerdictTitle = d.Title;
        VerdictDetail = d.Detail;
        foreach (var t in d.Tips) Tips.Add(t);
        if (Seconds < 120 && d.Verdict is Verdict.Ok or Verdict.Shaky && HasWifi)
            Tips.Add("O teste rápido não pega picos que acontecem a cada minuto. Se o jogo trava de tempos em tempos, rode o teste de 3 minutos.");
    }
}
