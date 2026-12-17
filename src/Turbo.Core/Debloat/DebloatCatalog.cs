using Turbo.Core.Tweaks;

namespace Turbo.Core.Debloat;

/// <summary>
/// Ajustes da tela Debloat. A seleção foi inspirada no Win11Debloat (Raphire, licença MIT).
/// Passam pelo mesmo motor das Otimizações: têm backup e aparecem em Backups.
/// </summary>
public static class DebloatCatalog
{
    private const string Cv = @"HKCU\Software\Microsoft\Windows\CurrentVersion";
    private const string Cdm = Cv + @"\ContentDeliveryManager";
    private const string Adv = Cv + @"\Explorer\Advanced";
    private const string Toast = Cv + @"\Notifications\Settings";
    private const string Pol = @"HKLM\SOFTWARE\Policies\Microsoft";
    private const string Ai = Pol + @"\Windows\WindowsAI";
    private const string UserAi = @"HKCU\Software\Policies\Microsoft\Windows\WindowsAI";
    private const string Edge = Pol + @"\Edge";
    private const string Paint = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Paint";
    private const string Ink = @"HKCU\Software\Microsoft\InputPersonalization";

    private const int Last10 = WindowsBuild.Windows11 - 1;

    private static RegValue D(string path, string name, int value, int? def = null) => new(path, name, RegKind.DWord, value, def);
    private static RegistryAction Reg(params RegValue[] v) => new(v);
    private static VersionedAction Win11(ITweakAction a, int min = WindowsBuild.Windows11, int max = int.MaxValue) => new(a, min, max);
    private static VersionedAction Win10(ITweakAction a) => new(a, 0, Last10);

    public static IReadOnlyList<TweakCategory> Categories { get; } =
    [
        new("anuncios", "Anúncios e sugestões", "Propaganda dentro do Windows"),
        new("ia", "IA e Copilot", "Copilot, Recall e recursos de IA"),
        new("rastreamento", "Rastreamento", "Dados de uso enviados à Microsoft"),
        new("barra", "Iniciar e barra de tarefas", "Botões e painéis que ninguém pediu"),
        new("explorador", "Explorador de Arquivos", "Pastas e menus"),
        new("edge", "Microsoft Edge", "Compras, recompensas e Copilot no navegador"),
    ];

    /// <summary>Ajustes do catálogo de Otimizações que também são debloat. Mostrados aqui, mas definidos lá.</summary>
    private static readonly Dictionary<string, string> Shared = new()
    {
        ["sugestoes"] = "anuncios", ["id-anuncio"] = "anuncios",
        ["telemetria"] = "rastreamento", ["svc-diagtrack"] = "rastreamento", ["bing-iniciar"] = "barra",
    };

