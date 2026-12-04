using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Turbo.App.Controls;
using Turbo.Core.Net;
using Turbo.Core.Tweaks;

namespace Turbo.App.ViewModels;

internal static class Ms
{
    private static readonly CultureInfo Br = CultureInfo.GetCultureInfo("pt-BR");
    public static string Text(double? v) => v is null ? "—" : v.Value.ToString(v < 10 ? "0.0" : "0", Br) + " ms";
}

public sealed partial class DnsRowViewModel(RedeViewModel owner, DnsProvider? provider, string name, string servers, string hint) : ObservableObject
{
    public DnsProvider? Provider { get; } = provider;
    public string Name { get; } = name;
    public string Servers { get; } = servers;
    public string Hint { get; } = hint;
    /// <summary>Linha do DNS atual (roteador ou definido à mão fora do Turbo): só mede, não tem botão.</summary>
    public bool IsCurrent => Provider is null;

    [ObservableProperty] private string _time = "—";
    [ObservableProperty] private string _detail = "";
    [ObservableProperty] private bool _fastest;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanUse))] private bool _inUse;
    public double? Median { get; set; }

    public bool CanUse => Provider is not null && !InUse;

    [RelayCommand] private Task Use() => owner.Use(this);
}

public sealed partial class LatencyRowViewModel(LatencyTarget target) : ObservableObject
{
    public LatencyTarget Target { get; } = target;
    public string Name => Target.Name;
    public string Detail => Target.Detail;

    [ObservableProperty] private string _ping = "—";
    [ObservableProperty] private string _jitter = "—";
    [ObservableProperty] private string _loss = "—";
    /// <summary>"good", "ok", "bad" ou "unknown": define a cor do ping.</summary>
    [ObservableProperty] private string _kind = "unknown";

    public void Set(ProbeResult r)
    {
        Ping = r.Reachable ? Ms.Text(r.Median) : "sem resposta";
        Jitter = Ms.Text(r.Jitter);
        Loss = r.Loss.ToString("0", CultureInfo.InvariantCulture) + "%";
        Kind = r.Median switch { null => "bad", < 60 => "good", < 160 => "ok", _ => "bad" };
        if (r.Loss > 0 && Kind == "good") Kind = "ok";
    }
}

/// <summary>Tela Rede: escolhe o DNS mais rápido para esta conexão e mede a latência até os datacenters dos jogos.</summary>
public sealed partial class RedeViewModel : PageViewModel
{
    private readonly IUi _ui;
    private readonly TweakEngine _engine;

