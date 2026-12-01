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
design/            imagem original da turbina usada na marca
```

## Andamento

| Etapa | Conteúdo | Situação |
|---|---|---|
| 1 | Estrutura, tema e navegação | Feito |
| 2 | Painel | Feito (status de otimização e de BIOS entram nas etapas 3 e 8) |
| 3 | Motor de ajustes e Otimizações | A fazer |
| 4 | Backups | A fazer |
| 5 | Sistema: Limpeza (com agendamento), Inicialização, Apps do Windows | A fazer |
| 6 | Apps Essenciais | A fazer |
| 7 | Drivers (inventário e busca nos fabricantes) | A fazer |
| 8 | BIOS passo a passo | A fazer |
| 9 | Perfis por jogo | A fazer |
| 10 | Formatar Windows | A fazer |
| 11 | Instalador | A fazer |

## Verificação visual

`Turbo.exe --page <id> --shot <arquivo.png>` abre numa tela, salva uma captura e fecha. Ids: `painel`, `otimizacoes`, `jogos`, `bios`, `sistema`, `backups`, `essenciais`, `drivers`, `formatar`.

## Observação sobre a marca

A imagem da turbina (`design/turbine-original.webp`) é uma prévia de banco de imagens com marca d'água. Serve para estudo privado; exige licença para qualquer distribuição.