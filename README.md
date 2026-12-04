# Turbo

Otimizador de Windows para jogos competitivos. Projeto de estudo (faculdade), sem fins comerciais, escrito em C# / WPF.

O código é próprio: nada foi copiado nem descompilado, e todos os ajustes são configurações documentadas do Windows.

A primeira versão, em Electron, está preservada no branch `electron`.

## Requisitos

- Windows 10 ou 11 (x64)
- .NET 10 SDK

## Rodar

```
dotnet run --project src/Turbo.App
```

Em Debug o app abre como usuário comum. A versão Release sempre pede administrador (necessário para ajustes de sistema).

## Instalador

```
tools\release.ps1
```

Publica o app em Release com o .NET embutido e monta `dist\Turbo-Setup-<versão>.exe` com o Inno Setup 6 (`winget install JRSoftware.InnoSetup`). O instalador pronto fica nas Releases do repositório. Como o executável não é assinado, o Windows mostra o aviso do SmartScreen na primeira execução.

## Testes

```
dotnet test
```

## Estrutura

```
Turbo.slnx
src/Turbo.App/     interface WPF (Views, ViewModels, Controls, Themes, Assets)
src/Turbo.Core/    regras, sem interface
tests/             testes do Turbo.Core
installer/         script do Inno Setup
tools/             scripts de build, verificação e release
design/            imagem original da turbina usada na marca
iso/               ISOs do Windows para a tela Formatar (fora do git)
third_party/       PresentMon 2.6.0 da Intel (MIT), com as licenças
```

## Andamento

| Etapa | Conteúdo | Situação |
|---|---|---|
| 1 | Estrutura, tema e navegação | Feito |
| 2 | Painel | Feito |
| 3 | Motor de ajustes e Otimizações | Feito |
| 4 | Backups | Feito |
| 5 | Sistema: Limpeza (com agendamento), Inicialização, Apps do Windows | Feito |
| 6 | Apps Essenciais | Feito |
| 7 | Drivers (inventário e busca nos fabricantes) | Feito |
| 8 | BIOS passo a passo | Feito |
| 9 | Perfis por jogo | Feito |
| 10 | Formatar Windows | Feito |
| 11 | Instalador | Feito |
| 12 | Medição (teste de antes e depois) | Feito |
| 13 | Rede: DNS mais rápido e latência até os servidores | Feito |
| 14 | Prioridade alta de CPU por jogo | Feito |
| 15 | Modo MSI na placa de vídeo | Feito |
| 16 | Modo Jogo: fecha programas, pausa serviços e libera memória durante a partida | Feito |
| 17 | FPS nos jogos (PresentMon): gravação manual ou automática, com 1% e 0,1% baixos | Feito |
| 18 | Modo Jogo automático (opcional): ativa quando um jogo abre e desativa quando ele fecha | Feito |

## O que cada tela altera no sistema

| Tela | Altera | Como desfazer |
|---|---|---|
| Otimizações, Jogos | Registro, serviços, plano de energia, BCD | Backups guarda o valor anterior de cada ajuste |
| Modo Jogo | Fecha os programas escolhidos, para Windows Update/Otimização de Entrega/Indexação e esvazia a memória em espera, só enquanto está ativo | "Desativar" religa os serviços e reabre os programas; o estado fica em boost.json mesmo se o Turbo fechar |
| Rede | DNS IPv4 das conexões com IP (só quando você escolhe um) | "Voltar ao DNS anterior" ou Backups devolvem o DNS de cada conexão |
| Medição | Nada: só mede e guarda o histórico. O FPS é lido pelo PresentMon dos eventos do próprio Windows, sem tocar no jogo | – |
| Sistema | Apaga temporários, liga/desliga inicialização, remove apps da Store | Inicialização é reversível; apps voltam pela Store |
| Apps Essenciais | Instala pelo winget | Desinstalar pelo Windows |
| Drivers | Nada: só lista e abre o link oficial do fabricante | – |
| BIOS | Nada: só lê e orienta. Nenhuma configuração de firmware é gravada | – |
| Formatar Windows | Apaga somente o pendrive escolhido | – |

Na tela Formatar, o arquivo de respostas nunca define disco: onde instalar o Windows é escolhido no instalador.

## Limites da verificação

Cobertos por testes automatizados e por captura de tela: leitura de estado, catálogo, análise de BIOS, inventário e pesquisa de drivers, geração do arquivo de respostas e as conferências de segurança do gravador de pendrive.

Não exercitados em máquina real até aqui: aplicar ajustes que exigem administrador, a gravação do pendrive e a instalação do Windows a partir dele, e os cartões de jogo com jogos instalados. Teste primeiro em uma máquina virtual ou em um PC sem dados importantes.

## Verificação visual

`Turbo.exe --page <id> --shot <arquivo.png>` abre numa tela, salva uma captura e fecha. Ids: `painel`, `otimizacoes`, `jogos`, `bios`, `sistema`, `backups`, `essenciais`, `drivers`, `formatar`. Subseções: `sistema:apps`, `drivers:buscar`, `formatar:3`.

## Observação sobre a marca

A imagem da turbina (`design/turbine-original.webp`) é uma prévia de banco de imagens com marca d'água. Serve para estudo privado; exige licença para qualquer distribuição.