/* Interface do Turbo. Todo texto vindo do sistema entra via textContent. */
const api = window.turbo;
window.__errors = [];
window.addEventListener('error', (e) => window.__errors.push(String(e.message)));
window.addEventListener('unhandledrejection', (e) => window.__errors.push(String(e.reason)));

const $ = (s, r = document) => r.querySelector(s);
const SVG = 'http://www.w3.org/2000/svg';

function h(tag, attrs, ...kids) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v == null || v === false) continue;
    if (k === 'class') el.className = v;
    else if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k in el) el[k] = v;
    else el.setAttribute(k, v === true ? '' : v);
  }
  for (const kid of kids.flat(Infinity)) if (kid != null && kid !== false) el.append(kid);
  return el;
}

function svg(tag, attrs, ...kids) {
  const el = document.createElementNS(SVG, tag);
  for (const [k, v] of Object.entries(attrs || {})) el.setAttribute(k, v);
  el.append(...kids);
  return el;
}

const ICONS = {
  home: 'M3 11l9-8 9 8v9a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z',
  bolt: 'M13 2 4 14h7l-1 8 9-12h-7z',
  chip: 'M8 8h8v8H8zM5 5h14v14H5zM9 2v3M15 2v3M9 19v3M15 19v3M2 9h3M2 15h3M19 9h3M19 15h3',
  monitor: 'M3 4h18v12H3zM8 20h8M12 16v4',
  history: 'M3 12a9 9 0 1 0 3-6.7L3 8M3 3v5h5M12 7v5l3 2',
  download: 'M12 3v12M7 10l5 5 5-5M4 20h16',
  card: 'M2 7h20v10H2zM6 11h5v2H6zM14 12h4',
  windows: 'M3 5l8-1v7H3zM13 4l8-1v8h-8zM3 13h8v7l-8-1zM13 13h8v8l-8-1z',
  broom: 'M14 4l6 6M4 20l6-8 4 4-8 6zM11 11l3-3',
  rocket: 'M5 15c-1 2-1 4-1 5 1 0 3 0 5-1M9 15l-1-4c2-5 6-8 12-8 0 6-3 10-8 12zM15 9h.01',
  grid: 'M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h6v6h-6z',
  search: 'M11 4a7 7 0 1 0 0 14 7 7 0 0 0 0-14zM21 21l-5-5',
  star: 'M12 3l2.7 5.6 6.1.9-4.4 4.3 1 6.1L12 17l-5.4 2.9 1-6.1L3.2 9.5l6.1-.9z',
  undo: 'M4 9h10a5 5 0 0 1 0 10H9M4 9l4-4M4 9l4 4',
  warn: 'M12 4l9 16H3zM12 10v4M12 17h.01',
  check: 'M5 12l5 5 9-10',
  refresh: 'M4 12a8 8 0 0 1 14-5l2 2M20 4v5h-5M20 12a8 8 0 0 1-14 5l-2-2M4 20v-5h5',
  shield: 'M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z',
  ram: 'M3 8h18v8H3zM7 16v3M12 16v3M17 16v3M7 11v2M12 11v2M17 11v2',
  disk: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 9a3 3 0 1 0 0 6 3 3 0 0 0 0-6z',
  play: 'M7 4l13 8-13 8z',
  filter: 'M4 5h16l-6 8v6l-4-2v-4z',
  clock: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18zM12 7v5l3 2',
  files: 'M8 3h9l3 3v12H8zM4 7v14h12',
  lock: 'M6 11h12v9H6zM9 11V8a3 3 0 0 1 6 0v3',
};
const icon = (name, fill) => svg('svg', { class: `ic${fill ? ' fill' : ''}`, viewBox: '0 0 24 24' }, svg('path', { d: ICONS[name] }));
const ibox = (name, cls = '') => h('div', { class: `iconbox ${cls}` }, icon(name));

const gb = (b) => `${(b / 1073741824).toFixed(1)} GB`;
const size = (b) => (b >= 1073741824 ? `${(b / 1073741824).toFixed(2)} GB` : b >= 1048576 ? `${(b / 1048576).toFixed(1)} MB` : b >= 1024 ? `${Math.round(b / 1024)} KB` : `${b} B`);
const loading = (text) => h('div', { class: 'empty' }, h('span', { class: 'spin' }), text);
const section = (ic, text) => h('div', { class: 'section' }, ibox(ic), text);
const put = (el, ...kids) => el.replaceChildren(...kids.flat(Infinity).filter((k) => k != null && k !== false));
const store = { get: (k) => { try { return localStorage.getItem(k); } catch { return null; } }, set: (k, v) => { try { localStorage.setItem(k, v); } catch { /* sem armazenamento */ } } };

function toast(msg, bad) {
  const t = h('div', { class: `toast${bad ? ' bad' : ''}` }, msg);
  $('#toasts').append(t);
  setTimeout(() => t.remove(), bad ? 7000 : 3500);
}

function confirmBox(title, text, okLabel = 'Continuar', danger = false) {
  return new Promise((resolve) => {
    const m = $('#modal');
    const done = (v) => { m.hidden = true; m.replaceChildren(); resolve(v); };
    m.replaceChildren(h('div', { class: 'box' }, h('h2', null, title), h('p', null, text),
      h('div', { class: 'row' }, h('button', { class: 'btn ghost', onclick: () => done(false) }, 'Cancelar'),
        h('button', { class: danger ? 'btn danger' : 'btn', onclick: () => done(true) }, okLabel))));
    m.hidden = false;
  });
}

function busy(title) {
  const m = $('#modal');
  const line = h('p', null, '');
  m.replaceChildren(h('div', { class: 'box' }, h('h2', null, h('span', { class: 'spin' }), title), line));
  m.hidden = false;
  return { set: (t) => { line.textContent = t; }, close: () => { m.hidden = true; m.replaceChildren(); } };
}

const S = { admin: false, page: null, timer: null, token: 0 };
const setBadge = (...kids) => $('#page-badge').replaceChildren(...kids);

async function elevate() {
  const r = await api.elevate();
  if (!r.ok) toast(r.error || 'Não foi possível elevar.', true);
}

// Aplica ou reverte vários ajustes com progresso. Cria ponto de restauração antes de aplicar.
async function batch(ids, mode, titles) {
  if (!ids.length) return toast('Nada a fazer.');
  const applying = mode === 'apply';
  if (applying && S.admin) {
    const b = busy('Criando ponto de restauração');
    const rp = await api.restorePoint();
    b.close();
    if (!rp.ok && !(await confirmBox('Ponto de restauração falhou', `${rp.error}\n\nContinuar mesmo assim?`))) return;
  }
  const b2 = busy(applying ? 'Aplicando ajustes' : 'Revertendo ajustes');
  let ok = 0;
  const fails = [];
  for (let i = 0; i < ids.length; i++) {
    b2.set(`${i + 1} de ${ids.length} — ${titles.get(ids[i]) || ids[i]}`);
    const r = applying ? await api.applyTweak(ids[i]) : await api.revertTweak(ids[i]);
    if (r.ok) ok++; else fails.push(titles.get(ids[i]) || ids[i]);
  }
  b2.close();
  toast(`${ok} de ${ids.length} ${applying ? 'aplicados' : 'revertidos'}.${fails.length ? ` Falharam: ${fails.join('; ')}` : ''}`, fails.length > 0);
}

