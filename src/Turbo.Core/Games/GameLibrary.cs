using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Turbo.Core.Tweaks;

namespace Turbo.Core.Games;

/// <param name="Exe">Executável principal; nulo quando não foi possível identificar (os ajustes por jogo ficam indisponíveis).</param>
public sealed record Game(string Key, string Name, string Source, string InstallDir, string? Exe, bool Competitive)
{
    /// <summary>Como abrir pelo launcher; nulo quando só dá para abrir o executável.</summary>
    public GameLaunch? Launch { get; init; }
}

/// <param name="File">Programa a abrir, ou um endereço do launcher (steam://...).</param>
public sealed record GameLaunch(string File, string Args = "")
{
    public bool IsUri => File.Contains("://", StringComparison.Ordinal);
}

/// <summary>
/// Detecta os jogos instalados (Steam, Epic e Riot) e monta os ajustes por jogo.
/// Só lê os manifestos dos launchers e grava preferências do Windows para o executável:
/// nenhum arquivo do jogo é alterado nem nada é injetado no processo.
/// </summary>
public static partial class GameLibrary
{
    // Executável real de jogos em que o maior .exe da pasta não é o do jogo (ou fica fundo demais para a busca).
    private static readonly (string Name, string[] Paths)[] KnownExes =
    [
        ("counter-strike 2", [@"game\bin\win64\cs2.exe"]), ("dota 2", [@"game\bin\win64\dota2.exe"]),
        ("apex legends", ["r5apex_dx12.exe", "r5apex.exe"]), ("pubg", [@"TslGame\Binaries\Win64\TslGame.exe"]),
        ("fortnite", [@"FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe"]),
        ("valorant", [@"ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe"]), ("league of legends", [@"Game\League of Legends.exe"]),
        ("rainbow six", ["RainbowSix.exe", "RainbowSix_DX11.exe"]), ("grand theft auto v", ["GTA5.exe", "GTA5_Enhanced.exe"]),
        ("rocket league", [@"Binaries\Win64\RocketLeague.exe"]), ("rust", ["RustClient.exe"]), ("overwatch", [@"_retail_\Overwatch.exe"]),
    ];

    [GeneratedRegex("counter-strike|valorant|apex legends|fortnite|league of legends|dota 2|rainbow six|pubg|overwatch|call of duty|rocket league|the finals|marvel rivals|deadlock|team fortress", RegexOptions.IgnoreCase)]
    private static partial Regex CompetitiveTitles();

    [GeneratedRegex("unins|crash|redist|setup|install|launcher|anticheat|anti-cheat|battleye|vc_|dxsetup|dotnet|helper|report|update|cef|webview|overlay|benchmark", RegexOptions.IgnoreCase)]
    private static partial Regex NotTheGame();

    [GeneratedRegex("redistributable|proton|steam linux runtime|steamworks|steamvr|dedicated server", RegexOptions.IgnoreCase)]
    private static partial Regex NotAGame();

