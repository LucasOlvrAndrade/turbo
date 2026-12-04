using Turbo.Core.Games;
using Turbo.Core.Tweaks;
using Xunit;

namespace Turbo.Core.Tests;

public class GameLibraryTests
{
    [Fact]
    public void Bibliotecas_da_steam_saem_do_vdf()
    {
        const string vdf = "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t}\n\t\"1\"\n\t{\n\t\t\"path\"\t\t\"D:\\\\Jogos\"\n\t}\n}";
        Assert.Equal([@"C:\Program Files (x86)\Steam", @"D:\Jogos"], GameLibrary.ParseLibraryFolders(vdf));
    }

    [Fact]
    public void Manifesto_da_steam_da_nome_e_pasta()
    {
        var m = GameLibrary.ParseManifest("\"AppState\"\n{\n\t\"appid\"\t\t\"730\"\n\t\"name\"\t\t\"Counter-Strike 2\"\n\t\"installdir\"\t\t\"Counter-Strike Global Offensive\"\n}");
        Assert.Equal(("730", "Counter-Strike 2", "Counter-Strike Global Offensive"), m);
        Assert.Null(GameLibrary.ParseManifest("\"AppState\" { }"));
    }

    [Fact]
    public void Manifesto_da_epic_ignora_instalacao_incompleta()
    {
        var m = GameLibrary.ParseEpicManifest("""{"DisplayName":"Fortnite","InstallLocation":"D:/Epic/Fortnite","LaunchExecutable":"FortniteGame/Binaries/Win64/FortniteLauncher.exe","bIsIncompleteInstall":false}""");
        Assert.Equal(("Fortnite", @"D:\Epic\Fortnite", @"FortniteGame\Binaries\Win64\FortniteLauncher.exe"), m);
        Assert.Null(GameLibrary.ParseEpicManifest("""{"DisplayName":"X","InstallLocation":"D:/X","bIsIncompleteInstall":true}"""));
        Assert.Null(GameLibrary.ParseEpicManifest("isto não é json"));
    }

    [Fact]
    public void Executavel_ignora_instaladores_e_prefere_o_conhecido()
    {
        var dir = Path.Combine(Path.GetTempPath(), "turbo-game-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "game", "bin", "win64"));
        File.WriteAllBytes(Path.Combine(dir, "unins000.exe"), new byte[5000]);
        File.WriteAllBytes(Path.Combine(dir, "CrashReporter.exe"), new byte[4000]);
        File.WriteAllBytes(Path.Combine(dir, "jogo.exe"), new byte[1000]);
        File.WriteAllBytes(Path.Combine(dir, "pequeno.exe"), new byte[10]);
        File.WriteAllBytes(Path.Combine(dir, "game", "bin", "win64", "cs2.exe"), new byte[100]);
        try
        {
            Assert.Equal(Path.Combine(dir, "jogo.exe"), GameLibrary.FindExe(dir, "Um Jogo Qualquer"));
            Assert.Equal(Path.Combine(dir, "game", "bin", "win64", "cs2.exe"), GameLibrary.FindExe(dir, "Counter-Strike 2"));
            Assert.Null(GameLibrary.FindExe(Path.Combine(dir, "nao-existe"), "X"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Ajustes_do_jogo_gravam_so_no_registro_do_usuario_e_revertem()
    {
        var game = new Game("abc123", "Counter-Strike 2", "Steam", @"D:\Jogos\cs2", @"D:\Jogos\cs2\cs2.exe", true);
        var tweaks = GameLibrary.Tweaks(game);
        Assert.Equal(3, tweaks.Count);
        Assert.All(tweaks.Where(t => !t.Id.EndsWith(GameLibrary.CpuSuffix)), t => Assert.False(t.RequiresAdmin));
        Assert.True(tweaks.Single(t => t.Id.EndsWith(GameLibrary.CpuSuffix)).RequiresAdmin);
        Assert.Empty(GameLibrary.Tweaks(game with { Exe = null }));
        Assert.True(GameLibrary.IsCompetitive("Counter-Strike 2"));
        Assert.False(GameLibrary.IsCompetitive("Stardew Valley"));

        var registry = new FakeRegistry();
        var file = Path.Combine(Path.GetTempPath(), "turbo-game-state-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var engine = new TweakEngine(new TweakContext(registry, new FakeRunner()), new TweakStore(file), []);
            engine.Register(tweaks);
            var gpu = tweaks[0].Id;
            Assert.True(engine.Apply(gpu).Ok);
            Assert.Equal("GpuPreference=2;", registry.Read(@"HKCU\Software\Microsoft\DirectX\UserGpuPreferences", game.Exe!).Value);
            Assert.Contains(engine.GetAllStatus(), s => s.Tweak.Id == gpu && s.Active);
            Assert.True(engine.Revert(gpu).Ok);
            Assert.False(registry.Read(@"HKCU\Software\Microsoft\DirectX\UserGpuPreferences", game.Exe!).Exists);

            // Prioridade de CPU: chave pelo nome do executável, valor 3 (Alta), e some ao reverter.
            var cpu = tweaks.Single(t => t.Id.EndsWith(GameLibrary.CpuSuffix)).Id;
            var perf = $@"{GameLibrary.Ifeo}\cs2.exe\PerfOptions";
            Assert.True(engine.Apply(cpu).Ok);
            Assert.Equal(3, registry.Read(perf, "CpuPriorityClass").Value);
            Assert.True(engine.Revert(cpu).Ok);
            Assert.False(registry.Read(perf, "CpuPriorityClass").Exists);
        }
        finally { File.Delete(file); }
    }
}
