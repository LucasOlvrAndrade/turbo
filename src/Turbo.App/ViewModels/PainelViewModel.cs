using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Hardware;

namespace Turbo.App.ViewModels;

/// <summary>Um medidor do painel: percentual, nome do componente e histórico dos últimos 60 pontos.</summary>
public sealed partial class MetricViewModel(string label, Geometry icon, Brush color, Brush soft) : ObservableObject
{
    private readonly List<int> _history = [];

    public string Label { get; } = label;
    public Geometry Icon { get; } = icon;
    public Brush Color { get; } = color;
    public Brush Soft { get; } = soft;

    [ObservableProperty] private string _percent = "–";
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string? _tag;
    [ObservableProperty] private PointCollection _points = [];

    public void Push(int? value)
    {
        Percent = value is null ? "n/d" : $"{value}%";
        if (value is null) return;
        _history.Add(value.Value);
        if (_history.Count > 60) _history.RemoveAt(0);
        // Gráfico em caixa 100x40: o ponto mais novo fica sempre na borda direita.
        var pts = new PointCollection(_history.Count);
        for (var i = 0; i < _history.Count; i++)
            pts.Add(new System.Windows.Point(100.0 * (i + 60 - _history.Count) / 59, 38 - _history[i] * 0.36));
        pts.Freeze();
        Points = pts;
    }
}

public sealed partial class PainelViewModel : PageViewModel
{
    private static Brush B(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }

    private readonly IUi _ui;
    private readonly Turbo.Core.Tweaks.TweakEngine _engine;
    private readonly SystemMetrics _metrics = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.5) };

    public MetricViewModel Cpu { get; } = new("CPU", Icons.Chip, B("#4C8DFF"), B("#0D1B36"));
    public MetricViewModel Gpu { get; } = new("GPU", Icons.Card, B("#35C46A"), B("#0C2415"));
    public MetricViewModel Ram { get; } = new("RAM", Icons.Ram, B("#A56BFF"), B("#1E1236"));
    public MetricViewModel Disk { get; } = new("DISCO", Icons.Disk, B("#F5A524"), B("#2A1E08"));
    public IReadOnlyList<MetricViewModel> Metrics { get; }

    [ObservableProperty] private string _os = "–";
    [ObservableProperty] private string _version = "–";
    [ObservableProperty] private string _uptime = "–";
    [ObservableProperty] private string _diskModel = "–";

    public override bool ShowHeader => false;

    [ObservableProperty] private string _tweaksTotal = "–";
    [ObservableProperty] private string _tweaksActive = "–";
    [ObservableProperty] private string _tweaksPercent = "–";
    [ObservableProperty] private double _tweaksRatio;

    [ObservableProperty] private string _biosHeadline = "Analisando…";
    public System.Collections.ObjectModel.ObservableCollection<BiosCheckViewModel> BiosIssues { get; } = [];

    private async Task LoadBiosAsync()
    {
        var checks = Turbo.Core.Bios.BiosAnalyzer.Analyze(await Turbo.Core.Bios.BiosAnalyzer.ReadAsync());
        var good = checks.Count(c => c.State == Turbo.Core.Bios.CheckState.Good);
        BiosHeadline = $"{good} de {checks.Count} em ordem";
        BiosIssues.Clear();
        // No painel cabem três linhas: primeiro o que está errado, depois os avisos.
        foreach (var c in checks.Where(c => c.State is Turbo.Core.Bios.CheckState.Bad or Turbo.Core.Bios.CheckState.Warn).OrderBy(c => c.State == Turbo.Core.Bios.CheckState.Bad ? 0 : 1).Take(3))
            BiosIssues.Add(new BiosCheckViewModel(c));
    }

    public PainelViewModel(IUi ui, Turbo.Core.Tweaks.TweakEngine engine)
    {
        _ui = ui;
        _engine = engine;
        Title = "Painel";
        Icon = Icons.Home;
        Metrics = [Cpu, Gpu, Ram, Disk];
        _timer.Tick += (_, _) => Tick();
    }

    public override async Task OnOpenAsync()
    {
        Tick();
        _timer.Start();
        _ = LoadTweaksAsync();
        _ = LoadBiosAsync();
        try
        {
            var i = await SystemInfoReader.GetAsync();
            Cpu.Name = i.Cpu;
            Cpu.Tag = i.Cores > 0 ? $"{i.Cores} NÚCLEOS" : null;
            var gpu = i.Gpus.FirstOrDefault();
            Gpu.Name = gpu?.Name ?? "Não detectada";
            Gpu.Tag = gpu?.RefreshRate is { } hz ? $"{hz} HZ" : null;
            Ram.Name = $"{i.MemoryType ?? "RAM"} · {Math.Round(i.MemoryBytes / 1073741824.0)} GB";
            Ram.Tag = i.MemorySpeed > 0 ? $"{i.MemorySpeed} MHZ" : i.MemoryType;
            var disk = i.Disks.FirstOrDefault();
            Disk.Name = disk is null ? "–" : $"{Math.Round(disk.Bytes / 1e9)} GB";
            Disk.Tag = disk?.Bus ?? disk?.Media;
            Os = i.Os;
            Version = i.DisplayVersion ?? (i.Build > 0 ? $"build {i.Build}" : "–");
            DiskModel = disk?.Name ?? "–";
        }
        catch (Exception)
        {
            Cpu.Name = "Não foi possível ler o hardware";
        }
    }

    public override void OnClose() => _timer.Stop();

    private async Task LoadTweaksAsync()
    {
        var status = await Task.Run(_engine.GetStatus);
        var active = status.Count(s => s.Active);
        var pct = status.Count == 0 ? 0 : (double)active / status.Count;
        TweaksTotal = status.Count.ToString();
        TweaksActive = active.ToString();
        TweaksPercent = $"{Math.Round(pct * 100)}%";
        TweaksRatio = pct;
    }

    private void Tick()
    {
        var s = _metrics.Read();
        Cpu.Push(s.Cpu);
        Gpu.Push(s.Gpu);
        Ram.Push(s.Ram);
        Disk.Push(s.Disk);
        Uptime = Formatting.Uptime(s.Uptime);
    }

    [RelayCommand]
    private void OpenTweaks() => _ui.Navigate("otimizacoes");

    [RelayCommand]
    private void OpenBios() => _ui.Navigate("bios");
}
