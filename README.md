# Turbo

Otimizador de Windows para jogos competitivos, escrito em C# / WPF. Projeto de estudo (faculdade), gratuito e sem fins comerciais.

O Turbo junta num app só o que normalmente fica espalhado em guias e ferramentas: ajustes de desempenho e latência do Windows, um Modo Jogo para a hora da partida, teste de rede, medição de FPS e utilitários para manter o PC em dia. Todo ajuste é uma configuração documentada do Windows, tem backup e pode ser desfeito.

## Baixar e instalar

1. Baixe o `Turbo-Setup-<versão>.exe` da versão mais recente em [Releases](../../releases/latest).
2. Execute. Como o instalador não é assinado, o Windows mostra o aviso do SmartScreen: clique em **Mais informações → Executar assim mesmo**.
3. O Turbo sempre abre como administrador, porque a maior parte dos ajustes mexe em configurações do sistema.

Requisitos: Windows 10 ou 11, 64 bits. O .NET já vem embutido no instalador.

> **Antes de aplicar ajustes**, crie um ponto de restauração em **Backups** (um clique). Se puder, teste primeiro numa máquina virtual ou num PC sem dados importantes.

## O que tem

| Tela | O que faz |
|---|---|
| **Painel** | Resumo do PC (CPU, GPU, RAM, disco), quantos ajustes estão ativos e o estado da BIOS. |
| **Otimizações** | 37 ajustes em 6 categorias (desempenho, resposta, rede, visual, privacidade, serviços), com perfis prontos: Seguro, Competitivo e Extremo. Cada ajuste explica o que muda e o risco. |
| **Debloat** | Para Windows 10 e 11. **Aplicativos:** remove os pré-instalados, separados entre dispensáveis e "só se não usa", e impede que voltem em contas novas. **Ajustes:** desliga anúncios, Copilot e Recall, rastreamento, Widgets e extras do Edge, e mostra só o que existe na sua versão do Windows. O botão **Debloat recomendado** faz o essencial de uma vez, com ponto de restauração antes. |
| **Modo Jogo** | Antes da partida: fecha os programas que você escolher (navegadores, nuvem, Teams…), pausa Windows Update e indexação, libera memória e pausa a busca de redes do Wi-Fi (a causa dos picos de ping a cada minuto). Ao desativar, desfaz tudo. Pode ativar sozinho quando um jogo abre (opcional, vem desligado). |
| **Modo Console** | Transforma o PC num videogame enquanto você joga: fecha os apps que você escolher e a área de trabalho do Windows, pausa serviços dispensáveis e mostra os jogos em tela cheia. Ao sair, tudo volta; se o Turbo travar, um vigia traz a área de trabalho de volta. |
| **Memória** | Mostra quanto de RAM e processador cada aplicação usa, atualizado a cada 2 segundos, e quanto está em uso, em cache e livre. Em cada app: **Liberar** tira da RAM o que ele não está usando agora, e **Suspender** congela o app e tira a memória dele da RAM até você retomar. Peças do Windows, antivírus e anti-cheats ficam protegidos; fechar o Turbo retoma tudo. **Liberação automática** (opcional, vem desligada): libera a RAM de todos os apps no intervalo que você escolher, com o Turbo aberto ou minimizado, menos os que você marcar como exceção. Por padrão também pula jogos abertos e o app em uso. **RAM Inteligente** (opcional, vem desligada): um app parado há alguns minutos devolve a RAM que não está usando e cede memória antes dos outros; ao voltar para ele, acorda sozinho. Jogos, apps com som ou em chamada e acesso remoto nunca são afetados. |
| **RAM do Windows** | Mostra para onde vai a memória que a lista de apps não explica: processos do Windows, programas em segundo plano, núcleo e drivers, memória comprimida e compartilhada. Reúne os ajustes que reduzem esse consumo e deixa sob demanda os serviços de outros programas que ligam com o PC. Antivírus, anti-cheats, VPNs e drivers conhecidos ficam de fora. Guarda a medição de antes para você comparar depois de reiniciar. |
| **Jogos** | Detecta os jogos da Steam, Epic e Riot e aplica um perfil por jogo: GPU de alto desempenho, tela cheia exclusiva e prioridade alta de CPU. |
| **Rede** | Testa qual DNS responde mais rápido na sua conexão (Cloudflare, Google, Quad9, OpenDNS) e troca com um clique. Mede ping, variação e perda até São Paulo, EUA e Europa. |
| **Conexão** | Descobre onde está o problema da sua conexão: mede ao mesmo tempo o trecho do PC ao roteador (Wi-Fi), do roteador à operadora e até o servidor do jogo, e diz qual deles falha, com dicas para resolver. Mostra sinal, faixa, canal e quantas redes vizinhas disputam o seu canal, e tira a economia de energia da placa Wi-Fi. **Rota alternativa:** compara o ping até o servidor pela rota da operadora e pelo Cloudflare WARP (grátis) e liga o WARP com um clique quando ele ganha. |
| **Medição** | Teste de antes e depois dos ajustes (CPU, memória, disco, latência do sistema) e **FPS nos jogos**: FPS médio, 1% e 0,1% mais baixos e engasgos, comparando com a partida anterior. Pode gravar sozinho cada partida (opcional, vem desligado). |
| **BIOS** | Lê a configuração atual (XMP, Secure Boot, versão) e mostra um passo a passo do que vale mudar. Não grava nada no firmware. |
| **Sistema** | Limpeza de temporários (com agendamento) e programas de inicialização. |
| **Backups** | Tudo o que o Turbo alterou, com o valor anterior, para desfazer um por um ou tudo de uma vez. Cria ponto de restauração do Windows. |
| **Apps Essenciais** | Instala pelo winget o que quem joga costuma precisar: launchers (Steam, Epic, EA, Ubisoft, GOG), Discord, navegadores, runtimes (Visual C++, DirectX, .NET), monitoramento (Afterburner, HWiNFO, CPU-Z) e OBS. |
| **Drivers** | Lista os drivers instalados e abre a página oficial do fabricante para atualizar. |
| **Formatar Windows** | Grava um pendrive de instalação do Windows com respostas prontas: idioma e teclado, conta local, telemetria no mínimo e, no Windows 11, a opção de ignorar TPM e Secure Boot. Só apaga o pendrive escolhido; o disco de destino você escolhe no instalador. |

