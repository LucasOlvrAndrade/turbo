using System.Globalization;

namespace Turbo.Core.Fps;

/// <summary>Resumo de uma gravação a partir do tempo de cada quadro.</summary>
/// <param name="Low1">"1% baixo": FPS do quadro no percentil 99 de tempo (só 1% dos quadros foram mais lentos).</param>
/// <param name="Low01">"0,1% baixo": o mesmo no percentil 99,9. Mostra os piores engasgos.</param>
/// <param name="Stutters">Quadros que demoraram mais que o dobro do normal e mais de 25 ms: travadinhas que se sentem.</param>
public sealed record FpsStats(int Frames, double Seconds, double Average, double Low1, double Low01, double MedianMs, int Stutters)
{
    /// <summary>Menos que isso não dá estatística confiável (o jogo estava em menu, minimizado ou carregando).</summary>
    public const int MinFrames = 120;

    public static FpsStats? From(IReadOnlyList<double> frameMs)
    {
        var ms = frameMs.Where(x => x > 0 && x < 5000 && double.IsFinite(x)).ToList();
        if (ms.Count < MinFrames) return null;
        var total = ms.Sum();
        var sorted = ms.Order().ToList();
        var median = Percentile(sorted, 50);
        return new FpsStats(
            ms.Count,
            total / 1000,
            ms.Count / (total / 1000),
            1000 / Percentile(sorted, 99),
            1000 / Percentile(sorted, 99.9),
            median,
            ms.Count(x => x > Math.Max(25, median * 2)));
    }

    /// <summary>Percentil por interpolação linear entre os vizinhos (lista já ordenada).</summary>
    public static double Percentile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 1) return sorted[0];
        var pos = (sorted.Count - 1) * p / 100;
        var lo = (int)Math.Floor(pos);
        var hi = Math.Min(lo + 1, sorted.Count - 1);
        return sorted[lo] + (sorted[hi] - sorted[lo]) * (pos - lo);
    }
}

/// <summary>Leitura do CSV do PresentMon: uma linha por quadro apresentado.</summary>
public static class PresentMonCsv
{
    public const string FrameColumn = "MsBetweenPresents";
    public const string AppColumn = "Application";

    /// <summary>Tempo entre quadros (ms) de um executável. Colunas achadas pelo nome, então a ordem pode mudar entre versões.</summary>
    public static List<double> FrameTimes(IEnumerable<string> lines, string? exe = null)
    {
        var result = new List<double>();
        int frame = -1, app = -1;
        foreach (var line in lines)
        {
            if (line.Length == 0) continue;
            var cells = line.Split(',');
            if (frame < 0)
            {
                frame = Array.FindIndex(cells, c => c.Trim() == FrameColumn);
                app = Array.FindIndex(cells, c => c.Trim() == AppColumn);
                if (frame < 0) throw new InvalidDataException($"O arquivo do PresentMon não tem a coluna {FrameColumn}.");
                continue;
            }
            if (cells.Length <= frame) continue;
            if (exe is not null && app >= 0 && app < cells.Length && !string.Equals(cells[app], exe, StringComparison.OrdinalIgnoreCase)) continue;
            if (double.TryParse(cells[frame], NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) result.Add(v);
        }
        return result;
    }
}
