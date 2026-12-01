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
// Inventário de todos os dispositivos físicos, diagnóstico por dispositivo e busca
// de drivers no catálogo do Windows Update (fonte oficial, assinada pela Microsoft).
const VENDORS = { '10DE': 'NVIDIA', '1002': 'AMD', '1022': 'AMD', '8086': 'Intel', '8087': 'Intel', '10EC': 'Realtek', '0BDA': 'Realtek', '14E4': 'Broadcom', '168C': 'Qualcomm Atheros', '17CB': 'Qualcomm', '1969': 'Qualcomm Atheros', '14C3': 'MediaTek', '1B21': 'ASMedia', '144D': 'Samsung', '15B7': 'Western Digital', '1987': 'Phison', '1C5C': 'SK hynix', '1E0F': 'Kioxia', '1D6A': 'Marvell (Aquantia)', '046D': 'Logitech', '1532': 'Razer', '1038': 'SteelSeries', '1B1C': 'Corsair', '0951': 'Kingston (HyperX)' };
const PROBLEMS = { 1: 'Driver mal configurado', 10: 'O dispositivo não consegue iniciar', 18: 'O driver precisa ser reinstalado', 22: 'Dispositivo desativado', 24: 'Dispositivo ausente ou driver incorreto', 28: 'Driver não instalado', 31: 'O Windows não consegue carregar o driver', 37: 'Falha ao inicializar o driver', 39: 'Driver corrompido ou ausente', 43: 'O dispositivo parou após relatar um erro', 52: 'Assinatura do driver inválida' };
const DRIVER_GROUPS = [
  { id: 'video', name: 'Placa de vídeo', cls: ['DISPLAY'] },
  { id: 'chipset', name: 'Chipset e placa-mãe', cls: ['SYSTEM', 'PROCESSOR', 'FIRMWARE'] },
  { id: 'audio', name: 'Áudio', cls: ['MEDIA'] },
  { id: 'rede', name: 'Rede e Wi-Fi', cls: ['NET'] },
  { id: 'bluetooth', name: 'Bluetooth', cls: ['BLUETOOTH'] },
  { id: 'disco', name: 'Armazenamento', cls: ['HDC', 'SCSIADAPTER'] },
  { id: 'usb', name: 'USB', cls: ['USB'] },
  { id: 'perifericos', name: 'Periféricos e monitor', cls: ['HIDCLASS', 'MOUSE', 'KEYBOARD', 'IMAGE', 'CAMERA', 'BIOMETRIC', 'MONITOR'] },
  { id: 'outros', name: 'Outros', cls: [] },
];
const SKIP_CLS = new Set(['SOFTWARECOMPONENT', 'SOFTWAREDEVICE', 'AUDIOENDPOINT', 'VOLUME', 'DISKDRIVE', 'PRINTQUEUE', 'PRINTER', 'COMPUTER', 'BATTERY', 'CDROM', 'WPD', 'EXTENSION']);
const GPU_URL = { NVIDIA: 'https://www.nvidia.com/pt-br/drivers/', AMD: 'https://www.amd.com/pt/support/download/drivers.html', Intel: 'https://www.intel.com.br/content/www/br/pt/download-center/home.html' };
const SUPPORT = [
  [/lenovo/i, 'Lenovo', 'https://pcsupport.lenovo.com/'],
  [/dell|alienware/i, 'Dell', 'https://www.dell.com/support/home/pt-br'],
  [/hewlett|^hp\b/i, 'HP', 'https://support.hp.com/br-pt/drivers'],
  [/asus/i, 'ASUS', 'https://www.asus.com/br/support/download-center/'],
  [/gigabyte/i, 'Gigabyte', 'https://www.gigabyte.com/br/Support'],
  [/micro-star|msi/i, 'MSI', 'https://br.msi.com/support'],
  [/asrock/i, 'ASRock', 'https://www.asrock.com/support/index.br.asp'],
  [/acer/i, 'Acer', 'https://www.acer.com/br-pt/support/drivers-and-manuals'],
];

