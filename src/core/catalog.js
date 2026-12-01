// Catálogo de otimizações. Três formatos:
//   reg: [{ p, n, t, v, d }]  -> valor de registro (d = padrão do Windows; ausente = valor não existe por padrão)
//   svc: { name, def }        -> serviço desativado (def = tipo de inicialização padrão)
//   cmd: { check, apply, revert, capture? } -> scripts PowerShell fixos
// Antes de aplicar, o valor atual é salvo e é ele que volta ao reverter.

const os = require('node:os');

const HKLM = 'HKLM:\\';
const HKCU = 'HKCU:\\';
const MM = HKLM + 'SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion\\Multimedia\\SystemProfile';
const GCS = HKCU + 'System\\GameConfigStore';
const CDM = HKCU + 'Software\\Microsoft\\Windows\\CurrentVersion\\ContentDeliveryManager';
const TURBO_PLAN = '7a11b0b0-5c1e-4d2a-9f00-0000000a11ce';
const ULTIMATE = 'e9a42b02-d5df-448d-aa00-03f14749eb61';
const BALANCED = '381b4222-f694-41f0-9685-ff5bb260df2e';
const TCPIF = "'HKLM:\\SYSTEM\\CurrentControlSet\\Services\\Tcpip\\Parameters\\Interfaces'";

const CATEGORIES = [
  { id: 'desempenho', name: 'Desempenho', hint: 'Energia, agendador e prioridade de processos' },
  { id: 'resposta', name: 'Resposta', hint: 'Mouse, teclado e latência de entrada' },
  { id: 'rede', name: 'Rede', hint: 'Latência e uso de banda em segundo plano' },
  { id: 'visual', name: 'Visual', hint: 'Efeitos e animações da interface' },
  { id: 'privacidade', name: 'Privacidade', hint: 'Telemetria, anúncios e sugestões' },
  { id: 'servicos', name: 'Serviços', hint: 'Serviços em segundo plano dispensáveis para jogos' },
];

