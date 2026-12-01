// Motor de otimizações: lê o estado, aplica guardando o valor anterior e reverte.
const fs = require('node:fs');
const path = require('node:path');
const { ps, psJson, q } = require('./ps');
const { TWEAKS, CATEGORIES, PROFILES, GAMES } = require('./catalog');

const byId = new Map(TWEAKS.map((t) => [t.id, t]));

const FN = `
function NtReadReg($p,$n){ try { $k=Get-Item -LiteralPath $p -ErrorAction Stop; if($k.GetValueNames() -contains $n){ @{e=$true; v=$k.GetValue($n,$null,'DoNotExpandEnvironmentNames'); t=$k.GetValueKind($n).ToString()} } else { @{e=$false} } } catch { @{e=$false} } }
function NtWriteReg($p,$n,$t,$v){ if(-not (Test-Path -LiteralPath $p)){ New-Item -Path $p -Force | Out-Null }; New-ItemProperty -LiteralPath $p -Name $n -PropertyType $t -Value $v -Force | Out-Null }
function NtRemoveReg($p,$n){ if(Test-Path -LiteralPath $p){ Remove-ItemProperty -LiteralPath $p -Name $n -ErrorAction SilentlyContinue } }
function NtSvcMode($n){ try { (Get-Service -Name $n -ErrorAction Stop).StartType.ToString() } catch { $null } }
`;

const lit = (t, v) => (t === 'DWord' ? String(Number(v) | 0) : q(v));
const same = (cur, r) => cur && cur.e && String(cur.v) === String(r.v);

let statePath = null;
let state = { applied: {} };

function init(userDataDir) {
  statePath = path.join(userDataDir, 'state.json');
  try {
    state = JSON.parse(fs.readFileSync(statePath, 'utf8'));
    if (!state.applied) state.applied = {};
  } catch {
    state = { applied: {} };
  }
}

function save() {
  fs.mkdirSync(path.dirname(statePath), { recursive: true });
  fs.writeFileSync(statePath, JSON.stringify(state, null, 2));
}

// Uma única chamada ao PowerShell para ler o estado dos ajustes pedidos.
async function readRaw(tweaks) {
  const lines = [FN, '$r=@{}'];
  for (const t of tweaks) {
    if (t.reg) t.reg.forEach((r, i) => lines.push(`$r[${q(`${t.id}#${i}`)}]=NtReadReg ${q(r.p)} ${q(r.n)}`));
    if (t.svc) lines.push(`$r[${q(t.id)}]=NtSvcMode ${q(t.svc.name)}`);
    if (t.cmd) lines.push(`$r[${q(t.id)}]=try { [bool](& { ${t.cmd.check} } 2>$null) } catch { $false }`);
  }
  lines.push('$r | ConvertTo-Json -Compress -Depth 4');
  const res = await psJson(lines.join('\n'), { timeout: 45000 });
  return res.data || {};
}

function isActive(t, raw) {
  if (t.reg) return t.reg.every((r, i) => same(raw[`${t.id}#${i}`], r));
  if (t.svc) return raw[t.id] === 'Disabled';
  return raw[t.id] === true;
}

async function list() {
  const raw = await readRaw(TWEAKS);
  return {
    categories: CATEGORIES,
    profiles: PROFILES,
    games: GAMES,
    tweaks: TWEAKS.map((t) => ({
      id: t.id, cat: t.cat, title: t.title, desc: t.desc, risk: t.risk, rec: Boolean(t.rec),
      admin: t.admin, reboot: Boolean(t.reboot), relog: Boolean(t.relog),
      active: isActive(t, raw),
      missing: Boolean(t.svc && raw[t.id] == null),
      appliedAt: state.applied[t.id]?.at || null,
    })),
  };
}

async function apply(id) {
  const t = byId.get(id);
  if (!t) return { ok: false, error: 'Ajuste desconhecido' };
  const raw = await readRaw([t]);
  if (isActive(t, raw)) return { ok: true, already: true };

  let backup;
  let script;
  if (t.reg) {
    backup = t.reg.map((_, i) => raw[`${t.id}#${i}`] || { e: false });
    script = FN + t.reg.map((r) => `NtWriteReg ${q(r.p)} ${q(r.n)} ${r.t} ${lit(r.t, r.v)}`).join('\n');
  } else if (t.svc) {
    if (raw[t.id] == null) return { ok: false, error: `Serviço ${t.svc.name} não existe neste Windows` };
    backup = raw[t.id];
    script = `Stop-Service -Name ${q(t.svc.name)} -Force -ErrorAction SilentlyContinue; Set-Service -Name ${q(t.svc.name)} -StartupType Disabled`;
  } else {
    if (t.cmd.capture) backup = (await ps(t.cmd.capture)).stdout || null;
    script = t.cmd.apply;
  }

  const res = await ps(`$ErrorActionPreference='Stop'\n${script}`);
  const after = isActive(t, await readRaw([t]));
  if (!after) return { ok: false, error: res.stderr || 'O Windows não aceitou a alteração (execute como administrador?)' };
  state.applied[id] = { at: new Date().toISOString(), backup };
  save();
  return { ok: true };
}

async function revert(id) {
  const t = byId.get(id);
  if (!t) return { ok: false, error: 'Ajuste desconhecido' };
  const saved = state.applied[id];
  let script;
  if (t.reg) {
    script = FN + t.reg.map((r, i) => {
      const b = saved?.backup?.[i];
      if (b && b.e) return `NtWriteReg ${q(r.p)} ${q(r.n)} ${b.t === 'DWord' ? 'DWord' : 'String'} ${lit(b.t, b.v)}`;
      if (b && !b.e) return `NtRemoveReg ${q(r.p)} ${q(r.n)}`;
      return r.d === undefined ? `NtRemoveReg ${q(r.p)} ${q(r.n)}` : `NtWriteReg ${q(r.p)} ${q(r.n)} ${r.t} ${lit(r.t, r.d)}`;
    }).join('\n');
  } else if (t.svc) {
    const mode = ['Automatic', 'Manual', 'Disabled'].includes(saved?.backup) ? saved.backup : t.svc.def;
    script = `Set-Service -Name ${q(t.svc.name)} -StartupType ${mode}`;
    if (mode === 'Automatic') script += `; Start-Service -Name ${q(t.svc.name)} -ErrorAction SilentlyContinue`;
  } else {
    const b = /^[0-9a-f-]{36}$/i.test(saved?.backup || '') ? saved.backup : '';
    script = `$backup=${q(b)}\n${t.cmd.revert}`;
  }
  const res = await ps(`$ErrorActionPreference='Stop'\n${script}`);
  const still = isActive(t, await readRaw([t]));
  if (still) return { ok: false, error: res.stderr || 'Não foi possível reverter (execute como administrador?)' };
  delete state.applied[id];
  save();
  return { ok: true };
}

module.exports = { init, list, apply, revert, hasTweak: (id) => byId.has(id) };
