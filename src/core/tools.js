// Limpeza, inicialização, apps do Windows, apps essenciais, drivers e arquivo de resposta.
const os = require('node:os');
const fs = require('node:fs');
const path = require('node:path');
const { spawn } = require('node:child_process');
const { ps, psJson, q, arr } = require('./ps');

// ---------- limpeza ----------
const LOCAL = process.env.LOCALAPPDATA || path.join(os.homedir(), 'AppData', 'Local');
const WIN = process.env.SystemRoot || 'C:\\Windows';
const CLEAN = [
  { id: 'temp', label: 'Temporários do usuário', hint: 'Arquivos em %TEMP%. Os que estiverem em uso são mantidos.', dirs: [os.tmpdir()], on: true },
  { id: 'wintemp', label: 'Temporários do Windows', hint: 'Windows\\Temp.', dirs: [path.join(WIN, 'Temp')], admin: true, on: true },
  { id: 'wu', label: 'Cache do Windows Update', hint: 'Instaladores já aplicados. O Windows baixa de novo se precisar.', dirs: [path.join(WIN, 'SoftwareDistribution', 'Download')], admin: true, on: true },
  { id: 'prefetch', label: 'Arquivos do Prefetch', hint: 'Cache que o Windows usa para acelerar a abertura de programas. É recriado sozinho.', dirs: [path.join(WIN, 'Prefetch')], admin: true, on: false },
  { id: 'thumbs', label: 'Cache de miniaturas', hint: 'Miniaturas do Explorador de Arquivos. São recriadas quando necessário.', dirs: [path.join(LOCAL, 'Microsoft', 'Windows', 'Explorer')], match: /^(thumb|icon)cache_.*\.db$/i, on: false },
  { id: 'crash', label: 'Despejos de falha', hint: 'Arquivos .dmp de programas que travaram.', dirs: [path.join(LOCAL, 'CrashDumps')], on: true },
  { id: 'shaders', label: 'Cache de shaders', hint: 'DirectX, NVIDIA e AMD. Os jogos recompilam na próxima abertura (primeira partida pode engasgar).', dirs: [path.join(LOCAL, 'D3DSCache'), path.join(LOCAL, 'NVIDIA', 'DXCache'), path.join(LOCAL, 'NVIDIA', 'GLCache'), path.join(LOCAL, 'AMD', 'DxCache')], on: false },
  { id: 'bin', label: 'Lixeira', hint: 'Esvazia a lixeira de todas as unidades. Não tem volta.', bin: true, on: false },
];

async function dirSize(dir, match) {
  let total = 0;
  let files = 0;
  if (match) {
    let names = [];
    try { names = await fs.promises.readdir(dir); } catch { /* pasta ausente */ }
    for (const n of names.filter((x) => match.test(x))) {
      try { total += (await fs.promises.lstat(path.join(dir, n))).size; files++; } catch { /* em uso */ }
    }
    return { bytes: total, files };
  }
  const stack = [dir];
  while (stack.length) {
    const cur = stack.pop();
    let entries;
    try { entries = await fs.promises.readdir(cur, { withFileTypes: true }); } catch { continue; }
    for (const e of entries) {
      const p = path.join(cur, e.name);
      if (e.isSymbolicLink()) continue;
      if (e.isDirectory()) stack.push(p);
      else {
        try { total += (await fs.promises.lstat(p)).size; files++; } catch { /* em uso */ }
      }
    }
  }
  return { bytes: total, files };
}

async function targetStat(t) {
  if (t.bin) {
    const r = await ps("$s=0; $n=0; (New-Object -ComObject Shell.Application).NameSpace(10).Items() | ForEach-Object { $s+=$_.Size; $n++ }; \"$s $n\"");
    const [bytes, files] = r.stdout.split(' ').map(Number);
    return { bytes: bytes || 0, files: files || 0 };
  }
  const sum = { bytes: 0, files: 0 };
  for (const d of t.dirs) {
    const s = await dirSize(d, t.match);
    sum.bytes += s.bytes;
    sum.files += s.files;
  }
  return sum;
}
const targetSize = async (t) => (await targetStat(t)).bytes;

