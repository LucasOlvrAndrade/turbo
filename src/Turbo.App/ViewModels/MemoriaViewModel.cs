using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Boost;
using Turbo.Core.Hardware;
using Turbo.Core.Memory;

namespace Turbo.App.ViewModels;

/// <summary>Uma aplicação na lista da tela Memória.</summary>
public sealed partial class AppRowViewModel(MemoriaViewModel owner, string key) : ObservableObject
{
    public string Key { get; } = key;
    public AppUsage? App { get; private set; }

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private string _memory = "";
    [ObservableProperty] private long _bytes;
    [ObservableProperty] private string _cpu = "";
    [ObservableProperty] private double _share;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Actions))] private bool _protected;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Actions))] private bool _suspended;

    /// <summary>Exceção: a liberação automática não mexe neste app.</summary>
    [ObservableProperty] private bool _excepted;

    public bool Actions => !Protected;

    public void Update(AppUsage app, long max)
    {
        App = app;
        Name = app.Name;
        Protected = app.Protected;
        Suspended = app.Suspended;
        Bytes = app.Memory;
        Memory = Formatting.Bytes(app.Memory);
        Cpu = app.Suspended ? "parado" : app.Cpu < 0.1 ? "0%" : app.Cpu.ToString(app.Cpu < 10 ? "0.#" : "0", CultureInfo.GetCultureInfo("pt-BR")) + "%";
        Share = max > 0 ? (double)app.Memory / max : 0;
        var count = app.Count == 1 ? "1 processo" : $"{app.Count} processos";
        Detail = app.Protected ? $"{count} · não podem ser suspensos" : $"{app.Processes[0].Name}.exe · {count}";
    }

    [RelayCommand] private void ToggleException() => owner.Auto.SetException(Key, Name, !Excepted);
    [RelayCommand] private Task Trim() => owner.Trim(this);
    [RelayCommand] private Task ToggleSuspend() => owner.ToggleSuspend(this);
}

/// <summary>
/// Tela Memória: quanto de RAM e processador cada aplicação usa, com as ações de liberar a memória
/// de um app e de suspendê-lo (congelar) enquanto o Turbo estiver aberto.
/// </summary>
public sealed partial class MemoriaViewModel : PageViewModel
{
    private readonly IUi _ui;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, string?> _names = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<int, (long Ticks, long Created)> _prev = [];
    private DateTime _prevAt;
    private bool _reading, _warned;

    public ObservableCollection<AppRowViewModel> Rows { get; } = [];

    [ObservableProperty] private string _total = "—";
    [ObservableProperty] private string _inUse = "—";
    [ObservableProperty] private string _cache = "—";
    [ObservableProperty] private string _free = "—";
    [ObservableProperty] private string _compressed = "—";
    [ObservableProperty] private string _commit = "—";
    [ObservableProperty] private double _inUseShare;
    [ObservableProperty] private double _cacheShare;
    [ObservableProperty] private double _freeShare;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _search = "";

    public bool IsAdmin => _ui.IsAdmin;
    public AutoMemoryService Auto { get; }
    public SmartMemoryService Smart { get; }

    public MemoriaViewModel(IUi ui, AutoMemoryService auto, SmartMemoryService smart)
    {
        Smart = smart;
        _ui = ui;
        Auto = auto;
        auto.ExceptionsChanged += () => { foreach (var r in Rows) r.Excepted = auto.IsException(r.Key); };
        Title = "Memória";
        Subtitle = "Quanto cada aplicação usa de RAM e processador, e o que fazer com elas";
        Icon = Icons.Ram;
        _timer.Tick += async (_, _) => await Read();
    }

    public override async Task OnOpenAsync()
    {
        await Read();
        _timer.Start();
    }

    public override void OnClose() => _timer.Stop();

    partial void OnSearchChanged(string value) => _ = Read();

    private string? NameOf(ProcInfo p)
    {
        if (_names.TryGetValue(p.Name, out var n)) return n;
        return _names[p.Name] = AppMemory.Describe(AppMemory.ImagePath(p.Pid));
    }

