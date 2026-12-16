using Turbo.Core.Tweaks;
using Xunit;

namespace Turbo.Core.Tests;

/// <summary>Registro em memória: nenhum teste toca no registro real.</summary>
internal sealed class FakeRegistry : IRegistry
{
    public readonly Dictionary<string, (RegKind Kind, object Value)> Values = new(StringComparer.OrdinalIgnoreCase);
    public bool DenyWrites;

    private static string K(string path, string name) => $"{path}|{name}";

    public RegRead Read(string path, string name) => Values.TryGetValue(K(path, name), out var v) ? new RegRead(true, v.Kind, v.Value) : RegRead.Missing;

    public void Write(string path, string name, RegKind kind, object value)
    {
        if (DenyWrites) throw new UnauthorizedAccessException();
        Values[K(path, name)] = (kind, value);
    }

    public void Delete(string path, string name)
    {
        if (DenyWrites) throw new UnauthorizedAccessException();
        Values.Remove(K(path, name));
    }

    public void DeleteTree(string path)
    {
        if (DenyWrites) throw new UnauthorizedAccessException();
        foreach (var k in Values.Keys.Where(k => k.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase) || k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
            Values.Remove(k);
    }

    public IReadOnlyList<string> SubKeys(string path) =>
        Values.Keys.Where(k => k.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase))
            .Select(k => k[(path.Length + 1)..].Split('|')[0].Split('\\')[0]).Distinct().ToList();
}

internal sealed class FakeRunner(Func<string, string, (int, string)>? handler = null) : ICommandRunner
{
    public readonly List<string> Calls = [];

    public (int Code, string Output) Run(string exe, string args)
    {
        Calls.Add($"{exe} {args}");
        return handler?.Invoke(exe, args) ?? (0, "");
    }
}

