using Turbo.Core.Hardware;
using Xunit;

namespace Turbo.Core.Tests;

public class FormattingTests
{
    [Theory]
    [InlineData(0UL, 0UL, 50UL, 100UL, 50)]     // metade do intervalo ocioso
    [InlineData(100UL, 200UL, 100UL, 300UL, 100)] // nada ocioso
    [InlineData(100UL, 200UL, 200UL, 300UL, 0)]   // tudo ocioso
    [InlineData(100UL, 200UL, 100UL, 200UL, 0)]   // sem tempo decorrido
    public void CpuUsage_calcula_o_percentual_ocupado(ulong prevIdle, ulong prevTotal, ulong idle, ulong total, int expected) =>
        Assert.Equal(expected, Formatting.CpuUsage(prevIdle, prevTotal, idle, total));

    [Fact]
    public void Uptime_mostra_dias_so_quando_passa_de_um_dia()
    {
        Assert.Equal("17h 19min", Formatting.Uptime(new TimeSpan(17, 19, 5)));
        Assert.Equal("3d 22h", Formatting.Uptime(new TimeSpan(3, 22, 10, 0)));
        Assert.Equal("0h 05min", Formatting.Uptime(TimeSpan.FromMinutes(5)));
    }

    [Theory]
    [InlineData(26, "DDR4")]
    [InlineData(34, "DDR5")]
    [InlineData(0, null)]
    public void MemoryType_traduz_o_codigo_smbios(int code, string? expected) =>
        Assert.Equal(expected, Formatting.MemoryType(code));

    [Fact]
    public void CpuName_remove_marcas_e_espacos() =>
        Assert.Equal("Intel Core i3-6100T @ 3.20GHz", Formatting.CpuName("Intel(R) Core(TM) i3-6100T CPU @ 3.20GHz"));

    [Fact]
    public void Bytes_escolhe_a_unidade()
    {
        Assert.Equal("512 B", Formatting.Bytes(512));
        Assert.Equal("2 KB", Formatting.Bytes(2048));
        Assert.Equal("1,5 MB", Formatting.Bytes(1572864));
        Assert.Equal("2,06 GB", Formatting.Bytes(2211908157));
    }
}
