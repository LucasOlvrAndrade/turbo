using Turbo.Core.Bench;
using Xunit;

namespace Turbo.Core.Tests;

public class BenchTests
{
    private static BenchMetric M(string id) => Benchmark.Metrics.Single(m => m.Id == id);

    [Fact]
    public void Diferenca_dentro_da_variacao_normal_conta_como_igual()
    {
        var before = new BenchResult { CpuSingle = 1000, RamUsedGb = 4.0 };
        Assert.Equal(Verdict.Same, Benchmark.Delta(M("cpu1"), before, before with { CpuSingle = 1020 }).Verdict);
        Assert.Equal(Verdict.Better, Benchmark.Delta(M("cpu1"), before, before with { CpuSingle = 1100 }).Verdict);
        Assert.Equal(Verdict.Worse, Benchmark.Delta(M("cpu1"), before, before with { CpuSingle = 900 }).Verdict);
    }

    [Fact]
    public void Em_metrica_que_quanto_menor_melhor_a_queda_e_ganho()
    {
        var before = new BenchResult { RamUsedGb = 4.0, Processes = 200 };
        var d = Benchmark.Delta(M("ram"), before, before with { RamUsedGb = 3.0 });
        Assert.Equal(Verdict.Better, d.Verdict);
        Assert.Equal(-25, d.Percent!.Value, 3);
        Assert.Equal(Verdict.Worse, Benchmark.Delta(M("proc"), before, before with { Processes = 230 }).Verdict);
    }

    [Fact]
    public void Sem_um_dos_lados_nao_ha_veredito()
    {
        var r = new BenchResult { BootSeconds = null, DiskRead = 500 };
        Assert.Equal(Verdict.Unknown, Benchmark.Delta(M("boot"), r, r with { BootSeconds = 30 }).Verdict);
        Assert.Equal(Verdict.Unknown, Benchmark.Delta(M("diskr"), null, r).Verdict);
        Assert.Equal(Verdict.Same, Benchmark.Delta(M("dpc"), r, r).Verdict); // 0 → 0
        Assert.Equal(Verdict.Worse, Benchmark.Delta(M("dpc"), r, r with { DpcPercent = 1 }).Verdict); // 0 → algo, sem percentual
        Assert.Null(Benchmark.Delta(M("dpc"), r, r with { DpcPercent = 1 }).Percent);
    }

    [Fact]
    public void Comparacao_traz_todas_as_metricas_uma_vez()
    {
        var deltas = Benchmark.Compare(new BenchResult(), new BenchResult());
        Assert.Equal(Benchmark.Metrics.Count, deltas.Count);
        Assert.Equal(Benchmark.Metrics.Count, Benchmark.Metrics.Select(m => m.Id).Distinct().Count());
    }

    [Fact]
    public void Percentil_usa_o_valor_da_posicao()
    {
        double[] v = [.. Enumerable.Range(1, 100).Select(i => (double)i)];
        Assert.Equal(99, Benchmark.Percentile(v, 99));
        Assert.Equal(50, Benchmark.Percentile(v, 50));
        Assert.Equal(7, Benchmark.Percentile([7], 99));
        Assert.Equal(0, Benchmark.Percentile([], 99));
    }

    [Fact]
    public void Tempo_de_boot_sai_do_xml_do_evento()
    {
        const string xml = "<Event><EventData><Data Name='BootTsVersion'>2</Data><Data Name='BootTime'>41234</Data><Data Name='MainPathBootTime'>12000</Data></EventData></Event>";
        Assert.Equal(41.234, Benchmark.ParseBootSeconds(xml)!.Value, 3);
        Assert.Null(Benchmark.ParseBootSeconds("Acesso negado."));
        Assert.Null(Benchmark.ParseBootSeconds("<Data Name='BootTime'>0</Data>"));
    }

    [Fact]
    public void Referencia_e_a_escolhida_ou_a_mais_antiga()
    {
        var (a, b, c) = (new BenchResult { At = new DateTime(2026, 1, 1) }, new BenchResult { At = new DateTime(2026, 1, 2) }, new BenchResult { At = new DateTime(2026, 1, 3) });
        var h = new BenchHistory { Results = [b, c, a] };
        Assert.Same(a, h.ReferenceResult);
        Assert.Same(c, h.Latest);
        h.Reference = b.At;
        Assert.Same(b, h.ReferenceResult);
        h.Reference = new DateTime(2020, 1, 1); // referência apagada: volta para a mais antiga
        Assert.Same(a, h.ReferenceResult);
        Assert.Null(new BenchHistory().ReferenceResult);
    }

    [Fact]
    public void Resolucao_do_temporizador_e_lida_do_sistema()
    {
        // No Windows fica entre 0,5 ms e 15,6 ms.
        Assert.InRange(Benchmark.TimerResolutionMs(), 0.4, 16);
    }
}