// Nomes genéricos que o Windows dá a componentes conhecidos quando falta o driver.
const KNOWN_MISSING = [
  [/SM Bus|barramento SM/i, 'SYSTEM', 'É o SMBus do chipset. Resolve com o pacote de driver de chipset do fabricante.'],
  [/PCI Simple Communications|comunica..o PCI simples/i, 'SYSTEM', 'Normalmente é a Intel Management Engine Interface (MEI). Resolve com o driver Intel ME.'],
  [/PCI Memory Controller|Mem.ria PCI/i, 'SYSTEM', 'Componente do chipset (controle térmico/energia). Resolve com o pacote de driver de chipset.'],
  [/PCI Data Acquisition|aquisi..o de dados/i, 'SYSTEM', 'Componente do chipset (Intel DPTF ou similar). Resolve com o pacote de chipset.'],
  [/PCI Encryption|criptografia.*PCI/i, 'SYSTEM', 'Processador de segurança (AMD PSP). Resolve com o driver de chipset AMD.'],
  [/Network Controller|Controlador de rede/i, 'NET', 'Placa Wi-Fi sem driver.'],
  [/Ethernet Controller|Controlador Ethernet/i, 'NET', 'Placa de rede cabeada sem driver.'],
  [/Multimedia Audio|Controlador de .udio/i, 'MEDIA', 'Placa de som sem driver.'],
  [/Video Controller|Controlador de v.deo/i, 'DISPLAY', 'Placa de vídeo sem driver.'],
  [/Universal Serial Bus|USB.*Controller|Controlador.*USB/i, 'USB', 'Controlador USB sem driver.'],
];
const hwVendor = (hwid) => { const m = /(?:VEN|VID)_([0-9A-F]{4})/i.exec(hwid || ''); return m ? VENDORS[m[1].toUpperCase()] || null : null; };
const monthsSince = (d) => (d && Number(d.slice(0, 4)) >= 2006 ? Math.floor((Date.now() - new Date(d).getTime()) / 2.628e9) : null);

function nvidiaVersion(v) {
  const d = String(v || '').replace(/\./g, '').slice(-5);
  return d.length === 5 ? `${Number(d.slice(0, 3))}.${d.slice(3)}` : null;
}

function classify(d) {
  const ms = /microsoft/i.test(d.vendor || '');
  const bus = d.id.split('\\')[0];
  if (SKIP_CLS.has(d.cls)) return null;
  // Drivers de caixa do Windows que não representam um componente a atualizar.
  if (ms && ['SYSTEM', 'HIDCLASS', 'MOUSE', 'KEYBOARD', 'PROCESSOR', 'BLUETOOTH', 'FIRMWARE'].includes(d.cls)) return null;
  if (ms && bus === 'ACPI') return null;
  if (ms && d.cls === 'USB' && !/host controller|controlador de host|controlador host/i.test(d.name)) return null;
  if (ms && d.cls === 'NET' && bus !== 'PCI' && bus !== 'USB') return null;

  const months = monthsSince(d.date);
  const maker = hwVendor(d.hwid) || (ms ? null : d.vendor);
  const out = { name: d.name, cls: d.cls, vendor: d.vendor, maker, version: d.version, date: d.date, months, hwid: d.hwid, status: 'ok', note: null, url: null };
  if (d.cls === 'DISPLAY' && maker === 'NVIDIA') out.friendly = nvidiaVersion(d.version);

  const generic = ms && ((d.cls === 'DISPLAY') || (d.cls === 'MEDIA' && /high definition audio/i.test(d.name)) || (d.cls === 'NET' && bus === 'PCI'));
  if (generic) {
    out.status = 'generic';
    out.note = `Usando o driver genérico do Windows${maker ? `; o driver da ${maker} libera todos os recursos` : ''}.`;
  } else if (ms) {
    out.note = 'Driver padrão do Windows — é o esperado para este componente.';
  } else if (months != null && months >= (d.cls === 'DISPLAY' ? 6 : 36)) {
    out.status = 'old';
    out.note = d.cls === 'DISPLAY' ? `Driver de vídeo com ${months} meses. Versões novas trazem otimizações para jogos recentes.` : `Driver com ${Math.floor(months / 12)} anos. Vale conferir se há versão mais nova.`;
  } else if (d.date && months == null) {
    out.note = 'A data deste driver é simbólica (padrão do fabricante), não indica idade.';
  }
  if (d.cls === 'DISPLAY') out.url = GPU_URL[maker] || null;
  return out;
}