    public static IReadOnlyList<string> ParseLibraryFolders(string vdf) =>
        [.. Regex.Matches(vdf, "\"path\"\\s+\"([^\"]+)\"").Select(m => m.Groups[1].Value.Replace(@"\\", @"\"))];

    public static (string AppId, string Name, string InstallDir)? ParseManifest(string acf)
    {
        static string? Field(string text, string name) => Regex.Match(text, $"\"{name}\"\\s+\"([^\"]*)\"") is { Success: true } m ? m.Groups[1].Value : null;
        var (id, name, dir) = (Field(acf, "appid"), Field(acf, "name"), Field(acf, "installdir"));
        return string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name) || string.IsNullOrEmpty(dir) ? null : (id, name, dir);
    }

    public static bool IsCompetitive(string name) => CompetitiveTitles().IsMatch(name);

    /// <summary>Acha o executável do jogo: tabela de jogos conhecidos e, fora dela, o maior .exe que não seja instalador nem utilitário.</summary>
    public static string? FindExe(string dir, string name)
    {
        if (!Directory.Exists(dir)) return null;
        foreach (var (known, paths) in KnownExes)
        {
            if (!name.Contains(known, StringComparison.OrdinalIgnoreCase)) continue;
            foreach (var p in paths)
                if (File.Exists(Path.Combine(dir, p))) return Path.Combine(dir, p);
        }
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
            return new DirectoryInfo(dir).EnumerateFiles("*.exe", options)
                .Where(f => !NotTheGame().IsMatch(f.Name))
                .OrderByDescending(f => f.Length).FirstOrDefault()?.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static string KeyOf(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToLowerInvariant())))[..12].ToLowerInvariant();

    private static Game Make(string name, string source, string dir, string? exe = null)
    {
        exe ??= FindExe(dir, name);
        return new Game(KeyOf(exe ?? $"{source}|{dir}"), name, source, dir, exe, IsCompetitive(name));
    }

    private static string? ReadText(string file)
    {
        try { return File.ReadAllText(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    private static IEnumerable<string> Files(string dir, string pattern, bool recurse = false)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern, recurse ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly) : []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    private static IEnumerable<Game> Steam()
    {
        string? root;
        try { root = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string; }
        catch (System.Security.SecurityException) { root = null; }
        if (string.IsNullOrEmpty(root)) yield break;
        root = root.Replace('/', '\\');
        var libraries = ParseLibraryFolders(ReadText(Path.Combine(root, "steamapps", "libraryfolders.vdf")) ?? "").Append(root).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var lib in libraries)
        foreach (var file in Files(Path.Combine(lib, "steamapps"), "appmanifest_*.acf"))
        {
            if (ParseManifest(ReadText(file) ?? "") is not { } m || NotAGame().IsMatch(m.Name)) continue;
            var dir = Path.Combine(lib, "steamapps", "common", m.InstallDir);
            if (Directory.Exists(dir)) yield return Make(m.Name, "Steam", dir) with { Launch = SteamLaunch(m.AppId) };
        }
    }

    public static (string Name, string Dir, string? Exe)? ParseEpicManifest(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            string? S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            if (r.TryGetProperty("bIsIncompleteInstall", out var inc) && inc.ValueKind == JsonValueKind.True) return null;
            var (name, dir, exe) = (S("DisplayName"), S("InstallLocation"), S("LaunchExecutable"));
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(dir)) return null;
            return (name, dir.Replace('/', '\\'), string.IsNullOrEmpty(exe) ? null : exe.Replace('/', '\\'));
        }
        catch (JsonException) { return null; }
    }

