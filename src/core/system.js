// Informações de hardware, métricas ao vivo, privilégios e análise de firmware.
const os = require('node:os');
const fs = require('node:fs');
const { execFile } = require('node:child_process');
const { ps, psJson, q, arr } = require('./ps');

// ---------- métricas ----------
let lastCpu = cpuTimes();
let gpuMode = 'unknown'; // 'nvidia' | 'none'

function cpuTimes() {
  let idle = 0;
  let total = 0;
  for (const c of os.cpus()) {
    for (const k of Object.keys(c.times)) total += c.times[k];
    idle += c.times.idle;
  }
  return { idle, total };
}

function nvidia() {
  return new Promise((resolve) => {
    if (gpuMode === 'none') return resolve(null);
    execFile(
      'nvidia-smi',
      ['--query-gpu=utilization.gpu,temperature.gpu,memory.used,memory.total', '--format=csv,noheader,nounits'],
      { timeout: 4000, windowsHide: true },
      (err, out) => {
        if (err) {
          gpuMode = 'none';
          return resolve(null);
        }
        gpuMode = 'nvidia';
        const [load, temp, used, total] = String(out).split('\n')[0].split(',').map((s) => Number(s.trim()));
        resolve({ load, temp, vramUsed: used, vramTotal: total });
      },
    );
  });
}

async function metrics() {
  const now = cpuTimes();
  const dt = now.total - lastCpu.total;
  const cpu = dt > 0 ? Math.round(100 * (1 - (now.idle - lastCpu.idle) / dt)) : 0;
  lastCpu = now;

  const totalMem = os.totalmem();
  const usedMem = totalMem - os.freemem();
  let disk = null;
  try {
    const drive = (process.env.SystemDrive || 'C:') + '\\';
    const s = await fs.promises.statfs(drive);
    const total = s.blocks * s.bsize;
    const free = s.bavail * s.bsize;
    disk = { drive, total, used: total - free, pct: Math.round((100 * (total - free)) / total) };
  } catch { /* sem leitura de disco */ }

  return {
    cpu: Math.max(0, Math.min(100, cpu)),
    ram: { used: usedMem, total: totalMem, pct: Math.round((100 * usedMem) / totalMem) },
    gpu: await nvidia(),
    disk,
    uptime: os.uptime(),
  };
}

// ---------- hardware ----------
const INFO = `
$cpu=Get-CimInstance Win32_Processor | Select-Object -First 1
$os=Get-CimInstance Win32_OperatingSystem
$bb=Get-CimInstance Win32_BaseBoard
$bios=Get-CimInstance Win32_BIOS
$cs=Get-CimInstance Win32_ComputerSystem
$sb=$null; try { $sb=[bool](Confirm-SecureBootUEFI -ErrorAction Stop) } catch {}
$tpm=$null; try { $t=Get-CimInstance -Namespace root/cimv2/Security/MicrosoftTpm -ClassName Win32_Tpm -ErrorAction Stop; $tpm=[string]$t.SpecVersion } catch {}
$uefi=$null; try { $uefi=((Get-ItemProperty 'HKLM:\\SYSTEM\\CurrentControlSet\\Control' -Name PEFirmwareType).PEFirmwareType -eq 2) } catch {}
$vbs=$null; try { $vbs=(Get-CimInstance -Namespace root/Microsoft/Windows/DeviceGuard -ClassName Win32_DeviceGuard -ErrorAction Stop).VirtualizationBasedSecurityStatus } catch {}
[pscustomobject]@{
  cpu=$cpu.Name.Trim(); cores=$cpu.NumberOfCores; threads=$cpu.NumberOfLogicalProcessors; cpuVendor=$cpu.Manufacturer
  virtFirmware=$cpu.VirtualizationFirmwareEnabled; hypervisor=$cs.HypervisorPresent; vbs=$vbs
  os=$os.Caption; build=$os.BuildNumber; displayVersion=$(try { (Get-ItemProperty 'HKLM:\\SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion' -Name DisplayVersion -ErrorAction Stop).DisplayVersion } catch { $null })
  board=("$($bb.Manufacturer) $($bb.Product)").Trim(); boardVendor=$bb.Manufacturer
  biosVersion=$bios.SMBIOSBIOSVersion; biosDate=$(if($bios.ReleaseDate){$bios.ReleaseDate.ToString('yyyy-MM-dd')})
  secureBoot=$sb; tpm=$tpm; uefi=$uefi
  gpus=@(Get-CimInstance Win32_VideoController | ForEach-Object { [pscustomobject]@{ name=$_.Name; driver=$_.DriverVersion; date=$(if($_.DriverDate){$_.DriverDate.ToString('yyyy-MM-dd')}); hz=$_.CurrentRefreshRate; res="$($_.CurrentHorizontalResolution)x$($_.CurrentVerticalResolution)" } })
  ram=@(Get-CimInstance Win32_PhysicalMemory | ForEach-Object { [pscustomobject]@{ gb=[math]::Round($_.Capacity/1GB); speed=$_.Speed; type=$_.SMBIOSMemoryType; configured=$_.ConfiguredClockSpeed; maker=$_.Manufacturer; part=([string]$_.PartNumber).Trim(); slot=$_.DeviceLocator } })
  disks=@(Get-PhysicalDisk -ErrorAction SilentlyContinue | ForEach-Object { [pscustomobject]@{ name=$_.FriendlyName; media=[string]$_.MediaType; bus=[string]$_.BusType; gb=[math]::Round($_.Size/1GB) } })
} | ConvertTo-Json -Compress -Depth 4
`;

