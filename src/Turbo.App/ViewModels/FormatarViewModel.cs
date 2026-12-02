using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Hardware;
using Turbo.Core.Install;

namespace Turbo.App.ViewModels;

public sealed partial class IsoItemViewModel(IsoFile iso) : ObservableObject
{
    public IsoFile Iso { get; } = iso;
    public string Version => Iso.Version;
    public string Name => Iso.Name;
    public string Detail { get; } = $"{Formatting.Bytes(iso.Bytes)}  ·  {System.IO.Path.GetDirectoryName(iso.Path)}";
    [ObservableProperty] private bool _isSelected;
}

public sealed partial class DiskItemViewModel(UsbDisk disk, string? problem) : ObservableObject
{
    public UsbDisk Disk { get; } = disk;
    public string Name => Disk.Name;
    public string Detail { get; } = $"{Formatting.Bytes(disk.Bytes)}  ·  Disco {disk.Number}{(disk.Letters.Length > 0 ? $"  ·  {string.Join(", ", disk.Letters.Split(',').Select(l => l + ":"))}" : "")}";
    public string? Problem { get; } = problem;
    public bool HasProblem => Problem is not null;
    public bool Usable => Problem is null;
    [ObservableProperty] private bool _isSelected;
}

public sealed record ReviewLine(string Label, string Value);

/// <summary>
/// Tela Formatar Windows: assistente que grava o pendrive de instalação com respostas automáticas.
/// O Turbo apaga somente o pendrive escolhido; o disco onde o Windows será instalado é escolhido no instalador.
/// </summary>
public sealed partial class FormatarViewModel : PageViewModel
{
    private static readonly string[] StepTitles = ["Versão", "Pendrive", "Opções", "Revisão"];
    private readonly IUi _ui;

