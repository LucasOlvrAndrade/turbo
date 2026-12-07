using System.Runtime.InteropServices;

namespace Turbo.Core.Tweaks;

/// <summary>Catálogo de otimizações. Todos são ajustes documentados do Windows.</summary>
public static partial class Catalog
{
    private const string Mm = @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string Gcs = @"HKCU\System\GameConfigStore";
    private const string Cdm = @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string Ccs = @"HKLM\SYSTEM\CurrentControlSet\Control";

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetPhysicallyInstalledSystemMemory(out long kilobytes);

    private static int RamKb => GetPhysicallyInstalledSystemMemory(out var kb) ? (int)Math.Min(int.MaxValue, kb) : 8 * 1024 * 1024;

    private static RegValue D(string path, string name, int value, int? def = null) => new(path, name, RegKind.DWord, value, def);
    private static RegValue S(string path, string name, string value, string? def = null) => new(path, name, RegKind.String, value, def);
    private static RegistryAction Reg(params RegValue[] v) => new(v);

    public static IReadOnlyList<TweakCategory> Categories { get; } =
    [
        new("desempenho", "Desempenho", "Energia, agendador e prioridade de processos"),
        new("resposta", "Resposta", "Mouse, teclado e latência de entrada"),
        new("rede", "Rede", "Latência e uso de banda em segundo plano"),
        new("visual", "Visual", "Efeitos e animações da interface"),
        new("privacidade", "Privacidade", "Telemetria, anúncios e sugestões"),
        new("servicos", "Serviços", "Serviços em segundo plano dispensáveis para jogos"),
    ];

