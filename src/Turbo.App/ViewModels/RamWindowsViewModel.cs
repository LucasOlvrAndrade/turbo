using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Hardware;
using Turbo.Core.Memory;
using Turbo.Core.Tweaks;

namespace Turbo.App.ViewModels;

/// <summary>Uma fatia da RAM em uso.</summary>
public sealed partial class RamSliceViewModel(string name, string hint, string color) : ObservableObject
{
    public string Name { get; } = name;
    public string Hint { get; } = hint;
    public string Color { get; } = color;

    [ObservableProperty] private string _size = "—";
    [ObservableProperty] private double _share;

    public void Set(long bytes, long total)
    {
        Size = Formatting.Bytes(bytes);
        Share = total > 0 ? (double)bytes / total : 0;
    }
}

/// <summary>Algo que pode sair da RAM: um ajuste do Windows ou um serviço de outro programa.</summary>
public sealed partial class RamCutViewModel(RamWindowsViewModel owner, Tweak tweak, string title, string detail, bool on, string? size = null) : ObservableObject
{
    public Tweak Tweak { get; } = tweak;
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    public string? Size { get; } = size;
    public bool On { get; } = on;
    public bool Reboot => Tweak.Reboot;
    public bool Risky => Tweak.Risk == Risk.Medium;

    [RelayCommand]
    private async Task Toggle()
    {
        await owner.Toggle(this);
        OnPropertyChanged(nameof(On)); // se não mudou, a chave volta para a posição real
    }
}

public sealed record RamKeptViewModel(string Name, string Reason, string Size);

/// <summary>
/// Tela RAM do Windows: para onde vai a memória que a lista de apps não explica
/// (processos do Windows, serviços de outros programas, núcleo e drivers) e o que dá para tirar de lá.
/// </summary>
public sealed partial class RamWindowsViewModel : PageViewModel
{
    /// <summary>Ajustes que já existem no Turbo e reduzem a RAM usada pelo Windows. Definidos em Otimizações e Debloat.</summary>
    private static readonly string[] WindowsCuts =
        ["svchost-split", "apps-segundo-plano", "debloat-widgets", "debloat-edge-segundo-plano", "svc-diagtrack", "svc-mapas", "isolamento-nucleo"];

    private readonly IUi _ui;
    private readonly TweakEngine _engine;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private RamBreakdown? _last;
    private bool _reading;

    private readonly RamSliceViewModel
        _apps = new("Seus aplicativos", "O que você abriu. Dá para liberar ou suspender na tela Memória.", "#A56BFF"),
        _third = new("Programas em segundo plano", "Serviços que outros programas deixaram ligados.", "#FF5A1F"),
        _windows = new("Processos do Windows", "Serviços, área de trabalho e antivírus do Windows.", "#4C8DFF"),
        _kernel = new("Núcleo e drivers", "Não dá para cortar direto. Se só cresce, costuma ser driver com defeito.", "#35C46A"),
        _compressed = new("Memória comprimida", "Dados de apps parados, compactados para caber mais.", "#F5A524"),
        _rest = new("Compartilhada e controle", "Calculada por diferença: partes usadas por vários programas, proteção do Windows e controle da própria memória.", "#6B6B74");

    public IReadOnlyList<RamSliceViewModel> Slices { get; }
    public ObservableCollection<RamCutViewModel> Windows { get; } = [];
    public ObservableCollection<RamCutViewModel> Services { get; } = [];
    public ObservableCollection<RamKeptViewModel> Kept { get; } = [];

    [ObservableProperty] private string _inUse = "—";
    [ObservableProperty] private string _total = "—";
    [ObservableProperty] private string _background = "Medindo…";
    [ObservableProperty] private string _comparison = "";
    [ObservableProperty] private bool _noServices;
    [ObservableProperty] private bool _hasKept;

