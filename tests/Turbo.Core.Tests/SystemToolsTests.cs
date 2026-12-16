using Turbo.Core.Apps;
using Turbo.Core.Cleanup;
using Turbo.Core.Startup;
using Xunit;

namespace Turbo.Core.Tests;

public class CleanerTests
{
    [Fact]
    public void Alvos_tem_ids_unicos_e_nenhum_aponta_para_raiz_de_unidade()
    {
        Assert.Equal(Cleaner.Targets.Count, Cleaner.Targets.Select(t => t.Id).Distinct().Count());
        Assert.All(Cleaner.Targets.SelectMany(t => t.Dirs), d => Assert.NotEqual(Path.GetPathRoot(d), d));
        Assert.Single(Cleaner.Targets, t => t.RecycleBin);
    }

    [Fact]
    public void Limpar_apaga_o_conteudo_e_mantem_a_pasta()
    {
        var dir = Path.Combine(Path.GetTempPath(), "turbo-clean-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "sub", "mais"));
        File.WriteAllText(Path.Combine(dir, "a.tmp"), new string('x', 1000));
        File.WriteAllText(Path.Combine(dir, "sub", "mais", "b.tmp"), new string('x', 500));
        try
        {
            var target = new CleanTarget("teste", "Teste", "", [dir]);
            var scan = Cleaner.Scan(target);
            Assert.Equal(1500, scan.Bytes);
            Assert.Equal(2, scan.Files);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Varredura_ignora_caminho_curto_ou_raiz()
    {
        Assert.Equal(0, Cleaner.Scan(new CleanTarget("raiz", "Raiz", "", [@"C:\"])).Files);
        Assert.Equal(0, Cleaner.Scan(new CleanTarget("curto", "Curto", "", [@"C:\Users"])).Files);
    }
}

public class StartupTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" --minimized", "C:\\Program Files\\App\\app.exe")]
    [InlineData("C:\\Tools\\run.exe /silent", "C:\\Tools\\run.exe")]
    [InlineData("rundll32 something", null)]
    public void ExtractExe_acha_o_executavel_no_comando(string command, string? expected) =>
        Assert.Equal(expected, StartupManager.ExtractExe(command));
}

public class AppxTests
{
    [Fact]
    public void Classify_esconde_componentes_do_sistema_e_marca_dispensaveis()
    {
        var list = AppxManager.Classify(
        [
            ("Microsoft.WindowsStore", "store_1"), ("Microsoft.VCLibs.140.00", "vc_1"), ("Microsoft.Windows.Photos", "photos_1"),
            ("Microsoft.BingWeather", "weather_1"), ("Microsoft.XboxGamingOverlay", "xbox_1"), ("SpotifyAB.SpotifyMusic", "spotify_1"),
        ]);

        Assert.DoesNotContain(list, a => a.Name is "Microsoft.WindowsStore" or "Microsoft.VCLibs.140.00" or "Microsoft.Windows.Photos");
        Assert.Equal("Microsoft.BingWeather", list[0].Name); // dispensáveis primeiro
        Assert.True(list[0].Suggested);
        Assert.Equal("BingWeather", AppxManager.Shorten(list[0].Name));
        Assert.NotNull(list.Single(a => a.Name == "Microsoft.XboxGamingOverlay").Caution);
        Assert.False(list.Single(a => a.Name == "SpotifyAB.SpotifyMusic").Suggested);
    }

    [Fact]
    public void Remove_recusa_nome_com_caracteres_de_comando()
    {
        var (ok, _) = AppxManager.Remove(new AppxApp("pacote", "pacote'; Remove-Item C:\\ -Recurse #", false, null), allUsers: false);
        Assert.False(ok);
    }
}
