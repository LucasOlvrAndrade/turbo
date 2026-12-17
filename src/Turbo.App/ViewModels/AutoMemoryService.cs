using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.Core.Hardware;
using Turbo.Core.Memory;

namespace Turbo.App.ViewModels;

public sealed partial class MemoryExceptionViewModel(string key, string name, AutoMemoryService owner)
{
    public string Key { get; } = key;
    public string Name { get; } = name;
    [RelayCommand] private void Remove() => owner.SetException(Key, Name, false);
}

/// <summary>
/// Liberação automática de memória: roda de tempos em tempos enquanto o Turbo estiver aberto ou minimizado,
/// em qualquer tela. A tela Memória mostra e altera as escolhas.
/// </summary>
public sealed partial class AutoMemoryService : ObservableObject
{
    private readonly IUi _ui;
    private readonly GameMonitor _games;
    private readonly AutoMemorySettings _settings = AutoMemorySettings.Load();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private DateTime _next;
    private string? _last;

    public IReadOnlyList<int> Presets { get; } = [5, 15, 30, 60, 120];
    public ObservableCollection<MemoryExceptionViewModel> Exceptions { get; } = [];

    [ObservableProperty] private bool _enabled;
    [ObservableProperty] private int _minutes;
    [ObservableProperty] private string _minutesText = "";
    [ObservableProperty] private bool _purgeCache;
    [ObservableProperty] private bool _skipActive;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _hasExceptions;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(RunNowCommand))] private bool _running;

    public bool CanUse => _ui.IsAdmin;

    /// <summary>A lista de exceções mudou.</summary>
    public event Action? ExceptionsChanged;

    public AutoMemoryService(IUi ui, GameMonitor games)
    {
        _ui = ui;
        _games = games;
        // Direto nos campos: carregar não deve salvar de novo.
        _enabled = _settings.Enabled && ui.IsAdmin;
        _minutes = _settings.Minutes;
        _minutesText = _minutes.ToString();
        _purgeCache = _settings.PurgeCache;
        _skipActive = _settings.SkipActive;
        LoadExceptions();
        _timer.Tick += (_, _) => Tick();
        Restart();
    }

    partial void OnEnabledChanged(bool value)
    {
        _settings.Enabled = value;
        _settings.Save();
        Restart();
    }

    partial void OnMinutesChanged(int value)
    {
        _settings.Minutes = value;
        _settings.Save();
        if (MinutesText != value.ToString()) MinutesText = value.ToString();
        Restart();
    }

    partial void OnMinutesTextChanged(string value)
    {
        if (int.TryParse(value, out var n) && n is >= AutoMemorySettings.MinMinutes and <= AutoMemorySettings.MaxMinutes) Minutes = n;
        ShowStatus();
    }

    partial void OnPurgeCacheChanged(bool value)
    {
        _settings.PurgeCache = value;
        _settings.Save();
    }

    partial void OnSkipActiveChanged(bool value)
    {
        _settings.SkipActive = value;
        _settings.Save();
    }

    [RelayCommand] private void SetMinutes(int minutes)
    {
        Minutes = minutes;
        MinutesText = minutes.ToString(); // também quando o campo tinha um valor inválido
    }

    // ----- exceções -----
    public bool IsException(string key) => _settings.Exceptions.ContainsKey(key);

    public void SetException(string key, string name, bool on)
    {
        if (on) _settings.Exceptions[key] = name;
        else _settings.Exceptions.Remove(key);
        _settings.Save();
        LoadExceptions();
        ExceptionsChanged?.Invoke();
    }

    private void LoadExceptions()
    {
        Exceptions.Clear();
        foreach (var (key, name) in _settings.Exceptions.OrderBy(e => e.Value, StringComparer.CurrentCultureIgnoreCase)) Exceptions.Add(new(key, name, this));
        HasExceptions = Exceptions.Count > 0;
    }

    // ----- relógio -----
    private void Restart()
    {
        _next = DateTime.UtcNow.AddMinutes(Minutes);
        if (Enabled) _timer.Start();
        else _timer.Stop();
        ShowStatus();
    }

    private void Tick()
    {
        if (!Running && DateTime.UtcNow >= _next) _ = Run();
        ShowStatus();
    }

    private void ShowStatus()
    {
        if (!int.TryParse(MinutesText, out var typed) || typed != Minutes)
        {
            Status = $"Digite de {AutoMemorySettings.MinMinutes} a {AutoMemorySettings.MaxMinutes} minutos. Valendo: {Minutes} min.";
            return;
        }
        var left = _next - DateTime.UtcNow;
        var next = !CanUse ? "Abra o Turbo como administrador para usar"
            : Running ? "Liberando agora…"
            : !Enabled ? "Desligada"
            : left.TotalMinutes >= 1 ? $"Próxima em {Math.Ceiling(left.TotalMinutes):0} min"
            : $"Próxima em {Math.Max(0, (int)left.TotalSeconds)} s";
        Status = _last is null ? next : $"{next} · {_last}";
    }

    private static string Count(int apps) => apps == 1 ? "1 app" : $"{apps} apps";

    private bool CanRun() => CanUse && !Running;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunNow()
    {
        if (await Run() is { } r)
            _ui.Toast(r.Apps == 0 ? "Nenhum app para liberar." : $"{Formatting.Bytes(r.Freed)} liberados de {Count(r.Apps)}.{(r.CacheFailed ? " O cache não pôde ser limpo." : "")}", r.CacheFailed);
    }

    private async Task<AutoMemoryResult?> Run()
    {
        if (Running) return null;
        Running = true;
        ShowStatus();
        try
        {
            var choices = _settings.Copy();
            var r = await Task.Run(() => AutoMemory.Run(choices, _games.Running()));
            _last = $"Última às {DateTime.Now:HH:mm}: {Formatting.Bytes(r.Freed)} de {Count(r.Apps)}{(r.CacheFailed ? ", sem o cache" : "")}";
            return r;
        }
        finally
        {
            Running = false;
            Restart();
        }
    }
}