    private static IEnumerable<Game> Epic()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        foreach (var file in Files(dir, "*.item"))
        {
            var text = ReadText(file) ?? "";
            if (ParseEpicManifest(text) is not { } m || !Directory.Exists(m.Dir)) continue;
            // O manifesto costuma apontar para um launcher; a tabela de jogos conhecidos tem prioridade.
            var known = KnownExes.Any(k => m.Name.Contains(k.Name, StringComparison.OrdinalIgnoreCase)) ? FindExe(m.Dir, m.Name) : null;
            var declared = m.Exe is not null && File.Exists(Path.Combine(m.Dir, m.Exe)) ? Path.Combine(m.Dir, m.Exe) : null;
            yield return Make(m.Name, "Epic Games", m.Dir, known ?? declared) with { Launch = EpicLaunch(text) };
        }
    }

    private static IEnumerable<Game> Riot()
    {
        var meta = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games", "Metadata");
        foreach (var file in Files(meta, "*.product_settings.yaml", recurse: true))
        {
            var text = ReadText(file) ?? "";
            var path = Regex.Match(text, "product_install_full_path:\\s*\"?([^\"\\r\\n]+)\"?");
            if (!path.Success) continue;
            var dir = path.Groups[1].Value.Trim().Replace('/', '\\');
            var id = Path.GetFileName(Path.GetDirectoryName(file)) ?? "";
            var name = id.StartsWith("valorant", StringComparison.OrdinalIgnoreCase) ? "VALORANT"
                : id.StartsWith("league_of_legends", StringComparison.OrdinalIgnoreCase) ? "League of Legends"
                : id.StartsWith("bacon", StringComparison.OrdinalIgnoreCase) ? "Legends of Runeterra" : null;
            if (name is not null && Directory.Exists(dir)) yield return Make(name, "Riot Games", dir) with { Launch = RiotLaunch(id) };
        }
    }

    public static GameLaunch? SteamLaunch(string appId) =>
        appId.Length > 0 && appId.All(char.IsAsciiDigit) ? new($"steam://rungameid/{appId}") : null;

    public static GameLaunch? EpicLaunch(string manifest)
    {
        try
        {
            using var doc = JsonDocument.Parse(manifest);
            return doc.RootElement.TryGetProperty("AppName", out var v) && v.GetString() is { Length: > 0 } app
                ? new($"com.epicgames.launcher://apps/{Uri.EscapeDataString(app)}?action=launch&silent=true") : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    /// <param name="id">Pasta do produto: "valorant.live", por exemplo.</param>
    private static GameLaunch? RiotLaunch(string id)
    {
        var parts = id.Split('.');
        if (parts.Length != 2 || !parts.All(p => Regex.IsMatch(p, "^[a-z0-9_]+$"))) return null;
        try
        {
            using var doc = JsonDocument.Parse(ReadText(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Riot Games", "RiotClientInstalls.json")) ?? "");
            return doc.RootElement.TryGetProperty("rc_default", out var v) && v.GetString()?.Replace('/', '\\') is { } exe && File.Exists(exe)
                ? new(exe, $"--launch-product={parts[0]} --launch-patchline={parts[1]}") : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
    }

    public static IReadOnlyList<Game> Detect() =>
        [.. Steam().Concat(Epic()).Concat(Riot()).GroupBy(g => g.Key).Select(g => g.First()).OrderByDescending(g => g.Competitive).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)];

    public const string GpuSuffix = "-gpu";
    public const string FullscreenSuffix = "-tela";
    public const string CpuSuffix = "-cpu";

    public const string Ifeo = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";

    /// <summary>
    /// Os ajustes de um jogo: são preferências do Windows guardadas por executável. GPU e tela inteira ficam no registro
    /// do usuário; a prioridade de CPU fica nas opções de execução do executável (HKLM), por isso exige administrador.
    /// Passam pelo mesmo motor dos outros ajustes, então têm backup e aparecem em Backups.
    /// </summary>
    public static IReadOnlyList<Tweak> Tweaks(Game game)
    {
        if (game.Exe is null) return [];
        return
        [
            new Tweak($"jogo-{game.Key}{GpuSuffix}", "jogos", $"{game.Name}: GPU de alto desempenho",
                "Marca o jogo para usar sempre a placa de vídeo mais forte (Configurações → Sistema → Tela → Elementos gráficos).",
                new RegistryAction(new RegValue(@"HKCU\Software\Microsoft\DirectX\UserGpuPreferences", game.Exe, RegKind.String, "GpuPreference=2;"))),
            new Tweak($"jogo-{game.Key}{FullscreenSuffix}", "jogos", $"{game.Name}: sem otimizações de tela inteira",
                "Marca \"Desabilitar otimizações de tela inteira\" na compatibilidade do executável: tela cheia exclusiva de verdade, com menos latência em jogos DX9–DX11.",
                new RegistryAction(new RegValue(@"HKCU\Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers", game.Exe, RegKind.String, "~ DISABLEDXMAXIMIZEDWINDOWEDMODE"))),
            new Tweak($"jogo-{game.Key}{CpuSuffix}", "jogos", $"{game.Name}: prioridade alta de CPU",
                "O Windows abre o jogo sempre com prioridade Alta (PerfOptions\\CpuPriorityClass=3 nas opções de execução do executável), "
                + "acima de navegador, Discord e atualizações. Não usa \"Tempo real\", que pode travar mouse e áudio. Vale para qualquer programa com o mesmo nome de executável.",
                new RegistryAction(new RegValue($@"{Ifeo}\{Path.GetFileName(game.Exe)}\PerfOptions", "CpuPriorityClass", RegKind.DWord, 3)), Risk.Low),
        ];
    }
}
