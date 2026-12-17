using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.Core.Hardware;
using Turbo.Core.Memory;

namespace Turbo.App.ViewModels;

public sealed record NapRowViewModel(string Name, string Change, string Freed);

/// <summary>
/// RAM Inteligente do app inteiro: observa os apps enquanto o Turbo estiver aberto ou minimizado.
/// A tela Memória mostra quem está cochilando e altera as escolhas.
/// </summary>
public sealed partial class SmartMemoryService : ObservableObject
{
    private const int ScanSeconds = 10;

    private readonly IUi _ui;
    private readonly GameMonitor _games;
    private readonly AutoMemoryService _auto;
    private readonly SmartMemorySettings _settings = SmartMemorySettings.Load();
    private readonly SmartMemory _smart;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly int _cores = Environment.ProcessorCount;
    private readonly int _session;
    private Dictionary<int, (long Ticks, long Created)> _prev = [];
    private Dictionary<string, string?> _names = [];
    private DateTime _prevAt, _nextScan;
    private long _compressedBefore = -1;
    private bool _busy;

    public IReadOnlyList<int> Presets { get; } = [2, 5, 10, 30];
    public ObservableCollection<NapRowViewModel> Naps { get; } = [];

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private int _idleMinutes;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _hasNaps;

    public bool CanUse => _ui.IsAdmin;

    public SmartMemoryService(IUi ui, GameMonitor games, AutoMemoryService auto)
    {
        _ui = ui;
        _games = games;
        _auto = auto;
        using (var me = Process.GetCurrentProcess()) _session = me.SessionId;
        var host = new WindowsNapHost();
        SmartMemory.Recover(host, AppMemory.Snapshot());
        _smart = new SmartMemory(host);
        // Direto nos campos: carregar não deve salvar de novo.
        _enabled = _settings.Enabled && ui.IsAdmin;
        _idleMinutes = _settings.IdleMinutes;
        _timer.Tick += (_, _) => _ = Tick();
        if (_enabled) _timer.Start();
        ShowStatus(0);
    }

    partial void OnEnabledChanged(bool value)
    {
        _settings.Enabled = value;
        _settings.Save();
        if (value)
        {
            _nextScan = DateTime.UtcNow;
            _timer.Start();
            ShowStatus(0);
        }
        else Stop();
    }

    partial void OnIdleMinutesChanged(int value)
    {
        _settings.IdleMinutes = value;
        _settings.Save();
        ShowStatus(0);
    }

    [RelayCommand] private void SetIdle(int minutes) => IdleMinutes = minutes;

    /// <summary>Para e devolve a prioridade normal a todos. Também roda ao fechar o Turbo.</summary>
    public void Stop()
    {
        _timer.Stop();
        _smart.WakeAll();
        _prev = [];
        _compressedBefore = -1;
        Naps.Clear();
        HasNaps = false;
        ShowStatus(0);
    }

    private async Task Tick()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            // A cada segundo só olha qual janela está na frente, para acordar o app na hora.
            var foreground = AutoMemory.ForegroundPid();
            var scan = DateTime.UtcNow >= _nextScan;
            var exceptions = _auto.Exceptions.Select(e => e.Key).ToList();
            var idle = IdleMinutes;
            var compressed = await Task.Run(() =>
            {
                var woke = _smart.WakeProcess(foreground, DateTime.UtcNow);
                return scan ? Scan(foreground, exceptions, idle) : woke ? 0 : -1;
            });
            if (scan) _nextScan = DateTime.UtcNow.AddSeconds(ScanSeconds);
            if (!Enabled) { _smart.WakeAll(); return; } // desligada no meio da passada
            if (compressed >= 0) Show(scan ? compressed : null);
        }
        finally { _busy = false; }
    }

    /// <summary>Devolve quanto há de memória comprimida no PC.</summary>
    private long Scan(int foreground, IReadOnlyCollection<string> exceptions, int idleMinutes)
    {
        var snap = AppMemory.Snapshot();
        var now = DateTime.UtcNow;
        var (prev, elapsed) = (_prev, now - _prevAt);
        double Cpu(ProcInfo p) => prev.TryGetValue(p.Pid, out var b) && b.Created == p.CreateTime ? AppMemory.CpuPercent(b.Ticks, p.CpuTicks, elapsed, _cores) : 0;
        string? NameOf(string name) => _names.TryGetValue(name, out var n) ? n
            : _names[name] = snap.FirstOrDefault(p => p.Name == name) is { } p ? AppMemory.Describe(AppMemory.ImagePath(p.Pid)) : null;
        var apps = AppMemory.Group(snap, _session, Cpu, NameOf, AppMemory.SuspendedKeys());
        _prev = snap.GroupBy(p => p.Pid).ToDictionary(g => g.Key, g => (g.First().CpuTicks, g.First().CreateTime));
        _prevAt = now;

        var games = _games.Running();
        // Com um jogo aberto, quem está parado cochila bem mais cedo.
        var idle = TimeSpan.FromMinutes(games.Count > 0 ? Math.Min(1, idleMinutes) : idleMinutes);
        _smart.Scan(apps, new SmartContext(foreground, AudioSessions.ActivePids(), games, exceptions), idle, now);
        return snap.FirstOrDefault(p => p.Name.Equals("Memory Compression", StringComparison.OrdinalIgnoreCase))?.WorkingSet ?? 0;
    }

    private void Show(long? compressed)
    {
        var naps = _smart.Naps;
        Naps.Clear();
        foreach (var n in naps) Naps.Add(new(n.Name, $"{Formatting.Bytes(n.Before)} → {Formatting.Bytes(n.Now)}", Formatting.Bytes(n.Freed)));
        HasNaps = naps.Count > 0;
        if (naps.Count == 0 && compressed is { } c) _compressedBefore = c; // referência: antes de alguém cochilar
        var gross = naps.Sum(n => n.Freed);
        // O que só foi comprimido continua ocupando RAM: não conta como ganho.
        var grew = compressed is { } now && _compressedBefore >= 0 ? Math.Max(0, now - _compressedBefore) : 0;
        ShowStatus(Math.Max(0, gross - grew), naps.Count);
    }

    private void ShowStatus(long freed, int count = 0) =>
        Status = !CanUse ? "Abra o Turbo como administrador para usar"
            : !Enabled ? "Desligada"
            : count == 0 ? $"Observando: um app cochila depois de {IdleMinutes} min parado (1 min com um jogo aberto)"
            : $"{(count == 1 ? "1 app cochilando" : $"{count} apps cochilando")} · {Formatting.Bytes(freed)} a menos na RAM, já sem contar o que foi comprimido";
}