    public RamWindowsViewModel(IUi ui, TweakEngine engine)
    {
        _ui = ui;
        _engine = engine;
        Slices = [_apps, _third, _windows, _kernel, _compressed, _rest];
        Title = "RAM do Windows";
        Subtitle = "A memória que some sem aparecer na lista de apps, e como recuperar parte dela";
        Icon = Icons.Pulse;
        _timer.Tick += async (_, _) => await Measure();
    }

    public override async Task OnOpenAsync()
    {
        _timer.Start();
        await Refresh();
    }

    public override void OnClose() => _timer.Stop();

    private async Task Refresh()
    {
        await Measure();
        await LoadCuts();
    }

    private async Task Measure()
    {
        if (_reading) return;
        _reading = true;
        try
        {
            if (await Task.Run(() => RamBreakdown.Read(BackgroundServices.IsThirdParty)) is not { } b) return;
            _last = b;
            InUse = Formatting.Bytes(b.InUse);
            Total = Formatting.Bytes(b.Total);
            _apps.Set(b.Apps, b.InUse);
            _third.Set(b.ThirdParty, b.InUse);
            _windows.Set(b.Windows, b.InUse);
            _kernel.Set(b.Kernel, b.InUse);
            _compressed.Set(b.Compressed, b.InUse);
            _rest.Set(b.Rest, b.InUse);
            Background = $"{Formatting.Bytes(b.Background)} em segundo plano: {b.BackgroundProcesses} processos, mais o núcleo e os drivers";
            Compare(b);
        }
        finally { _reading = false; }
    }

    private void Compare(RamBreakdown b)
    {
        if (RamBaseline.Load() is not { } before)
        {
            Comparison = "No primeiro corte, o Turbo guarda a medição de antes para você comparar depois de reiniciar.";
            return;
        }
        var diff = before.Background - b.Background;
        var procs = before.Processes - b.BackgroundProcesses;
        Comparison = $"Desde {before.At:dd/MM HH:mm}: {Formatting.Bytes(Math.Abs(diff))} {(diff >= 0 ? "a menos" : "a mais")} em segundo plano" +
                     (procs == 0 ? "." : $" e {Math.Abs(procs)} {(Math.Abs(procs) == 1 ? "processo" : "processos")} {(procs > 0 ? "a menos" : "a mais")}.") +
                     " Para uma comparação justa, reinicie e espere alguns minutos.";
    }

    private async Task LoadCuts()
    {
        var virtualization = _last?.Virtualization ?? false;
        try
        {
            var (status, services, memory) = await Task.Run(() =>
            {
                var s = BackgroundServices.Read(new WindowsRegistry());
                _engine.Register(s.Where(x => x.Keep is null).Select(x => BackgroundServices.TweakFor(x.Name, x.Display)));
                return (_engine.GetAllStatus().ToDictionary(x => x.Tweak.Id), s, AppMemory.Snapshot().ToDictionary(p => p.Pid, p => p.PrivateWorkingSet));
            });
            long BytesOf(BackgroundService s) => s.Running ? memory.GetValueOrDefault(s.Pid) : 0;
            string SizeOf(BackgroundService s) => s.Running ? Formatting.Bytes(BytesOf(s)) : "parado";

            Windows.Clear();
            foreach (var id in WindowsCuts)
            {
                if (!status.TryGetValue(id, out var t) || !t.Available) continue;
                // só aparece em PC com a proteção por virtualização ligada (ou já desligada por aqui)
                if (id == "isolamento-nucleo" && !virtualization && !t.Active) continue;
                Windows.Add(new(this, t.Tweak, t.Tweak.Title, t.Tweak.Description, t.Active));
            }

            Services.Clear();
            Kept.Clear();
            foreach (var s in services.OrderByDescending(BytesOf))
            {
                if (s.Keep is not null)
                {
                    if (s.Running) Kept.Add(new(s.Display, s.Keep, SizeOf(s)));
                    continue;
                }
                var on = status.TryGetValue(BackgroundServices.IdOf(s.Name), out var st) && st is { Active: true, AppliedAt: not null };
                if (!on && !(s.Start == 2 && s.Running)) continue; // os que já são sob demanda não pesam no início
                var state = !on ? "Liga junto com o Windows" : s.Running ? "Sob demanda, em uso agora" : "Sob demanda";
                Services.Add(new(this, BackgroundServices.TweakFor(s.Name, s.Display), s.Display, $"{s.Company} · {state}", on, SizeOf(s)));
            }
            NoServices = Services.Count == 0;
            HasKept = Kept.Count > 0;
        }
        catch (Win32Exception) { _ui.Toast("Não foi possível listar os serviços do Windows.", true); }
    }

