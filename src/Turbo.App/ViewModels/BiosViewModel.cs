using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Bios;
using Turbo.Core.Storage;
using Turbo.Core.Util;

namespace Turbo.App.ViewModels;

public sealed record BiosCheckViewModel(BiosCheck Check)
{
    public string Title => Check.Title;
    public string Value => Check.Value;
    public string Detail => Check.Detail;
    /// <summary>"good", "warn", "bad" ou "unknown".</summary>
    public string Kind { get; } = Check.State.ToString().ToLowerInvariant();
}

public sealed partial class BiosStepViewModel(BiosStep step, int number, bool done, Action<BiosStepViewModel> changed) : ObservableObject
{
    public BiosStep Step { get; } = step;
    public string Number { get; } = number.ToString();
    public string Title => Step.Title;
    public string Why => Step.Why;
    public string Path => Step.Path;
    public string Level { get; } = step.Level.ToUpperInvariant();
    public bool IsRecommended => Step.Level == "Recomendado";
    public string? Caution => Step.Caution;
    public bool HasCaution => Step.Caution is not null;
    public bool AlreadyOk => Step.AlreadyOk;
    public bool CanMark => !Step.AlreadyOk;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Faded))]
    private bool _isDone = done;

    public bool Faded => IsDone || AlreadyOk;

    partial void OnIsDoneChanged(bool value) => changed(this);
}

/// <summary>Tela BIOS: análise do que o Windows enxerga do firmware e guia passo a passo. Nada é gravado na BIOS.</summary>
public sealed partial class BiosViewModel : PageViewModel
{
    private readonly IUi _ui;
    private readonly Settings _settings = Settings.Load();
    private bool _analyzed;
    private bool? _uefi;

    public ObservableCollection<BiosCheckViewModel> Checks { get; } = [];
    public ObservableCollection<BiosStepViewModel> Steps { get; } = [];
    public ObservableCollection<string> Changes { get; } = [];

    [ObservableProperty] private bool _loading = true;
    [ObservableProperty] private string _vendor = "BIOS";
    [ObservableProperty] private string _entry = "Lendo o hardware…";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _hasChanges;
    [ObservableProperty] private bool _canReboot;
    [ObservableProperty] private string _rebootHint = "";
    [ObservableProperty] private string _progress = "";

    public BiosViewModel(IUi ui)
    {
        _ui = ui;
        Title = "BIOS";
        Subtitle = "Análise do hardware e passo a passo do que ajustar";
        Icon = Icons.Chip;
    }

    public override Task OnOpenAsync() => _analyzed ? Task.CompletedTask : Analyze();

    [RelayCommand]
    private async Task Analyze()
    {
        Loading = !_analyzed;
        var facts = await BiosAnalyzer.ReadAsync();
        var checks = BiosAnalyzer.Analyze(facts);
        var guide = BiosAnalyzer.Guide(facts);
        _uefi = facts.Uefi;

        Checks.Clear();
        foreach (var c in checks) Checks.Add(new BiosCheckViewModel(c));
        Steps.Clear();
        var n = 1;
        foreach (var s in guide.Steps) Steps.Add(new BiosStepViewModel(s, n++, _settings.BiosDone.Contains(s.Id), OnStepChanged));

        // Compara com a análise anterior: é assim que o usuário confirma que a mudança feita na BIOS pegou.
        var changes = BiosAnalyzer.Diff(_settings.BiosSnapshot, checks);
        if (changes.Count > 0 || !_analyzed)
        {
            Changes.Clear();
            foreach (var c in changes) Changes.Add(c);
            HasChanges = Changes.Count > 0;
        }
        _settings.BiosSnapshot = BiosAnalyzer.Snapshot(checks);
        _settings.Save();

        Vendor = $"BIOS {guide.Vendor}";
        Entry = $"Para entrar: ligue o PC e pressione {guide.EntryKey} repetidamente.";
        var good = checks.Count(c => c.State == CheckState.Good);
        Summary = $"{good} de {checks.Count} verificações em ordem";
        Badge = Summary;
        CanReboot = _ui.IsAdmin && facts.Uefi == true;
        RebootHint = facts.Uefi == false ? "Em boot Legacy o Windows não consegue reiniciar direto na BIOS: use a tecla acima."
            : facts.Uefi is null ? "Modo de boot não identificado: use a tecla acima para entrar na BIOS."
            : _ui.IsAdmin ? "Reinicia o PC e abre a BIOS sem precisar acertar a tecla."
            : "Reiniciar direto na BIOS exige abrir o Turbo como administrador.";
        UpdateProgress();
        if (_analyzed) _ui.Toast(changes.Count > 0 ? $"{changes.Count} mudança(s) desde a última análise." : "Análise atualizada: nada mudou.");
        _analyzed = true;
        Loading = false;
    }

    private void OnStepChanged(BiosStepViewModel step)
    {
        _settings.BiosDone.Remove(step.Step.Id);
        if (step.IsDone) _settings.BiosDone.Add(step.Step.Id);
        _settings.Save();
        UpdateProgress();
    }

    private void UpdateProgress() => Progress = $"{Steps.Count(s => s.IsDone || s.AlreadyOk)} de {Steps.Count} concluídos";

    [RelayCommand]
    private async Task Reboot()
    {
        if (!CanReboot || _uefi != true) return;
        if (!await _ui.Confirm("Reiniciar na BIOS", "O computador será reiniciado em 10 segundos e abrirá a configuração da BIOS. Salve seus trabalhos antes.", "Reiniciar", danger: true)) return;
        var r = await Task.Run(() => Shell.Run("shutdown.exe", "/r /fw /t 10"));
        _ui.Toast(r.Ok ? "Reiniciando em 10 segundos. Para cancelar, execute: shutdown /a" : $"Não foi possível agendar o reinício: {(r.Error.Length > 0 ? r.Error : r.Output)}", !r.Ok);
    }
}
