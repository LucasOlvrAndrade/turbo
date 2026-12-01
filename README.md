# Turbo

Otimizador de Windows para jogos competitivos. Projeto de estudo, escrito do zero em Electron + PowerShell.

A lista de funções foi inspirada no que otimizadores comerciais anunciam publicamente (painel, catálogo de ajustes, perfis, BIOS, limpeza, inicialização, apps, drivers, formatação). Nenhum código foi copiado ou descompilado, e a marca e o logotipo deles não são usados; todos os ajustes são configurações documentadas do Windows. Projeto privado, sem fins comerciais.

## Rodar

```
npm install
npm start
```

Ajustes em `HKLM`, serviços, `bcdedit`, plano de energia e ponto de restauração exigem administrador (botão "Reiniciar como administrador" dentro do app).

## Instalador

```nnpm run dist
```n
Gera `dist/Turbo-Setup-<versão>.exe` (NSIS, com atalho na área de trabalho e no menu Iniciar). O executável não é assinado, então o Windows SmartScreen avisa na primeira execução. O ícone vem de `build/icon.png`; para redesenhar, `npx electron build/make-icon.js`.

No rodapé da barra lateral há a opção **Sempre abrir como administrador**: ligada, o app pede elevação ao iniciar.

## Módulos

| Tela | O que faz |
|---|---|
| Painel | CPU, GPU (NVIDIA via `nvidia-smi`), RAM e disco ao vivo; resumo do hardware |
| Otimizações | 35 ajustes em 6 categorias, com busca, filtro, "Ativar Recomendadas", perfis (Seguro, Competitivo, Extremo) e reverter por cartão |
| BIOS | Somente leitura: XMP/EXPO, dual channel, UEFI, Secure Boot, TPM, VBS + lista do que conferir no firmware |
| Backups | Lista o que o Turbo alterou, restaura valores salvos e cria ponto de restauração |
| Sistema › Limpeza | Temporários, cache do Windows Update, despejos, shaders e lixeira |
| Sistema › Inicialização | Liga/desliga programas que abrem com o Windows (mesmo mecanismo do Gerenciador de Tarefas) |
| Sistema › Apps do Windows | Remove aplicativos pré-instalados da Store para o usuário atual |
| Apps essenciais | Instala lojas, dependências e monitores via `winget` |
| Drivers | Inventário de todos os componentes, diagnóstico (sem driver / genérico / antigo), identificação por ID de hardware e busca do driver oficial nas fontes dos fabricantes: catálogo Lenovo por modelo, serviço de drivers da NVIDIA e páginas de download da Intel, AMD e Realtek. Não usa o Windows Update e não instala nada sozinho. |

## Como o reverter funciona

Antes de aplicar, o valor atual de cada chave/serviço é salvo em `%APPDATA%\turbo\state.json`. Reverter restaura esse valor; se o arquivo se perder, usa o padrão do Windows declarado em `src/core/catalog.js`.

## Limites conhecidos

- A tela de BIOS não grava no firmware. Isso depende de ferramentas proprietárias por fabricante e um valor errado pode impedir o boot.
- Uso de GPU ao vivo só em placas NVIDIA.
- Os ganhos de cada ajuste variam por máquina. O app não promete FPS: meça antes e depois.

## Testes

```
node test/engine.test.js   # aplicar/reverter numa chave de registro descartável
npm run smoke              # abre o app, executa todas as leituras e fecha (não altera nada)
```