    private void KeepBaseline()
    {
        if (_last is { } b && RamBaseline.Load() is null) new RamBaseline(DateTime.Now, b.Background, b.BackgroundProcesses).Save();
    }

    internal async Task Toggle(RamCutViewModel row)
    {
        var t = row.Tweak;
        if (t.RequiresAdmin && !_ui.IsAdmin) { _ui.Toast("Abra o Turbo como administrador para fazer esta mudança.", true); return; }
        var service = t.Id.StartsWith(BackgroundServices.Prefix, StringComparison.Ordinal);
        if (!row.On && service && !await _ui.Confirm($"Deixar sob demanda: {row.Title}",
                "O serviço para agora e deixa de ligar junto com o Windows. O programa continua instalado e pode ligá-lo quando precisar, " +
                "mas o que ele fazia sozinho em segundo plano (acesso remoto, atualização, sincronização, luzes e teclas de periféricos) pode parar até você abrir o programa. " +
                "Se você está usando este PC por acesso remoto com ele, a conexão cai. Dá para desfazer aqui ou em Backups.", "Deixar sob demanda")) return;
        if (!row.On && row.Risky && !await _ui.Confirm(t.Title, t.Description + " Dá para desfazer aqui ou em Backups.", "Aplicar", danger: true)) return;

        if (!row.On) KeepBaseline();
        var r = await Task.Run(() => row.On ? _engine.Revert(t.Id) : _engine.Apply(t.Id));
        _ui.Toast(!r.Ok ? r.Error ?? "Falhou." : (row.On ? "Desfeito: " : "Aplicado: ") + row.Title + (t.Reboot ? ". Reinicie o PC para valer." : "."), !r.Ok);
        await Refresh();
    }

    [RelayCommand]
    private async Task ApplySafe()
    {
        var pending = Windows.Where(w => !w.On && !w.Risky).ToList();
        if (pending.Count == 0) { _ui.Toast("Os cortes de baixo risco já estão aplicados."); return; }
        if (!_ui.IsAdmin) { _ui.Toast("Abra o Turbo como administrador para aplicar os cortes.", true); return; }
        if (!await _ui.Confirm("Cortes de baixo risco", "Serão aplicados:\n\n" + string.Join("\n", pending.Select(w => "• " + w.Title)) +
                "\n\nOs serviços de outros programas não entram: esses você escolhe um por um. Tudo pode ser desfeito em Backups.", "Aplicar")) return;
        KeepBaseline();
        var failed = 0;
        using (var busy = _ui.Busy("Aplicando cortes"))
            foreach (var w in pending)
            {
                busy.Set(w.Title);
                if (!(await Task.Run(() => _engine.Apply(w.Tweak.Id))).Ok) failed++;
            }
        _ui.Toast($"{pending.Count - failed} de {pending.Count} aplicados." + (pending.Any(w => w.Reboot) ? " Reinicie o PC para valer." : ""), failed > 0);
        await Refresh();
    }

    [RelayCommand]
    private void ResetBaseline()
    {
        if (_last is not { } b) return;
        new RamBaseline(DateTime.Now, b.Background, b.BackgroundProcesses).Save();
        Compare(b);
        _ui.Toast("Medição de agora guardada como ponto de comparação.");
    }

    [RelayCommand] private void OpenApps() => _ui.Navigate("memoria");
    [RelayCommand] private void OpenStartup() => _ui.Navigate("sistema");
}