// ======================= Painel =======================
const hist = { cpu: [], gpu: [], ram: [], disk: [] };
const RAM_TYPE = { 20: 'DDR', 21: 'DDR2', 24: 'DDR3', 26: 'DDR4', 34: 'DDR5' };

function metric(key, label, ic, color) {
  const pct = h('span', { class: 'pct' }, '–');
  const name = h('span', { class: 'grow' }, ' ');
  const chip = h('span', { class: `tag ${color}`, hidden: true });
  const line = svg('polyline', { points: '', stroke: `var(--${color})` });
  const el = h('div', { class: 'card metric' },
    h('div', { class: 'head' }, h('span', { class: `dotbox bg-${color} c-${color}` }, icon(ic)), label, pct),
    h('div', { class: 'name' }, name, chip),
    svg('svg', { class: 'spark', viewBox: '0 0 100 40', preserveAspectRatio: 'none' }, line));
  return {
    el,
    info(text, tag) { name.textContent = text || ' '; chip.hidden = !tag; chip.textContent = tag || ''; },
    set(v) {
      pct.textContent = v == null ? 'n/d' : `${v}%`;
      if (v == null) return;
      hist[key].push(v);
      if (hist[key].length > 60) hist[key].shift();
      const n = hist[key].length;
      line.setAttribute('points', hist[key].map((x, i) => `${(100 * (i + 60 - n)) / 59},${38 - x * 0.36}`).join(' '));
    },
  };
}

function uptime(s) {
  const d = Math.floor(s / 86400);
  const hh = Math.floor((s % 86400) / 3600);
  const mm = Math.floor((s % 3600) / 60);
  return d ? `${d}d ${hh}h` : `${hh}h ${String(mm).padStart(2, '0')}min`;
}

async function pagePainel(root, token) {
  const m = { cpu: metric('cpu', 'CPU', 'chip', 'blue'), gpu: metric('gpu', 'GPU', 'card', 'green'), ram: metric('ram', 'RAM', 'ram', 'purple'), disk: metric('disk', 'DISCO', 'disk', 'amber') };
  const ringFg = svg('circle', { class: 'fg', cx: 56, cy: 56, r: 48, 'stroke-dasharray': '301.6', 'stroke-dashoffset': '301.6' });
  const ringTxt = h('span', null, '–');
  const nAvail = h('span', { class: 'num' }, '–');
  const nActive = h('span', { class: 'num ok' }, '–');
  const biosBody = h('div', { class: 'row' }, loading('Analisando…'));
  biosBody.style.marginTop = '26px';
  const f = { os: h('dd', null, '–'), ver: h('dd', null, '–'), up: h('dd', null, '–'), disk: h('dd', { class: 'clip' }, '–') };
  const statusRow = h('div', { class: 'row' }, h('div', { class: 'ring' }, svg('svg', { viewBox: '0 0 112 112' }, svg('circle', { class: 'bg', cx: 56, cy: 56, r: 48 }), ringFg), ringTxt),
    h('div', { class: 'grow' }, h('div', { class: 'statline' }, 'Ajustes disponíveis', nAvail), h('div', { class: 'statline' }, 'Ajustes ativos', nActive)));
  statusRow.style.gap = '34px';
  statusRow.style.marginTop = '18px';

  root.append(h('div', { class: 'stack' },
    !S.admin && h('div', { class: 'banner' }, icon('lock'), h('div', { class: 'grow' }, 'Sem privilégios de administrador: ajustes de sistema, serviços e ponto de restauração ficam bloqueados.'),
      h('button', { class: 'btn small', onclick: elevate }, 'Reiniciar como administrador')),
    h('div', { class: 'card glow hero' }, ibox('bolt', 'lg'),
      h('div', { class: 'grow' }, h('h2', null, 'Turbine seu PC'), h('p', { class: 'muted' }, 'Aplique os ajustes recomendados e reverta quando quiser.')),
      h('button', { class: 'btn big', onclick: () => go('otimizacoes') }, 'Abrir Ajustes')),
    h('div', { class: 'grid g4' }, m.cpu.el, m.gpu.el, m.ram.el, m.disk.el),
    h('div', { class: 'grid g2' },
      h('div', { class: 'card' }, h('div', { class: 'row' }, ibox('refresh'), h('h3', null, 'Status de otimização')), statusRow),
      h('div', { class: 'card' }, h('div', { class: 'row' }, ibox('chip'), h('h3', null, 'Análise de BIOS')), biosBody)),
    h('div', { class: 'card' }, h('dl', { class: 'facts' },
      h('div', null, h('dt', null, 'Sistema operacional'), f.os), h('div', null, h('dt', null, 'Versão'), f.ver),
      h('div', null, h('dt', null, 'Tempo ligado'), f.up), h('div', null, h('dt', null, 'Modelo do disco'), f.disk)))));
  root.querySelector('.facts').style.margin = '0';
  root.querySelector('.hero p').style.marginTop = '6px';

  const tick = async () => {
    const x = await api.metrics();
    if (S.token !== token || !x || x.error) return;
    m.cpu.set(x.cpu);
    m.gpu.set(x.gpu ? x.gpu.load : null);
    m.ram.set(x.ram.pct);
    m.disk.set(x.disk ? x.disk.pct : null);
    f.up.textContent = uptime(x.uptime);
  };
  tick();
  S.timer = setInterval(tick, 1500);

  api.info().then((i) => {
    if (S.token !== token || i.error) return;
    const ramGb = i.ram.reduce((a, r) => a + (r.gb || 0), 0);
    const type = RAM_TYPE[i.ram[0]?.type] || 'RAM';
    m.cpu.info(i.cpu.replace(/\(R\)|\(TM\)| CPU| Processor/g, '').replace(/\s+/g, ' ').trim(), `${i.cores} núcleos`);
    m.gpu.info(i.gpus[0]?.name || 'Não detectada', i.gpus[0]?.hz ? `${i.gpus[0].hz} Hz` : null);
    m.ram.info(`${type} · ${ramGb} GB`, type !== 'RAM' ? type : null);
    m.disk.info(i.disks[0] ? `${i.disks[0].gb} GB` : '–', i.disks[0]?.bus || null);
    f.os.textContent = (i.os || '').replace('Microsoft ', '');
    f.ver.textContent = i.displayVersion || `build ${i.build}`;
    f.disk.textContent = i.disks[0]?.name || '–';
  });

  api.tweaks().then((d) => {
    if (S.token !== token || !d.tweaks) return;
    const on = d.tweaks.filter((t) => t.active).length;
    const pct = Math.round((100 * on) / d.tweaks.length);
    ringTxt.textContent = `${pct}%`;
    ringFg.setAttribute('stroke-dashoffset', String(301.6 * (1 - pct / 100)));
    nAvail.textContent = String(d.tweaks.length);
    nActive.textContent = String(on);
  });

  api.firmware().then((fw) => {
    if (S.token !== token) return;
    const warns = fw.checks ? fw.checks.filter((c) => c.state === 'warn').length : 0;
    biosBody.replaceChildren(ibox(warns ? 'warn' : 'check', `lg ${warns ? 'warn' : 'ok'}`),
      h('div', { class: 'grow' }, h('div', { class: 't' }, fw.error ? 'Não analisada' : warns ? `${warns} ponto(s) de atenção` : 'Tudo certo'),
        h('div', { class: 'muted' }, fw.error || (warns ? 'Há configurações de firmware que valem conferir.' : 'Nada a corrigir no que dá para ler pelo Windows.'))),
      h('button', { class: 'btn ghost', onclick: () => go('bios') }, 'Ver análise'));
    biosBody.querySelector('.t').style.color = warns ? 'var(--warn)' : 'var(--ok)';
  });
}