async function cleanScan() {
  return Promise.all(CLEAN.map(async (t) => ({ id: t.id, label: t.label, hint: t.hint, admin: Boolean(t.admin), on: t.on, danger: Boolean(t.bin), ...(await targetStat(t)) })));
}

async function cleanRun(ids) {
  let freed = 0;
  for (const t of CLEAN.filter((c) => ids.includes(c.id))) {
    const before = await targetSize(t);
    if (t.bin) await ps('Clear-RecycleBin -Force -ErrorAction SilentlyContinue');
    else {
      for (const d of t.dirs) {
        let entries = [];
        try { entries = await fs.promises.readdir(d); } catch { continue; }
        // Apaga só o conteúdo; a pasta em si permanece.
        for (const name of entries.filter((n) => !t.match || t.match.test(n))) await fs.promises.rm(path.join(d, name), { recursive: true, force: true }).catch(() => {});
      }
    }
    freed += Math.max(0, before - (await targetSize(t)));
  }
  return { ok: true, freed };
}

// ---------- inicialização ----------
const RUN = 'Software\\Microsoft\\Windows\\CurrentVersion\\Run';
const APPROVED = 'Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\StartupApproved\\Run';

async function startupList() {
  const r = await psJson(`
$out=@()
foreach($h in 'HKCU','HKLM'){
  $run="\${h}:\\${RUN}"; $ap="\${h}:\\${APPROVED}"
  if(Test-Path $run){
    $k=Get-Item $run
    foreach($n in $k.GetValueNames()){
      if(-not $n){ continue }
      $en=$true
      try { $b=(Get-Item $ap -ErrorAction Stop).GetValue($n); if($b -and ($b[0] % 2) -eq 1){ $en=$false } } catch {}
      $cmd=[string]$k.GetValue($n); $pub=$null
      try { $exe=$null; if($cmd -match '^\\s*"([^"]+)"'){ $exe=$Matches[1] } elseif($cmd -match '^\\s*(.+?\\.exe)'){ $exe=$Matches[1] }; if($exe){ $pub=(Get-Item -LiteralPath ([Environment]::ExpandEnvironmentVariables($exe)) -ErrorAction Stop).VersionInfo.CompanyName } } catch {}
      $out+=[pscustomobject]@{ hive=$h; name=$n; command=$cmd; enabled=$en; publisher=$pub; updater=[bool]($n -match 'update|updater') }
    }
  }
}
ConvertTo-Json @($out) -Compress`);
  return arr(r.data);
}

async function startupToggle(hive, name, enabled) {
  if (!['HKCU', 'HKLM'].includes(hive)) return { ok: false, error: 'Chave inválida' };
  const known = (await startupList()).some((e) => e.hive === hive && e.name === name);
  if (!known) return { ok: false, error: 'Entrada não encontrada' };
  const p = `${hive}:\\${APPROVED}`;
  const first = enabled ? 2 : 3;
  const r = await ps(`$ErrorActionPreference='Stop'; if(-not (Test-Path ${q(p)})){ New-Item -Path ${q(p)} -Force | Out-Null }; New-ItemProperty -LiteralPath ${q(p)} -Name ${q(name)} -PropertyType Binary -Value ([byte[]](${first},0,0,0,0,0,0,0,0,0,0,0)) -Force | Out-Null`);
  return r.ok ? { ok: true } : { ok: false, error: hive === 'HKLM' ? 'Entrada de todos os usuários: execute como administrador.' : r.stderr };
}