    public ObservableCollection<IsoItemViewModel> Isos { get; } = [];
    public ObservableCollection<DiskItemViewModel> Disks { get; } = [];
    public ObservableCollection<ReviewLine> Review { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStep1), nameof(IsStep2), nameof(IsStep3), nameof(IsStep4), nameof(IsDone), nameof(CanGoBack), nameof(ShowNext), nameof(ShowWrite), nameof(ShowFooter))]
    private int _step = 1;

    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;
    public bool IsStep4 => Step == 4;
    public bool IsDone => Step == 5;
    public bool CanGoBack => Step is > 1 and < 5;
    public bool ShowNext => Step < 4;
    public bool ShowWrite => Step == 4;
    public bool ShowFooter => Step < 5;
    public bool IsAdmin => _ui.IsAdmin;
    public bool NotAdmin => !_ui.IsAdmin;

    [ObservableProperty] private bool _noIsos;
    [ObservableProperty] private bool _noDisks;
    [ObservableProperty] private bool _disksLoading;
    [ObservableProperty] private string _isoFolder = "";

    // opções
    [ObservableProperty] private string _accountName = Environment.UserName;
    [ObservableProperty] private string _edition = "";
    [ObservableProperty] private string _keyboard = "abnt2";
    [ObservableProperty] private bool _bypass;
    [ObservableProperty] private bool _minimalPrivacy = true;
    [ObservableProperty] private bool _isWindows11;
    [ObservableProperty] private string _doneDrive = "";

    private IsoItemViewModel? SelectedIso => Isos.FirstOrDefault(i => i.IsSelected);
    private DiskItemViewModel? SelectedDisk => Disks.FirstOrDefault(d => d.IsSelected);

    public FormatarViewModel(IUi ui)
    {
        _ui = ui;
        Title = "Formatar Windows";
        Subtitle = "Grava o pendrive e instala o Windows já configurado";
        Icon = Icons.Windows;
        Badge = "Etapa 1 de 4 · Versão";
        IsoFolder = UsbWriter.IsoFolders().FirstOrDefault(System.IO.Directory.Exists) ?? UsbWriter.IsoFolders()[0];
    }

    public override Task OnOpenAsync() => Isos.Count == 0 ? RefreshIsos() : Task.CompletedTask;

    public override void OpenSection(string section)
    {
        if (int.TryParse(section, out var n) && n is >= 1 and <= 4) _ = Jump(n);
    }

    // Usado só pela verificação por captura: abre uma etapa sem passar pelas validações.
    private async Task Jump(int step)
    {
        await RefreshIsos();
        if (Isos.Count > 0) SelectIso(Isos[0]);
        if (step >= 2) await RefreshDisks();
        if (step == 4) BuildReview();
        SetStep(step);
    }

    private void SetStep(int step)
    {
        Step = step;
        Badge = step <= 4 ? $"Etapa {step} de 4 · {StepTitles[step - 1]}" : "Pendrive pronto";
    }

    [RelayCommand]
    private async Task RefreshIsos()
    {
        var keep = SelectedIso?.Iso.Path;
        var found = await Task.Run(() => UsbWriter.FindIsos());
        var extra = Isos.Where(i => found.All(f => !f.Path.Equals(i.Iso.Path, StringComparison.OrdinalIgnoreCase)) && System.IO.File.Exists(i.Iso.Path)).Select(i => i.Iso).ToList();
        Isos.Clear();
        foreach (var iso in found.Concat(extra)) Isos.Add(new IsoItemViewModel(iso) { IsSelected = iso.Path == keep });
        NoIsos = Isos.Count == 0;
        if (SelectedIso is null && Isos.Count == 1) SelectIso(Isos[0]);
    }

    [RelayCommand]
    private void BrowseIso()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Imagem ISO do Windows (*.iso)|*.iso", Title = "Escolher a ISO do Windows" };
        if (dialog.ShowDialog() != true) return;
        var info = new System.IO.FileInfo(dialog.FileName);
        var item = Isos.FirstOrDefault(i => i.Iso.Path.Equals(info.FullName, StringComparison.OrdinalIgnoreCase));
        if (item is null) Isos.Add(item = new IsoItemViewModel(new IsoFile(info.FullName, UsbWriter.VersionOf(info.Name), info.Length)));
        NoIsos = false;
        SelectIso(item);
    }

    [RelayCommand]
    private void SelectIso(IsoItemViewModel item)
    {
        foreach (var i in Isos) i.IsSelected = ReferenceEquals(i, item);
        IsWindows11 = item.Iso.IsWindows11;
        if (!IsWindows11) Bypass = false;
    }

    [RelayCommand]
    private async Task RefreshDisks()
    {
        DisksLoading = true;
        var keep = SelectedDisk?.Disk.UniqueId;
        var isoBytes = SelectedIso?.Iso.Bytes ?? 0;
        var disks = await Task.Run(UsbWriter.ListDisks);
        Disks.Clear();
        foreach (var d in disks)
        {
            var problem = UsbWriter.WhyNot(d, isoBytes);
            Disks.Add(new DiskItemViewModel(d, problem) { IsSelected = problem is null && d.UniqueId == keep });
        }
        NoDisks = Disks.Count == 0;
        DisksLoading = false;
    }

    [RelayCommand]
    private void SelectDisk(DiskItemViewModel item)
    {
        if (!item.Usable) return;
        foreach (var d in Disks) d.IsSelected = ReferenceEquals(d, item);
    }

    [RelayCommand] private void SetEdition(string edition) => Edition = edition;
    [RelayCommand] private void SetKeyboard(string keyboard) => Keyboard = keyboard;

    private InstallOptions Options => new(AccountName.Trim(), Edition, Keyboard, Bypass && IsWindows11, MinimalPrivacy);

    private void BuildReview()
    {
        Review.Clear();
        Review.Add(new("Windows", SelectedIso is { } iso ? $"{iso.Version}  ·  {iso.Name}" : "–"));
        Review.Add(new("Pendrive (será apagado)", SelectedDisk is { } d ? $"{d.Name}  ·  {Formatting.Bytes(d.Disk.Bytes)}" : "–"));
        Review.Add(new("Idioma e teclado", $"Português (Brasil)  ·  {Keyboard switch { "abnt" => "ABNT", "us-intl" => "EUA Internacional", _ => "ABNT2" }}"));
        Review.Add(new("Conta local", $"{AccountName.Trim()} (administrador, sem senha)"));
        Review.Add(new("Edição", Edition switch { "home" => "Home", "pro" => "Pro", _ => "Escolher na instalação" }));
        Review.Add(new("Privacidade", MinimalPrivacy ? "Telemetria e sugestões no mínimo" : "Padrão do Windows"));
        if (IsWindows11) Review.Add(new("Requisitos do Windows 11", Bypass ? "Ignorar TPM, Secure Boot, RAM e CPU" : "Verificar normalmente"));
        Review.Add(new("Disco de destino", "Você escolhe na tela do instalador do Windows"));
    }

    [RelayCommand]
    private async Task Next()
    {
        switch (Step)
        {
            case 1:
                if (SelectedIso is null) { _ui.Toast("Escolha a ISO do Windows.", true); return; }
                SetStep(2);
                await RefreshDisks();
                break;
            case 2:
                if (SelectedDisk is null) { _ui.Toast("Escolha o pendrive.", true); return; }
                SetStep(3);
                break;
            case 3:
                if (Unattend.ValidateAccount(AccountName) is { } problem) { _ui.Toast(problem, true); return; }
                BuildReview();
                SetStep(4);
                break;
        }
    }

    [RelayCommand]
    private void Back()
    {
        if (CanGoBack) SetStep(Step - 1);
    }

    [RelayCommand]
    private async Task Write()
    {
        if (!_ui.IsAdmin) { _ui.Toast("Gravar o pendrive exige abrir o Turbo como administrador.", true); return; }
        if (SelectedIso is not { } iso || SelectedDisk is not { } disk) return;
        if (!await _ui.Confirm("Apagar o pendrive",
                $"TUDO o que está em \"{disk.Name}\" ({Formatting.Bytes(disk.Disk.Bytes)}, disco {disk.Disk.Number}) será apagado para gravar o instalador do {iso.Version}.\n\nNenhum outro disco é alterado.",
                "Apagar e gravar", danger: true)) return;

        (bool Ok, string? Error, char? Drive) result;
        var options = Options;
        using (var busy = _ui.Busy("Gravando o pendrive"))
        {
            busy.Set("Preparando…");
            result = await Task.Run(() => UsbWriter.Write(iso.Iso, disk.Disk, options, busy.Set));
        }
        if (!result.Ok)
        {
            _ui.Toast(result.Error ?? "A gravação falhou.", true);
            return;
        }
        DoneDrive = $"{result.Drive}:";
        SetStep(5);
    }

    [RelayCommand]
    private void Restart()
    {
        foreach (var d in Disks) d.IsSelected = false;
        SetStep(1);
    }

    [RelayCommand] private void OpenBios() => _ui.Navigate("bios");
}