let infoCache = null;
async function info(force) {
  if (infoCache && !force) return infoCache;
  const r = await psJson(INFO, { timeout: 60000 });
  if (!r.data) return { error: r.stderr || 'Falha ao ler o hardware' };
  const d = r.data;
  d.gpus = arr(d.gpus);
  d.ram = arr(d.ram);
  d.disks = arr(d.disks);
  infoCache = d;
  return d;
}

// ---------- privilégios ----------
let adminCache = null;
async function isAdmin() {
  if (adminCache !== null) return adminCache;
  const r = await ps("([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)");
  adminCache = r.stdout === 'True';
  return adminCache;
}

async function elevate(exe, args) {
  const argList = args.length ? ` -ArgumentList ${args.map((a) => q(`"${a}"`)).join(',')}` : '';
  const r = await ps(`Start-Process -FilePath ${q(exe)}${argList} -Verb RunAs`);
  return { ok: r.ok, error: r.ok ? null : 'Elevação cancelada' };
}

async function restorePoint() {
  const r = await ps(
    "$ErrorActionPreference='Stop'; Enable-ComputerRestore -Drive \"$env:SystemDrive\\\"; " +
      "Checkpoint-Computer -Description 'Turbo' -RestorePointType MODIFY_SETTINGS -WarningVariable w -WarningAction SilentlyContinue; if($w){ Write-Output \"WARN:$w\" }",
    { timeout: 180000 },
  );
  if (!r.ok) return { ok: false, error: r.stderr || 'Falha ao criar o ponto de restauração' };
  if (r.stdout.startsWith('WARN:')) return { ok: true, warning: 'O Windows já criou um ponto de restauração nas últimas 24 horas e reaproveitou o existente.' };
  return { ok: true };
}

const rebootToFirmware = () => ps('shutdown /r /fw /t 5');
const openSystemRestore = () => ps('Start-Process rstrui.exe');