// ======================= Otimizações =======================
const F = { q: '', cat: 'todas', showFilter: false };
const CAT_ICON = { desempenho: 'bolt', resposta: 'rocket', rede: 'refresh', visual: 'monitor', privacidade: 'shield', servicos: 'grid' };

async function pageOtimizacoes(root, token) {
  root.append(loading('Lendo o estado atual do Windows…'));
  let d = null;
  const usable = (t) => !t.missing && (S.admin || !t.admin);

  const load = async () => {
    const r = await api.tweaks();
    if (S.token !== token) return false;
    if (!r.tweaks) { put(root, h('div', { class: 'empty' }, r.error || 'Falha ao ler os ajustes.')); return false; }
    d = r;
    return true;
  };

  const card = (t) => {
    const cat = d.categories.find((c) => c.id === t.cat);
    const locked = !usable(t);
    const act = async (fn, verb) => {
      const r = await fn(t.id);
      if (!r.ok) toast(r.error || 'Falhou.', true);
      else toast(`${verb}: ${t.title}${t.reboot ? ' — reinicie para valer' : t.relog ? ' — saia e entre na conta para valer' : ''}`);
      if (await load()) draw();
    };
    const apply = async (e) => {
      if (t.risk === 'médio' && !(await confirmBox(t.title, `${t.desc}\n\nAjuste de risco médio: o resultado depende do seu hardware. Dá para reverter pelo botão do cartão.`, 'Ativar'))) return;
      e.target.disabled = true;
      act(api.applyTweak, 'Ativado');
    };
    return h('div', { class: `card tweak${t.active ? ' on' : ''}` },
      h('div', { class: 'head' }, t.rec && h('span', { class: 'star', title: 'Recomendado' }, icon('star', true)),
        h('span', { class: 'tag' }, icon(CAT_ICON[t.cat] || 'bolt'), cat ? cat.name : t.cat), h('span', { class: 'grow' }),
        t.active && h('button', { class: 'iconbtn', title: locked ? 'Requer administrador' : 'Reverter', 'aria-label': `Reverter ${t.title}`, disabled: locked, onclick: (e) => { e.currentTarget.disabled = true; act(api.revertTweak, 'Revertido'); } }, icon('undo'))),
      h('div', { class: 't' }, t.title),
      h('div', { class: 'muted clamp2', title: t.desc }, t.desc),
      h('div', { class: 'foot' },
        (t.risk === 'médio' || t.reboot) && h('span', { class: 'warnic', title: [t.risk === 'médio' && 'Risco médio', t.reboot && 'Requer reinício'].filter(Boolean).join(' · ') }, icon('warn', true)),
        h('span', { class: `state${t.active ? ' on' : ''}` }, t.active ? 'Ativo' : 'Inativo'), h('span', { class: 'grow' }),
        locked && h('span', { class: 'tag grey', title: t.missing ? 'Serviço inexistente neste Windows' : 'Requer administrador' }, icon('lock'), t.missing ? 'indisponível' : 'admin'),
        !t.active && !locked && h('button', { class: 'btn ghost small', onclick: apply }, 'Ativar')));
  };

  const draw = () => {
    const y = $('#page').scrollTop;
    const titles = new Map(d.tweaks.map((t) => [t.id, t.title]));
    const on = d.tweaks.filter((t) => t.active).length;
    setBadge(h('span', { class: 'pill ok' }, `${d.tweaks.length} disponíveis · `, h('b', null, `${on} ativos`)));
    $('#page-sub').textContent = `Otimize seu sistema com ${d.tweaks.length} ajustes disponíveis`;

    const run = async (ids, mode, title, text) => {
      if (!ids.length) return toast(mode === 'apply' ? 'Todos esses ajustes já estão ativos (ou exigem administrador).' : 'Nenhum ajuste ativo para reverter.');
      if (!(await confirmBox(title, text.replace('{n}', ids.length), mode === 'apply' ? 'Aplicar' : 'Reverter', mode !== 'apply'))) return;
      await batch(ids, mode, titles);
      if (await load()) draw();
    };
    const pending = (ids) => ids.filter((id) => { const t = d.tweaks.find((x) => x.id === id); return t && !t.active && usable(t); });
    const more = h('select', { 'aria-label': 'Mais opções', onchange: (e) => {
      const v = e.target.value;
      e.target.value = '';
      if (v === 'revert') return run(d.tweaks.filter((t) => t.active && usable(t)).map((t) => t.id), 'revert', 'Reverter tudo', 'Reverter {n} ajustes para o valor que estava antes?');
      const p = d.profiles.find((x) => x.id === v);
      if (p) run(pending(p.tweaks), 'apply', `Perfil ${p.name}`, `${p.desc}\n\nSerão aplicados {n} ajustes.${S.admin ? ' Um ponto de restauração é criado antes.' : ''}`);
    } }, h('option', { value: '' }, 'Mais opções'), d.profiles.map((p) => h('option', { value: p.id }, `Aplicar perfil ${p.name}`)), h('option', { value: 'revert' }, 'Reverter tudo'));

    const search = h('input', { type: 'text', placeholder: 'Buscar ajuste...', value: F.q, oninput: (e) => { F.q = e.target.value; body.replaceChildren(...cards()); } });
    const q = () => F.q.trim().toLowerCase();
    const cards = () => {
      const out = d.categories.filter((c) => F.cat === 'todas' || c.id === F.cat).flatMap((c) => {
        const list = d.tweaks.filter((t) => t.cat === c.id && (!q() || `${t.title} ${t.desc}`.toLowerCase().includes(q())));
        return list.length ? [section(CAT_ICON[c.id] || 'bolt', c.name), h('div', { class: 'grid g3' }, list.map(card))] : [];
      });
      return out.length ? out : [h('div', { class: 'empty' }, 'Nenhum ajuste encontrado.')];
    };
    const body = h('div', null, cards());
    const chips = h('div', { class: 'chips', hidden: !F.showFilter }, [{ id: 'todas', name: 'Todas' }, ...d.categories].map((c) =>
      h('button', { class: `chip${F.cat === c.id ? ' on' : ''}`, onclick: () => { F.cat = c.id; draw(); } }, c.name)));
    chips.style.marginTop = '12px';

    put(root, 
      h('div', { class: 'toolbar' }, h('label', { class: 'search' }, icon('search'), search),
        h('button', { class: 'btn ghost', onclick: () => { F.showFilter = !F.showFilter; chips.hidden = !F.showFilter; } }, icon('filter'), 'Filtrar'), more, h('span', { class: 'grow' }),
        h('button', { class: 'btn', onclick: () => run(pending(d.tweaks.filter((t) => t.rec).map((t) => t.id)), 'apply', 'Ativar recomendadas', `Serão aplicados {n} ajustes recomendados (risco baixo).${S.admin ? ' Um ponto de restauração é criado antes.' : ''}`) }, icon('star', true), 'Ativar Recomendadas')),
      chips, body);
    search.style.border = '0';
    search.style.background = 'none';
    search.style.padding = '0';
    $('#page').scrollTop = y;
  };

  if (await load()) draw();
}