    private static readonly Tweak[] All =
    [
        // ---------- Desempenho ----------
        new("plano-energia", "desempenho", "Ativar plano de energia Desempenho Máximo",
            "Cria e ativa uma cópia do plano \"Desempenho Máximo\": sem estacionamento de núcleos e sem redução de frequência em carga leve. Aumenta o consumo em repouso.",
            new PowerPlanAction()),
        new("prioridade-primeiro-plano", "desempenho", "Prioridade para o programa em primeiro plano",
            "Ajusta o Win32PrioritySeparation para fatias de tempo curtas e variáveis com reforço máximo ao processo em foco (0x26).",
            Reg(D($@"{Ccs}\PriorityControl", "Win32PrioritySeparation", 38, 2))),
        new("mmcss-responsividade", "desempenho", "Reserva de CPU para multimídia reduzida",
            "Reduz de 20% para 10% a fatia de CPU que o agendador multimídia (MMCSS) reserva para tarefas de baixa prioridade.",
            Reg(D(Mm, "SystemResponsiveness", 10, 20))),
        new("mmcss-jogos", "desempenho", "Perfil \"Games\" do agendador multimídia",
            "Eleva prioridade de CPU, de GPU e de E/S da classe de tarefas \"Games\" do MMCSS.",
            Reg(D($@"{Mm}\Tasks\Games", "GPU Priority", 8, 8), D($@"{Mm}\Tasks\Games", "Priority", 6, 2),
                S($@"{Mm}\Tasks\Games", "Scheduling Category", "High", "Medium"), S($@"{Mm}\Tasks\Games", "SFIO Priority", "High", "Normal"))),
        new("power-throttling", "desempenho", "Desativar Power Throttling",
            "Impede o Windows de limitar a frequência de processos que ele classifica como \"em segundo plano\". Em notebooks reduz a autonomia na bateria.",
            Reg(D($@"{Ccs}\Power\PowerThrottling", "PowerThrottlingOff", 1))),
        new("hags", "desempenho", "Agendamento de GPU acelerado por hardware",
            "Ativa o HAGS, que passa o agendamento de vídeo para a própria GPU. Exigido pelo DLSS Frame Generation. Em GPUs antigas pode piorar; teste e reverta se necessário.",
            Reg(D($@"{Ccs}\GraphicsDrivers", "HwSchMode", 2, 1)), Risk.Medium, Reboot: true),
        new("modo-jogo", "desempenho", "Modo de Jogo ativado",
            "Mantém o Modo de Jogo do Windows ligado: suspende instalações do Windows Update e prioriza o jogo durante a partida.",
            Reg(D(@"HKCU\Software\Microsoft\GameBar", "AutoGameModeEnabled", 1), D(@"HKCU\Software\Microsoft\GameBar", "AllowAutoGameMode", 1))),
        new("inicializacao-rapida", "desempenho", "Desativar Inicialização Rápida",
            "Faz o desligamento ser completo em vez de hibernar o kernel. Evita estado \"sujo\" de drivers entre sessões; o boot fica alguns segundos mais lento.",
            Reg(D($@"{Ccs}\Session Manager\Power", "HiberbootEnabled", 0, 1))),
        new("paginacao-kernel", "desempenho", "Desativar paginação de memória do sistema",
            "Mantém o kernel e os drivers sempre na RAM (DisablePagingExecutive) em vez de permitir que vão para o arquivo de paginação. Indicado com 16 GB ou mais.",
            Reg(D($@"{Ccs}\Session Manager\Memory Management", "DisablePagingExecutive", 1, 0)), Risk.Medium, Reboot: true),
        new("svchost-split", "desempenho", "Desativar divisão de Service Host (svchost)",
            "Ajusta o limite de divisão para o tamanho da sua RAM, fazendo os serviços voltarem a compartilhar processos svchost. Reduz a contagem de processos e o uso de memória.",
            Reg(D(Ccs, "SvcHostSplitThresholdInKB", RamKb, 3670016)), Reboot: true),
        new("ntfs", "desempenho", "Otimizar opções do NTFS",
            "Para de gravar a data de último acesso a cada leitura de arquivo e de gerar nomes curtos 8.3. Menos escrita no disco em operações com muitos arquivos.",
            Reg(D($@"{Ccs}\FileSystem", "NtfsDisableLastAccessUpdate", 1, -2147483646), D($@"{Ccs}\FileSystem", "NtfsDisable8dot3NameCreation", 1, 2)), Reboot: true),
        new("isolamento-nucleo", "desempenho", "Desativar Isolamento de Núcleo",
            "Desliga a Integridade de Memória (HVCI). Recupera alguns % de FPS em jogos limitados por CPU, mas remove uma proteção do Windows contra drivers maliciosos. Valorant pode exigir que fique ligado.",
            Reg(D($@"{Ccs}\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0)), Risk.Medium, Reboot: true),

        // ---------- Resposta ----------
        new("aceleracao-mouse", "resposta", "Desativar aceleração do mouse",
            "Desliga \"Aprimorar precisão do ponteiro\". O cursor passa a andar sempre a mesma distância para o mesmo movimento físico.",
            Reg(S(@"HKCU\Control Panel\Mouse", "MouseSpeed", "0", "1"), S(@"HKCU\Control Panel\Mouse", "MouseThreshold1", "0", "6"), S(@"HKCU\Control Panel\Mouse", "MouseThreshold2", "0", "10")), Relog: true),
        new("game-dvr", "resposta", "Desativar Xbox Game Bar (gravação em segundo plano)",
            "Desliga a captura contínua da Xbox Game Bar, que consome GPU e disco durante o jogo.",
            Reg(D(Gcs, "GameDVR_Enabled", 0, 1), D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, 1), D(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0))),
        new("fso", "resposta", "Desativar otimizações de tela inteira",
            "Faz jogos em tela inteira usarem o modo exclusivo clássico em vez do modo sem bordas otimizado. O ganho depende do jogo; em títulos DX12 costuma não mudar nada.",
            Reg(D(Gcs, "GameDVR_FSEBehaviorMode", 2, 0), D(Gcs, "GameDVR_HonorUserFSEBehaviorMode", 1, 0), D(Gcs, "GameDVR_DXGIHonorFSEWindowsCompatible", 1, 0)), Risk.Medium),
        new("teclado-repeticao", "resposta", "Repetição de teclado no mínimo de atraso",
            "Menor atraso antes da repetição e taxa de repetição máxima.",
            Reg(S(@"HKCU\Control Panel\Keyboard", "KeyboardDelay", "0", "1"), S(@"HKCU\Control Panel\Keyboard", "KeyboardSpeed", "31", "31")), Relog: true),
        new("teclas-aderencia", "resposta", "Desativar atalho das Teclas de Aderência",
            "Evita o aviso que tira o jogo de foco ao apertar Shift cinco vezes.",
            Reg(S(@"HKCU\Control Panel\Accessibility\StickyKeys", "Flags", "506", "510"))),
        new("tick-dinamico", "resposta", "Desativar tick dinâmico",
            "Mantém o temporizador do sistema sempre ativo (bcdedit disabledynamictick). Pode reduzir variação de tempo de quadro; aumenta o consumo em repouso. O efeito varia por máquina: meça antes e depois.",
            new BcdAction("disabledynamictick"), Risk.Medium, Reboot: true),
        new("timer-global", "resposta", "Resolução de timer global (Windows 11)",
            "Restaura o comportamento antigo em que a resolução de timer pedida por um processo vale para o sistema todo.",
            Reg(D($@"{Ccs}\Session Manager\kernel", "GlobalTimerResolutionRequests", 1)), Reboot: true),
        new("gpu-msi", "resposta", "Modo MSI na placa de vídeo",
            "Faz a placa de vídeo usar interrupções por mensagem (MSI) em vez de dividir uma linha de interrupção com outros dispositivos. Reduz o tempo em interrupções e DPC; compare em Medição. "
            + "Placas AMD e Intel e as NVIDIA recentes já vêm assim. Reinstalar o driver da NVIDIA costuma desligar: se o ajuste aparecer inativo depois, aplique de novo.",
            new MsiAction(), Risk.Medium, Reboot: true),
        new("menu-atraso", "resposta", "Menus sem atraso",
            "Remove a espera de 400 ms antes de abrir submenus.",
            Reg(S(@"HKCU\Control Panel\Desktop", "MenuShowDelay", "0", "400")), Relog: true),

        // ---------- Rede ----------
        new("limite-rede-multimidia", "rede", "Remover limite de rede do agendador multimídia",
            "Desativa o NetworkThrottlingIndex, que limita o processamento de pacotes enquanto há áudio ou vídeo tocando.",
            Reg(D(Mm, "NetworkThrottlingIndex", -1, 10))),
        new("nagle", "rede", "Desativar algoritmo de Nagle",
            "Define TcpAckFrequency=1 e TCPNoDelay=1 nas interfaces com IP. Só afeta tráfego TCP; a maioria dos jogos competitivos usa UDP, então o efeito costuma ser pequeno.",
            new NagleAction()),
        new("wifi-energia", "rede", "Wi-Fi sem economia de energia",
            "Impede a placa Wi-Fi de \"cochilar\" entre pacotes para economizar energia: cada despertar vira atraso ou pico de ping. "
            + "Coloca o adaptador sem fio em desempenho máximo no plano de energia atual (na tomada e na bateria) e desliga \"permitir que o computador desligue este dispositivo\". "
            + "Faz mais diferença em notebooks; gasta um pouco mais de bateria. Só aparece em PCs com Wi-Fi.",
            new WifiPowerAction(), Reboot: true),
        new("otimizacao-entrega", "rede", "Desativar Otimização de Entrega (P2P)",
            "Impede o Windows Update de enviar atualizações para outros PCs usando a sua banda.",
            Reg(D(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0))),

        // ---------- Visual ----------
        new("transparencia", "visual", "Desativar transparência",
            "Remove o efeito de vidro/desfoque de janelas, barra de tarefas e menu Iniciar.",
            Reg(D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, 1))),
        new("animacoes", "visual", "Desativar animações de janelas",
            "Remove a animação de minimizar/maximizar e da barra de tarefas.",
            Reg(S(@"HKCU\Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", "1"), D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0, 1)), Relog: true),
        new("efeitos-visuais", "visual", "Efeitos visuais em \"melhor desempenho\"",
            "Equivale a escolher \"Ajustar para obter um melhor desempenho\" nas opções de desempenho. Deixa a interface mais crua (sem sombras nem suavização de arrasto).",
            Reg(D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2, 0)), Relog: true),