## O que cada tela altera e como desfazer

| Tela | Altera | Como desfazer |
|---|---|---|
| Otimizações, Jogos | Registro, serviços, plano de energia, opções de boot | Backups guarda o valor anterior de cada ajuste |
| Debloat | Remove apps e altera o registro | Ajustes: na própria tela ou em Backups. Apps: "Abrir na Store" na lista de removidos (os dados do app não voltam, e os descontinuados podem não estar mais na Store) |
| Modo Jogo | Fecha programas escolhidos e pausa serviços, só enquanto está ativo | "Desativar" religa os serviços e reabre os programas |
| Modo Console | Fecha apps e a área de trabalho e pausa serviços, só enquanto está ativo | "Voltar ao Windows"; reiniciar o PC também desfaz |
| Memória | Libera ou suspende apps quando você pede, e libera de tempos em tempos se você ligar a liberação automática | "Retomar" ou "Retomar todos"; fechar o Turbo retoma tudo |
| RAM do Windows | Registro e início de serviços de outros programas (de automático para manual) | Na própria tela ou em Backups |
| Rede | DNS das conexões (só quando você escolhe um) | "Voltar ao DNS anterior" ou Backups |
| Conexão | Liga o Cloudflare WARP só quando você pede (a comparação de rotas volta ao estado de antes sozinha) | "Desligar o WARP" |
| Sistema | Apaga temporários, liga/desliga inicialização | Inicialização é reversível |
| Apps Essenciais | Instala pelo winget | Desinstalar pelo Windows |
| Formatar Windows | Apaga somente o pendrive escolhido | – |
| Painel, Medição, BIOS, Drivers | Nada: só leem e medem | – |

O FPS é lido pelo [PresentMon](https://github.com/GameTechDev/PresentMon) da Intel a partir dos eventos do próprio Windows: nada é injetado no jogo, então não há o que um anti-cheat estranhar.

## Testando? Me conte

Este é um projeto em teste. Partes que ainda não rodaram em muitas máquinas:

- Ajustes que exigem administrador em PCs diferentes (cada hardware reage de um jeito: compare em **Medição**).
- Remoção de apps e ajustes da tela Debloat, principalmente no Windows 10.
- Troca de DNS, Modo Jogo e liberação de memória.
- Tela Conexão em PCs no Wi-Fi (leitura do sinal e do canal, economia de energia da placa, pausa da busca de redes) e a comparação com o WARP.
- Liberar e suspender apps na tela Memória.
- Modo Console e RAM Inteligente.
- Gravação de FPS e os modos automáticos com jogos de verdade.
- Gravação do pendrive na tela Formatar.

Achou um problema ou tem uma ideia? Abra uma [issue](../../issues) dizendo a tela, o que você fez e o que apareceu. Um print ajuda muito.

A primeira versão, em Electron, está no branch `electron`.

## Licenças de terceiros

- [PresentMon](https://github.com/GameTechDev/PresentMon) (Intel), licença MIT: `third_party/presentmon/LICENSE.txt` e `THIRD_PARTY.txt`. Vai junto do instalador.
- [Win11Debloat](https://github.com/Raphire/Win11Debloat) (Raphire), licença MIT: a lista de apps e de ajustes da tela Debloat foi baseada nele. `third_party/win11debloat/LICENSE.txt`.
