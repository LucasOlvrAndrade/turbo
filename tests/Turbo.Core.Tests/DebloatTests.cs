using Turbo.Core.Apps;
using Turbo.Core.Debloat;
using Turbo.Core.Tweaks;
using Xunit;

namespace Turbo.Core.Tests;

public class DebloatTests : IDisposable
{
    private const string Cv = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"turbo-debloat-{Guid.NewGuid():N}.json");
    private readonly FakeRegistry _reg = new();

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    private TweakEngine Engine(int build)
    {
        _reg.Write(Cv, "CurrentBuildNumber", RegKind.String, build.ToString());
        return new TweakEngine(new TweakContext(_reg, new FakeRunner()), new TweakStore(_file), DebloatCatalog.Tweaks);
    }

    private static IEnumerable<RegValue> Values(ITweakAction a) => a switch
    {
        VersionedAction v => Values(v.Inner),
        RegistryAction r => r.Values,
        _ => [],
    };

    [Fact]
    public void Ids_sao_unicos_inclusive_com_as_otimizacoes_e_as_categorias_existem()
    {
        var ids = Catalog.Tweaks.Concat(DebloatCatalog.Tweaks).Select(t => t.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        var cats = DebloatCatalog.Categories.Select(c => c.Id).ToHashSet();
        Assert.All(DebloatCatalog.All, t => Assert.Contains(t.Category, cats));
        Assert.Equal(DebloatCatalog.Tweaks.Count + 5, DebloatCatalog.All.Count); // 5 vêm das Otimizações
    }

    [Fact]
    public void Dois_ajustes_nunca_mexem_no_mesmo_valor()
    {
        // Se mexessem, reverter um desfaria o outro e o backup guardaria o valor errado.
        var all = Catalog.Tweaks.Concat(DebloatCatalog.Tweaks).SelectMany(t => Values(t.Action)).Select(v => $"{v.Path}|{v.Name}".ToUpperInvariant());
        Assert.Empty(all.GroupBy(v => v).Where(g => g.Count() > 1).Select(g => g.Key));
    }

    [Fact]
    public void Recomendados_tem_risco_baixo() =>
        Assert.All(DebloatCatalog.All.Where(t => t.Recommended), t => Assert.Equal(Risk.Low, t.Risk));

    [Theory]
    [InlineData(19045, "debloat-noticias", true)]
    [InlineData(19045, "debloat-cortana", true)]
    [InlineData(19045, "debloat-widgets", false)]
    [InlineData(19045, "debloat-menu-classico", false)]
    [InlineData(19045, "debloat-extensoes", true)]
    [InlineData(26200, "debloat-noticias", false)]
    [InlineData(26200, "debloat-widgets", true)]
    [InlineData(26200, "debloat-recall", true)]
    [InlineData(22631, "debloat-recall", false)]
    [InlineData(22631, "debloat-chat", true)]
    [InlineData(26200, "debloat-chat", false)]
    public void Cada_versao_do_windows_so_recebe_o_que_existe_nela(int build, string id, bool available)
    {
        var engine = Engine(build);
        Assert.Equal(available, engine.GetStatus().Single(s => s.Tweak.Id == id).Available);
        Assert.Equal(available, engine.Apply(id).Ok);
    }

    [Theory]
    [InlineData(19045)]
    [InlineData(26200)]
    public void Aplicar_e_reverter_tudo_devolve_o_registro_ao_estado_inicial(int build)
    {
        var engine = Engine(build);
        // Metade dos valores já existe com algo diferente do padrão, para provar que volta ao anterior.
        var i = 0;
        foreach (var v in DebloatCatalog.Tweaks.SelectMany(t => Values(t.Action)))
            if (i++ % 2 == 0 && v.Kind == RegKind.DWord) _reg.Write(v.Path, v.Name, v.Kind, 77);
        var before = _reg.Values.ToDictionary();

        var usable = engine.GetStatus().Where(s => s.Available).Select(s => s.Tweak.Id).ToList();
        Assert.All(usable, id => Assert.True(engine.Apply(id).Ok, id));
        Assert.NotEqual(before.Count, _reg.Values.Count);
        Assert.All(usable, id => Assert.True(engine.Revert(id).Ok, id));

        Assert.Equal(before.OrderBy(x => x.Key), _reg.Values.OrderBy(x => x.Key));
    }

    [Fact]
    public void Apagar_chave_ampla_e_recusado() =>
        Assert.Throws<InvalidOperationException>(() => new WindowsRegistry().DeleteTree(@"HKCU\Software\Turbo-nao-existe"));

    [Fact]
    public void Valor_padrao_vazio_e_remocao_da_chave_funcionam_no_registro_real()
    {
        // O menu clássico depende disso. Usa uma chave própria, que não afeta o Windows.
        var reg = new WindowsRegistry();
        var key = $@"HKCU\Software\TurboTests\Debloat\{Guid.NewGuid():N}";
        try
        {
            reg.Write(key + @"\InprocServer32", "", RegKind.String, "");
            Assert.True(reg.Read(key + @"\InprocServer32", "") is { Exists: true, Value: "" });

            reg.DeleteTree(key);

            Assert.False(reg.Read(key + @"\InprocServer32", "").Exists);
            reg.DeleteTree(key); // não falha quando já não existe
        }
        finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\TurboTests", false); }
    }
}