// ======================= BIOS =======================
async function pageBios(root, token) {
  const state = h('span', { class: 'pill' }, h('span', { class: 'dot' }), 'Pronto para analisar');
  setBadge(state);
  const results = h('div', { class: 'stack' });
  const start = h('button', { class: 'btn big' }, icon('play', true), 'Iniciar análise');
  const LABEL = { ok: 'ok', warn: 'atenção', info: 'verificar' };

  start.onclick = async () => {
    start.disabled = true;
    state.replaceChildren(h('span', { class: 'spin' }), 'Analisando…');
    const f = await api.firmware();
    if (S.token !== token) return;
    start.disabled = false;
    if (f.error) { state.replaceChildren('Falhou'); return toast(f.error, true); }
    const warns = f.checks.filter((c) => c.state === 'warn').length;
    state.className = `pill ${warns ? 'warn' : 'ok'}`;
    state.replaceChildren(warns ? `${warns} ponto(s) de atenção` : 'Nada a corrigir');
    const item = (c, withState) => h('div', { class: 'card rowcard' }, withState && h('span', { class: `dot ${c.state}` }),
      h('div', { class: 'grow' }, h('div', { class: 't' }, c.title), h('div', { class: 'sub' }, c.detail), c.where && h('div', { class: 'sub mono dim' }, c.where)),
      withState && h('span', { class: `pill ${c.state === 'info' ? 'info' : c.state}` }, LABEL[c.state]));
    put(results, 
      h('div', { class: 'card rowcard' }, ibox('chip'),
        h('div', { class: 'grow' }, h('div', { class: 't' }, f.board || 'Placa-mãe não identificada'), h('div', { class: 'sub' }, `BIOS ${f.biosVersion || '?'} · ${f.biosDate || 'data desconhecida'} · ${f.cpu}`)),
        h('button', { class: 'btn ghost', disabled: !S.admin, title: S.admin ? '' : 'Requer administrador', onclick: async () => { const r = await api.rebootFirmware(); if (!r.ok && !r.cancelled) toast(r.error, true); } }, 'Reiniciar direto na BIOS')),
      section('search', 'Detectado a partir do Windows'), h('div', { class: 'stack' }, f.checks.map((c) => item(c, true))),
      section('chip', 'Conferir manualmente na BIOS'), h('div', { class: 'grid g2' }, f.manual.map((c) => item(c, false))));
    results.querySelectorAll('.stack').forEach((s) => { s.style.gap = '10px'; });
    results.scrollIntoView({ behavior: 'smooth', block: 'start' });
  };

  const safe = h('span', { class: 'row muted small' }, icon('shield'), 'Somente leitura: nada é gravado no firmware');
  safe.style.color = 'var(--ok)';
  const actions = h('div', { class: 'row' }, start, safe);
  actions.style.marginTop = '28px';
  actions.style.gap = '18px';
  root.append(h('div', { class: 'stack' },
    h('div', { class: 'card spot' }, h('div', { class: 'kicker' }, 'Analisador de BIOS'),
      h('h2', null, 'Encontre o que está travando o seu hardware'),
      h('p', null, 'A análise lê memória, modo de boot, Secure Boot, TPM e virtualização e aponta o que vale ajustar no firmware da sua placa.'),
      actions, h('div', { class: 'orbit' }, ibox('chip'))),
    h('div', { class: 'card rowcard' }, ibox('warn', 'warn'),
      h('div', { class: 'grow' }, h('div', { class: 't' }, 'Informação importante'),
        h('div', { class: 'sub' }, 'Esta versão orienta, mas não altera a BIOS sozinha. Gravar configurações de firmware pelo Windows depende de ferramentas proprietárias de cada fabricante, e um valor errado pode impedir o computador de ligar.'))),
    results));
}

// ======================= Sistema =======================
let sysTab = 'limpeza';
const SUBS = {
  limpeza: 'Libere espaço apagando arquivos temporários e lixo acumulado do sistema',
  inicializacao: 'Controle o que abre junto com o Windows. Desligar é seguro e reversível.',
  apps: 'Remova aplicativos pré-instalados que você não usa. Todos podem ser reinstalados pela Microsoft Store.',
};
const CLEAN_ICON = { temp: 'files', wintemp: 'files', wu: 'refresh', prefetch: 'rocket', thumbs: 'monitor', crash: 'warn', shaders: 'card', bin: 'broom' };

async function pageSistema(root, token) {
  const body = h('div');
  body.style.marginTop = '18px';
  const tabs = h('div', { class: 'tabs' });
  const show = (id) => {
    sysTab = id;
    setBadge();
    $('#page-sub').textContent = SUBS[id];
    tabs.replaceChildren(...[['limpeza', 'Limpeza', 'broom'], ['inicializacao', 'Inicialização', 'rocket'], ['apps', 'Apps do Windows', 'grid']].map(([k, n, ic]) =>
      h('button', { class: k === id ? 'on' : '', onclick: () => show(k) }, icon(ic), n)));
    body.replaceChildren();
    ({ limpeza: tabLimpeza, inicializacao: tabInicializacao, apps: tabApps })[id](body, token, () => sysTab === id);
  };
  root.append(tabs, body);
  show(sysTab);
}

