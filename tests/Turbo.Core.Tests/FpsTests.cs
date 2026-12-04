using Turbo.Core.Fps;
using Xunit;

namespace Turbo.Core.Tests;

public class FpsTests : IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"turbo-fps-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        if (File.Exists(_file)) File.Delete(_file);
    }

    [Fact]
    public void Quadros_constantes_dao_fps_igual_em_todas_as_medidas()
    {
        var s = FpsStats.From([.. Enumerable.Repeat(4.0, 1000)])!;
        Assert.Equal(1000, s.Frames);
        Assert.Equal(4, s.Seconds, 6);
        Assert.Equal(250, s.Average, 6);
        Assert.Equal(250, s.Low1, 6);
        Assert.Equal(250, s.Low01, 6);
        Assert.Equal(0, s.Stutters);
    }

    [Fact]
    public void Engasgos_derrubam_o_1_porcento_baixo_mas_pouco_a_media()
    {
        // 980 quadros de 5 ms (200 FPS) e 20 travadas de 50 ms (2% dos quadros).
        var frames = Enumerable.Repeat(5.0, 980).Concat(Enumerable.Repeat(50.0, 20)).ToList();
        var s = FpsStats.From(frames)!;
        Assert.Equal(1000 / 5.9, s.Average, 3);      // 1000 quadros em 5,9 s: a média ainda parece boa
        Assert.Equal(20, s.Low1, 3);                 // mas o 1% mais lento é a travada de 50 ms
        Assert.Equal(20, s.Low01, 3);
        Assert.Equal(20, s.Stutters);
        Assert.Equal(5, s.MedianMs);
    }

    [Fact]
    public void Poucos_quadros_nao_viram_estatistica()
    {
        Assert.Null(FpsStats.From([.. Enumerable.Repeat(16.6, FpsStats.MinFrames - 1)]));
        // Valores absurdos (zero, negativos, pausas de vários segundos) são descartados antes de contar.
        Assert.Null(FpsStats.From([.. Enumerable.Repeat(0.0, 500), .. Enumerable.Repeat(9000.0, 5)]));
    }

    [Fact]
    public void Percentil_interpola_entre_vizinhos()
    {
        double[] v = [10, 20, 30, 40];
        Assert.Equal(10, FpsStats.Percentile(v, 0));
        Assert.Equal(25, FpsStats.Percentile(v, 50));
        Assert.Equal(40, FpsStats.Percentile(v, 100));
        Assert.Equal(7, FpsStats.Percentile([7.0], 99));
    }

    [Fact]
    public void Csv_acha_as_colunas_pelo_nome_e_filtra_o_jogo()
    {
        string[] csv =
        [
            "Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,CPUStartTime,MsBetweenSimulationStart,MsBetweenPresents,MsBetweenDisplayChange",
            "cs2.exe,100,0x1,DXGI,0,512,1,Hardware: Independent Flip,1.0,NA,6.94,6.94",
            "cs2.exe,100,0x1,DXGI,0,512,1,Hardware: Independent Flip,1.1,NA,7.10,NA",
            "dwm.exe,50,0x2,Other,1,0,0,Composed: Flip,1.2,NA,16.6,16.6",
            "cs2.exe,100,0x1,DXGI,0,512,1,Hardware: Independent Flip,1.3,NA,NA,NA",
            "",
        ];
        Assert.Equal([6.94, 7.10], PresentMonCsv.FrameTimes(csv, "CS2.EXE"));
        Assert.Equal(3, PresentMonCsv.FrameTimes(csv).Count);
        Assert.Throws<InvalidDataException>(() => PresentMonCsv.FrameTimes(["Application,Outra", "a,1"]));
    }

    [Fact]
    public void Modo_automatico_dispara_uma_vez_por_partida()
    {
        var t = new FpsAutoTrigger();
        Assert.Null(t.Tick([], false));
        Assert.Equal("cs2.exe", t.Tick(["cs2.exe"], false));
        Assert.Null(t.Tick(["cs2.exe"], true));          // mesma partida, já gravando
        Assert.Null(t.Tick(["cs2.exe"], false));         // a gravação acabou mas o jogo segue aberto: não regrava
        Assert.Null(t.Tick([], false));                  // fechou
        Assert.Equal("cs2.exe", t.Tick(["cs2.exe"], false)); // abriu de novo: nova partida
    }

    [Fact]
    public void Jogo_aberto_durante_outra_gravacao_nao_dispara_depois()
    {
        var t = new FpsAutoTrigger();
        Assert.Equal("a.exe", t.Tick(["a.exe"], false));
        Assert.Null(t.Tick(["a.exe", "b.exe"], true));
        Assert.Null(t.Tick(["b.exe"], false));
    }

    [Fact]
    public void Historico_salva_compara_com_a_anterior_do_mesmo_jogo_e_limita_o_tamanho()
    {
        var h = FpsHistory.Load(_file);
        Assert.False(h.Auto); // começa desligado: o usuário precisa ligar
        var stats = FpsStats.From([.. Enumerable.Repeat(5.0, 200)])!;
        FpsSession S(string exe, int day) => new() { Game = exe, Exe = exe, At = new DateTime(2026, 12, day), Stats = stats };
        var a1 = S("a.exe", 1); var b1 = S("b.exe", 2); var a2 = S("a.exe", 3);
        h.Add(a1); h.Add(b1); h.Add(a2);
        h.Auto = true;
        h.Save();

        var back = FpsHistory.Load(_file);
        Assert.True(back.Auto);
        Assert.Equal(3, back.Sessions.Count);
        Assert.Equal(200, back.Sessions[0].Stats.Average, 6);
        Assert.Equal(a1.Id, back.Previous(back.Sessions.Single(s => s.Id == a2.Id))!.Id);
        Assert.Null(back.Previous(back.Sessions.Single(s => s.Id == b1.Id)));

        for (var i = 0; i < FpsHistory.Max + 10; i++) back.Add(S("c.exe", 1 + i % 28));
        Assert.Equal(FpsHistory.Max, back.Sessions.Count);
    }
}