public class TweakEngineTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"turbo-state-{Guid.NewGuid():N}.json");
    private readonly FakeRegistry _reg = new();
    private readonly FakeRunner _runner = new();

    private const string Key = @"HKCU\Software\Teste";
    private static readonly Tweak Sample = new("t", "desempenho", "Teste", "d", new RegistryAction(
        new RegValue(Key, "Existente", RegKind.String, "novo", "padrao"),
        new RegValue(Key, "Criado", RegKind.DWord, -1),
        new RegValue(Key, "Numero", RegKind.DWord, 7, 1)));

    private TweakEngine Engine(params Tweak[] tweaks) => new(new TweakContext(_reg, _runner), new TweakStore(_file), tweaks.Length > 0 ? tweaks : [Sample]);

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    [Fact]
    public void Aplicar_grava_os_valores_e_marca_como_ativo()
    {
        var engine = Engine();
        Assert.False(engine.GetStatus()[0].Active);

        Assert.True(engine.Apply("t").Ok);

        Assert.Equal("novo", _reg.Read(Key, "Existente").Value);
        Assert.Equal(-1, _reg.Read(Key, "Criado").Value);
        var status = engine.GetStatus()[0];
        Assert.True(status.Active);
        Assert.NotNull(status.AppliedAt);
    }

    [Fact]
    public void Reverter_volta_ao_valor_anterior_e_nao_ao_padrao()
    {
        _reg.Write(Key, "Existente", RegKind.String, "original");
        _reg.Write(Key, "Numero", RegKind.DWord, 3);
        var engine = Engine();
        engine.Apply("t");

        Assert.True(engine.Revert("t").Ok);

        Assert.Equal("original", _reg.Read(Key, "Existente").Value);
        Assert.Equal(3, _reg.Read(Key, "Numero").Value);
        Assert.False(_reg.Read(Key, "Criado").Exists); // não existia antes: é removido
        Assert.False(engine.GetStatus()[0].Active);
    }

    [Fact]
    public void Backup_sobrevive_a_reabrir_o_app()
    {
        _reg.Write(Key, "Existente", RegKind.String, "original");
        Engine().Apply("t");

        Assert.True(Engine().Revert("t").Ok); // motor novo, lendo o state.json do disco

        Assert.Equal("original", _reg.Read(Key, "Existente").Value);
    }

    [Fact]
    public void Sem_backup_reverter_usa_o_padrao_do_windows()
    {
        var engine = Engine();
        engine.Apply("t");
        File.Delete(_file);

        Assert.True(Engine().Revert("t").Ok);

        Assert.Equal("padrao", _reg.Read(Key, "Existente").Value);
        Assert.Equal(1, _reg.Read(Key, "Numero").Value);
        Assert.False(_reg.Read(Key, "Criado").Exists);
    }

    [Fact]
    public void Aplicar_de_novo_nao_sobrescreve_o_backup()
    {
        _reg.Write(Key, "Existente", RegKind.String, "original");
        var engine = Engine();
        engine.Apply("t");

        Assert.True(engine.Apply("t").Already);
        engine.Revert("t");

        Assert.Equal("original", _reg.Read(Key, "Existente").Value);
    }

    [Fact]
    public void Sem_permissao_devolve_erro_e_nao_registra_como_aplicado()
    {
        _reg.DenyWrites = true;
        var engine = Engine();

        var r = engine.Apply("t");

        Assert.False(r.Ok);
        Assert.Contains("administrador", r.Error);
        Assert.Null(engine.GetStatus()[0].AppliedAt);
    }

    [Fact]
    public void Servico_ausente_fica_indisponivel_e_servico_existente_e_desativado_e_restaurado()
    {
        var svc = new Tweak("s", "servicos", "Serviço", "d", new ServiceAction("Exemplo", 2));
        var engine = Engine(svc);
        Assert.False(engine.GetStatus()[0].Available);
        Assert.False(engine.Apply("s").Ok);

        const string key = @"HKLM\SYSTEM\CurrentControlSet\Services\Exemplo";
        _reg.Write(key, "Start", RegKind.DWord, 3);
        var runner = new FakeRunner((_, args) =>
        {
            // Simula o sc.exe alterando o tipo de inicialização.
            if (args.Contains("start= disabled")) _reg.Write(key, "Start", RegKind.DWord, 4);
            if (args.Contains("start= demand")) _reg.Write(key, "Start", RegKind.DWord, 3);
            return (0, "");
        });
        engine = new TweakEngine(new TweakContext(_reg, runner), new TweakStore(_file), [svc]);

        Assert.True(engine.Apply("s").Ok);
        Assert.Equal(4, _reg.Read(key, "Start").Value);
        Assert.True(engine.Revert("s").Ok);
        Assert.Equal(3, _reg.Read(key, "Start").Value); // volta para manual, que era o valor anterior
    }

    [Fact]
    public void Nagle_so_altera_interfaces_com_ip()
    {
        const string root = @"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
        _reg.Write($@"{root}\{{com-ip}}", "DhcpIPAddress", RegKind.String, "192.168.0.10");
        _reg.Write($@"{root}\{{sem-ip}}", "DhcpIPAddress", RegKind.String, "0.0.0.0");
        var engine = Engine(new Tweak("n", "rede", "Nagle", "d", new NagleAction()));

        Assert.True(engine.Apply("n").Ok);

        Assert.Equal(1, _reg.Read($@"{root}\{{com-ip}}", "TCPNoDelay").Value);
        Assert.False(_reg.Read($@"{root}\{{sem-ip}}", "TCPNoDelay").Exists);
        Assert.True(engine.Revert("n").Ok);
        Assert.False(_reg.Read($@"{root}\{{com-ip}}", "TCPNoDelay").Exists);
    }
}

public class CatalogTests
{
    [Fact]
    public void Ids_sao_unicos_e_as_categorias_existem()
    {
        Assert.Equal(Catalog.Tweaks.Count, Catalog.Tweaks.Select(t => t.Id).Distinct().Count());
        var cats = Catalog.Categories.Select(c => c.Id).ToHashSet();
        Assert.All(Catalog.Tweaks, t => Assert.Contains(t.Category, cats));
        Assert.Equal(37, Catalog.Tweaks.Count);
    }

    [Fact]
    public void Perfis_so_citam_ajustes_do_catalogo_e_crescem_do_seguro_ao_extremo()
    {
        var ids = Catalog.Tweaks.Select(t => t.Id).ToHashSet();
        Assert.All(Catalog.Profiles, p => Assert.All(p.Tweaks, id => Assert.Contains(id, ids)));
        var (safe, comp, extreme) = (Catalog.Profiles[0].Tweaks, Catalog.Profiles[1].Tweaks, Catalog.Profiles[2].Tweaks);
        Assert.All(safe, id => Assert.Contains(id, comp));
        Assert.All(comp, id => Assert.Contains(id, extreme));
    }

    [Fact]
    public void Perfil_seguro_e_recomendados_nao_tem_risco_medio()
    {
        var byId = Catalog.Tweaks.ToDictionary(t => t.Id);
        Assert.All(Catalog.Profiles[0].Tweaks, id => Assert.Equal(Risk.Low, byId[id].Risk));
        Assert.All(Catalog.Tweaks.Where(t => t.Recommended), t => Assert.Equal(Risk.Low, t.Risk));
        Assert.Contains(Catalog.Tweaks, t => t.Recommended);
    }
}