async function drivers() {
  const r = await psJson(`
$fmt={ param($d) if($d){ $d.ToString('yyyy-MM-dd') } }
$cs=Get-CimInstance Win32_ComputerSystem; $p=Get-CimInstance Win32_ComputerSystemProduct; $bb=Get-CimInstance Win32_BaseBoard
[pscustomobject]@{
  maker=$cs.Manufacturer; model=$cs.Model; family=$p.Version; board=("$($bb.Manufacturer) $($bb.Product)").Trim()
  drivers=@(Get-CimInstance Win32_PnPSignedDriver | Where-Object { $_.DeviceName -and $_.DeviceID -match '^(PCI|USB|HDAUDIO|ACPI|DISPLAY|UEFI|INTELAUDIO|BTH|SD|HID)\\\\' } | ForEach-Object { [pscustomobject]@{ id=$_.DeviceID; name=$_.DeviceName; cls=$_.DeviceClass; vendor=$_.DriverProviderName; version=$_.DriverVersion; date=(& $fmt $_.DriverDate); hwid=$_.HardWareID } })
  problems=@(Get-CimInstance Win32_PnPEntity -Filter 'ConfigManagerErrorCode <> 0' | ForEach-Object { [pscustomobject]@{ id=$_.DeviceID; name=$_.Name; cls=$_.PNPClass; code=$_.ConfigManagerErrorCode; hwid=$(if($_.HardwareID){ $_.HardwareID[0] }) } })
} | ConvertTo-Json -Compress -Depth 4`, { timeout: 180000 });
  if (!r.data) return { error: r.stderr || 'Falha ao listar drivers' };

  const problems = new Map(arr(r.data.problems).map((p) => [p.id, p]));
  const seen = new Set();
  const devices = [];
  const str = (v) => (typeof v === 'string' && v ? v : null);
  for (const raw of arr(r.data.drivers)) {
    const d = { ...raw, id: String(raw.id), name: String(raw.name), date: str(raw.date), hwid: str(raw.hwid), vendor: str(raw.vendor), version: str(raw.version) };
    const prob = problems.get(d.id);
    problems.delete(d.id);
    const c = classify({ ...d, cls: String(d.cls || '').toUpperCase() });
    if (!c && !prob) continue;
    const item = c || { name: d.name, cls: String(d.cls || '').toUpperCase(), vendor: d.vendor, maker: hwVendor(d.hwid), version: d.version, date: d.date, months: null, hwid: d.hwid, status: 'ok', note: null, url: null };
    if (prob) Object.assign(item, problemInfo(prob.code));
    const key = `${item.name}|${item.version}|${item.status}`;
    if (seen.has(key)) continue;
    seen.add(key);
    devices.push(item);
  }
  // Dispositivos com problema que nem têm driver associado (o caso clássico de "driver faltando").
  for (const p of problems.values()) {
    if (!/^(PCI|USB|HDAUDIO|ACPI|BTH|HID|SD)\\/i.test(p.id)) continue;
    const maker = hwVendor(p.hwid);
    const known = KNOWN_MISSING.find(([re]) => re.test(p.name || ''));
    const cls = String(p.cls || '').toUpperCase() || (known ? known[1] : /^PCI/i.test(p.id) ? 'SYSTEM' : '');
    devices.push({ what: known ? known[2] : null, name: p.name || 'Dispositivo desconhecido', cls, vendor: null, maker, version: null, date: null, months: null, hwid: p.hwid, url: null, ...problemInfo(p.code, maker) });
  }

  const sup = SUPPORT.find(([re]) => re.test(r.data.maker || '') || re.test(r.data.board || ''));
  const rank = { missing: 0, generic: 1, old: 2, disabled: 3, ok: 4 };
  const groups = DRIVER_GROUPS.map((g) => ({
    id: g.id, name: g.name,
    devices: devices.filter((d) => (g.cls.length ? g.cls.includes(d.cls) : !DRIVER_GROUPS.some((x) => x.cls.includes(d.cls)))).sort((a, b) => rank[a.status] - rank[b.status] || a.name.localeCompare(b.name)),
  })).filter((g) => g.devices.length);
  const count = (s) => devices.filter((d) => d.status === s).length;
  return {
    system: { maker: r.data.maker, model: /lenovo/i.test(r.data.maker || '') && r.data.family ? `${r.data.family} (${r.data.model})` : r.data.model, board: r.data.board, supportName: sup ? sup[1] : null, supportUrl: sup ? sup[2] : null },
    summary: { total: devices.length, missing: count('missing'), generic: count('generic'), old: count('old') },
    groups,
  };
}