// ---------- apps do Windows ----------
const BLOAT = ['Microsoft.BingNews', 'Microsoft.BingWeather', 'Microsoft.BingSearch', 'Microsoft.GetHelp', 'Microsoft.Getstarted', 'Microsoft.MicrosoftSolitaireCollection', 'Microsoft.People', 'Microsoft.WindowsFeedbackHub', 'Microsoft.ZuneMusic', 'Microsoft.ZuneVideo', 'Microsoft.MicrosoftOfficeHub', 'Microsoft.Todos', 'Microsoft.PowerAutomateDesktop', 'Clipchamp.Clipchamp', 'MicrosoftTeams', 'MSTeams', 'Microsoft.549981C3F5F10', 'Microsoft.WindowsMaps', 'Microsoft.MixedReality.Portal', 'Microsoft.SkypeApp', 'Microsoft.YourPhone', 'Microsoft.Copilot', 'Microsoft.OutlookForWindows', 'Microsoft.Windows.DevHome', 'MicrosoftCorporationII.QuickAssist', 'Microsoft.Microsoft3DViewer', 'Microsoft.OneConnect', 'Microsoft.Messaging', 'Microsoft.WindowsCommunicationsApps', 'MicrosoftCorporationII.MicrosoftFamily'];
const HIDDEN = /^(Microsoft\.WindowsStore|Microsoft\.DesktopAppInstaller|Microsoft\.StorePurchaseApp|Microsoft\.SecHealthUI|Microsoft\.Windows\.|Microsoft\.UI\.|Microsoft\.VCLibs|Microsoft\.NET\.|Microsoft\.WindowsAppRuntime|MicrosoftWindows\.|Microsoft\.Winget|Microsoft\.AAD|windows\.|NVIDIACorp|AdvancedMicroDevices|AppUp\.Intel|RealtekSemiconductor)/i;

async function appxList() {
  const r = await psJson("ConvertTo-Json @(Get-AppxPackage | Where-Object { -not $_.IsFramework -and -not $_.NonRemovable -and $_.SignatureKind -ne 'System' } | Select-Object Name,PackageFullName) -Compress", { timeout: 60000 });
  return arr(r.data)
    .filter((a) => a && a.Name && !HIDDEN.test(a.Name))
    .map((a) => ({
      name: a.Name,
      full: a.PackageFullName,
      suggested: BLOAT.includes(a.Name),
      caution: /xbox|gaming/i.test(a.Name) ? 'Usado por jogos da Microsoft Store / Game Pass' : null,
    }))
    .sort((a, b) => Number(b.suggested) - Number(a.suggested) || a.name.localeCompare(b.name));
}

async function appxRemove(fulls) {
  const valid = new Set((await appxList()).map((a) => a.full));
  const results = [];
  for (const full of fulls.filter((f) => valid.has(f))) {
    const r = await ps(`$ErrorActionPreference='Stop'; Remove-AppxPackage -Package ${q(full)}`, { timeout: 120000 });
    results.push({ full, ok: r.ok, error: r.ok ? null : r.stderr.split('\n')[0] });
  }
  return results;
}