async function tabLimpeza(root, token, alive) {
  root.append(loading('Medindo o que pode ser removido…'));
  const draw = async () => {
    const items = await api.cleanScan();
    if (S.token !== token || !alive()) return;
    if (!Array.isArray(items)) return put(root, h('div', { class: 'empty' }, items.error || 'Falha na análise.'));
    const can = (i) => i.bytes > 0 && (S.admin || !i.admin);
    const sel = new Set();
    const label = h('div', { class: 't' });
    const hint = h('div', { class: 'sub muted' });
    const btn = h('button', { class: 'btn' });
    const last = store.get('turbo.lastClean');
    const upd = () => {
      const sum = items.filter((i) => sel.has(i.id)).reduce((a, i) => a + i.bytes, 0);
      label.textContent = sel.size ? `${sel.size} item(ns) selecionado(s) · ${size(sum)}` : 'Nenhum item selecionado';
      hint.textContent = sel.size ? 'Arquivos em uso são pulados automaticamente.' : 'Marque o que quer limpar, ou limpe tudo de uma vez';
      btn.textContent = sel.size ? 'Limpar selecionados' : 'Limpar Tudo';
      btn.disabled = !items.some(can);
    };
    btn.onclick = async () => {
      const ids = sel.size ? [...sel] : items.filter(can).map((i) => i.id);
      if (ids.includes('bin') && !(await confirmBox('Esvaziar a lixeira', 'A seleção inclui a Lixeira: os arquivos dela serão apagados em definitivo.', 'Limpar', true))) return;
      const b = busy('Limpando');
      const r = await api.cleanRun(ids);
      b.close();
      if (r.ok) store.set('turbo.lastClean', new Date().toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' }));
      toast(r.ok ? `${size(r.freed)} liberados.` : r.error, !r.ok);
      draw();
    };
    const total = items.filter((i) => S.admin || !i.admin).reduce((a, i) => a + i.bytes, 0);
    const files = items.reduce((a, i) => a + i.files, 0);
    const stat = (ic, value, text) => h('div', null, ibox(ic), h('div', null, h('b', null, value), h('span', { class: 'muted small' }, text)));
    const actions = h('div', { class: 'row' }, ibox('broom'), h('div', { class: 'grow' }, label, hint), btn);
    actions.style.marginTop = '20px';
    actions.style.paddingTop = '20px';
    actions.style.borderTop = '1px solid var(--line)';
    put(root, 
      h('div', { class: 'card glow' }, h('div', { class: 'stat3' }, stat('disk', size(total), 'Espaço recuperável'), stat('files', files.toLocaleString('pt-BR'), 'Arquivos encontrados'), stat('clock', last || 'nunca', 'Última limpeza')), actions),
      h('div', { class: 'grid auto' }, items.map((i) => {
        const locked = i.admin && !S.admin;
        const cb = h('input', { type: 'checkbox', disabled: !can(i), 'aria-label': i.label, onchange: (e) => { e.target.checked ? sel.add(i.id) : sel.delete(i.id); upd(); } });
        return h('label', { class: 'card cleancard' }, h('div', { class: 'row' }, ibox(CLEAN_ICON[i.id] || 'files', 'plain'), h('span', { class: 'grow' }), cb),
          h('div', { class: 't' }, i.label), h('div', { class: 'd grow' }, i.hint),
          h('div', { class: 'row' }, h('span', { class: 'sizechip' }, size(i.bytes)), h('span', { class: 'grow' }),
            locked && h('span', { class: 'tag grey' }, icon('lock'), 'admin'), i.danger && h('span', { class: 'warnic', title: 'Não pode ser desfeito' }, icon('warn', true))));
      })));
    root.lastChild.style.marginTop = '16px';
    upd();
  };
  await draw();
}

let startSort = 'estado';
async function tabInicializacao(root, token, alive) {
  root.append(loading('Listando programas de inicialização…'));
  const draw = async () => {
    const items = await api.startupList();
    if (S.token !== token || !alive()) return;
    if (!Array.isArray(items) || !items.length) return put(root, h('div', { class: 'empty' }, 'Nenhum programa registrado para iniciar com o Windows.'));
    const on = items.filter((i) => i.enabled).length;
    setBadge(h('span', { class: 'pill ok' }, `${items.length} programas · `, h('b', null, `${on} ativos`)));
    const sorted = [...items].sort((a, b) => (startSort === 'estado' ? Number(b.enabled) - Number(a.enabled) : 0) || a.name.localeCompare(b.name));
    const head = h('div', { class: 'row' }, h('span', { class: 'warnic' }, icon('warn')),
      h('div', { class: 'grow t' }, h('span', { class: 'accent' }, `${on} programa(s) `), 'abrem junto com o Windows'),
      h('span', { class: 'muted' }, 'Ordenar por'),
      h('div', { class: 'seg' }, ['estado', 'nome'].map((k) => h('button', { class: startSort === k ? 'on' : '', onclick: () => { startSort = k; draw(); } }, k === 'estado' ? 'Estado' : 'Nome'))));
    head.style.marginBottom = '16px';
    put(root, head, h('div', { class: 'grid g2' }, sorted.map((i) => {
      const locked = i.hive === 'HKLM' && !S.admin;
      const sw = h('button', { class: `switch${i.enabled ? ' on' : ''}`, role: 'switch', 'aria-checked': String(i.enabled), 'aria-label': i.name, disabled: locked, title: locked ? 'Entrada de todos os usuários: requer administrador' : '',
        onclick: async () => { sw.classList.add('busy'); const r = await api.startupToggle(i.hive, i.name, !i.enabled); if (!r.ok) toast(r.error, true); draw(); } });
      return h('div', { class: `card rowcard${i.enabled ? '' : ' off'}`, title: i.command }, h('div', { class: 'avatar' }, (i.name[0] || '?').toUpperCase()),
        h('div', { class: 'grow' }, h('div', { class: 'row' }, h('span', { class: 't clip' }, i.name), i.updater && h('span', { class: 'tag grey' }, 'Atualizador')),
          h('div', { class: 'sub clip' }, h('b', { class: i.enabled ? 'accent' : '' }, i.enabled ? 'Inicia com o Windows' : 'Desligado'), i.publisher ? ` · ${i.publisher}` : '')), sw);
    })));
  };
  await draw();
}

async function tabApps(root, token, alive) {
  root.append(loading('Listando aplicativos instalados…'));
  const draw = async () => {
    const items = await api.appxList();
    if (S.token !== token || !alive()) return;
    if (!Array.isArray(items)) return put(root, h('div', { class: 'empty' }, items.error || 'Falha ao listar.'));
    const sug = items.filter((a) => a.suggested);
    setBadge(h('span', { class: 'pill ok' }, `${items.length} apps · `, h('b', null, `${sug.length} dispensáveis`)));
    const sel = new Set();
    const boxes = [];
    const info = h('div', { class: 'grow muted' });
    const btn = h('button', { class: 'btn danger' }, 'Remover selecionados');
    const upd = () => { btn.disabled = sel.size === 0; info.textContent = sel.size ? `${sel.size} selecionado(s)` : 'Marque os aplicativos que quer remover do seu usuário.'; };
    const row = (a) => {
      const cb = h('input', { type: 'checkbox', 'aria-label': a.name, onchange: (e) => { e.target.checked ? sel.add(a.full) : sel.delete(a.full); upd(); } });
      boxes.push({ a, cb });
      const short = a.name.replace(/^Microsoft(Corporation(II)?)?\.|^Microsoft(Windows)?\./, '');
      return h('label', { class: 'card rowcard' }, h('div', { class: 'avatar' }, (short[0] || '?').toUpperCase()),
        h('div', { class: 'grow' }, h('div', { class: 't clip' }, short), h('div', { class: 'sub clip mono' }, a.caution || a.name)),
        a.suggested && h('span', { class: 'tag' }, 'dispensável'), a.caution && h('span', { class: 'tag amber' }, 'cuidado'), cb);
    };
    btn.onclick = async () => {
      if (!(await confirmBox('Remover aplicativos', `Remover ${sel.size} aplicativo(s) do seu usuário?`, 'Remover', true))) return;
      const b = busy('Removendo aplicativos');
      const res = await api.appxRemove([...sel]);
      b.close();
      const bad = Array.isArray(res) ? res.filter((r) => !r.ok) : [];
      toast(Array.isArray(res) ? `${res.length - bad.length} removido(s).${bad.length ? ` ${bad.length} falharam: ${bad[0].error}` : ''}` : res.error, bad.length > 0 || !Array.isArray(res));
      draw();
    };
    const rest = items.filter((a) => !a.suggested);
    put(root, 
      h('div', { class: 'toolbar' }, info, h('button', { class: 'btn ghost', disabled: !sug.length, onclick: () => { boxes.forEach(({ a, cb }) => { if (a.suggested) { cb.checked = true; sel.add(a.full); } }); upd(); } }, 'Marcar dispensáveis'), btn),
      sug.length ? section('broom', 'Pré-instalados dispensáveis') : null, sug.length ? h('div', { class: 'grid g2' }, sug.map(row)) : null,
      section('grid', 'Outros aplicativos da Store'), rest.length ? h('div', { class: 'grid g2' }, rest.map(row)) : h('div', { class: 'empty' }, 'Nada além dos componentes do sistema.'));
    root.querySelector('.toolbar').style.padding = '12px 16px';
    upd();
  };
  await draw();
}

// ======================= Backups =======================
async function pageBackups(root, token) {
  root.append(loading('Lendo alterações feitas…'));
  const draw = async () => {
    const d = await api.tweaks();
    if (S.token !== token || !d.tweaks) return;
    const titles = new Map(d.tweaks.map((t) => [t.id, t.title]));
    const mine = d.tweaks.filter((t) => t.active && t.appliedAt).sort((a, b) => b.appliedAt.localeCompare(a.appliedAt));
    const pre = d.tweaks.filter((t) => t.active && !t.appliedAt);
    setBadge(h('span', { class: 'pill ok' }, h('b', null, `${mine.length} alterações salvas`)));
    const rp = h('button', { class: 'btn', disabled: !S.admin, title: S.admin ? '' : 'Requer administrador' }, 'Criar ponto de restauração');
    rp.onclick = async () => { rp.disabled = true; rp.textContent = 'Criando…'; const r = await api.restorePoint(); rp.disabled = false; rp.textContent = 'Criar ponto de restauração'; toast(r.ok ? (r.warning || 'Ponto de restauração criado.') : r.error, !r.ok); };
    const fmt = (iso) => new Date(iso).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' });
    put(root, 
      h('div', { class: 'card glow rowcard' }, ibox('shield', 'lg'),
        h('div', { class: 'grow' }, h('div', { class: 't' }, 'Ponto de restauração do Windows'), h('div', { class: 'sub' }, 'Volta registro, serviços e drivers ao estado de agora. É criado automaticamente antes de aplicar ajustes em lote.')),
        h('button', { class: 'btn ghost', onclick: () => api.openRestore() }, 'Abrir Restauração do Sistema'), rp),
      section('history', 'Ajustes aplicados pelo Turbo'),
      mine.length ? h('div', { class: 'stack' }, mine.map((t) => h('div', { class: 'card rowcard' }, ibox('undo', 'plain'),
        h('div', { class: 'grow' }, h('div', { class: 't' }, t.title), h('div', { class: 'sub' }, `Valor anterior salvo em ${fmt(t.appliedAt)}`)),
        h('button', { class: 'btn ghost small', disabled: t.admin && !S.admin, onclick: async (e) => { e.currentTarget.disabled = true; const r = await api.revertTweak(t.id); toast(r.ok ? `Revertido: ${t.title}` : r.error, !r.ok); draw(); } }, 'Restaurar'))))
        : h('div', { class: 'empty' }, 'Nenhum ajuste aplicado pelo Turbo ainda.'),
      mine.length > 1 ? h('div', { class: 'row' }, h('span', { class: 'grow' }), h('button', { class: 'btn danger', onclick: async () => {
        if (!(await confirmBox('Restaurar tudo', `Reverter ${mine.length} ajustes para os valores salvos?`, 'Restaurar', true))) return;
        await batch(mine.filter((t) => S.admin || !t.admin).map((t) => t.id), 'revert', titles);
        draw();
      } }, 'Restaurar tudo')) : null,
      pre.length ? h('p', { class: 'muted small' }, `${pre.length} ajuste(s) já estavam ativos antes do Turbo (sem backup salvo). Revertê-los pela tela de Otimizações aplica o padrão do Windows.`) : null);
    root.querySelectorAll('.stack').forEach((s) => { s.style.gap = '10px'; });
    const tail = root.querySelector('p.small');
    if (tail) tail.style.marginTop = '18px';
    const all = root.querySelector('.row > .btn.danger');
    if (all) all.parentElement.style.marginTop = '14px';
  };
  await draw();
}

// ======================= Apps essenciais =======================
const installState = new Map();
let progressBound = false;
let appQuery = '';
const GROUP_ICON = { Jogos: 'rocket', Comunicação: 'grid', Navegadores: 'search', Dependências: 'files', Monitoramento: 'chip', Utilitários: 'download' };

async function pageEssenciais(root, token) {
  const apps = await api.essentials();
  if (S.token !== token) return;
  setBadge(h('span', { class: 'pill ok' }, `${apps.length} apps no catálogo`));
  if (!progressBound) {
    progressBound = true;
    api.onInstallProgress(({ id, line }) => { const el = document.querySelector(`[data-progress="${CSS.escape(id)}"]`); if (el) el.textContent = line; });
  }
  const body = h('div');
  const card = (a) => {
    const st = installState.get(a.id);
    const line = h('div', { class: 'muted clamp2', 'data-progress': a.id }, a.desc);
    const btn = h('button', { class: 'btn small', disabled: st === 'busy' || st === 'ok' }, st === 'ok' ? 'Instalado' : st === 'busy' ? 'Instalando…' : 'Instalar');
    btn.onclick = async () => {
      installState.set(a.id, 'busy'); btn.disabled = true; btn.textContent = 'Instalando…';
      const r = await api.installApp(a.id);
      installState.set(a.id, r.ok ? 'ok' : 'fail');
      const b = document.querySelector(`[data-app="${CSS.escape(a.id)}"]`) || btn;
      b.textContent = r.ok ? 'Instalado' : 'Tentar de novo'; b.disabled = r.ok;
      const el = document.querySelector(`[data-progress="${CSS.escape(a.id)}"]`);
      if (el) el.textContent = r.ok ? (r.already ? 'Já estava instalado e atualizado.' : 'Instalação concluída.') : r.error;
      if (!r.ok) toast(`${a.name}: ${r.error}`, true);
    };
    btn.dataset.app = a.id;
    const foot = h('div', { class: 'row' }, h('span', { class: 'grow' }), btn);
    const c = h('div', { class: 'card stack' }, h('div', { class: 'row' }, h('div', { class: 'avatar' }, a.name[0]), h('div', { class: 't grow clip' }, a.name)), line, foot);
    c.style.gap = '10px';
    return c;
  };
  const draw = () => {
    const q = appQuery.trim().toLowerCase();
    const groups = [...new Set(apps.map((a) => a.group))];
    const out = groups.flatMap((g) => {
      const list = apps.filter((a) => a.group === g && (!q || `${a.name} ${a.desc}`.toLowerCase().includes(q)));
      return list.length ? [section(GROUP_ICON[g] || 'download', g), h('div', { class: 'grid g3' }, list.map(card))] : [];
    });
    body.replaceChildren(...(out.length ? out : [h('div', { class: 'empty' }, 'Nenhum app encontrado.')]));
  };
  const input = h('input', { type: 'text', placeholder: 'Buscar app...', value: appQuery, oninput: (e) => { appQuery = e.target.value; draw(); } });
  input.style.border = '0'; input.style.background = 'none'; input.style.padding = '0';
  root.append(h('div', { class: 'toolbar' }, h('label', { class: 'search wide' }, icon('search'), input)), body);
  draw();
}

// ======================= Drivers =======================
const ageText = (m) => (m == null ? 'Sem data' : m < 1 ? 'Recente' : `${m} ${m === 1 ? 'mês' : 'meses'}`);

async function pageDrivers(root, token) {
  root.append(loading('Lendo drivers instalados (pode levar alguns segundos)…'));
  const d = await api.drivers();
  if (S.token !== token) return;
  if (d.error) return put(root, h('div', { class: 'empty' }, d.error));
  const VENDOR = { nvidia: 'NVIDIA', amd: 'AMD', intel: 'Intel' };
  const big = (kicker, name, detail, months, url, ic) => {
    const foot = h('div', { class: 'row' }, h('span', { class: 'muted mono grow clip' }, detail),
      h('button', { class: 'btn ghost small', disabled: !url, onclick: () => api.open(url) }, icon('search'), 'Verificar atualização'));
    foot.style.marginTop = '22px'; foot.style.paddingTop = '16px'; foot.style.borderTop = '1px solid var(--line)';
    return h('div', { class: 'card' }, h('div', { class: 'row' }, ibox(ic, 'lg'),
      h('div', { class: 'grow' }, h('div', { class: 'small dim' }, kicker.toUpperCase()), h('div', { class: 't' }, name)),
      h('span', { class: `pill ${months != null && months >= 12 ? 'warn' : months != null ? 'ok' : ''}` }, h('span', { class: `dot ${months != null && months >= 12 ? 'warn' : months != null ? 'ok' : ''}` }), ageText(months))), foot);
  };
  const chipset = d.others.find((o) => o.cls === 'Chipset');
  const chipUrl = chipset && /amd/i.test(chipset.vendor) ? 'https://www.amd.com/pt/support/download/drivers.html' : chipset && /intel/i.test(chipset.vendor) ? 'https://www.intel.com.br/content/www/br/pt/download-center/home.html' : null;
  const rest = d.others.filter((o) => o !== chipset);
  put(root, 
    h('div', { class: 'grid g2' },
      d.gpus.map((g) => big(`GPU · ${VENDOR[g.vendor] || 'vídeo'}`, g.name, `${g.friendly ? `${g.friendly} · ` : ''}${g.version || '?'} · ${g.date || 'sem data'}`, g.months, g.url, 'card')),
      chipset ? big(`Chipset · ${chipset.vendor}`, chipset.name, `${chipset.version || '?'} · ${chipset.date || 'sem data'}`, chipset.months, chipUrl, 'chip') : null),
    h('div', { class: 'card rowcard' }, ibox('refresh', 'lg'),
      h('div', { class: 'grow' }, h('div', { class: 't' }, 'Atualizações direto da fonte'),
        h('div', { class: 'sub' }, 'O botão abre a página oficial do fabricante (NVIDIA, AMD, Intel). Nada é baixado nem instalado sozinho; a idade mostrada é a data declarada pelo driver instalado.'))),
    rest.length ? section('chip', 'Outros drivers de fabricante') : null,
    rest.length ? h('div', { class: 'grid g2' }, rest.map((o) => h('div', { class: 'card rowcard' },
      h('div', { class: 'grow' }, h('div', { class: 't clip' }, o.name), h('div', { class: 'sub mono clip' }, `${o.vendor} · ${o.version || '?'} · ${o.date || 'sem data'}`)),
      h('span', { class: 'tag grey' }, o.cls), h('span', { class: `pill ${o.months != null && o.months >= 12 ? 'warn' : ''}` }, ageText(o.months))))) : null);
  root.children[1].style.marginTop = '16px';
}

// ======================= Formatar Windows =======================
const W = { step: 0, version: '11', user: 'Jogador', keyboard: 'abnt2', local: true, privacy: true };

function pageFormatar(root) {
  const STEPS = ['Versão', 'Conta', 'Pendrive', 'Revisão'];
  const URL = { 11: 'https://www.microsoft.com/pt-br/software-download/windows11', 10: 'https://www.microsoft.com/pt-br/software-download/windows10' };
  const draw = () => {
    const option = (v, title, text, rec) => h('label', { class: `option${W.version === v ? ' on' : ''}` },
      h('input', { type: 'radio', name: 'ver', checked: W.version === v, onchange: () => { W.version = v; draw(); } }),
      h('div', null, h('div', { class: 'row' }, h('span', { class: 't' }, title), rec && h('span', { class: 'tag' }, 'Recomendado')), h('div', { class: 'muted' }, text)));
    const head = (ic, title, text) => h('div', { class: 'row' }, ibox(ic), h('div', null, h('div', { class: 't' }, title), h('div', { class: 'muted' }, text)));
    let content;
    if (W.step === 0) {
      content = [head('windows', 'Versão do Windows', 'A imagem vem sempre da Microsoft, na versão mais recente.'),
        option('11', 'Windows 11', 'O mais atual, com melhor suporte a hardware novo e a anti-cheats.', true),
        option('10', 'Windows 10', 'Mais leve em PCs antigos. Sem suporte de segurança da Microsoft desde outubro de 2025.')];
    } else if (W.step === 1) {
      const user = h('input', { type: 'text', value: W.user, maxLength: 20, oninput: (e) => { W.user = e.target.value; } });
      const kb = h('select', { onchange: (e) => { W.keyboard = e.target.value; } }, h('option', { value: 'abnt2', selected: W.keyboard === 'abnt2' }, 'Português (ABNT2)'), h('option', { value: 'us-intl', selected: W.keyboard === 'us-intl' }, 'EUA Internacional'));
      content = [head('lock', 'Conta e idioma', 'Respostas que o instalador vai preencher sozinho.'),
        h('div', { class: 'grid g2' }, h('label', { class: 'field' }, 'Nome da conta local', user), h('label', { class: 'field' }, 'Teclado', kb)),
        h('label', { class: 'check' }, h('input', { type: 'checkbox', checked: W.local, onchange: (e) => { W.local = e.target.checked; } }), 'Criar conta local e pular a conta Microsoft'),
        h('label', { class: 'check' }, h('input', { type: 'checkbox', checked: W.privacy, onchange: (e) => { W.privacy = e.target.checked; } }), 'Recusar as opções de coleta de dados da instalação')];
    } else if (W.step === 2) {
      content = [head('download', 'Pendrive de instalação', 'Use um pendrive de 8 GB ou mais. Tudo o que estiver nele será apagado pela ferramenta da Microsoft.'),
        h('div', { class: 'option' }, ibox('windows', 'plain'), h('div', { class: 'grow' }, h('div', { class: 't' }, `Ferramenta de Criação de Mídia do Windows ${W.version}`), h('div', { class: 'muted' }, 'Baixe na página oficial, execute e escolha "Unidade flash USB".')),
          h('button', { class: 'btn ghost', onclick: () => api.open(URL[W.version]) }, 'Abrir página oficial')),
        h('p', { class: 'muted' }, 'O Turbo não grava o pendrive nem toca nos seus discos: a ferramenta oficial faz a gravação e você escolhe o disco de destino dentro do instalador.')];
    } else {
      content = [head('check', 'Revisão', 'Confira e gere o arquivo de resposta.'),
        h('dl', { class: 'kv' }, h('dt', null, 'Versão'), h('dd', null, `Windows ${W.version}`), h('dt', null, 'Conta'), h('dd', null, W.local ? `Local: ${W.user}` : 'Conta Microsoft (padrão do instalador)'),
          h('dt', null, 'Teclado'), h('dd', null, W.keyboard === 'abnt2' ? 'Português (ABNT2)' : 'EUA Internacional'), h('dt', null, 'Coleta de dados'), h('dd', null, W.privacy ? 'Recusada' : 'Padrão')),
        h('p', { class: 'muted' }, 'Salve o arquivo na raiz do pendrive com o nome autounattend.xml, inicie o PC por ele e escolha o disco. Faça backup antes: a instalação limpa apaga a unidade escolhida. A conta é criada sem senha — defina uma depois.')];
    }
    const next = W.step < 3
      ? h('button', { class: 'btn', onclick: () => { W.step++; draw(); } }, 'Avançar')
      : h('button', { class: 'btn', onclick: async () => { const r = await api.saveUnattend({ user: W.user.trim(), keyboard: W.keyboard, localAccount: W.local, privacy: W.privacy }); if (r.ok) toast(`Salvo em ${r.path}`); else if (!r.cancelled) toast(r.error, true); } }, 'Gerar autounattend.xml');
    put(root, h('div', { class: 'card glow' },
      h('div', { class: 'wizard' }, STEPS.map((s, i) => h('div', { class: i === W.step ? 'on' : i < W.step ? 'done' : '' }, h('i', null, String(i + 1)), s))),
      h('div', { class: 'stack' }, content,
        h('div', { class: 'row' }, W.step > 0 && h('button', { class: 'btn ghost', onclick: () => { W.step--; draw(); } }, 'Voltar'), h('span', { class: 'grow' }), next))));
    root.firstChild.style.padding = '28px 34px';
  };
  draw();
}

// ======================= Navegação =======================
const PAGES = [
  { sep: 'GERAL' },
  { id: 'painel', name: 'Painel', icon: 'home', bare: true, render: pagePainel },
  { sep: 'DESEMPENHO' },
  { id: 'otimizacoes', name: 'Otimizações', icon: 'bolt', sub: 'Otimize seu sistema com os ajustes disponíveis', render: pageOtimizacoes },
  { id: 'bios', name: 'BIOS', icon: 'chip', sub: 'Análise inteligente, compatível com o seu hardware', render: pageBios },
  { id: 'sistema', name: 'Sistema', icon: 'monitor', sub: '', render: pageSistema },
  { sep: 'SEGURANÇA' },
  { id: 'backups', name: 'Backups', icon: 'history', sub: 'Tudo o que o Turbo alterou e como voltar atrás', render: pageBackups },
  { sep: 'FERRAMENTAS' },
  { id: 'essenciais', name: 'Apps Essenciais', icon: 'download', sub: 'Instale seus aplicativos essenciais em poucos cliques.', render: pageEssenciais },
  { id: 'drivers', name: 'Drivers', icon: 'card', sub: 'Confira a versão dos drivers da placa de vídeo e do chipset.', render: pageDrivers },
  { id: 'formatar', name: 'Formatar Windows', icon: 'windows', sub: 'Prepare uma instalação limpa do Windows com as respostas já preenchidas.', render: pageFormatar },
];

function go(id) {
  const p = PAGES.find((x) => x.id === id);
  if (!p) return;
  clearInterval(S.timer);
  S.timer = null;
  S.page = id;
  const token = ++S.token;
  document.querySelectorAll('#nav button').forEach((b) => b.classList.toggle('on', b.dataset.id === id));
  $('.top').hidden = Boolean(p.bare);
  $('#page-title').textContent = p.name;
  $('#page-sub').textContent = p.sub || '';
  $('#page-icon').replaceChildren(icon(p.icon));
  setBadge();
  const root = $('#page');
  put(root, );
  root.scrollTop = 0;
  Promise.resolve(p.render(root, token)).catch((err) => { window.__errors.push(String(err && err.stack ? err.stack : err)); if (S.token === token) put(root, h('div', { class: 'empty' }, `Erro ao abrir a página: ${err.message || err}`)); });
}
window.__go = go;
window.__tab = (t) => { sysTab = t; go('sistema'); };

async function boot() {
  $('#nav').append(...PAGES.map((p) => (p.sep ? h('div', { class: 'sep' }, p.sep) : h('button', { onclick: () => go(p.id), 'data-id': p.id }, icon(p.icon), p.name))));
  document.querySelectorAll('#nav button').forEach((b, i) => { b.dataset.id = PAGES.filter((p) => !p.sep)[i].id; });
  S.admin = (await api.isAdmin()) === true;
  const badge = $('#admin-badge');
  badge.textContent = S.admin ? 'Administrador' : 'Usuário padrão';
  badge.className = `pill ${S.admin ? 'ok' : 'warn'}`;
  const el = $('#elevate');
  el.hidden = S.admin;
  el.onclick = elevate;
  go('painel');
}
boot();
