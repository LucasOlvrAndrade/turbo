# NitroTune

Otimizador de Windows para jogos competitivos. Projeto de estudo, escrito do zero em Electron + PowerShell.

A lista de funções foi inspirada no que otimizadores comerciais anunciam publicamente (painel, catálogo de ajustes, perfis, BIOS, limpeza, inicialização, apps, drivers, formatação). Nenhum código, marca, texto ou tela de terceiros foi copiado ou descompilado; todos os ajustes são configurações documentadas do Windows.

## Rodar

```
npm install
npm start
```

Ajustes em `HKLM`, serviços, `bcdedit`, plano de energia e ponto de restauração exigem administrador (botão "Reiniciar como administrador" dentro do app).

## Módulos

| Tela | O que faz |
|---|---|
| Painel | CPU, GPU (NVIDIA via `nvidia-smi`), RAM e disco ao vivo; resumo do hardware |
| Otimizações | 31 ajustes em 6 categorias, cada um com descrição, risco e botão de reverter |
| Perfis | Seguro, Competitivo e Extremo; cria ponto de restauração antes de aplicar |
| BIOS | Somente leitura: XMP/EXPO, dual channel, UEFI, Secure Boot, TPM, VBS + lista do que conferir no firmware |
| Limpeza | Temporários, cache do Windows Update, despejos, shaders e lixeira |
| Inicialização | Liga/desliga programas que abrem com o Windows (mesmo mecanismo do Gerenciador de Tarefas) |
| Apps do Windows | Remove aplicativos pré-instalados da Store para o usuário atual |
| Apps essenciais | Instala lojas, dependências e monitores via `winget` |
| Drivers | Versão e idade dos drivers; link para a página oficial do fabricante |
| Formatação | Gera `autounattend.xml` (idioma, teclado, conta local) e guia a instalação limpa |

## Como o reverter funciona

Antes de aplicar, o valor atual de cada chave/serviço é salvo em `%APPDATA%\nitrotune\state.json`. Reverter restaura esse valor; se o arquivo se perder, usa o padrão do Windows declarado em `src/core/catalog.js`.

## Limites conhecidos

- A tela de BIOS não grava no firmware. Isso depende de ferramentas proprietárias por fabricante e um valor errado pode impedir o boot.
- A formatação não grava pendrive nem particiona disco; usa a ferramenta oficial da Microsoft.
- Uso de GPU ao vivo só em placas NVIDIA.
- Os ganhos de cada ajuste variam por máquina. O app não promete FPS: meça antes e depois.

## Testes

```
node test/engine.test.js   # aplicar/reverter numa chave de registro descartável
npm run smoke              # abre o app, executa todas as leituras e fecha (não altera nada)
```