// ---------- análise de firmware (somente leitura) ----------
async function firmware() {
  const i = await info();
  if (i.error) return i;
  const checks = [];
  const add = (id, title, state, detail, where) => checks.push({ id, title, state, detail, where });
  const amd = /amd/i.test(i.cpuVendor || i.cpu);

  const rated = Math.max(0, ...i.ram.map((m) => m.speed || 0));
  const running = Math.max(0, ...i.ram.map((m) => m.configured || 0));
  const profile = amd ? 'EXPO / DOCP' : 'XMP';
  if (!rated || !running) add('xmp', `Perfil de memória (${profile})`, 'info', 'O firmware não informa a velocidade da memória.', 'Menu de memória / overclock');
  else if (running < rated) add('xmp', `Perfil de memória (${profile})`, 'warn', `A memória roda a ${running} MHz, mas os módulos anunciam ${rated} MHz. O perfil provavelmente está desligado.`, 'Ai Tweaker / OC / Tweaker → perfil de memória');
  else if (running <= 2666 && i.ram.length) add('xmp', `Perfil de memória (${profile})`, 'info', `Rodando a ${running} MHz. Alguns módulos informam só a velocidade base; confirme na BIOS se há um perfil mais rápido.`, 'Ai Tweaker / OC / Tweaker → perfil de memória');
  else add('xmp', `Perfil de memória (${profile})`, 'ok', `Memória rodando a ${running} MHz, igual ao anunciado pelos módulos.`, '');

  const slots = i.ram.length;
  add('dual', 'Memória em dual channel', slots >= 2 ? 'ok' : 'warn', slots >= 2 ? `${slots} módulos instalados.` : 'Apenas um módulo: single channel reduz bastante o FPS mínimo.', 'Hardware (slots A2 + B2)');

  if (i.uefi === false) add('uefi', 'Modo UEFI', 'warn', 'O Windows iniciou em modo Legacy/CSM. Resizable BAR e Secure Boot exigem UEFI.', 'Boot → CSM: desativado');
  else add('uefi', 'Modo UEFI', i.uefi ? 'ok' : 'info', i.uefi ? 'Sistema iniciado em UEFI.' : 'Não foi possível detectar.', '');

  add('sb', 'Secure Boot', i.secureBoot === true ? 'ok' : i.secureBoot === false ? 'warn' : 'info',
    i.secureBoot === true ? 'Ativo.' : i.secureBoot === false ? 'Desligado. Valorant (Vanguard) e outros anti-cheats exigem no Windows 11.' : 'Leitura exige executar como administrador.',
    'Boot / Security → Secure Boot');
  add('tpm', 'TPM 2.0', i.tpm ? (i.tpm.startsWith('2') ? 'ok' : 'warn') : 'info',
    i.tpm ? `Versão ${i.tpm.split(',')[0]}.` : 'Leitura exige executar como administrador, ou o TPM está desligado.',
    amd ? 'Advanced → AMD fTPM' : 'Advanced → Intel PTT');

  add('vbs', 'Isolamento de núcleo (VBS)', i.vbs === 2 ? 'warn' : i.vbs == null ? 'info' : 'ok',
    i.vbs === 2 ? 'A segurança baseada em virtualização está em execução; custa alguns % de FPS em jogos limitados por CPU. Desligar reduz a proteção do sistema — decisão sua.' : i.vbs == null ? 'Não foi possível detectar.' : 'VBS não está em execução.',
    'Segurança do Windows → Segurança do dispositivo → Isolamento de núcleo');

  const manual = [
    { title: 'Resizable BAR / Above 4G Decoding', detail: 'Ative os dois (GPUs RTX 30+, RX 6000+, Arc). Confirme depois no painel do driver.', where: 'Advanced → PCI Subsystem' },
    { title: amd ? 'Precision Boost Overdrive (PBO)' : 'Limites de potência (PL1/PL2)', detail: amd ? 'Mantenha em Auto ou Enabled; Curve Optimizer só com teste de estabilidade.' : 'Verifique se a placa não está limitando o processador abaixo do especificado.', where: amd ? 'Advanced → AMD Overclocking' : 'Ai Tweaker / OC → CPU Power' },
    { title: 'Curva das ventoinhas', detail: 'Temperatura alta causa queda de frequência. Ajuste a curva antes de mexer em qualquer limite.', where: 'Monitor / Q-Fan / Smart Fan' },
    { title: 'Fast Boot da placa-mãe', detail: 'Opcional: desligado facilita entrar na BIOS e evita periféricos USB não detectados.', where: 'Boot → Fast Boot' },
    { title: 'Atualização de BIOS', detail: `Versão atual: ${i.biosVersion || '?'} (${i.biosDate || 'data desconhecida'}). Compare com o site do fabricante; atualize só pelo método oficial.`, where: 'Site de suporte da placa-mãe' },
  ];

  return { board: i.board, biosVersion: i.biosVersion, biosDate: i.biosDate, cpu: i.cpu, checks, manual };
}

module.exports = { metrics, info, isAdmin, elevate, restorePoint, rebootToFirmware, openSystemRestore, firmware };
