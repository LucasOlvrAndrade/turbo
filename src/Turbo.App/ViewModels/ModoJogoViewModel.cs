using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Boost;

namespace Turbo.App.ViewModels;

internal static class ByteSize
{
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    public static string Text(long bytes) => bytes >= 1L << 30
        ? (bytes / (double)(1L << 30)).ToString("0.0", Br) + " GB"
        : (bytes / (double)(1L << 20)).ToString("0", Br) + " MB";
}

public sealed partial class BoostAppViewModel(BoostApp app, long memory, int count, bool selected, ModoJogoViewModel owner) : ObservableObject
{
    public BoostApp App { get; } = app;
    public string Name => App.Name;
    public string Detail { get; } = $"{app.Group} · {ByteSize.Text(memory)}" + (count > 1 ? $" em {count} processos" : "");

    [ObservableProperty] private bool _selected = selected;

    partial void OnSelectedChanged(bool value) => owner.SaveChoices();
}

/// <summary>Tela Modo Jogo: prepara o PC para a partida e desfaz tudo ao sair.</summary>
public sealed partial class ModoJogoViewModel : PageViewModel
{
    private readonly IUi _ui;
    private readonly BoostService _service;
    private bool _loading;

    private BoostState State => _service.State;

    public ObservableCollection<BoostAppViewModel> Apps { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inactive))] private bool _active;
    [ObservableProperty] private string _activeText = "";
    [ObservableProperty] private bool _noApps;
    [ObservableProperty] private bool _pauseServices;
    [ObservableProperty] private bool _purgeStandby;
    [ObservableProperty] private bool _pauseWifiScan;
    [ObservableProperty] private bool _reopen;
    [ObservableProperty] private bool _autoActivate;
    [ObservableProperty] private bool _working;

    public bool Inactive => !Active;
    public bool IsAdmin => _ui.IsAdmin;
    public bool NotAdmin => !_ui.IsAdmin;
    public string ServicesHint { get; } = string.Join(", ", GameBoost.Services.Select(s => s.Title)) + ". Voltam a funcionar ao desativar.";

    public ModoJogoViewModel(IUi ui, BoostService service)
    {
        _ui = ui;
        _service = service;
        Title = "Modo Jogo";
        Subtitle = "Prepara o PC antes da partida e desfaz depois";
        Icon = Icons.Rocket;
        // O automático pode ativar ou desativar com a tela aberta.
        service.Changed += () => { if (!Working) _ = Reload(); };
    }

    public override Task OnOpenAsync() => Reload();

    partial void OnPauseServicesChanged(bool value) => SaveChoices();
    partial void OnPurgeStandbyChanged(bool value) => SaveChoices();
    partial void OnPauseWifiScanChanged(bool value) => SaveChoices();
    partial void OnReopenChanged(bool value) => SaveChoices();
    partial void OnAutoActivateChanged(bool value)
    {
        if (_loading) return;
        _service.AutoActivate = value;
        _ui.Toast(value
            ? "Modo Jogo automático ligado: ativa quando um jogo da tela Jogos abrir e desativa quando ele fechar."
            : "Modo Jogo automático desligado.");
    }

    [RelayCommand]
    private async Task Reload()
    {
        var running = await Task.Run(_service.Boost.Running);
        var chosen = State.Apps ?? [.. GameBoost.Apps.Where(a => a.Default).Select(a => a.Id)];

        _loading = true;
        Apps.Clear();
        foreach (var (app, memory, count) in running.OrderByDescending(r => r.Memory))
            Apps.Add(new BoostAppViewModel(app, memory, count, chosen.Contains(app.Id), this));
        PauseServices = State.PauseServices && IsAdmin;
        PurgeStandby = State.PurgeStandby && IsAdmin;
        PauseWifiScan = State.PauseWifiScan && IsAdmin;
        Reopen = State.Reopen;
        AutoActivate = State.AutoActivate;
        _loading = false;

        NoApps = Apps.Count == 0;
        Refresh();
    }

    private void Refresh()
    {
        Active = State.Active;
        var parts = new List<string>();
        if (State.Closed.Count > 0) parts.Add(State.Closed.Count == 1 ? "1 programa fechado" : $"{State.Closed.Count} programas fechados");
        if (State.StoppedServices.Count > 0) parts.Add(State.StoppedServices.Count == 1 ? "1 serviço pausado" : $"{State.StoppedServices.Count} serviços pausados");
        if (State.PausedWifi.Count > 0) parts.Add("busca de redes Wi-Fi pausada");
        if (State.FreedBytes > 0) parts.Add($"{ByteSize.Text(State.FreedBytes)} liberados");
        var by = State.AutoGame is null ? "" : " pelo modo automático";
        ActiveText = $"Ativo desde {State.Since:HH:mm}{by}" + (parts.Count > 0 ? " · " + string.Join(" · ", parts) : "");
        Badge = Active ? "ATIVO" : AutoActivate ? "AUTOMÁTICO" : null;
    }

    internal void SaveChoices()
    {
        if (_loading) return;
        // Programas que não estão abertos agora mantêm a escolha anterior.
        var visible = Apps.Select(a => a.App.Id).ToHashSet();
        var previous = State.Apps ?? [.. GameBoost.Apps.Where(a => a.Default).Select(a => a.Id)];
        State.Apps = [.. previous.Where(id => !visible.Contains(id)), .. Apps.Where(a => a.Selected).Select(a => a.App.Id)];
        State.PauseServices = PauseServices;
        State.PurgeStandby = PurgeStandby;
        State.PauseWifiScan = PauseWifiScan;
        State.Reopen = Reopen;
        State.Save();
    }

    [RelayCommand]
    private async Task Activate()
    {
        if (Working || Active) return;
        var apps = Apps.Where(a => a.Selected).ToList();
        if (apps.Count > 0 && !await _ui.Confirm("Ativar Modo Jogo",
                $"Fechar {string.Join(", ", apps.Select(a => a.Name))}? Salve o que estiver aberto neles: o que não estiver salvo pode ser perdido.", "Ativar"))
            return;

        Working = true;
        BoostReport report;
        using (var busy = _ui.Busy("Ativando Modo Jogo"))
            report = await _service.Activate(new BoostOptions([.. apps.Select(a => a.App.Id)], PauseServices && IsAdmin, PurgeStandby && IsAdmin, PauseWifiScan && IsAdmin), busy);
        Working = false;
        await Reload();
        _ui.Toast(report.Problems.Count > 0 ? "Modo Jogo ativo, com avisos: " + string.Join(" ", report.Problems) : "Modo Jogo ativo. Bom jogo!", report.Problems.Count > 0);
    }

    [RelayCommand]
    private async Task Deactivate()
    {
        if (Working || !Active) return;
        Working = true;
        IReadOnlyList<string> problems;
        using (var busy = _ui.Busy("Desativando Modo Jogo"))
            problems = await _service.Deactivate(busy);
        Working = false;
        await Reload();
        _ui.Toast(problems.Count > 0 ? string.Join(" ", problems) : "Modo Jogo desativado. Tudo voltou ao normal.", problems.Count > 0);
    }
}
