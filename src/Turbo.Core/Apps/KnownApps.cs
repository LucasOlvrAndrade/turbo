namespace Turbo.Core.Apps;

/// <param name="Id">Nome do pacote. Com "*" na frente, vale para qualquer pacote que contenha o texto (apps promovidos mudam de prefixo).</param>
/// <param name="Suggested">Verdadeiro quando quase ninguém sente falta: entra na limpeza recomendada.</param>
public sealed record KnownApp(string Id, string Title, string Description, bool Suggested, string? Caution = null);

/// <summary>Apps que costumam vir com o Windows ou com o PC. Lista baseada no Win11Debloat (Raphire, licença MIT).</summary>
public static class KnownApps
{
    private const string Xbox = "Usado por jogos da Microsoft Store e do Game Pass";
    private const string Vendor = "Programa do fabricante: pode controlar teclas, ventoinhas ou atualizações de BIOS";

    private static readonly KnownApp[] All =
    [
        // ----- dispensáveis -----
        new("Clipchamp.Clipchamp", "Clipchamp", "Editor de vídeo", true),
        new("Microsoft.3DBuilder", "3D Builder", "Modelagem 3D, descontinuado", true),
        new("Microsoft.549981C3F5F10", "Cortana", "Assistente de voz, descontinuada", true),
        new("Microsoft.BingFinance", "Dinheiro", "Notícias de finanças", true),
        new("Microsoft.BingFoodAndDrink", "Receitas MSN", "Receitas", true),
        new("Microsoft.BingHealthAndFitness", "Saúde MSN", "Saúde e exercícios", true),
        new("Microsoft.BingNews", "Notícias", "Notícias da Microsoft", true),
        new("Microsoft.BingSearch", "Pesquisa do Bing", "Resultados da web no menu Iniciar", true),
        new("Microsoft.BingSports", "Esportes", "Notícias de esportes", true),
        new("Microsoft.BingTranslator", "Tradutor", "Tradutor do Bing", true),
        new("Microsoft.BingTravel", "Viagens", "Dicas de viagem", true),
        new("Microsoft.BingWeather", "Clima", "Previsão do tempo", true),
        new("Microsoft.Copilot", "Copilot", "Assistente de IA", true),
        new("Microsoft.Getstarted", "Dicas", "Tutoriais do Windows", true),
        new("Microsoft.Messaging", "Mensagens", "SMS, descontinuado", true),
        new("Microsoft.Microsoft3DViewer", "Visualizador 3D", "Visualizador de modelos 3D", true),
        new("Microsoft.MicrosoftOfficeHub", "Microsoft 365 Copilot", "Atalho para o Office na web. Não remove o Office instalado", true),
        new("Microsoft.MicrosoftSolitaireCollection", "Solitaire Collection", "Jogos de cartas com anúncios", true),
        new("Microsoft.MixedReality.Portal", "Portal de Realidade Misturada", "Óculos VR antigos do Windows", true),
        new("Microsoft.NetworkSpeedTest", "Teste de velocidade", "Descontinuado", true),
        new("Microsoft.Office.Sway", "Sway", "Apresentações na web", true),
        new("Microsoft.OneConnect", "Planos móveis", "Planos de dados de operadoras", true),
        new("Microsoft.People", "Pessoas", "Contatos, descontinuado", true),
        new("Microsoft.PowerAutomateDesktop", "Power Automate", "Automação de tarefas", true),
        new("Microsoft.Print3D", "Print 3D", "Impressão 3D, descontinuado", true),
        new("Microsoft.SkypeApp", "Skype", "Descontinuado", true),
        new("Microsoft.Windows.DevHome", "Dev Home", "Painel para programadores, descontinuado", true),
        new("Microsoft.WindowsCommunicationsApps", "Email e Calendário", "Descontinuado", true),
        new("Microsoft.WindowsFeedbackHub", "Hub de Comentários", "Envio de opiniões à Microsoft", true),
        new("Microsoft.WindowsMaps", "Mapas", "Mapas do Bing, descontinuado", true),
        new("Microsoft.ZuneVideo", "Filmes e TV", "Loja de filmes, descontinuada", true),
        new("MicrosoftCorporationII.MicrosoftFamily", "Family Safety", "Controle dos pais", true),
        new("MicrosoftTeams", "Teams pessoal (antigo)", "Versão antiga, descontinuada", true),
        new("*CandyCrush", "Candy Crush", "Jogo promovido", true),
        new("*BubbleWitch", "Bubble Witch", "Jogo promovido", true),
        new("*FarmVille", "FarmVille", "Jogo promovido", true),
        new("*MarchofEmpires", "March of Empires", "Jogo promovido", true),
        new("*HiddenCity", "Hidden City", "Jogo promovido", true),
        new("*CaesarsSlots", "Caesars Slots", "Jogo promovido", true),
        new("*DisneyMagicKingdoms", "Disney Magic Kingdoms", "Jogo promovido", true),

        // ----- só se você não usa -----
        new("Microsoft.GetHelp", "Obter Ajuda", "Ajuda do Windows", false, "As soluções de problemas do Windows 11 dependem dele"),
        new("Microsoft.MSPaint", "Paint 3D", "Editor de imagens 3D", false),
        new("Microsoft.Paint", "Paint", "Editor de imagens", false),
        new("Microsoft.MicrosoftStickyNotes", "Notas Autoadesivas", "Suas notas saem junto se não estiverem sincronizadas", false, "Confira se suas notas estão sincronizadas"),
        new("Microsoft.Office.OneNote", "OneNote", "Cadernos de anotações", false),
        new("Microsoft.OutlookForWindows", "Outlook (novo)", "Cliente de email", false),
        new("Microsoft.ScreenSketch", "Ferramenta de Captura", "Prints de tela (Win+Shift+S)", false),
        new("Microsoft.StartExperiencesApp", "Notícias dos Widgets", "Conteúdo do painel de Widgets", false),
        new("Microsoft.Todos", "Microsoft To Do", "Lista de tarefas", false),
        new("Microsoft.Whiteboard", "Whiteboard", "Quadro branco", false),
        new("Microsoft.WindowsAlarms", "Relógio", "Alarmes e cronômetro", false),
        new("Microsoft.WindowsCalculator", "Calculadora", "Calculadora do Windows", false),
        new("Microsoft.WindowsCamera", "Câmera", "Câmera do Windows", false),
        new("Microsoft.WindowsNotepad", "Bloco de Notas", "Editor de texto", false),
        new("Microsoft.WindowsSoundRecorder", "Gravador de Som", "Gravação de áudio", false),
        new("Microsoft.WindowsTerminal", "Terminal", "Prompt e PowerShell", false, "É o terminal padrão do Windows 11"),
        new("Microsoft.YourPhone", "Vincular ao Celular", "Mensagens e fotos do celular no PC", false),
        new("Microsoft.ZuneMusic", "Reprodutor Multimídia", "Player padrão de música e vídeo", false),
        new("MicrosoftCorporationII.QuickAssist", "Assistência Rápida", "Ajuda remota", false),
        new("MSTeams", "Microsoft Teams", "Reuniões e conversas", false),
        new("Microsoft.GamingApp", "Xbox", "Loja e Game Pass", false, Xbox),
        new("Microsoft.XboxApp", "Xbox Console Companion", "App antigo do Xbox", false, Xbox),
        new("Microsoft.XboxGamingOverlay", "Xbox Game Bar", "Sobreposição do Win+G", false, Xbox),
        new("Microsoft.XboxGameOverlay", "Xbox Game Bar (complemento)", "Parte da Game Bar", false, Xbox),
        new("Microsoft.XboxIdentityProvider", "Login do Xbox", "Entrada na conta Xbox", false, Xbox),
        new("Microsoft.XboxSpeechToTextOverlay", "Legendas do Xbox", "Acessibilidade em jogos", false, Xbox),
        new("Microsoft.Xbox.TCUI", "Interface do Xbox", "Convites e perfil em jogos", false, Xbox),
        new("SpotifyAB.SpotifyMusic", "Spotify", "Música", false),
        new("*LinkedIn", "LinkedIn", "Rede profissional", false),
        new("*Netflix", "Netflix", "Filmes e séries", false),
        new("*PrimeVideo", "Prime Video", "Filmes e séries", false),
        new("Disney.37853FC22B2CE", "Disney+", "Filmes e séries", false),
        new("*TikTok", "TikTok", "Rede social", false),
        new("*Instagram", "Instagram", "Rede social", false),
        new("FACEBOOK.FACEBOOK", "Facebook", "Rede social", false),
        new("*LenovoCompanion", "Lenovo Vantage", "Central da Lenovo", false, Vendor),
        new("*AcerCareCenter", "Acer Care Center", "Central da Acer", false, Vendor),
        new("*ASUSPCAssistant", "MyASUS", "Central da ASUS", false, Vendor),
        new("*MSICenter", "MSI Center", "Central da MSI", false, Vendor),
        new("*OMENCommandCenter", "OMEN Gaming Hub", "Central da HP OMEN", false, Vendor),
        new("*HPSupportAssistant", "HP Support Assistant", "Suporte da HP", false, Vendor),
        new("*DellSupportAssist", "Dell SupportAssist", "Suporte da Dell", false, Vendor),
    ];

    private static readonly Dictionary<string, KnownApp> Exact = All.Where(a => a.Id[0] != '*').ToDictionary(a => a.Id, StringComparer.OrdinalIgnoreCase);
    private static readonly KnownApp[] Partial = [.. All.Where(a => a.Id[0] == '*')];

    public static KnownApp? Find(string package) =>
        Exact.GetValueOrDefault(package) ?? Partial.FirstOrDefault(a => package.Contains(a.Id[1..], StringComparison.OrdinalIgnoreCase));
}