const TWEAKS = [
  // ---------- Desempenho ----------
  {
    id: 'plano-energia', cat: 'desempenho', title: 'Plano de energia de desempenho máximo',
    desc: 'Cria e ativa uma cópia do plano "Desempenho Máximo" do Windows: sem estacionamento de núcleos e sem redução de frequência em carga leve. Aumenta o consumo em repouso.',
    risk: 'baixo', admin: true,
    cmd: {
      capture: `((powercfg /getactivescheme) | Select-String -Pattern '[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}').Matches[0].Value`,
      check: `[bool]((powercfg /getactivescheme) -match '${TURBO_PLAN}')`,
      apply: `if(-not ((powercfg /list) -match '${TURBO_PLAN}')){ powercfg -duplicatescheme ${ULTIMATE} ${TURBO_PLAN} | Out-Null; powercfg -changename ${TURBO_PLAN} 'Turbo' 'Desempenho maximo para jogos' }; powercfg -setactive ${TURBO_PLAN}; if($LASTEXITCODE -ne 0){ throw 'Falha ao ativar o plano de energia' }`,
      revert: `if($backup -and $backup -ne '${TURBO_PLAN}'){ powercfg -setactive $backup } else { powercfg -setactive ${BALANCED} }; powercfg -delete ${TURBO_PLAN} | Out-Null`,
    },
  },
  {
    id: 'prioridade-primeiro-plano', cat: 'desempenho', title: 'Prioridade para o programa em primeiro plano',
    desc: 'Ajusta o Win32PrioritySeparation para fatias de tempo curtas e variáveis com reforço máximo ao processo em foco (0x26).',
    risk: 'baixo',
    reg: [{ p: HKLM + 'SYSTEM\\CurrentControlSet\\Control\\PriorityControl', n: 'Win32PrioritySeparation', t: 'DWord', v: 38, d: 2 }],
  },
  {
    id: 'mmcss-responsividade', cat: 'desempenho', title: 'Reserva de CPU para multimídia reduzida',
    desc: 'Reduz de 20% para 10% a fatia de CPU que o agendador multimídia (MMCSS) reserva para tarefas de baixa prioridade.',
    risk: 'baixo',
    reg: [{ p: MM, n: 'SystemResponsiveness', t: 'DWord', v: 10, d: 20 }],
  },
  {
    id: 'mmcss-jogos', cat: 'desempenho', title: 'Perfil "Games" do agendador multimídia',
    desc: 'Eleva prioridade de CPU, de GPU e de E/S da classe de tarefas "Games" do MMCSS.',
    risk: 'baixo',
    reg: [
      { p: MM + '\\Tasks\\Games', n: 'GPU Priority', t: 'DWord', v: 8, d: 8 },
      { p: MM + '\\Tasks\\Games', n: 'Priority', t: 'DWord', v: 6, d: 2 },
      { p: MM + '\\Tasks\\Games', n: 'Scheduling Category', t: 'String', v: 'High', d: 'Medium' },
      { p: MM + '\\Tasks\\Games', n: 'SFIO Priority', t: 'String', v: 'High', d: 'Normal' },
    ],
  },
  {
    id: 'power-throttling', cat: 'desempenho', title: 'Desativar Power Throttling',
    desc: 'Impede o Windows de limitar a frequência de processos que ele classifica como "em segundo plano". Em notebooks reduz a autonomia na bateria.',
    risk: 'baixo',
    reg: [{ p: HKLM + 'SYSTEM\\CurrentControlSet\\Control\\Power\\PowerThrottling', n: 'PowerThrottlingOff', t: 'DWord', v: 1 }],
  },
  {
    id: 'hags', cat: 'desempenho', title: 'Agendamento de GPU acelerado por hardware',
    desc: 'Ativa o HAGS, que passa o agendamento de vídeo para a própria GPU. Exigido pelo DLSS Frame Generation. Em GPUs antigas pode piorar; teste e reverta se necessário.',
    risk: 'médio', reboot: true,
    reg: [{ p: HKLM + 'SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers', n: 'HwSchMode', t: 'DWord', v: 2, d: 1 }],
  },
  {
    id: 'modo-jogo', cat: 'desempenho', title: 'Modo de Jogo ativado',
    desc: 'Mantém o Modo de Jogo do Windows ligado: suspende instalações do Windows Update e prioriza o jogo durante a partida.',
    risk: 'baixo',
    reg: [
      { p: HKCU + 'Software\\Microsoft\\GameBar', n: 'AutoGameModeEnabled', t: 'DWord', v: 1 },
      { p: HKCU + 'Software\\Microsoft\\GameBar', n: 'AllowAutoGameMode', t: 'DWord', v: 1 },
    ],
  },
  {
    id: 'inicializacao-rapida', cat: 'desempenho', title: 'Desativar Inicialização Rápida',
    desc: 'Faz o desligamento ser completo em vez de hibernar o kernel. Evita estado "sujo" de drivers entre sessões; o boot fica alguns segundos mais lento.',
    risk: 'baixo',
    reg: [{ p: HKLM + 'SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Power', n: 'HiberbootEnabled', t: 'DWord', v: 0, d: 1 }],
  },

  {
    id: 'paginacao-kernel', cat: 'desempenho', title: 'Desativar paginação de memória do sistema',
    desc: 'Mantém o kernel e os drivers sempre na RAM (DisablePagingExecutive) em vez de permitir que vão para o arquivo de paginação. Indicado com 16 GB ou mais.',
    risk: 'médio', reboot: true,
    reg: [{ p: HKLM + 'SYSTEM\\CurrentControlSet\\Control\\Session Manager\\Memory Management', n: 'DisablePagingExecutive', t: 'DWord', v: 1, d: 0 }],
  },
  {
    id: 'svchost-split', cat: 'desempenho', title: 'Desativar divisão de Service Host (svchost)',
    desc: 'Ajusta o limite de divisão para o tamanho da sua RAM, fazendo os serviços voltarem a compartilhar processos svchost. Reduz a contagem de processos e o uso de memória.',
    risk: 'baixo', reboot: true,
    reg: [{ p: HKLM + 'SYSTEM\\CurrentControlSet\\Control', n: 'SvcHostSplitThresholdInKB', t: 'DWord', v: Math.min(2147483647, Math.ceil(os.totalmem() / 1024)), d: 3670016 }],
  },
  {
    id: 'ntfs', cat: 'desempenho', title: 'Otimizar opções do NTFS',
    desc: 'Para de gravar a data de último acesso a cada leitura de arquivo e de gerar nomes curtos 8.3. Menos escrita no disco em operações com muitos arquivos.',
    risk: 'baixo', reboot: true,
    reg: [
      { p: HKLM + 'SYSTEM\\CurrentControlSet\\Control\\FileSystem', n: 'NtfsDisableLastAccessUpdate', t: 'DWord', v: 1, d: -2147483646 },
      { p: HKLM + 'SYSTEM\\CurrentControlSet\\Control\\FileSystem', n: 'NtfsDisable8dot3NameCreation', t: 'DWord', v: 1, d: 2 },
    ],
  },
  {
    id: 'isolamento-nucleo', cat: 'desempenho', title: 'Desativar Isolamento de Núcleo',
    desc: 'Desliga a Integridade de Memória (HVCI). Recupera alguns % de FPS em jogos limitados por CPU, mas remove uma proteção do Windows contra drivers maliciosos. Valorant pode exigir que fique ligado.',
    risk: 'médio', reboot: true,
    reg: [{ p: HKLM + 'SYSTEM\\CurrentControlSet\\Control\\DeviceGuard\\Scenarios\\HypervisorEnforcedCodeIntegrity', n: 'Enabled', t: 'DWord', v: 0 }],
  },

  // ---------- Resposta ----------
  {
    id: 'aceleracao-mouse', cat: 'resposta', title: 'Desativar aceleração do mouse',
    desc: 'Desliga "Aprimorar precisão do ponteiro". O cursor passa a andar sempre a mesma distância para o mesmo movimento físico.',
    risk: 'baixo',
    reg: [
      { p: HKCU + 'Control Panel\\Mouse', n: 'MouseSpeed', t: 'String', v: '0', d: '1' },
      { p: HKCU + 'Control Panel\\Mouse', n: 'MouseThreshold1', t: 'String', v: '0', d: '6' },
      { p: HKCU + 'Control Panel\\Mouse', n: 'MouseThreshold2', t: 'String', v: '0', d: '10' },
    ],
  },
  {
    id: 'game-dvr', cat: 'resposta', title: 'Desativar gravação em segundo plano (Game DVR)',
    desc: 'Desliga a captura contínua da Xbox Game Bar, que consome GPU e disco durante o jogo.',
    risk: 'baixo',
    reg: [
      { p: GCS, n: 'GameDVR_Enabled', t: 'DWord', v: 0, d: 1 },
      { p: HKCU + 'Software\\Microsoft\\Windows\\CurrentVersion\\GameDVR', n: 'AppCaptureEnabled', t: 'DWord', v: 0, d: 1 },
      { p: HKLM + 'SOFTWARE\\Policies\\Microsoft\\Windows\\GameDVR', n: 'AllowGameDVR', t: 'DWord', v: 0 },
    ],
  },
  {
    id: 'fso', cat: 'resposta', title: 'Desativar otimizações de tela inteira',
    desc: 'Faz jogos em tela inteira usarem o modo exclusivo clássico em vez do modo sem bordas otimizado. O ganho depende do jogo; em títulos DX12 costuma não mudar nada.',
    risk: 'médio',
    reg: [
      { p: GCS, n: 'GameDVR_FSEBehaviorMode', t: 'DWord', v: 2, d: 0 },
      { p: GCS, n: 'GameDVR_HonorUserFSEBehaviorMode', t: 'DWord', v: 1, d: 0 },
      { p: GCS, n: 'GameDVR_DXGIHonorFSEWindowsCompatible', t: 'DWord', v: 1, d: 0 },
    ],
  },
  {
    id: 'teclado-repeticao', cat: 'resposta', title: 'Repetição de teclado no mínimo de atraso',
    desc: 'Menor atraso antes da repetição e taxa de repetição máxima.',
    risk: 'baixo',
    reg: [
      { p: HKCU + 'Control Panel\\Keyboard', n: 'KeyboardDelay', t: 'String', v: '0', d: '1' },
      { p: HKCU + 'Control Panel\\Keyboard', n: 'KeyboardSpeed', t: 'String', v: '31', d: '31' },
    ],
  },
  {
    id: 'teclas-aderencia', cat: 'resposta', title: 'Desativar atalho das Teclas de Aderência',
    desc: 'Evita o aviso que tira o jogo de foco ao apertar Shift cinco vezes.',
    risk: 'baixo',
    reg: [{ p: HKCU + 'Control Panel\\Accessibility\\StickyKeys', n: 'Flags', t: 'String', v: '506', d: '510' }],
  },
  {
    id: 'tick-dinamico', cat: 'resposta', title: 'Desativar tick dinâmico',
    desc: 'Mantém o temporizador do sistema sempre ativo (bcdedit disabledynamictick). Pode reduzir variação de tempo de quadro; aumenta o consumo em repouso. O efeito varia por máquina — meça antes e depois.',
    risk: 'médio', reboot: true, admin: true,
    cmd: {
      check: `[bool]((bcdedit /enum '{current}') -match 'disabledynamictick\\s+Yes')`,
      apply: `bcdedit /set disabledynamictick yes | Out-Null; if($LASTEXITCODE -ne 0){ throw 'bcdedit falhou' }`,
      revert: `bcdedit /deletevalue disabledynamictick | Out-Null`,
    },
  },
  {
    id: 'timer-global', cat: 'resposta', title: 'Resolução de timer global (Windows 11)',
    desc: 'Restaura o comportamento antigo em que a resolução de timer pedida por um processo vale para o sistema todo.',
    risk: 'baixo', reboot: true,
    reg: [{ p: HKLM + 'SYSTEM\\CurrentControlSet\\Control\\Session Manager\\kernel', n: 'GlobalTimerResolutionRequests', t: 'DWord', v: 1 }],
  },
  {
    id: 'menu-atraso', cat: 'resposta', title: 'Menus sem atraso',
    desc: 'Remove a espera de 400 ms antes de abrir submenus.',
    risk: 'baixo',
    reg: [{ p: HKCU + 'Control Panel\\Desktop', n: 'MenuShowDelay', t: 'String', v: '0', d: '400' }],
  },

  // ---------- Rede ----------
  {
    id: 'limite-rede-multimidia', cat: 'rede', title: 'Remover limite de rede do agendador multimídia',
    desc: 'Desativa o NetworkThrottlingIndex, que limita o processamento de pacotes enquanto há áudio ou vídeo tocando.',
    risk: 'baixo',
    reg: [{ p: MM, n: 'NetworkThrottlingIndex', t: 'DWord', v: -1, d: 10 }],
  },
  {
    id: 'nagle', cat: 'rede', title: 'Desativar algoritmo de Nagle',
    desc: 'Define TcpAckFrequency=1 e TCPNoDelay=1 nas interfaces com IP. Só afeta tráfego TCP; a maioria dos jogos competitivos usa UDP, então o efeito costuma ser pequeno.',
    risk: 'baixo', admin: true,
    cmd: {
      check: `$i=@(Get-ChildItem ${TCPIF} | Where-Object { $v=Get-ItemProperty $_.PSPath; $v.DhcpIPAddress -or ($v.IPAddress -and $v.IPAddress[0] -ne '0.0.0.0') }); [bool]($i.Count -gt 0 -and @($i | Where-Object { (Get-ItemProperty $_.PSPath).TcpAckFrequency -ne 1 }).Count -eq 0)`,
      apply: `Get-ChildItem ${TCPIF} | ForEach-Object { $v=Get-ItemProperty $_.PSPath; if($v.DhcpIPAddress -or ($v.IPAddress -and $v.IPAddress[0] -ne '0.0.0.0')){ New-ItemProperty -Path $_.PSPath -Name TcpAckFrequency -PropertyType DWord -Value 1 -Force | Out-Null; New-ItemProperty -Path $_.PSPath -Name TCPNoDelay -PropertyType DWord -Value 1 -Force | Out-Null } }`,
      revert: `Get-ChildItem ${TCPIF} | ForEach-Object { Remove-ItemProperty -Path $_.PSPath -Name TcpAckFrequency,TCPNoDelay -ErrorAction SilentlyContinue }`,
    },
  },
  {
    id: 'otimizacao-entrega', cat: 'rede', title: 'Desativar Otimização de Entrega (P2P)',
    desc: 'Impede o Windows Update de enviar atualizações para outros PCs usando a sua banda.',
    risk: 'baixo',
    reg: [{ p: HKLM + 'SOFTWARE\\Policies\\Microsoft\\Windows\\DeliveryOptimization', n: 'DODownloadMode', t: 'DWord', v: 0 }],
  },

  // ---------- Visual ----------
  {
    id: 'transparencia', cat: 'visual', title: 'Desativar transparência',
    desc: 'Remove o efeito de vidro/desfoque de janelas, barra de tarefas e menu Iniciar.',
    risk: 'baixo',
    reg: [{ p: HKCU + 'Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize', n: 'EnableTransparency', t: 'DWord', v: 0, d: 1 }],
  },
  {
    id: 'animacoes', cat: 'visual', title: 'Desativar animações de janelas',
    desc: 'Remove a animação de minimizar/maximizar e da barra de tarefas.',
    risk: 'baixo', relog: true,
    reg: [
      { p: HKCU + 'Control Panel\\Desktop\\WindowMetrics', n: 'MinAnimate', t: 'String', v: '0', d: '1' },
      { p: HKCU + 'Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced', n: 'TaskbarAnimations', t: 'DWord', v: 0, d: 1 },
    ],
  },
  {
    id: 'efeitos-visuais', cat: 'visual', title: 'Efeitos visuais em "melhor desempenho"',
    desc: 'Equivale a escolher "Ajustar para obter um melhor desempenho" nas opções de desempenho. Deixa a interface mais crua (sem sombras nem suavização de arrasto).',
    risk: 'baixo', relog: true,
    reg: [{ p: HKCU + 'Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\VisualEffects', n: 'VisualFXSetting', t: 'DWord', v: 2, d: 0 }],
  },

  // ---------- Privacidade ----------
  {
    id: 'telemetria', cat: 'privacidade', title: 'Telemetria no mínimo',
    desc: 'Define a política AllowTelemetry=0. Nas edições Home/Pro o Windows trata como "dados obrigatórios".',
    risk: 'baixo',
    reg: [{ p: HKLM + 'SOFTWARE\\Policies\\Microsoft\\Windows\\DataCollection', n: 'AllowTelemetry', t: 'DWord', v: 0 }],
  },
  {
    id: 'id-anuncio', cat: 'privacidade', title: 'Desativar ID de publicidade',
    desc: 'Impede aplicativos de usar o identificador de anúncios da sua conta.',
    risk: 'baixo',
    reg: [{ p: HKCU + 'Software\\Microsoft\\Windows\\CurrentVersion\\AdvertisingInfo', n: 'Enabled', t: 'DWord', v: 0, d: 1 }],
  },
  {
    id: 'sugestoes', cat: 'privacidade', title: 'Desativar sugestões e apps promovidos',
    desc: 'Desliga dicas, sugestões no Iniciar e a instalação silenciosa de aplicativos promovidos.',
    risk: 'baixo',
    reg: [
      { p: CDM, n: 'SilentInstalledAppsEnabled', t: 'DWord', v: 0, d: 1 },
      { p: CDM, n: 'SystemPaneSuggestionsEnabled', t: 'DWord', v: 0, d: 1 },
      { p: CDM, n: 'SubscribedContent-338388Enabled', t: 'DWord', v: 0, d: 1 },
      { p: CDM, n: 'SubscribedContent-338389Enabled', t: 'DWord', v: 0, d: 1 },
    ],
  },
  {
    id: 'bing-iniciar', cat: 'privacidade', title: 'Remover busca na web do menu Iniciar',
    desc: 'A pesquisa do Iniciar passa a procurar só no PC, sem consultar o Bing a cada tecla.',
    risk: 'baixo',
    reg: [{ p: HKCU + 'Software\\Policies\\Microsoft\\Windows\\Explorer', n: 'DisableSearchBoxSuggestions', t: 'DWord', v: 1 }],
  },
  {
    id: 'apps-segundo-plano', cat: 'privacidade', title: 'Bloquear apps da Store em segundo plano',
    desc: 'Impede aplicativos da Microsoft Store de rodar sem estarem abertos. Notificações desses apps podem atrasar.',
    risk: 'baixo',
    reg: [{ p: HKCU + 'Software\\Microsoft\\Windows\\CurrentVersion\\BackgroundAccessApplications', n: 'GlobalUserDisabled', t: 'DWord', v: 1, d: 0 }],
  },

  // ---------- Serviços ----------
  {
    id: 'svc-diagtrack', cat: 'servicos', title: 'Desativar serviço de telemetria (DiagTrack)',
    desc: 'Para e desativa "Experiências do Usuário Conectado e Telemetria".',
    risk: 'baixo', svc: { name: 'DiagTrack', def: 'Automatic' },
  },
  {
    id: 'svc-sysmain', cat: 'servicos', title: 'Desativar SysMain (Superfetch)',
    desc: 'Para o pré-carregamento de programas na RAM. Recomendado só com SSD; em HD deixa a abertura de programas mais lenta.',
    risk: 'médio', svc: { name: 'SysMain', def: 'Automatic' },
  },
  {
    id: 'svc-mapas', cat: 'servicos', title: 'Desativar gerenciador de mapas baixados',
    desc: 'Serviço usado apenas pelo aplicativo Mapas.',
    risk: 'baixo', svc: { name: 'MapsBroker', def: 'Automatic' },
  },
  {
    id: 'svc-wersvc', cat: 'servicos', title: 'Desativar Relatório de Erros do Windows',
    desc: 'Não envia relatórios de falha à Microsoft. Dificulta o diagnóstico de travamentos por terceiros.',
    risk: 'baixo', svc: { name: 'WerSvc', def: 'Manual' },
  },
];