        // ---------- Privacidade ----------
        new("telemetria", "privacidade", "Telemetria no mínimo",
            "Define a política AllowTelemetry=0. Nas edições Home/Pro o Windows trata como \"dados obrigatórios\".",
            Reg(D(@"HKLM\SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0))),
        new("id-anuncio", "privacidade", "Desativar ID de publicidade",
            "Impede aplicativos de usar o identificador de anúncios da sua conta.",
            Reg(D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1))),
        new("sugestoes", "privacidade", "Desativar sugestões e apps promovidos",
            "Desliga dicas, sugestões no Iniciar e a instalação silenciosa de aplicativos promovidos.",
            Reg(D(Cdm, "SilentInstalledAppsEnabled", 0, 1), D(Cdm, "SystemPaneSuggestionsEnabled", 0, 1), D(Cdm, "SubscribedContent-338388Enabled", 0, 1), D(Cdm, "SubscribedContent-338389Enabled", 0, 1))),
        new("bing-iniciar", "privacidade", "Remover busca na web do menu Iniciar",
            "A pesquisa do Iniciar passa a procurar só no PC, sem consultar o Bing a cada tecla.",
            Reg(D(@"HKCU\Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1))),
        new("apps-segundo-plano", "privacidade", "Desativar apps rodando em segundo plano",
            "Impede aplicativos da Microsoft Store de rodar sem estarem abertos. Notificações desses apps podem atrasar.",
            Reg(D(@"HKCU\Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1, 0))),

        // ---------- Serviços ----------
        new("svc-diagtrack", "servicos", "Desativar serviço de telemetria (DiagTrack)",
            "Para e desativa \"Experiências do Usuário Conectado e Telemetria\".", new ServiceAction("DiagTrack", 2)),
        new("svc-sysmain", "servicos", "Desativar SysMain (Superfetch)",
            "Para o pré-carregamento de programas na RAM. Recomendado só com SSD; em HD deixa a abertura de programas mais lenta.", new ServiceAction("SysMain", 2), Risk.Medium),
        new("svc-mapas", "servicos", "Desativar gerenciador de mapas baixados",
            "Serviço usado apenas pelo aplicativo Mapas.", new ServiceAction("MapsBroker", 2)),
        new("svc-wersvc", "servicos", "Desativar Relatório de Erros do Windows",
            "Não envia relatórios de falha à Microsoft. Dificulta o diagnóstico de travamentos por terceiros.", new ServiceAction("WerSvc", 3)),
    ];

    private static readonly string[] Safe =
        ["plano-energia", "mmcss-responsividade", "mmcss-jogos", "modo-jogo", "aceleracao-mouse", "game-dvr", "teclas-aderencia", "limite-rede-multimidia", "otimizacao-entrega", "id-anuncio", "sugestoes", "bing-iniciar"];

    private static readonly string[] Competitive =
        [.. Safe, "prioridade-primeiro-plano", "power-throttling", "hags", "inicializacao-rapida", "svchost-split", "ntfs", "teclado-repeticao", "timer-global", "menu-atraso", "nagle", "wifi-energia", "transparencia", "telemetria", "apps-segundo-plano", "svc-diagtrack", "svc-mapas"];

    public static IReadOnlyList<TweakProfile> Profiles { get; } =
    [
        new("seguro", "Seguro", "Para qualquer PC", "Só ajustes de risco baixo e sem efeito colateral perceptível. Bom ponto de partida.", Safe),
        new("competitivo", "Competitivo", "FPS e latência", "Tudo do Seguro mais prioridade de primeiro plano, HAGS, Power Throttling, timer e serviços de telemetria.", Competitive),
        new("extremo", "Extremo", "PC só para jogar", "Catálogo inteiro, incluindo os ajustes de risco médio e a interface sem efeitos. Teste jogo a jogo.", [.. All.Select(t => t.Id)]),
    ];

    public static IReadOnlyList<Tweak> Tweaks { get; } =
        [.. All.Select(t => t with { Recommended = t.Risk == Risk.Low && Competitive.Contains(t.Id) })];
}