    public ObservableCollection<DnsRowViewModel> DnsRows { get; } = [];
    public ObservableCollection<LatencyRowViewModel> LatencyRows { get; } = [.. NetProbe.Targets.Select(t => new LatencyRowViewModel(t))];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Idle))] private bool _testing;
    [ObservableProperty] private string _step = "";
    [ObservableProperty] private string _dnsStatus = "";
    [ObservableProperty] private bool _turboDns;
    [ObservableProperty] private string? _advice;

    public bool Idle => !Testing;
    public bool IsAdmin => _ui.IsAdmin;

    public RedeViewModel(IUi ui, TweakEngine engine)
    {
        _ui = ui;
        _engine = engine;
        Title = "Rede";
        Subtitle = "DNS mais rápido e latência até os servidores";
        Icon = Icons.Globe;
    }

    private TweakStatus? ActiveDns() =>
        _engine.GetAllStatus().FirstOrDefault(s => s.Active && s.Tweak.Category == DnsProviders.Category);

    public override async Task OnOpenAsync()
    {
        if (Testing) return;
        await (_loading = Reload());
    }

    public override void OpenSection(string section)
    {
        if (section == "testar") _ = Test();
    }

    /// <summary>Última leitura do estado; o teste espera por ela para não medir uma lista vazia.</summary>
    private Task _loading = Task.CompletedTask;

    private async Task Reload()
    {
        var (active, current) = await Task.Run(() => (ActiveDns(), NetProbe.CurrentDnsServers()));
        var known = DnsProviders.All.SelectMany(p => new[] { p.Primary, p.Secondary }).ToHashSet();
        var others = current.Where(a => !known.Contains(a.ToString())).ToList();

        var old = DnsRows.ToDictionary(r => r.Provider?.Id ?? "atual");
        DnsRows.Clear();
        if (others.Count > 0)
            DnsRows.Add(Keep(old, "atual", new DnsRowViewModel(this, null, "DNS atual", string.Join(" · ", others),
                "O que a conexão usa hoje, normalmente entregue pelo roteador ou pela operadora.")));
        foreach (var p in DnsProviders.All)
            DnsRows.Add(Keep(old, p.Id, new DnsRowViewModel(this, p, p.Name, p.Servers, p.Hint)));
        foreach (var r in DnsRows) r.InUse = r.Provider is not null && active?.Tweak.Action is DnsAction a && a.Provider.Id == r.Provider.Id;

        TurboDns = active is not null;
        DnsStatus = active?.Tweak.Action is DnsAction d
            ? $"Em uso: {d.Provider.Name}, definido pelo Turbo."
            : current.Count == 0 ? "Nenhuma conexão ativa encontrada." : $"Em uso: {string.Join(" · ", current)} (automático ou definido fora do Turbo).";
        Badge = active?.Tweak.Action is DnsAction b ? $"DNS {b.Provider.Name}" : null;
    }

    /// <summary>Mantém o resultado do último teste ao recriar a linha.</summary>
    private static DnsRowViewModel Keep(Dictionary<string, DnsRowViewModel> old, string id, DnsRowViewModel row)
    {
        if (old.TryGetValue(id, out var o)) { row.Time = o.Time; row.Detail = o.Detail; row.Fastest = o.Fastest; row.Median = o.Median; }
        return row;
    }

    [RelayCommand]
    private async Task Test()
    {
        if (Testing) return;
        Testing = true;
        Advice = null;
        try
        {
            await _loading;
            if (DnsRows.Count == 0) await (_loading = Reload());
            foreach (var row in DnsRows)
            {
                Step = $"Testando DNS: {row.Name}";
                var server = row.Provider is { } p ? IPAddress.Parse(p.Primary) : IPAddress.Parse(row.Servers.Split(" · ")[0]);
                var r = await Task.Run(() => NetProbe.TestDns(server));
                row.Median = r.Median;
                row.Time = r.Reachable ? Ms.Text(r.Median) : "sem resposta";
                row.Detail = r.Loss > 0 ? $"{r.Loss:0}% sem resposta" : $"variação {Ms.Text(r.Jitter)}";
            }
            var best = DnsRows.Where(r => r.Median is not null).MinBy(r => r.Median);
            foreach (var r in DnsRows) r.Fastest = ReferenceEquals(r, best);

            foreach (var row in LatencyRows)
            {
                Step = $"Medindo latência: {row.Name}";
                row.Set(await NetProbe.TestLatency(row.Target));
            }

            var current = DnsRows.FirstOrDefault(r => r.InUse) ?? DnsRows.FirstOrDefault(r => r.IsCurrent);
            Advice = best switch
            {
                null => "Nenhum DNS respondeu. Confira se o PC está conectado à internet.",
                { InUse: true } => $"O DNS em uso ({best.Name}) já é o mais rápido desta conexão.",
                _ when current?.Median is { } c && best.Median is { } b && c - b < 3 =>
                    $"{best.Name} foi o mais rápido, mas a diferença para o DNS em uso é de menos de 3 ms: trocar não muda nada na prática.",
                { Provider: null } => "O DNS atual já é o mais rápido desta conexão.",
                _ when Tied(best).Count > 0 =>
                    $"{best.Name} foi o mais rápido, empatado com {string.Join(", ", Tied(best).Select(r => r.Name))} (menos de 2 ms de diferença): qualquer um deles serve. O DNS só pesa ao abrir conexões novas, não muda o ping dentro do jogo.",
                _ => $"{best.Name} foi o mais rápido nesta conexão. O DNS só pesa ao abrir conexões novas (entrar em partida, carregar lojas e páginas): não muda o ping dentro do jogo.",
            };
            _ui.Toast("Teste de rede concluído.");
        }
        finally
        {
            Testing = false;
            Step = "";
        }
    }

    /// <summary>Serviços públicos a menos de 2 ms do mais rápido: diferença que não se sente.</summary>
    private List<DnsRowViewModel> Tied(DnsRowViewModel best) =>
        [.. DnsRows.Where(r => !ReferenceEquals(r, best) && r.Provider is not null && r.Median - best.Median < 2)];

    internal async Task Use(DnsRowViewModel row)
    {
        if (row.Provider is null) return;
        if (!_ui.IsAdmin) { _ui.Toast("Trocar o DNS exige abrir o Turbo como administrador.", true); return; }
        var id = DnsProviders.Prefix + row.Provider.Id;
        var result = await Task.Run(() =>
        {
            // Volta primeiro ao DNS original: assim o backup salvo continua sendo o de antes do Turbo.
            if (ActiveDns() is { } on && on.Tweak.Id != id)
            {
                var r = _engine.Revert(on.Tweak.Id);
                if (!r.Ok) return r;
            }
            return _engine.Apply(id);
        });
        _ui.Toast(result.Ok ? $"DNS trocado para {row.Provider.Name}." : result.Error ?? "Não foi possível trocar o DNS.", !result.Ok);
        await Reload();
    }

    [RelayCommand]
    private async Task Restore()
    {
        if (await Task.Run(ActiveDns) is not { } on) return;
        if (!_ui.IsAdmin) { _ui.Toast("Restaurar o DNS exige abrir o Turbo como administrador.", true); return; }
        var r = await Task.Run(() => _engine.Revert(on.Tweak.Id));
        _ui.Toast(r.Ok ? "DNS anterior restaurado." : r.Error ?? "Não foi possível restaurar.", !r.Ok);
        await Reload();
    }
}
