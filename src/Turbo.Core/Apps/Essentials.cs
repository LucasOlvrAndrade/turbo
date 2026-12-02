using Turbo.Core.Util;

namespace Turbo.Core.Apps;

public sealed record EssentialApp(string Id, string Name, string Group, string Description);

/// <summary>Catálogo de aplicativos instaláveis pelo winget (repositório oficial da Microsoft).</summary>
public static class Essentials
{
    public static IReadOnlyList<EssentialApp> Apps { get; } =
    [
        new("Valve.Steam", "Steam", "Jogos", "Loja e launcher da Valve: CS2, Dota 2 e a maior biblioteca do PC."),
        new("EpicGames.EpicGamesLauncher", "Epic Games Launcher", "Jogos", "Launcher da Epic para Fortnite e jogos gratuitos."),
        new("ElectronicArts.EADesktop", "EA App", "Jogos", "Launcher para Battlefield, EA FC e Apex Legends."),
        new("Ubisoft.Connect", "Ubisoft Connect", "Jogos", "Launcher para Rainbow Six Siege e jogos da Ubisoft."),
        new("GOG.Galaxy", "GOG Galaxy", "Jogos", "Loja sem DRM e biblioteca unificada."),
        new("Discord.Discord", "Discord", "Comunicação", "Voz e texto para jogar em grupo."),
        new("TeamSpeakSystems.TeamSpeakClient", "TeamSpeak", "Comunicação", "Voz de baixa latência para times."),
        new("Brave.Brave", "Brave", "Navegadores", "Navegador com bloqueio de anúncios embutido."),
        new("Google.Chrome", "Google Chrome", "Navegadores", "Navegador do Google."),
        new("Mozilla.Firefox", "Firefox", "Navegadores", "Navegador da Mozilla."),
        new("Opera.OperaGX", "Opera GX", "Navegadores", "Navegador com limitadores de CPU e RAM."),
        new("Microsoft.VCRedist.2015+.x64", "Visual C++ 2015–2022 (x64)", "Dependências", "Bibliotecas exigidas pela maioria dos jogos."),
        new("Microsoft.DirectX", "DirectX End-User Runtime", "Dependências", "Componentes DirectX 9–11 usados por jogos antigos."),
        new("Microsoft.DotNet.DesktopRuntime.8", ".NET Desktop Runtime 8", "Dependências", "Necessário para launchers e ferramentas em .NET."),
        new("Guru3D.Afterburner", "MSI Afterburner", "Monitoramento", "Overlay de FPS, temperaturas e curva de ventoinha."),
        new("REALiX.HWiNFO", "HWiNFO", "Monitoramento", "Sensores detalhados de todo o hardware."),
        new("CPUID.CPU-Z", "CPU-Z", "Monitoramento", "Confere CPU, memória e se o XMP/EXPO está ativo."),
        new("CrystalDewWorld.CrystalDiskInfo", "CrystalDiskInfo", "Monitoramento", "Saúde e temperatura de SSDs e HDs."),
        new("CrystalDewWorld.CrystalDiskMark", "CrystalDiskMark", "Monitoramento", "Mede a velocidade de leitura e gravação do disco."),
        new("OBSProject.OBSStudio", "OBS Studio", "Utilitários", "Gravação e transmissão."),
        new("7zip.7zip", "7-Zip", "Utilitários", "Compactador gratuito."),
        new("VideoLAN.VLC", "VLC", "Utilitários", "Player que abre qualquer formato de vídeo."),
        new("Spotify.Spotify", "Spotify", "Utilitários", "Música."),
    ];

    /// <summary>Código do winget para "já instalado e sem atualização disponível".</summary>
    private const int AlreadyInstalled = unchecked((int)0x8A15002B);

    public static (bool Ok, bool Already, string? Error) Install(string id, Action<string>? onLine = null)
    {
        if (Apps.All(a => a.Id != id)) return (false, false, "Aplicativo fora do catálogo.");
        string? last = null;
        var r = Shell.Run("winget.exe", $"install --id {id} -e --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", 1800000, line =>
        {
            // O winget desenha barras de progresso com caracteres de bloco: só repassa linhas legíveis.
            var clean = new string([.. line.Where(c => c is >= ' ' and <= '~' || char.IsLetter(c))]).Trim();
            if (clean.Length <= 3) return;
            last = clean;
            onLine?.Invoke(clean);
        });
        if (r.Code == -2) return (false, false, "winget não encontrado. Instale o \"Instalador de Aplicativo\" pela Microsoft Store.");
        if (r.Ok) return (true, false, null);
        if (r.Code == AlreadyInstalled) return (true, true, null);
        return (false, false, last ?? $"O winget saiu com o código {r.Code}.");
    }
}