for (const t of TWEAKS) {
  if (t.admin === undefined) t.admin = Boolean(t.svc) || Boolean(t.reg && t.reg.some((r) => r.p.startsWith(HKLM)));
}

const PROFILES = [
  {
    id: 'seguro', name: 'Seguro', tag: 'Para qualquer PC',
    desc: 'Só ajustes de risco baixo e sem efeito colateral perceptível. Bom ponto de partida.',
    tweaks: ['plano-energia', 'mmcss-responsividade', 'mmcss-jogos', 'modo-jogo', 'aceleracao-mouse', 'game-dvr', 'teclas-aderencia', 'limite-rede-multimidia', 'otimizacao-entrega', 'id-anuncio', 'sugestoes', 'bing-iniciar'],
  },
  {
    id: 'competitivo', name: 'Competitivo', tag: 'FPS e latência',
    desc: 'Tudo do Seguro mais prioridade de primeiro plano, HAGS, Power Throttling, timer e serviços de telemetria.',
    tweaks: ['plano-energia', 'prioridade-primeiro-plano', 'mmcss-responsividade', 'mmcss-jogos', 'power-throttling', 'hags', 'modo-jogo', 'inicializacao-rapida', 'svchost-split', 'ntfs', 'aceleracao-mouse', 'game-dvr', 'teclado-repeticao', 'teclas-aderencia', 'timer-global', 'menu-atraso', 'limite-rede-multimidia', 'nagle', 'otimizacao-entrega', 'transparencia', 'telemetria', 'id-anuncio', 'sugestoes', 'bing-iniciar', 'apps-segundo-plano', 'svc-diagtrack', 'svc-mapas'],
  },
  {
    id: 'extremo', name: 'Extremo', tag: 'PC só para jogar',
    desc: 'Catálogo inteiro, incluindo os ajustes de risco médio e a interface sem efeitos. Teste jogo a jogo.',
    tweaks: TWEAKS.map((t) => t.id),
  },
];