function problemInfo(code, maker) {
  if (code === 22) return { status: 'disabled', note: 'Dispositivo desativado no Gerenciador de Dispositivos (não é falta de driver).' };
  return { status: 'missing', note: `${PROBLEMS[code] || 'Dispositivo com erro'} (código ${code}).${maker ? ` Fabricante do chip: ${maker}.` : ''}` };
}

const WU_QUERY = "IsInstalled=0 and Type='Driver' and IsHidden=0";

async function driverUpdates() {
  const r = await psJson(`
$ErrorActionPreference='Stop'
$s=New-Object -ComObject Microsoft.Update.Session
$q=$s.CreateUpdateSearcher()
$res=$q.Search("${WU_QUERY}")
ConvertTo-Json @($res.Updates | ForEach-Object { [pscustomobject]@{ id=$_.Identity.UpdateID; title=$_.Title; model=$_.DriverModel; maker=$_.DriverManufacturer; cls=$_.DriverClass; date=$(if($_.DriverVerDate){ ([datetime]$_.DriverVerDate).ToString('yyyy-MM-dd') }); mb=[math]::Round([double]$_.MaxDownloadSize/1MB,1); reboot=($_.InstallationBehavior.RebootBehavior -ne 0) } }) -Compress`, { timeout: 300000 });
  if (!r.ok) return { ok: false, error: /0x8024/i.test(r.stderr) ? 'O Windows Update não respondeu. Verifique a conexão e se o serviço não está bloqueado.' : (r.stderr.split('\n')[0] || 'Falha ao consultar o Windows Update.') };
  return { ok: true, updates: arr(r.data) };
}

async function driverInstall(ids) {
  const valid = ids.filter((i) => /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i.test(i));
  if (!valid.length) return { ok: false, error: 'Nenhum driver selecionado.' };
  const r = await psJson(`
$ErrorActionPreference='Stop'
$ids=@(${valid.map(q).join(',')})
$s=New-Object -ComObject Microsoft.Update.Session
$res=$s.CreateUpdateSearcher().Search("${WU_QUERY}")
$c=New-Object -ComObject Microsoft.Update.UpdateColl
foreach($u in $res.Updates){ if($ids -contains $u.Identity.UpdateID){ if(-not $u.EulaAccepted){ $u.AcceptEula() }; [void]$c.Add($u) } }
if($c.Count -eq 0){ throw 'Os drivers selecionados não estão mais disponíveis.' }
$d=$s.CreateUpdateDownloader(); $d.Updates=$c; [void]$d.Download()
$i=$s.CreateUpdateInstaller(); $i.Updates=$c; $out=$i.Install()
$list=@(); for($n=0; $n -lt $c.Count; $n++){ $list+=[pscustomobject]@{ title=$c.Item($n).Title; code=$out.GetUpdateResult($n).ResultCode } }
[pscustomobject]@{ reboot=[bool]$out.RebootRequired; results=$list } | ConvertTo-Json -Compress -Depth 4`, { timeout: 1800000 });
  if (!r.ok || !r.data) return { ok: false, error: r.stderr.split('\n')[0] || 'Falha na instalação (execute como administrador).' };
  // ResultCode: 2 = sucesso, 3 = sucesso com avisos.
  const results = arr(r.data.results).map((x) => ({ title: x.title, ok: x.code === 2 || x.code === 3 }));
  return { ok: true, reboot: Boolean(r.data.reboot), results };
}

module.exports = { cleanScan, cleanRun, startupList, startupToggle, appxList, appxRemove, ESSENTIALS, wingetInstall, drivers, driverUpdates, driverInstall };
