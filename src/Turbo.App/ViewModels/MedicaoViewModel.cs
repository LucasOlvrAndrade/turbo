using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Bench;
using Turbo.Core.Tweaks;

namespace Turbo.App.ViewModels;

public sealed class BenchRowViewModel(BenchDelta d)
{
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");

    private static string Value(BenchMetric m, double? v) => v is null ? "—" : (v.Value.ToString(m.Format, Br) + " " + m.Unit).TrimEnd();

    public string Name => d.Metric.Name;
    public string Hint => d.Metric.Hint;
    public string Before { get; } = Value(d.Metric, d.Before);
    public string After { get; } = Value(d.Metric, d.After);
    /// <summary>"better", "worse", "same" ou "unknown".</summary>
    public string Kind { get; } = d.Verdict.ToString().ToLowerInvariant();
    public string Delta { get; } = d.Verdict switch
    {
        Verdict.Unknown => "—",
        Verdict.Same => "igual",
        _ => d.Percent is { } p ? (p > 0 ? "+" : "−") + Math.Abs(p).ToString("0.0", Br) + "%" : d.Verdict == Verdict.Better ? "melhor" : "pior",
    };
}

public sealed partial class BenchRunViewModel(BenchResult result, bool isReference, MedicaoViewModel owner)
{
    public BenchResult Result { get; } = result;
    public string When { get; } = result.At.ToString("dd/MM/yyyy HH:mm");
    public string Tweaks { get; } = MedicaoViewModel.TweaksText(result);
    public bool IsReference { get; } = isReference;
    public bool CanSetReference => !IsReference;

    [RelayCommand] private void SetReference() => owner.SetReference(this);
    [RelayCommand] private Task Delete() => owner.Delete(this);
}

/// <summary>Tela Medição: teste de antes e depois, para saber o que os ajustes mudaram de verdade neste PC.</summary>
public sealed partial class MedicaoViewModel : PageViewModel
{
    private readonly IUi _ui;
    private readonly TweakEngine _engine;
    private BenchHistory _history = new();

    public ObservableCollection<BenchRowViewModel> Rows { get; } = [];
    public ObservableCollection<BenchRunViewModel> Runs { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Idle))] private bool _running;
    [ObservableProperty] private string _step = "";
    [ObservableProperty] private bool _hasResults;
    [ObservableProperty] private bool _noResults = true;
    [ObservableProperty] private string _beforeLabel = "";
    [ObservableProperty] private string _afterLabel = "";
    [ObservableProperty] private string _summary = "";

    public bool Idle => !Running;

    public MedicaoViewModel(IUi ui, TweakEngine engine)
    {
        _ui = ui;
        _engine = engine;
        Title = "Medição";
        Subtitle = "Teste de antes e depois dos ajustes";
        Icon = Icons.Gauge;
    }

    internal static string TweaksText(BenchResult r) => r.Tweaks.Count switch { 0 => "sem ajustes ativos", 1 => "1 ajuste ativo", var n => $"{n} ajustes ativos" };

    public override async Task OnOpenAsync()
    {
        if (Running) return;
        _history = await Task.Run(BenchHistory.Load);
        Rebuild();
    }

    public override void OpenSection(string section)
    {
        if (section == "medir") _ = Measure();
    }

    private void Rebuild()
    {
        var reference = _history.ReferenceResult;
        var latest = _history.Latest;
        // Com uma medição só, ela aparece na coluna da referência e a outra fica vazia.
        var after = ReferenceEquals(reference, latest) ? null : latest;
        var deltas = Benchmark.Compare(reference, after);

        Rows.Clear();
        foreach (var d in deltas) Rows.Add(new BenchRowViewModel(d));
        Runs.Clear();
        foreach (var r in _history.Results.OrderByDescending(r => r.At)) Runs.Add(new BenchRunViewModel(r, ReferenceEquals(r, reference), this));

        HasResults = reference is not null;
        NoResults = !HasResults;
        BeforeLabel = reference is null ? "" : $"{reference.At:dd/MM HH:mm} · {TweaksText(reference)}";
        AfterLabel = after is null ? "meça de novo para comparar" : $"{after.At:dd/MM HH:mm} · {TweaksText(after)}";
        int better = deltas.Count(d => d.Verdict == Verdict.Better), worse = deltas.Count(d => d.Verdict == Verdict.Worse), same = deltas.Count(d => d.Verdict == Verdict.Same);
        Summary = after is null
            ? "Esta é a referência. Aplique os ajustes, reinicie o PC e meça de novo: a comparação aparece aqui."
            : $"{better} melhoraram · {worse} pioraram · {same} iguais (dentro da variação normal entre duas medições)";
        Badge = after is null ? (HasResults ? "1 medição" : null) : $"{better} melhor · {worse} pior";
    }

    [RelayCommand]
    private async Task Measure()
    {
        if (Running) return;
        Running = true;
        Step = "Preparando";
        try
        {
            var result = await Task.Run(() =>
            {
                var active = _engine.GetAllStatus().Where(s => s.Active).Select(s => s.Tweak.Id);
                return Benchmark.Run(active, s => System.Windows.Application.Current.Dispatcher.BeginInvoke(() => Step = s));
            });
            _history.Results.Add(result);
            _history.Reference ??= _history.ReferenceResult?.At;
            _history.Save();
            Rebuild();
            _ui.Toast(_history.Results.Count == 1 ? "Referência registrada." : "Medição concluída.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _ui.Toast($"A medição falhou: {e.Message}", true);
        }
        finally
        {
            Running = false;
        }
    }

    internal void SetReference(BenchRunViewModel run)
    {
        _history.Reference = run.Result.At;
        _history.Save();
        Rebuild();
    }

    internal async Task Delete(BenchRunViewModel run)
    {
        if (!await _ui.Confirm("Excluir medição", $"Excluir a medição de {run.When}?", "Excluir", danger: true)) return;
        _history.Results.Remove(run.Result);
        if (_history.Reference == run.Result.At) _history.Reference = null;
        _history.Save();
        Rebuild();
    }
}
