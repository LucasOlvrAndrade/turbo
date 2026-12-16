using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Tweaks;

namespace Turbo.App.ViewModels;

public sealed partial class BackupItemViewModel(TweakStatus status, bool locked, BackupsViewModel owner)
{
    public Tweak Tweak { get; } = status.Tweak;
    public string Title => Tweak.Title;
    public string When { get; } = $"Valor anterior salvo em {status.AppliedAt:dd/MM/yyyy HH:mm}";
    public bool CanRestore { get; } = !locked;

    [RelayCommand] private Task Restore() => owner.RestoreOne(this);
}

/// <summary>Tudo o que o Turbo alterou, com a opção de voltar ao valor anterior.</summary>
public sealed partial class BackupsViewModel : PageViewModel
{
    private readonly IUi _ui;
    private readonly TweakEngine _engine;

    public ObservableCollection<BackupItemViewModel> Items { get; } = [];

    [ObservableProperty] private bool _empty;
    [ObservableProperty] private bool _hasMany;
    [ObservableProperty] private string? _preExistingNote;
    [ObservableProperty] private bool _creating;

    public bool IsAdmin => _ui.IsAdmin;

    public BackupsViewModel(IUi ui, TweakEngine engine)
    {
        _ui = ui;
        _engine = engine;
        Title = "Backups";
        Subtitle = "Tudo o que o Turbo alterou e como voltar atrás";
        Icon = Icons.History;
    }

    public override Task OnOpenAsync() => Reload();

    private async Task Reload()
    {
        var status = await Task.Run(_engine.GetAllStatus);
        Items.Clear();
        foreach (var s in status.Where(s => s.Active && s.AppliedAt is not null).OrderByDescending(s => s.AppliedAt))
            Items.Add(new BackupItemViewModel(s, s.Tweak.RequiresAdmin && !_ui.IsAdmin, this));
        Empty = Items.Count == 0;
        HasMany = Items.Count > 1;
        Badge = $"{Items.Count} alterações salvas";
        var pre = status.Count(s => s.Active && s.AppliedAt is null);
        PreExistingNote = pre == 0 ? null : $"{pre} ajuste(s) já estavam ativos antes do Turbo (sem backup salvo). Revertê-los na tela de origem (Otimizações ou Debloat) aplica o padrão do Windows.";
    }

    internal async Task RestoreOne(BackupItemViewModel item)
    {
        var r = await Task.Run(() => _engine.Revert(item.Tweak.Id));
        _ui.Toast(r.Ok ? $"Restaurado: {item.Title}" : r.Error ?? "Falhou.", !r.Ok);
        await Reload();
    }

    [RelayCommand]
    private async Task RestoreAll()
    {
        var list = Items.Where(i => i.CanRestore).ToList();
        if (list.Count == 0 || !await _ui.Confirm("Restaurar tudo", $"Reverter {list.Count} ajustes para os valores salvos?", "Restaurar", danger: true)) return;
        var failed = 0;
        using (var busy = _ui.Busy("Restaurando"))
        {
            for (var i = 0; i < list.Count; i++)
            {
                busy.Set($"{i + 1} de {list.Count} — {list[i].Title}");
                var id = list[i].Tweak.Id;
                if (!(await Task.Run(() => _engine.Revert(id))).Ok) failed++;
            }
        }
        _ui.Toast($"{list.Count - failed} de {list.Count} restaurados.", failed > 0);
        await Reload();
    }

    [RelayCommand]
    private async Task CreateRestorePoint()
    {
        Creating = true;
        var (ok, error) = await Task.Run(() => RestorePoint.Create());
        Creating = false;
        _ui.Toast(ok ? "Ponto de restauração criado." : error ?? "Falhou.", !ok);
    }

    [RelayCommand]
    private void OpenSystemRestore()
    {
        try { Process.Start(new ProcessStartInfo("rstrui.exe") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { _ui.Toast("Não foi possível abrir a Restauração do Sistema.", true); }
    }
}