// ---------- apps essenciais (winget) ----------
const ESSENTIALS = [
  { id: 'Valve.Steam', name: 'Steam', group: 'Jogos', desc: 'Loja e launcher da Valve: CS2, Dota 2 e a maior biblioteca do PC.' },
  { id: 'EpicGames.EpicGamesLauncher', name: 'Epic Games Launcher', group: 'Jogos', desc: 'Launcher da Epic para Fortnite e jogos gratuitos.' },
  { id: 'ElectronicArts.EADesktop', name: 'EA App', group: 'Jogos', desc: 'Launcher para Battlefield, EA FC e Apex Legends.' },
  { id: 'Ubisoft.Connect', name: 'Ubisoft Connect', group: 'Jogos', desc: 'Launcher para Rainbow Six Siege e jogos da Ubisoft.' },
  { id: 'GOG.Galaxy', name: 'GOG Galaxy', group: 'Jogos', desc: 'Loja sem DRM e biblioteca unificada.' },
  { id: 'Discord.Discord', name: 'Discord', group: 'Comunicação', desc: 'Voz e texto para jogar em grupo.' },
  { id: 'TeamSpeakSystems.TeamSpeakClient', name: 'TeamSpeak', group: 'Comunicação', desc: 'Voz de baixa latência para times.' },
  { id: 'Brave.Brave', name: 'Brave', group: 'Navegadores', desc: 'Navegador com bloqueio de anúncios embutido.' },
  { id: 'Google.Chrome', name: 'Google Chrome', group: 'Navegadores', desc: 'Navegador do Google.' },
  { id: 'Mozilla.Firefox', name: 'Firefox', group: 'Navegadores', desc: 'Navegador da Mozilla.' },
  { id: 'Opera.OperaGX', name: 'Opera GX', group: 'Navegadores', desc: 'Navegador com limitadores de CPU e RAM.' },
  { id: 'Microsoft.VCRedist.2015+.x64', name: 'Visual C++ 2015–2022 (x64)', group: 'Dependências', desc: 'Bibliotecas exigidas pela maioria dos jogos.' },
  { id: 'Microsoft.DirectX', name: 'DirectX End-User Runtime', group: 'Dependências', desc: 'Componentes DirectX 9–11 usados por jogos antigos.' },
  { id: 'Microsoft.DotNet.DesktopRuntime.8', name: '.NET Desktop Runtime 8', group: 'Dependências', desc: 'Necessário para launchers e ferramentas em .NET.' },
  { id: 'Guru3D.Afterburner', name: 'MSI Afterburner', group: 'Monitoramento', desc: 'Overlay de FPS, temperaturas e curva de ventoinha.' },
  { id: 'REALiX.HWiNFO', name: 'HWiNFO', group: 'Monitoramento', desc: 'Sensores detalhados de todo o hardware.' },
  { id: 'CPUID.CPU-Z', name: 'CPU-Z', group: 'Monitoramento', desc: 'Confere CPU, memória e se o XMP/EXPO está ativo.' },
  { id: 'CrystalDewWorld.CrystalDiskInfo', name: 'CrystalDiskInfo', group: 'Monitoramento', desc: 'Saúde e temperatura de SSDs e HDs.' },
  { id: 'OBSProject.OBSStudio', name: 'OBS Studio', group: 'Utilitários', desc: 'Gravação e transmissão.' },
  { id: '7zip.7zip', name: '7-Zip', group: 'Utilitários', desc: 'Compactador gratuito.' },
  { id: 'VideoLAN.VLC', name: 'VLC', group: 'Utilitários', desc: 'Player que abre qualquer formato de vídeo.' },
  { id: 'Spotify.Spotify', name: 'Spotify', group: 'Utilitários', desc: 'Música.' },
];

function wingetInstall(id, onLine) {
  if (!ESSENTIALS.some((e) => e.id === id)) return Promise.resolve({ ok: false, error: 'Aplicativo fora do catálogo' });
  return new Promise((resolve) => {
    const child = spawn('winget', ['install', '--id', id, '-e', '--silent', '--accept-package-agreements', '--accept-source-agreements', '--disable-interactivity'], { windowsHide: true });
    let tail = '';
    const feed = (buf) => {
      for (const line of String(buf).split(/[\r\n]+/)) {
        const s = line.replace(/[^\x20-\x7EÀ-ÿ]/g, '').trim();
        if (s.length > 3) { tail = s; onLine(s); }
      }
    };
    child.stdout.on('data', feed);
    child.stderr.on('data', feed);
    child.on('error', () => resolve({ ok: false, error: 'winget não encontrado (instale o "Instalador de Aplicativo" pela Microsoft Store).' }));
    // -1978335189: já instalado e sem atualização disponível.
    child.on('close', (code) => resolve(code === 0 || code === -1978335189 ? { ok: true, already: code !== 0 } : { ok: false, error: tail || `winget saiu com código ${code}` }));
  });
}

// ---------- drivers ----------
function nvidiaVersion(v) {
  const d = String(v || '').replace(/\./g, '').slice(-5);
  return d.length === 5 ? `${Number(d.slice(0, 3))}.${d.slice(3)}` : null;
}