// Recomendados: tudo do perfil Competitivo que é de risco baixo.
const REC = new Set(PROFILES[1].tweaks);
for (const t of TWEAKS) t.rec = REC.has(t.id) && t.risk === 'baixo';

const GAMES = [
  { name: 'Counter-Strike 2', notes: ['NVIDIA Reflex: Ativado + Boost', 'Modo de exibição: Tela inteira', 'V-Sync desligado no jogo e no driver', 'Multicore rendering ligado; limite fps_max um pouco abaixo do que a máquina sustenta'] },
  { name: 'Valorant', notes: ['Reflex: On + Boost', 'Renderização multithread: Ligada', 'Limitar FPS só em menus e em segundo plano', 'Exige TPM 2.0 e Secure Boot ligados na BIOS (Windows 11)'] },
  { name: 'Fortnite', notes: ['Modo de renderização: Desempenho', 'Reflex: On + Boost', 'Distância de visão: Épica; resto no mínimo', 'Cache de shaders precisa recompilar após limpar cache/atualizar driver'] },
  { name: 'Apex Legends', notes: ['Reflex: Ativado + Boost', 'Orçamento de streaming de textura conforme a VRAM', 'V-Sync desligado', 'Limite de FPS abaixo do teto do monitor para manter frame time estável'] },
];

module.exports = { CATEGORIES, TWEAKS, PROFILES, GAMES };
