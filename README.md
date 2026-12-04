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
| **Otimizações** | 36 ajustes em 6 categorias (desempenho, resposta, rede, visual, privacidade, serviços), com perfis prontos: Seguro, Competitivo e Extremo. Cada ajuste explica o que muda e o risco. |
| **Modo Jogo** | Antes da partida: fecha os programas que você escolher (navegadores, nuvem, Teams…), pausa Windows Update e indexação e libera memória. Ao desativar, desfaz tudo. Pode ativar sozinho quando um jogo abre (opcional, vem desligado). |
| **Jogos** | Detecta os jogos da Steam, Epic e Riot e aplica um perfil por jogo: GPU de alto desempenho, tela cheia exclusiva e prioridade alta de CPU. |
| **Rede** | Testa qual DNS responde mais rápido na sua conexão (Cloudflare, Google, Quad9, OpenDNS) e troca com um clique. Mede ping, variação e perda até São Paulo, EUA e Europa. |
| **Medição** | Teste de antes e depois dos ajustes (CPU, memória, disco, latência do sistema) e **FPS nos jogos**: FPS médio, 1% e 0,1% mais baixos e engasgos, comparando com a partida anterior. Pode gravar sozinho cada partida (opcional, vem desligado). |
| **BIOS** | Lê a configuração atual (XMP, Secure Boot, versão) e mostra um passo a passo do que vale mudar. Não grava nada no firmware. |
| **Sistema** | Limpeza de temporários (com agendamento), programas de inicialização e remoção de apps da Store. |
| **Backups** | Tudo o que o Turbo alterou, com o valor anterior, para desfazer um por um ou tudo de uma vez. Cria ponto de restauração do Windows. |
| **Apps Essenciais** | Instala pelo winget o que quem joga costuma precisar: launchers (Steam, Epic, EA, Ubisoft, GOG), Discord, navegadores, runtimes (Visual C++, DirectX, .NET), monitoramento (Afterburner, HWiNFO, CPU-Z) e OBS. |
| **Drivers** | Lista os drivers instalados e abre a página oficial do fabricante para atualizar. |
| **Formatar Windows** | Grava um pendrive de instalação do Windows com respostas prontas: idioma e teclado, conta local, telemetria no mínimo e, no Windows 11, a opção de ignorar TPM e Secure Boot. Só apaga o pendrive escolhido; o disco de destino você escolhe no instalador. |

## O que cada tela altera e como desfazer

| Tela | Altera | Como desfazer |
|---|---|---|
| Otimizações, Jogos | Registro, serviços, plano de energia, opções de boot | Backups guarda o valor anterior de cada ajuste |
| Modo Jogo | Fecha programas escolhidos e pausa serviços, só enquanto está ativo | "Desativar" religa os serviços e reabre os programas |
| Rede | DNS das conexões (só quando você escolhe um) | "Voltar ao DNS anterior" ou Backups |
| Sistema | Apaga temporários, liga/desliga inicialização, remove apps da Store | Inicialização é reversível; apps voltam pela Store |
| Apps Essenciais | Instala pelo winget | Desinstalar pelo Windows |
| Formatar Windows | Apaga somente o pendrive escolhido | – |
| Painel, Medição, BIOS, Drivers | Nada: só leem e medem | – |

O FPS é lido pelo [PresentMon](https://github.com/GameTechDev/PresentMon) da Intel a partir dos eventos do próprio Windows: nada é injetado no jogo, então não há o que um anti-cheat estranhar.

## Testando? Me conte

Este é um projeto em teste. Partes que ainda não rodaram em muitas máquinas:

- Ajustes que exigem administrador em PCs diferentes (cada hardware reage de um jeito: compare em **Medição**).
- Troca de DNS, Modo Jogo e liberação de memória.
- Gravação de FPS e os modos automáticos com jogos de verdade.
- Gravação do pendrive na tela Formatar.

Achou um problema ou tem uma ideia? Abra uma [issue](../../issues) dizendo a tela, o que você fez e o que apareceu. Um print ajuda muito.

## Para desenvolvedores

Requisitos: Windows 10/11 x64 e .NET 10 SDK.

```
dotnet run --project src/Turbo.App    # roda (em Debug abre como usuário comum)
dotnet test                           # testes do Turbo.Core
tools\release.ps1                     # gera dist\Turbo-Setup-<versão>.exe (precisa do Inno Setup 6)
```

```
src/Turbo.App/     interface WPF (Views, ViewModels, Controls, Themes, Assets)
src/Turbo.Core/    regras, sem interface (ajustes, rede, Modo Jogo, FPS, BIOS, drivers…)
tests/             testes do Turbo.Core
installer/         script do Inno Setup
tools/             scripts de build, verificação e release
third_party/       PresentMon 2.6.0 da Intel (MIT), com as licenças
```

Verificação por captura: `Turbo.exe --page <id> --shot <arquivo.png> [--wait ms] [--scroll end]` abre numa tela, salva uma captura e fecha. `tools\check.ps1 -Pages rede,modojogo` compila, roda os testes e captura as telas pedidas.

A primeira versão, em Electron, está no branch `electron`.

## Licenças de terceiros

- [PresentMon](https://github.com/GameTechDev/PresentMon) (Intel), licença MIT: `third_party/presentmon/LICENSE.txt` e `THIRD_PARTY.txt`. Vai junto do instalador.