    private async Task Read()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            var cores = Environment.ProcessorCount;
            var session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
            var (procs, overview, apps, now) = await Task.Run(() =>
            {
                var snap = AppMemory.Snapshot();
                var at = DateTime.UtcNow;
                var elapsed = at - _prevAt;
                double Cpu(ProcInfo p) => _prev.TryGetValue(p.Pid, out var b) && b.Created == p.CreateTime
                    ? AppMemory.CpuPercent(b.Ticks, p.CpuTicks, elapsed, cores) : 0;
                var grouped = AppMemory.Group(snap, session, Cpu, name => NameFromCache(snap, name), AppMemory.SuspendedKeys());
                return (snap, AppMemory.Overview(snap), grouped, at);
            });
            _prev = procs.GroupBy(p => p.Pid).ToDictionary(g => g.Key, g => (g.First().CpuTicks, g.First().CreateTime));
            _prevAt = now;
            if (overview is { } o) ShowOverview(o);
            ShowApps(apps);
        }
        finally { _reading = false; }
    }

    private string? NameFromCache(IReadOnlyList<ProcInfo> snap, string name)
    {
        lock (_names)
        {
            if (_names.TryGetValue(name, out var n)) return n;
            var p = snap.FirstOrDefault(x => x.Name == name);
            return p is null ? null : NameOf(p);
        }
    }

    private void ShowOverview(MemoryOverview o)
    {
        Total = Formatting.Bytes(o.Total);
        var used = Math.Max(0, o.InUse);
        InUse = Formatting.Bytes(used);
        Cache = Formatting.Bytes(o.Standby);
        Free = Formatting.Bytes(o.Free);
        Compressed = Formatting.Bytes(o.Compressed);
        Commit = $"{Formatting.Bytes(o.CommitUsed)} de {Formatting.Bytes(o.CommitLimit)}";
        InUseShare = o.Total > 0 ? (double)used / o.Total : 0;
        CacheShare = o.Total > 0 ? (double)o.Standby / o.Total : 0;
        FreeShare = Math.Max(0, 1 - InUseShare - CacheShare);
        Badge = $"{Math.Round(InUseShare * 100)}% EM USO";
    }

    private void ShowApps(IReadOnlyList<AppUsage> apps)
    {
        var filter = Search.Trim();
        var shown = filter.Length == 0 ? apps
            : [.. apps.Where(a => a.Name.Contains(filter, StringComparison.OrdinalIgnoreCase) || a.Key.Contains(filter, StringComparison.OrdinalIgnoreCase))];
        var max = apps.Select(a => a.Memory).DefaultIfEmpty(0).Max();
        var byKey = Rows.ToDictionary(r => r.Key);
        for (var i = 0; i < shown.Count; i++)
        {
            var app = shown[i];
            if (!byKey.Remove(app.Key, out var row))
            {
                row = new AppRowViewModel(this, app.Key);
                Rows.Insert(Math.Min(i, Rows.Count), row);
            }
            row.Update(app, max);
            row.Excepted = Auto.IsException(app.Key);
            var at = Rows.IndexOf(row);
            if (at != i) Rows.Move(at, i);
        }
        foreach (var gone in byKey.Values) Rows.Remove(gone);

        var user = apps.Where(a => !a.Protected).ToList();
        var suspended = user.Count(a => a.Suspended);
        Summary = $"{user.Count} aplicações abertas usando {Formatting.Bytes(user.Sum(a => a.Memory))}" +
                  (suspended > 0 ? $" · {suspended} suspensa{(suspended > 1 ? "s" : "")}" : "");
    }

    internal async Task Trim(AppRowViewModel row)
    {
        if (row.App is not { Protected: false } app) return;
        if (!_ui.IsAdmin) { _ui.Toast("Abra o Turbo como administrador para mexer na memória dos apps.", true); return; }
        var before = app.Memory;
        var count = await Task.Run(() => AppMemory.Trim(app));
        await Task.Delay(400);
        await Read();
        var freed = Math.Max(0, before - row.Bytes);
        _ui.Toast(count == 0 ? $"O Windows não deixou mexer em {app.Name}." : $"{app.Name}: {Formatting.Bytes(freed)} liberados da RAM.", count == 0);
    }

    internal async Task ToggleSuspend(AppRowViewModel row)
    {
        if (row.App is not { Protected: false } app) return;
        if (!_ui.IsAdmin) { _ui.Toast("Abra o Turbo como administrador para suspender apps.", true); return; }
        if (app.Suspended)
        {
            var n = await Task.Run(() => AppMemory.Resume(app.Key));
            _ui.Toast(n > 0 ? $"{app.Name} voltou a funcionar." : $"{app.Name} já tinha sido fechado.");
        }
        else
        {
            if (!_warned && !await _ui.Confirm($"Suspender {app.Name}",
                    "O app congela: a janela para de responder, ele não usa processador e a memória dele sai da RAM. " +
                    "Chamadas de voz, downloads e músicas param, e conexões podem cair. Ao retomar, ele volta de onde parou " +
                    "(os primeiros segundos podem ser lentos, enquanto a memória volta). Fechar o Turbo retoma tudo.", "Suspender"))
                return;
            _warned = true;
            var n = await Task.Run(() => AppMemory.Suspend(app));
            _ui.Toast(n > 0 ? $"{app.Name} suspenso. Toque em Retomar para voltar." : $"O Windows não deixou suspender {app.Name}.", n == 0);
        }
        await Read();
    }

    [RelayCommand]
    private async Task PurgeCache()
    {
        if (!_ui.IsAdmin) { _ui.Toast("Abra o Turbo como administrador para limpar o cache.", true); return; }
        var freed = await Task.Run(StandbyMemory.Purge);
        _ui.Toast(freed is { } f ? $"Cache limpo: {Formatting.Bytes(f)} liberados." : "O Windows não deixou limpar o cache.", freed is null);
        await Read();
    }

    [RelayCommand]
    private async Task ResumeAll()
    {
        var n = await Task.Run(AppMemory.ResumeAll);
        _ui.Toast(n > 0 ? "Todos os apps suspensos voltaram a funcionar." : "Nenhum app suspenso.");
        await Read();
    }
}
