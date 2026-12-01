using System.Globalization;

namespace Turbo.Core.Hardware;

/// <summary>Textos curtos para números de hardware.</summary>
public static class Formatting
{
    private static readonly CultureInfo Pt = CultureInfo.GetCultureInfo("pt-BR");

    public static string Bytes(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.##", Pt) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.#", Pt) + " MB",
        >= 1L << 10 => (bytes / 1024).ToString(Pt) + " KB",
        _ => bytes.ToString(Pt) + " B",
    };

    public static string Uptime(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h" : $"{t.Hours}h {t.Minutes:00}min";

    /// <summary>Código SMBIOS do tipo de memória para o nome comercial.</summary>
    public static string? MemoryType(int smbiosType) => smbiosType switch
    {
        20 => "DDR",
        21 => "DDR2",
        24 => "DDR3",
        26 => "DDR4",
        34 => "DDR5",
        _ => null,
    };

    /// <summary>Tira marcas registradas e sobras do nome do processador.</summary>
    public static string CpuName(string raw)
    {
        var s = raw.Replace("(R)", "").Replace("(TM)", "").Replace("(tm)", "").Replace(" CPU", "").Replace(" Processor", "");
        return string.Join(' ', s.Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Percentual de uso entre duas leituras de tempo de CPU (ocioso e total acumulados).</summary>
    public static int CpuUsage(ulong prevIdle, ulong prevTotal, ulong idle, ulong total)
    {
        var dt = total - prevTotal;
        if (total <= prevTotal || dt == 0) return 0;
        var busy = 1.0 - (idle - prevIdle) / (double)dt;
        return Math.Clamp((int)Math.Round(busy * 100), 0, 100);
    }
}