public class KnownAppsTests
{
    private static AppxApp Weather => new("Microsoft.BingWeather", "Microsoft.BingWeather_4.5_x64__8wekyb3d8bbwe", true, null) { Title = "Clima" };

    [Theory]
    [InlineData("king.com.CandyCrushSaga", "Candy Crush", true)]
    [InlineData("4DF9E0F8.Netflix", "Netflix", false)]
    [InlineData("Microsoft.OutlookForWindows", "Outlook (novo)", false)]
    [InlineData("microsoft.windowscommunicationsapps", "Email e Calendário", true)]
    public void Reconhece_pelo_nome_ou_por_parte_dele(string package, string title, bool suggested)
    {
        var app = AppxManager.Classify([(package, package + "_1.0_x64__abc123")]).Single();
        Assert.Equal((title, suggested, true), (app.Title, app.Suggested, app.Known));
    }

    [Fact]
    public void Apps_que_outros_dependem_tem_aviso_e_nao_sao_dispensaveis()
    {
        string[] risky = ["Microsoft.GetHelp", "Microsoft.XboxIdentityProvider", "Microsoft.WindowsTerminal", "E046963F.LenovoCompanion"];
        var list = AppxManager.Classify(risky.Select(r => (r, r + "_1_x64__a")));
        Assert.Equal(risky.Length, list.Count);
        Assert.All(list, a => { Assert.False(a.Suggested); Assert.NotNull(a.Caution); });
    }

    [Theory]
    [InlineData("Microsoft.LanguageExperiencePackpt-BR")]
    [InlineData("Microsoft.HEVCVideoExtension")]
    [InlineData("Microsoft.VP9VideoExtensions")]
    [InlineData("Microsoft.WebpImageExtension")]
    [InlineData("Microsoft.MicrosoftEdge.Stable")]
    [InlineData("MicrosoftWindows.Client.WebExperience")]
    public void Idiomas_codecs_e_pecas_do_sistema_nao_sao_oferecidos(string package) => Assert.Empty(AppxManager.Classify([(package, package + "_1")]));

    [Fact]
    public void Script_de_remocao_so_alcanca_todas_as_contas_quando_pedido()
    {
        Assert.DoesNotContain("-AllUsers", AppxManager.RemoveScript(Weather, allUsers: false));
        Assert.Contains("Remove-AppxPackage -AllUsers", AppxManager.RemoveScript(Weather, allUsers: true));
    }

    [Fact]
    public void Remover_app_inexistente_devolve_mensagem_legivel()
    {
        var app = new AppxApp("Turbo.NaoExiste", "Turbo.NaoExiste_1.0.0.0_x64__8wekyb3d8bbwe", false, null);
        var (ok, message) = AppxManager.Remove(app, allUsers: false);
        Assert.False(ok);
        Assert.False(string.IsNullOrWhiteSpace(message));
        Assert.DoesNotContain("CLIXML", message);
    }

    [Fact]
    public void Historico_guarda_o_link_da_store_sem_repetir()
    {
        var file = Path.Combine(Path.GetTempPath(), $"turbo-removed-{Guid.NewGuid():N}.json");
        try
        {
            new RemovedApps(file).Add(Weather);
            new RemovedApps(file).Add(Weather);
            var saved = Assert.Single(new RemovedApps(file).Load());
            Assert.Equal("ms-windows-store://pdp/?PFN=Microsoft.BingWeather_8wekyb3d8bbwe", saved.StoreLink);
        }
        finally { File.Delete(file); }
    }
}