    private static readonly Tweak[] Own =
    [
        // ---------- Anúncios e sugestões ----------
        new("debloat-promovidos", "anuncios", "Bloquear apps promovidos",
            "Impede o Windows e o fabricante do PC de instalarem aplicativos patrocinados na sua conta.",
            Reg(D(Cdm, "PreInstalledAppsEnabled", 0, 1), D(Cdm, "OemPreInstalledAppsEnabled", 0, 1))) { Recommended = true },
        new("debloat-boas-vindas", "anuncios", "Sem telas de \"conclua a configuração\"",
            "Tira a tela de boas-vindas depois das atualizações e o lembrete para terminar de configurar o PC.",
            Reg(D(Cdm, "SubscribedContent-310093Enabled", 0, 1), D(Cdm, "SoftLandingEnabled", 0, 1), D(Cv + @"\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, 1))) { Recommended = true },
        new("debloat-configuracoes", "anuncios", "Sem propaganda em Configurações",
            "Remove o conteúdo sugerido e as ofertas do Microsoft 365 e da conta Microsoft no app Configurações.",
            Reg(D(Cdm, "SubscribedContent-338393Enabled", 0, 1), D(Cdm, "SubscribedContent-353694Enabled", 0, 1), D(Cdm, "SubscribedContent-353696Enabled", 0, 1),
                D(Cv + @"\SystemSettings\AccountNotifications", "EnableAccountNotifications", 0, 1), D(Pol + @"\Windows\CloudContent", "DisableConsumerAccountStateContent", 1))) { Recommended = true },
        new("debloat-bloqueio", "anuncios", "Tela de bloqueio sem dicas",
            "Tira curiosidades, dicas e links da tela de bloqueio. A imagem de fundo continua.",
            Reg(D(Cdm, "SubscribedContent-338387Enabled", 0, 1), D(Cdm, "RotatingLockScreenOverlayEnabled", 0, 1))) { Recommended = true },
        new("debloat-notificacoes", "anuncios", "Sem notificações \"Sugeridas\"",
            "Bloqueia os avisos que divulgam serviços da Microsoft e o lembrete do Backup do Windows.",
            Reg(D(Toast + @"\Windows.SystemToast.Suggested", "Enabled", 0), D(Toast + @"\Windows.SystemToast.BackupReminder", "Enabled", 0))) { Recommended = true },
        new("debloat-onedrive-anuncio", "anuncios", "Explorador sem anúncios do OneDrive",
            "Desliga as notificações do provedor de sincronização, usadas para oferecer planos do OneDrive. A sincronização continua.",
            Reg(D(Adv, "ShowSyncProviderNotifications", 0, 1))) { Recommended = true },
        new("debloat-iniciar-dicas", "anuncios", "Iniciar sem recomendações promovidas",
            "Tira do menu Iniciar as dicas, os apps novos sugeridos e os avisos da conta Microsoft.",
            Win11(Reg(D(Adv, "Start_IrisRecommendations", 0, 1), D(Adv, "Start_AccountNotifications", 0, 1)))) { Recommended = true },
        new("debloat-wpbt", "anuncios", "Bloquear programas embutidos na placa-mãe",
            "Impede a placa-mãe de reinstalar o programa do fabricante (como o Armoury Crate) após formatar. Não use em notebook com antifurto no firmware.",
            Reg(D(@"HKLM\SYSTEM\CurrentControlSet\Control\Session Manager", "DisableWpbtExecution", 1), D(Pol + @"\Windows\Device Metadata", "PreventDeviceMetadataFromNetwork", 1)), Risk.Medium, Reboot: true),

        // ---------- IA e Copilot ----------
        new("debloat-copilot", "ia", "Desativar o Copilot do Windows",
            "Desliga o Copilot integrado, tira o botão da barra de tarefas e o \"Perguntar ao Copilot\" do menu de contexto. O aplicativo Copilot é removido na aba Aplicativos.",
            new VersionedAction(Reg(D(Adv, "ShowCopilotButton", 0), D(@"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                D(Pol + @"\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                new RegValue(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked", "{CB3B0003-8088-4EDE-8769-8B354AB2FF8C}", RegKind.String, "")), 19045)) { Recommended = true },
        new("debloat-recall", "ia", "Desativar o Recall e o Clique para Fazer",
            "Impede o Windows de guardar capturas periódicas da sua tela. Se você já usa o Recall, as capturas salvas são apagadas e não voltam ao reverter.",
            Win11(Reg(D(UserAi, "DisableAIDataAnalysis", 1), D(Ai, "DisableAIDataAnalysis", 1), D(Ai, "AllowRecallEnablement", 0),
                D(UserAi, "DisableClickToDo", 1), D(Ai, "DisableClickToDo", 1)), 26100), Risk.Medium, Reboot: true),
        new("debloat-ia-apps", "ia", "Paint e Bloco de Notas sem IA",
            "Esconde os recursos de IA generativa do Paint e do Bloco de Notas. O resto dos dois apps funciona igual.",
            Win11(Reg(D(Paint, "DisableCocreator", 1), D(Paint, "DisableGenerativeFill", 1), D(Paint, "DisableImageCreator", 1), D(Paint, "DisableGenerativeErase", 1),
                D(Paint, "DisableRemoveBackground", 1), D(@"HKLM\SOFTWARE\Policies\WindowsNotepad", "DisableAIFeatures", 1)), 22621)),

        // ---------- Rastreamento ----------
        new("debloat-experiencias", "rastreamento", "Sem experiências personalizadas",
            "Impede a Microsoft de usar seus dados de diagnóstico para escolher dicas e anúncios.",
            Reg(D(Cv + @"\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1))) { Recommended = true },
        new("debloat-atividade", "rastreamento", "Sem histórico de atividades",
            "Para de registrar e enviar à conta Microsoft os apps e arquivos que você abre.",
            Reg(D(Pol + @"\Windows\System", "PublishUserActivities", 0), D(Pol + @"\Windows\System", "UploadUserActivities", 0))) { Recommended = true },
        new("debloat-feedback", "rastreamento", "Sem pedidos de opinião",
            "O Windows deixa de pedir avaliações e comentários.",
            Reg(D(@"HKCU\Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0), D(Pol + @"\Windows\DataCollection", "DoNotShowFeedbackNotifications", 1))) { Recommended = true },
        new("debloat-digitacao", "rastreamento", "Não coletar digitação e escrita à mão",
            "Desliga o dicionário pessoal e o envio do que você digita ou escreve à caneta. As sugestões de texto ficam menos precisas.",
            Reg(D(@"HKCU\Software\Microsoft\Input\TIPC", "Enabled", 0), D(Ink, "RestrictImplicitInkCollection", 1, 0), D(Ink, "RestrictImplicitTextCollection", 1, 0),
                D(Ink + @"\TrainedDataStore", "HarvestContacts", 0, 1), D(@"HKCU\Software\Microsoft\Personalization\Settings", "AcceptedPrivacyPolicy", 0, 1))),
        new("debloat-apps-abertos", "rastreamento", "Não registrar os apps que você abre",
            "O Windows para de contar os programas abertos. A lista de mais usados do menu Iniciar deixa de funcionar.",
            Reg(D(Adv, "Start_TrackProgs", 0, 1))),

        // ---------- Iniciar e barra de tarefas ----------
        new("debloat-widgets", "barra", "Remover Widgets",
            "Desliga o painel de notícias e clima e tira o botão da barra de tarefas.",
            Win11(Reg(D(Pol + @"\Dsh", "AllowNewsAndInterests", 0)))) { Recommended = true },
        new("debloat-noticias", "barra", "Remover Notícias e Interesses",
            "Tira o clima e as notícias da barra de tarefas do Windows 10.",
            Win10(Reg(D(Pol + @"\Windows\Windows Feeds", "EnableFeeds", 0)))) { Recommended = true },
        new("debloat-chat", "barra", "Remover o botão Chat",
            "Tira da barra de tarefas o botão do Teams pessoal.",
            Win11(Reg(D(Adv, "TaskbarMn", 0, 1)), max: 22631)) { Recommended = true },
        new("debloat-reuniao", "barra", "Remover \"Reunir Agora\"",
            "Tira o ícone do Skype ao lado do relógio no Windows 10.",
            Win10(Reg(D(Cv + @"\Policies\Explorer", "HideSCAMeetNow", 1)))) { Recommended = true },
        new("debloat-cortana", "barra", "Desativar a Cortana",
            "Desliga a Cortana e tira o botão da barra de tarefas do Windows 10.",
            Win10(Reg(D(Adv, "ShowCortanaButton", 0, 1), D(Pol + @"\Windows\Windows Search", "AllowCortana", 0)))) { Recommended = true },
        new("debloat-finalizar", "barra", "\"Finalizar tarefa\" na barra de tarefas",
            "Adiciona a opção ao clicar com o botão direito num app, para fechar programas travados.",
            Win11(Reg(D(Adv + @"\TaskbarDeveloperSettings", "TaskbarEndTask", 1, 0)), 22631)) { Recommended = true },
        new("debloat-visao-tarefas", "barra", "Esconder o botão Visão de Tarefas",
            "Só tira o botão. Win+Tab continua funcionando.",
            Reg(D(Adv, "ShowTaskViewButton", 0, 1))),
        new("debloat-busca", "barra", "Esconder a caixa de pesquisa",
            "Só tira a pesquisa da barra de tarefas. Para pesquisar, abra o Iniciar e digite.",
            Reg(D(Cv + @"\Search", "SearchboxTaskbarMode", 0))),
        new("debloat-esquerda", "barra", "Barra de tarefas à esquerda",
            "Coloca o botão Iniciar no canto, como no Windows 10.",
            Win11(Reg(D(Adv, "TaskbarAl", 0, 1)))),

        // ---------- Explorador de Arquivos ----------
        new("debloat-extensoes", "explorador", "Mostrar extensões dos arquivos",
            "Mostra .exe, .pdf e as demais. Ajuda a perceber um programa disfarçado de documento.",
            Reg(D(Adv, "HideFileExt", 0, 1))) { Recommended = true },
        new("debloat-menu-classico", "explorador", "Menu de contexto completo",
            "O botão direito volta a abrir o menu inteiro, sem \"Mostrar mais opções\".",
            Win11(new ClassicMenuAction())),
        new("debloat-este-pc", "explorador", "Abrir o Explorador em \"Este Computador\"",
            "Em vez de abrir no Início ou no Acesso rápido.",
            Reg(D(Adv, "LaunchTo", 1))),
        new("debloat-ocultos", "explorador", "Mostrar arquivos ocultos",
            "Mostra arquivos e pastas marcados como ocultos. Os protegidos do sistema continuam escondidos.",
            Reg(D(Adv, "Hidden", 1, 2))),
        new("debloat-galeria", "explorador", "Esconder a Galeria",
            "Tira a Galeria do painel lateral do Explorador. Suas fotos não são tocadas.",
            Win11(Reg(D(@"HKCU\Software\Classes\CLSID\{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}", "System.IsPinnedToNameSpaceTree", 0)), 22621)),

        // ---------- Edge ----------
        new("debloat-edge-segundo-plano", "edge", "Edge só na RAM quando aberto",
            "Desliga o pré-carregamento do Edge no início do Windows e impede que ele continue rodando depois de fechado. O Edge passa a mostrar \"gerenciado pela sua organização\".",
            Reg(D(Edge, "StartupBoostEnabled", 0), D(Edge, "BackgroundModeEnabled", 0))),
        new("debloat-edge", "edge", "Edge sem compras, recompensas e notícias",
            "Desliga cupons, Microsoft Rewards, recomendações e o feed da nova guia. O Edge passa a mostrar \"gerenciado pela sua organização\": é o efeito normal dessas políticas.",
            Reg(D(Edge, "EdgeShoppingAssistantEnabled", 0), D(Edge, "ShowMicrosoftRewards", 0), D(Edge, "ShowRecommendationsEnabled", 0), D(Edge, "NewTabPageContentEnabled", 0),
                D(Edge, "SpotlightExperiencesAndRecommendationsEnabled", 0), D(Edge, "WalletDonationEnabled", 0), D(Edge, "PersonalizationReportingEnabled", 0), D(Edge, "HideFirstRunExperience", 1))),
        new("debloat-edge-ia", "edge", "Edge sem Copilot",
            "Tira a barra lateral, o Copilot e a ajuda de escrita com IA. O Edge passa a mostrar \"gerenciado pela sua organização\".",
            Reg(D(Edge, "HubsSidebarEnabled", 0), D(Edge, "CopilotPageContext", 0), D(Edge, "CopilotCDPPageContext", 0), D(Edge, "ComposeInlineEnabled", 0),
                D(Edge, "NewTabPageBingChatEnabled", 0), D(Edge, "EdgeHistoryAISearchEnabled", 0), D(Edge, "GenAILocalFoundationalModelSettings", 1))),
    ];

    /// <summary>Ajustes próprios do Debloat, para registrar no motor (os compartilhados já estão no catálogo).</summary>
    public static IReadOnlyList<Tweak> Tweaks => Own;

    /// <summary>Tudo o que a tela mostra, já na categoria do Debloat.</summary>
    public static IReadOnlyList<Tweak> All { get; } =
    [
        .. Catalog.Tweaks.Where(t => Shared.ContainsKey(t.Id)).Select(t => t with { Category = Shared[t.Id], Recommended = true }),
        .. Own,
    ];

    /// <summary>Verdadeiro quando a mudança só aparece depois de reiniciar o Explorador.</summary>
    public static bool NeedsExplorer(Tweak t) =>
        t.Category is "barra" or "explorador" || t.Id is "debloat-copilot" or "debloat-iniciar-dicas" or "debloat-onedrive-anuncio" or "debloat-apps-abertos";
}