async function drivers() {
  const r = await psJson(`
$fmt={ param($d) if($d){ $d.ToString('yyyy-MM-dd') } }
[pscustomobject]@{
  gpus=@(Get-CimInstance Win32_VideoController | ForEach-Object { [pscustomobject]@{ name=$_.Name; version=$_.DriverVersion; date=(& $fmt $_.DriverDate) } })
  others=@(Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceClass -in 'SYSTEM','NET','MEDIA','HDC','SCSIADAPTER','USB' -and $_.DriverProviderName -and $_.DriverProviderName -notmatch 'Microsoft' -and $_.DeviceName } | Sort-Object DeviceClass,DeviceName -Unique | ForEach-Object { [pscustomobject]@{ name=$_.DeviceName; cls=$_.DeviceClass; vendor=$_.DriverProviderName; version=$_.DriverVersion; date=(& $fmt $_.DriverDate) } })
} | ConvertTo-Json -Compress -Depth 4`, { timeout: 120000 });
  if (!r.data) return { error: r.stderr || 'Falha ao listar drivers' };
  const age = (d) => (d ? Math.floor((Date.now() - new Date(d).getTime()) / 2.628e9) : null);
  const gpus = arr(r.data.gpus).map((g) => {
    const n = g.name || '';
    const vendor = /nvidia|geforce|rtx|gtx/i.test(n) ? 'nvidia' : /amd|radeon/i.test(n) ? 'amd' : /intel|arc/i.test(n) ? 'intel' : null;
    return {
      ...g, vendor, months: age(g.date),
      friendly: vendor === 'nvidia' ? nvidiaVersion(g.version) : null,
      url: { nvidia: 'https://www.nvidia.com/pt-br/drivers/', amd: 'https://www.amd.com/pt/support/download/drivers.html', intel: 'https://www.intel.com.br/content/www/br/pt/download-center/home.html' }[vendor] || null,
    };
  });
  const CLS = { SYSTEM: 'Chipset', NET: 'Rede', MEDIA: 'Áudio', HDC: 'Armazenamento', SCSIADAPTER: 'Armazenamento', USB: 'USB' };
  const others = arr(r.data.others).map((o) => ({ ...o, cls: CLS[o.cls] || o.cls, months: age(o.date) }));
  return { gpus, others };
}

// ---------- arquivo de resposta para instalação limpa ----------
const xml = (s) => String(s).replace(/[<>&"']/g, (c) => ({ '<': '&lt;', '>': '&gt;', '&': '&amp;', '"': '&quot;', "'": '&apos;' }[c]));

function unattend({ user, keyboard, localAccount, privacy }) {
  if (!/^[A-Za-z0-9 ._-]{1,20}$/.test(user || '')) return { ok: false, error: 'Nome de usuário: até 20 caracteres, sem acentos ou símbolos.' };
  const kb = keyboard === 'us-intl' ? '0416:00020409' : '0416:00010416';
  const attrs = 'processorArchitecture="amd64" publicKeyToken="31bf3856ad364e35" language="neutral" versionScope="nonSxS"';
  const content = `<?xml version="1.0" encoding="utf-8"?>
<!-- Gerado pelo Turbo. Copie para a raiz do pendrive de instalação como autounattend.xml.
     Este arquivo NÃO particiona nem apaga discos: a escolha do disco continua manual. -->
<unattend xmlns="urn:schemas-microsoft-com:unattend" xmlns:wcm="http://schemas.microsoft.com/WMIConfig/2002/State">
  <settings pass="oobeSystem">
    <component name="Microsoft-Windows-International-Core" ${attrs}>
      <InputLocale>${kb}</InputLocale>
      <SystemLocale>pt-BR</SystemLocale>
      <UILanguage>pt-BR</UILanguage>
      <UserLocale>pt-BR</UserLocale>
    </component>
    <component name="Microsoft-Windows-Shell-Setup" ${attrs}>
      <OOBE>
        <HideEULAPage>true</HideEULAPage>
        <HideOnlineAccountScreens>${localAccount ? 'true' : 'false'}</HideOnlineAccountScreens>
        <HideWirelessSetupInOOBE>${localAccount ? 'true' : 'false'}</HideWirelessSetupInOOBE>
        <ProtectYourPC>${privacy ? 3 : 1}</ProtectYourPC>
      </OOBE>${localAccount ? `
      <UserAccounts>
        <LocalAccounts>
          <LocalAccount wcm:action="add">
            <Name>${xml(user)}</Name>
            <DisplayName>${xml(user)}</DisplayName>
            <Group>Administrators</Group>
            <Password><Value></Value><PlainText>true</PlainText></Password>
          </LocalAccount>
        </LocalAccounts>
      </UserAccounts>` : ''}
    </component>
  </settings>
</unattend>
`;
  return { ok: true, content };
}

module.exports = { cleanScan, cleanRun, startupList, startupToggle, appxList, appxRemove, ESSENTIALS, wingetInstall, drivers, unattend };
