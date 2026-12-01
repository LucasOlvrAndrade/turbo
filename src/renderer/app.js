/* Interface do NitroTune. Todo texto vindo do sistema entra via textContent. */
const api = window.nitro;
window.__errors = [];
window.addEventListener('error', (e) => window.__errors.push(String(e.message)));
window.addEventListener('unhandledrejection', (e) => window.__errors.push(String(e.reason)));

const $ = (s, r = document) => r.querySelector(s);

function h(tag, attrs, ...kids) {
  const el = document.createElementNS(tag === 'svg' || tag === 'polyline' ? 'http://www.w3.org/2000/svg' : 'http://www.w3.org/1999/xhtml', tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v == null || v === false) continue;
    if (k === 'class') el.setAttribute('class', v);
    else if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k === 'width%') el.style.width = `${v}%`;
    else if (k in el && tag !== 'svg' && tag !== 'polyline') el[k] = v;
    else el.setAttribute(k, v === true ? '' : v);
  }
  for (const kid of kids.flat(Infinity)) if (kid != null && kid !== false) el.append(kid);
  return el;
}

const gb = (b) => `${(b / 1073741824).toFixed(1)} GB`;
const size = (b) => (b >= 1073741824 ? gb(b) : b >= 1048576 ? `${Math.round(b / 1048576)} MB` : `${Math.round(b / 1024)} KB`);
const loading = (text) => h('div', { class: 'empty' }, h('span', { class: 'spin' }), text);

function toast(msg, bad) {
  const t = h('div', { class: `toast${bad ? ' bad' : ''}` }, msg);
  $('#toasts').append(t);
  setTimeout(() => t.remove(), bad ? 7000 : 3500);
}

function confirmBox(title, text, okLabel = 'Continuar', danger = false) {
  return new Promise((resolve) => {
    const m = $('#modal');
    const done = (v) => { m.hidden = true; m.replaceChildren(); resolve(v); };
    m.replaceChildren(h('div', { class: 'box' },
      h('h2', null, title), h('p', null, text),
      h('div', { class: 'row' },
        h('button', { class: 'btn ghost', onclick: () => done(false) }, 'Cancelar'),
        h('button', { class: danger ? 'btn danger' : 'btn', onclick: () => done(true) }, okLabel))));
    m.hidden = false;
  });
}

const S = { admin: false, page: null, timer: null, token: 0 };

// ======================= Painel =======================
const hist = { cpu: [], gpu: [], ram: [] };

function gauge(key, label) {
  const val = h('div', { class: 'val' }, '–');
  const line = h('polyline', { points: '' });
  const bar = h('i', { 'width%': 0 });
  const sub = h('div', { class: 'muted small', }, ' ');
  const el = h('div', { class: 'card gauge' }, h('h3', null, label), val,
    h('svg', { viewBox: '0 0 100 40', preserveAspectRatio: 'none' }, line),
    h('div', { class: 'bar' }, bar), h('div', { class: 'row' }, sub));
  sub.style.marginTop = '8px';
  return {
    el,
    set(pct, text) {
      if (pct == null) { val.textContent = 'n/d'; sub.textContent = text || ''; return; }
      val.replaceChildren(String(pct), h('small', null, ' %'));
      bar.style.width = `${pct}%`;
      sub.textContent = text || ' ';
      if (hist[key]) {
        hist[key].push(pct);
        if (hist[key].length > 60) hist[key].shift();
        const n = hist[key].length;
        line.setAttribute('points', hist[key].map((v, i) => `${(100 * (i + 60 - n)) / 59},${38 - v * 0.36}`).join(' '));
      }
    },
  };
}

async function pagePainel(root, token) {
  const g = { cpu: gauge('cpu', 'CPU'), gpu: gauge('gpu', 'GPU'), ram: gauge('ram', 'Memória'), disk: gauge('disk', 'Disco do sistema') };
  const hw = h('div', { class: 'card' }, h('h3', null, 'Este computador'), loading('Lendo hardware…'));
  const st = h('div', { class: 'card' }, h('h3', null, 'Estado'), loading('Lendo ajustes…'));
  root.append(h('div', { class: 'stack' },
    !S.admin && h('div', { class: 'banner' }, h('div', { class: 'grow' }, 'Sem privilégios de administrador: ajustes de sistema, serviços e ponto de restauração ficam bloqueados.'),
      h('button', { class: 'btn small', onclick: elevate }, 'Reiniciar como administrador')),
    h('div', { class: 'grid g4' }, g.cpu.el, g.gpu.el, g.ram.el, g.disk.el),
    h('div', { class: 'grid g2' }, hw, st)));

  const tick = async () => {
    const m = await api.metrics();
    if (S.token !== token || !m || m.error) return;
    g.cpu.set(m.cpu);
    g.gpu.set(m.gpu ? m.gpu.load : null, m.gpu ? `${m.gpu.temp} °C · ${(m.gpu.vramUsed / 1024).toFixed(1)} / ${(m.gpu.vramTotal / 1024).toFixed(0)} GB VRAM` : 'Leitura ao vivo disponível apenas para NVIDIA (nvidia-smi)');
    g.ram.set(m.ram.pct, `${gb(m.ram.used)} de ${gb(m.ram.total)}`);
    g.disk.set(m.disk ? m.disk.pct : null, m.disk ? `${gb(m.disk.used)} de ${gb(m.disk.total)} em ${m.disk.drive}` : '');
  };
  tick();
  S.timer = setInterval(tick, 1500);

  api.info().then((i) => {
    if (S.token !== token) return;
    if (i.error) return hw.replaceChildren(h('h3', null, 'Este computador'), h('p', { class: 'muted' }, i.error));
    const ramGb = i.ram.reduce((a, m) => a + (m.gb || 0), 0);
    const ramMhz = Math.max(0, ...i.ram.map((m) => m.configured || 0));
    const rows = [
      ['Processador', `${i.cpu} · ${i.cores} núcleos / ${i.threads} threads`],
      ...i.gpus.map((x) => ['Placa de vídeo', `${x.name}${x.hz ? ` · ${x.res} @ ${x.hz} Hz` : ''}`]),
      ['Memória', `${ramGb} GB em ${i.ram.length} módulo(s)${ramMhz ? ` · ${ramMhz} MHz` : ''}`],
      ['Placa-mãe', `${i.board || '?'} · BIOS ${i.biosVersion || '?'}`],
      ...i.disks.map((x) => ['Armazenamento', `${x.name} · ${x.gb} GB ${x.media && x.media !== 'Unspecified' ? x.media : ''} ${x.bus || ''}`]),
      ['Sistema', `${i.os} (build ${i.build})`],
    ];
    hw.replaceChildren(h('h3', null, 'Este computador'), h('dl', { class: 'kv' }, rows.map(([k, v]) => [h('dt', null, k), h('dd', null, v)])));
  });

  api.tweaks().then((d) => {
    if (S.token !== token || !d.tweaks) return;
    const on = d.tweaks.filter((t) => t.active).length;
    const reboot = d.tweaks.some((t) => t.active && t.reboot && t.appliedAt && Date.now() - new Date(t.appliedAt).getTime() < 6 * 3600e3);
    st.replaceChildren(h('h3', null, 'Estado'),
      h('div', { class: 'gauge' }, h('div', { class: 'val' }, String(on), h('small', null, ` de ${d.tweaks.length} ajustes ativos`)),
        h('div', { class: 'bar' }, h('i', { 'width%': Math.round((100 * on) / d.tweaks.length) }))),
      h('p', { class: 'muted' }, reboot ? 'Há ajustes aplicados recentemente que só valem após reiniciar.' : 'Cada ajuste guarda o valor anterior e pode ser revertido individualmente.'),
      h('div', { class: 'row' },
        h('button', { class: 'btn', onclick: () => go('perfis') }, 'Aplicar um perfil'),
        h('button', { class: 'btn ghost', disabled: !S.admin, title: S.admin ? '' : 'Requer administrador', onclick: restorePoint }, 'Criar ponto de restauração')));
    st.querySelector('.bar').style.margin = '10px 0';
    st.querySelector('.row').style.marginTop = '14px';
  });
}

async function restorePoint(e) {
  const b = e?.currentTarget;
  if (b) { b.disabled = true; b.textContent = 'Criando…'; }
  const r = await api.restorePoint();
  if (b) { b.disabled = false; b.textContent = 'Criar ponto de restauração'; }
  if (r.ok) toast(r.warning || 'Ponto de restauração criado.');
  else toast(r.error, true);
  return r.ok;
}

async function elevate() {
  const r = await api.elevate();
  if (!r.ok) toast(r.error || 'Não foi possível elevar.', true);
}

// ======================= Otimizações =======================
let catFilter = 'todas';

function tweakRow(t, refresh) {
  const sw = h('button', {
    class: `switch${t.active ? ' on' : ''}`, role: 'switch', 'aria-checked': String(t.active), 'aria-label': t.title,
    disabled: (t.admin && !S.admin) || t.missing,
    title: t.missing ? 'Serviço inexistente neste Windows' : t.admin && !S.admin ? 'Requer administrador' : '',
    onclick: async () => {
      if (!t.active && t.risk === 'médio' && !(await confirmBox(t.title, `${t.desc}\n\nEste ajuste é de risco médio: o resultado depende do seu hardware. Dá para reverter pelo mesmo botão.`, 'Aplicar'))) return;
      sw.classList.add('busy');
      const r = t.active ? await api.revertTweak(t.id) : await api.applyTweak(t.id);
      if (!r.ok) toast(r.error || 'Falhou.', true);
      else toast(`${t.active ? 'Revertido' : 'Aplicado'}: ${t.title}${t.reboot ? ' — reinicie para valer' : t.relog ? ' — saia e entre na conta para valer' : ''}`);
      refresh();
    },
  });
  return h('div', { class: 'item' },
    h('div', { class: 'grow' }, h('div', { class: 't' }, t.title), h('div', { class: 'd' }, t.desc),
      h('div', { class: 'tags' },
        h('span', { class: `badge ${t.risk === 'médio' ? 'warn' : 'ok'}` }, `risco ${t.risk}`),
        t.admin && h('span', { class: 'badge' }, 'administrador'),
        t.reboot && h('span', { class: 'badge info' }, 'requer reinício'),
        t.relog && h('span', { class: 'badge info' }, 'requer novo logon'))),
    sw);
}

async function pageOtimizacoes(root, token) {
  root.append(loading('Lendo o estado atual do Windows…'));
  const draw = async () => {
    const d = await api.tweaks();
    if (S.token !== token) return;
    if (!d.tweaks) return root.replaceChildren(h('div', { class: 'empty' }, d.error || 'Falha ao ler os ajustes.'));
    const y = $('#page').scrollTop;
    const cats = [{ id: 'todas', name: 'Todas' }, ...d.categories];
    const chips = h('div', { class: 'chips' }, cats.map((c) => {
      const n = c.id === 'todas' ? d.tweaks.length : d.tweaks.filter((t) => t.cat === c.id).length;
      return h('button', { class: `chip${catFilter === c.id ? ' on' : ''}`, onclick: () => { catFilter = c.id; draw(); } }, `${c.name} · ${n}`);
    }));
    const body = d.categories.filter((c) => catFilter === 'todas' || c.id === catFilter).map((c) => [
      h('div', { class: 'group-title' }, `${c.name} — ${c.hint}`),
      h('div', { class: 'list' }, d.tweaks.filter((t) => t.cat === c.id).map((t) => tweakRow(t, draw))),
    ]);
    root.replaceChildren(chips, ...body.flat());
    $('#page').scrollTop = y;
  };
  await draw();
}

// ======================= Perfis =======================
async function runBatch(ids, fn, label, btn) {
  const old = btn.textContent;
  btn.disabled = true;
  let ok = 0;
  const fails = [];
  for (let i = 0; i < ids.length; i++) {
    btn.textContent = `${label} ${i + 1}/${ids.length}…`;
    const r = await fn(ids[i]);
    if (r.ok) ok++; else fails.push(ids[i]);
  }
  btn.disabled = false;
  btn.textContent = old;
  toast(`${ok} de ${ids.length} concluídos.${fails.length ? ` Falharam: ${fails.join(', ')}` : ''}`, fails.length > 0);
}

async function pagePerfis(root, token) {
  root.append(loading('Lendo o estado atual…'));
  const draw = async () => {
    const d = await api.tweaks();
    if (S.token !== token || !d.tweaks) return;
    const map = new Map(d.tweaks.map((t) => [t.id, t]));
    const usable = (id) => { const t = map.get(id); return t && !t.missing && (S.admin || !t.admin); };
    const cards = d.profiles.map((p) => {
      const total = p.tweaks.length;
      const on = p.tweaks.filter((id) => map.get(id)?.active).length;
      const todo = p.tweaks.filter((id) => !map.get(id)?.active && usable(id));
      const blocked = p.tweaks.filter((id) => !map.get(id)?.active && !usable(id)).length;
      const reboot = todo.some((id) => map.get(id).reboot);
      return h('div', { class: 'card stack' },
        h('div', { class: 'row' }, h('h2', { class: 'grow' }, p.name), h('span', { class: 'badge accent' }, p.tag)),
        h('p', { class: 'muted' }, p.desc),
        h('div', null, h('div', { class: 'small muted' }, `${on} de ${total} já ativos${blocked ? ` · ${blocked} exigem administrador` : ''}`),
          h('div', { class: 'bar' }, h('i', { 'width%': Math.round((100 * on) / total) }))),
        h('button', {
          class: 'btn', disabled: todo.length === 0,
          onclick: async (e) => {
            const btn = e.currentTarget;
            const msg = `Serão aplicados ${todo.length} ajustes.${reboot ? ' Alguns só valem após reiniciar.' : ''}${S.admin ? '\n\nUm ponto de restauração será criado antes.' : '\n\nSem administrador não é possível criar ponto de restauração; cada ajuste ainda pode ser revertido individualmente.'}`;
            if (!(await confirmBox(`Aplicar perfil ${p.name}`, msg, 'Aplicar'))) return;
            if (S.admin) {
              btn.disabled = true; btn.textContent = 'Criando ponto de restauração…';
              const rp = await api.restorePoint();
              if (!rp.ok && !(await confirmBox('Ponto de restauração falhou', `${rp.error}\n\nContinuar mesmo assim?`, 'Continuar'))) return draw();
            }
            await runBatch(todo, api.applyTweak, 'Aplicando', btn);
            draw();
          },
        }, todo.length ? `Aplicar ${todo.length} ajustes` : 'Perfil completo'));
    });
    cards.forEach((c) => { c.querySelector('.bar').style.marginTop = '6px'; });
    const active = d.tweaks.filter((t) => t.active && usable(t.id)).map((t) => t.id);
    const games = d.games.map((g) => h('div', { class: 'card' }, h('h3', null, g.name),
      h('ul', { class: 'muted' }, g.notes.map((n) => h('li', null, n)))));
    games.forEach((c) => { const ul = c.querySelector('ul'); ul.style.margin = '0'; ul.style.paddingLeft = '18px'; ul.style.lineHeight = '1.7'; });
    root.replaceChildren(
      h('div', { class: 'grid g3' }, cards),
      h('div', { class: 'group-title' }, 'Dentro do jogo — o que o Windows não ajusta por você'),
      h('div', { class: 'grid g2' }, games),
      h('div', { class: 'group-title' }, 'Voltar ao padrão'),
      h('div', { class: 'card row' }, h('div', { class: 'grow muted' }, `${active.length} ajustes ativos podem ser revertidos para o valor que estava antes de cada aplicação.`),
        h('button', {
          class: 'btn danger', disabled: active.length === 0,
          onclick: async (e) => {
            const btn = e.currentTarget;
            if (!(await confirmBox('Reverter tudo', `Reverter ${active.length} ajustes para o valor anterior?`, 'Reverter', true))) return;
            await runBatch(active, api.revertTweak, 'Revertendo', btn);
            draw();
          },
        }, 'Reverter tudo')));
  };
  await draw();
}

// ======================= BIOS =======================
async function pageBios(root, token) {
  root.append(loading('Analisando firmware e memória…'));
  const f = await api.firmware();
  if (S.token !== token) return;
  if (f.error) return root.replaceChildren(h('div', { class: 'empty' }, f.error));
  const LABEL = { ok: 'ok', warn: 'atenção', info: 'verificar' };
  root.replaceChildren(
    h('div', { class: 'card row' },
      h('div', { class: 'grow' }, h('div', { class: 't' }, f.board || 'Placa-mãe não identificada'),
        h('div', { class: 'muted small' }, `BIOS ${f.biosVersion || '?'} · ${f.biosDate || 'data desconhecida'} · ${f.cpu}`)),
      h('button', { class: 'btn', disabled: !S.admin, title: S.admin ? '' : 'Requer administrador', onclick: async () => { const r = await api.rebootFirmware(); if (!r.ok && !r.cancelled) toast(r.error, true); } }, 'Reiniciar direto na BIOS')),
    h('div', { class: 'group-title' }, 'Detectado a partir do Windows'),
    h('div', { class: 'list' }, f.checks.map((c) => h('div', { class: 'item' }, h('span', { class: `dot ${c.state}` }),
      h('div', { class: 'grow' }, h('div', { class: 't' }, c.title), h('div', { class: 'd' }, c.detail), c.where && h('div', { class: 'd small mono' }, c.where)),
      h('span', { class: `badge ${c.state}` }, LABEL[c.state])))),
    h('div', { class: 'group-title' }, 'Conferir manualmente na BIOS'),
    h('div', { class: 'list' }, f.manual.map((c) => h('div', { class: 'item' },
      h('div', { class: 'grow' }, h('div', { class: 't' }, c.title), h('div', { class: 'd' }, c.detail), h('div', { class: 'd small mono' }, c.where))))),
    h('p', { class: 'muted small' }, 'Esta versão só lê e orienta: não grava nada no firmware. Escrever configurações de BIOS a partir do Windows depende de ferramentas proprietárias de cada fabricante e um valor errado pode impedir o boot.'));
  root.lastChild.style.marginTop = '16px';
}

// ======================= Limpeza =======================
async function pageLimpeza(root, token) {
  root.append(loading('Medindo o que pode ser removido…'));
  const draw = async () => {
    const items = await api.cleanScan();
    if (S.token !== token) return;
    if (!Array.isArray(items)) return root.replaceChildren(h('div', { class: 'empty' }, items.error || 'Falha na análise.'));
    const sel = new Set(items.filter((i) => i.on && i.bytes > 0 && (S.admin || !i.admin)).map((i) => i.id));
    const total = h('div', { class: 'grow' });
    const btn = h('button', { class: 'btn' }, 'Limpar selecionados');
    const upd = () => {
      const sum = items.filter((i) => sel.has(i.id)).reduce((a, i) => a + i.bytes, 0);
      total.replaceChildren(h('div', { class: 't' }, `${size(sum)} selecionados`), h('div', { class: 'muted small' }, 'Arquivos em uso são pulados automaticamente.'));
      btn.disabled = sel.size === 0;
    };
    btn.onclick = async () => {
      if (sel.has('bin') && !(await confirmBox('Esvaziar a lixeira', 'Os arquivos da lixeira serão apagados em definitivo.', 'Esvaziar', true))) return;
      btn.disabled = true; btn.textContent = 'Limpando…';
      const r = await api.cleanRun([...sel]);
      toast(r.ok ? `${size(r.freed)} liberados.` : r.error, !r.ok);
      draw();
    };
    root.replaceChildren(
      h('div', { class: 'card row' }, total, btn),
      h('div', { class: 'group-title' }, 'Categorias'),
      h('div', { class: 'list' }, items.map((i) => {
        const locked = i.admin && !S.admin;
        return h('label', { class: 'item' },
          h('input', { type: 'checkbox', checked: sel.has(i.id), disabled: locked || i.bytes === 0, onchange: (e) => { e.target.checked ? sel.add(i.id) : sel.delete(i.id); upd(); } }),
          h('div', { class: 'grow' }, h('div', { class: 't' }, i.label), h('div', { class: 'd' }, i.hint)),
          locked && h('span', { class: 'badge' }, 'administrador'),
          h('span', { class: 'mono' }, size(i.bytes)));
      })));
    upd();
  };
  await draw();
}

// ======================= Inicialização =======================
async function pageInicializacao(root, token) {
  root.append(loading('Listando programas de inicialização…'));
  const draw = async () => {
    const items = await api.startupList();
    if (S.token !== token) return;
    if (!Array.isArray(items) || !items.length) return root.replaceChildren(h('div', { class: 'empty' }, 'Nenhum programa registrado para iniciar com o Windows.'));
    root.replaceChildren(h('div', { class: 'list' }, items.map((i) => {
      const locked = i.hive === 'HKLM' && !S.admin;
      const sw = h('button', {
        class: `switch${i.enabled ? ' on' : ''}`, role: 'switch', 'aria-checked': String(i.enabled), 'aria-label': i.name, disabled: locked, title: locked ? 'Requer administrador' : '',
        onclick: async () => { sw.classList.add('busy'); const r = await api.startupToggle(i.hive, i.name, !i.enabled); if (!r.ok) toast(r.error, true); draw(); },
      });
      return h('div', { class: 'item' },
        h('div', { class: 'grow' }, h('div', { class: 't' }, i.name), h('div', { class: 'd mono clip', title: i.command }, i.command),
          h('div', { class: 'tags' }, h('span', { class: 'badge' }, i.hive === 'HKLM' ? 'todos os usuários' : 'este usuário'))),
        sw);
    })),
    h('p', { class: 'muted small' }, 'Desativar aqui equivale à aba "Aplicativos de inicialização" do Gerenciador de Tarefas: a entrada continua existindo e pode ser religada.'));
    root.lastChild.style.marginTop = '14px';
  };
  await draw();
}

// ======================= Apps do Windows =======================
async function pageApps(root, token) {
  root.append(loading('Listando aplicativos instalados…'));
  const draw = async () => {
    const items = await api.appxList();
    if (S.token !== token) return;
    if (!Array.isArray(items)) return root.replaceChildren(h('div', { class: 'empty' }, items.error || 'Falha ao listar.'));
    const sel = new Set();
    const btn = h('button', { class: 'btn danger', disabled: true }, 'Remover selecionados');
    const info = h('div', { class: 'grow muted' });
    const upd = () => { btn.disabled = sel.size === 0; info.textContent = `${sel.size} selecionado(s) de ${items.length}. A remoção vale para o seu usuário; todos podem ser reinstalados pela Microsoft Store.`; };
    const rows = [];
    const row = (a) => {
      const cb = h('input', { type: 'checkbox', onchange: (e) => { e.target.checked ? sel.add(a.full) : sel.delete(a.full); upd(); } });
      rows.push({ a, cb });
      return h('label', { class: 'item' }, cb,
        h('div', { class: 'grow' }, h('div', { class: 't' }, a.name), a.caution && h('div', { class: 'd' }, a.caution)),
        a.suggested && h('span', { class: 'badge accent' }, 'dispensável'), a.caution && h('span', { class: 'badge warn' }, 'cuidado'));
    };
    btn.onclick = async () => {
      if (!(await confirmBox('Remover aplicativos', `Remover ${sel.size} aplicativo(s) do seu usuário?`, 'Remover', true))) return;
      btn.disabled = true; btn.textContent = 'Removendo…';
      const res = await api.appxRemove([...sel]);
      const bad = Array.isArray(res) ? res.filter((r) => !r.ok) : [];
      toast(Array.isArray(res) ? `${res.length - bad.length} removido(s).${bad.length ? ` ${bad.length} falharam: ${bad[0].error}` : ''}` : res.error, bad.length > 0 || !Array.isArray(res));
      draw();
    };
    const sug = items.filter((a) => a.suggested);
    const rest = items.filter((a) => !a.suggested);
    root.replaceChildren(
      h('div', { class: 'card row' }, info,
        h('button', { class: 'btn ghost', disabled: !sug.length, onclick: () => { rows.forEach(({ a, cb }) => { if (a.suggested) { cb.checked = true; sel.add(a.full); } }); upd(); } }, 'Marcar dispensáveis'), btn),
      sug.length ? h('div', { class: 'group-title' }, 'Pré-instalados dispensáveis') : null,
      sug.length ? h('div', { class: 'list' }, sug.map(row)) : null,
      h('div', { class: 'group-title' }, 'Outros aplicativos da Store'),
      rest.length ? h('div', { class: 'list' }, rest.map(row)) : h('div', { class: 'empty' }, 'Nada além dos componentes do sistema.'));
    upd();
  };
  await draw();
}

// ======================= Apps essenciais =======================
const installState = new Map();
let progressBound = false;

async function pageEssenciais(root, token) {
  const apps = await api.essentials();
  if (S.token !== token) return;
  const status = new Map();
  if (!progressBound) {
    progressBound = true;
    api.onInstallProgress(({ id, line }) => { const el = document.querySelector(`[data-progress="${CSS.escape(id)}"]`); if (el) el.textContent = line; });
  }
  const groups = [...new Set(apps.map((a) => a.group))];
  root.replaceChildren(...groups.flatMap((g) => [
    h('div', { class: 'group-title' }, g),
    h('div', { class: 'list' }, apps.filter((a) => a.group === g).map((a) => {
      const line = h('div', { class: 'd mono clip', 'data-progress': a.id }, a.id);
      status.set(a.id, line);
      const done = installState.get(a.id);
      const btn = h('button', { class: 'btn ghost small', disabled: done === 'busy' || done === 'ok' }, done === 'ok' ? 'Instalado' : done === 'busy' ? 'Instalando…' : 'Instalar');
      btn.onclick = async () => {
        installState.set(a.id, 'busy'); btn.disabled = true; btn.textContent = 'Instalando…';
        const r = await api.installApp(a.id);
        installState.set(a.id, r.ok ? 'ok' : 'fail');
        btn.textContent = r.ok ? 'Instalado' : 'Tentar de novo'; btn.disabled = r.ok;
        const el = document.querySelector(`[data-progress="${CSS.escape(a.id)}"]`);
        if (el) el.textContent = r.ok ? (r.already ? 'Já estava instalado e atualizado.' : 'Instalação concluída.') : r.error;
        if (!r.ok) toast(`${a.name}: ${r.error}`, true);
      };
      return h('div', { class: 'item' }, h('div', { class: 'grow' }, h('div', { class: 't' }, a.name), line), btn);
    })),
  ]), h('p', { class: 'muted small' }, 'Instalações feitas pelo winget, a partir do repositório oficial da Microsoft, em modo silencioso.'));
  root.lastChild.style.marginTop = '14px';
}

// ======================= Drivers =======================
const ageBadge = (m) => (m == null ? h('span', { class: 'badge' }, 'sem data') : m >= 12 ? h('span', { class: 'badge warn' }, `${m} meses`) : h('span', { class: 'badge ok' }, m < 1 ? 'recente' : `${m} ${m === 1 ? 'mês' : 'meses'}`));

async function pageDrivers(root, token) {
  root.append(loading('Lendo drivers instalados (pode levar alguns segundos)…'));
  const d = await api.drivers();
  if (S.token !== token) return;
  if (d.error) return root.replaceChildren(h('div', { class: 'empty' }, d.error));
  root.replaceChildren(
    h('div', { class: 'group-title' }, 'Vídeo'),
    h('div', { class: 'list' }, d.gpus.map((g) => h('div', { class: 'item' },
      h('div', { class: 'grow' }, h('div', { class: 't' }, g.name), h('div', { class: 'd mono' }, `${g.friendly ? `${g.friendly} · ` : ''}${g.version || '?'} · ${g.date || 'sem data'}`)),
      ageBadge(g.months),
      g.url && h('button', { class: 'btn ghost small', onclick: () => api.open(g.url) }, 'Página oficial')))),
    h('div', { class: 'group-title' }, 'Chipset, rede, áudio e armazenamento'),
    d.others.length ? h('div', { class: 'list' }, d.others.map((o) => h('div', { class: 'item' },
      h('div', { class: 'grow' }, h('div', { class: 't' }, o.name), h('div', { class: 'd mono' }, `${o.vendor} · ${o.version || '?'} · ${o.date || 'sem data'}`)),
      h('span', { class: 'badge' }, o.cls), ageBadge(o.months)))) : h('div', { class: 'empty' }, 'Só drivers genéricos da Microsoft encontrados.'),
    h('p', { class: 'muted small' }, 'A idade é a data declarada pelo próprio driver; "antigo" não significa que exista versão mais nova. O app não baixa drivers: abra a página do fabricante e instale o pacote oficial.'));
  root.lastChild.style.marginTop = '14px';
}

// ======================= Formatação =======================
function pageFormatacao(root) {
  const user = h('input', { type: 'text', value: 'Jogador', maxLength: 20 });
  const kb = h('select', null, h('option', { value: 'abnt2' }, 'Português (ABNT2)'), h('option', { value: 'us-intl' }, 'EUA Internacional'));
  const local = h('input', { type: 'checkbox', checked: true });
  const priv = h('input', { type: 'checkbox', checked: true });
  root.append(h('div', { class: 'grid g2' },
    h('div', { class: 'card' }, h('h3', null, 'Passo a passo'),
      h('ol', { class: 'steps' },
        h('li', null, h('div', null, 'Faça backup do que importa. A instalação limpa apaga a unidade escolhida.')),
        h('li', null, h('div', null, 'Baixe a ferramenta oficial da Microsoft e crie o pendrive (8 GB ou mais). ',
          h('button', { class: 'btn ghost small', onclick: () => api.open('https://www.microsoft.com/pt-br/software-download/windows11') }, 'Windows 11'), ' ',
          h('button', { class: 'btn ghost small', onclick: () => api.open('https://www.microsoft.com/pt-br/software-download/windows10') }, 'Windows 10'))),
        h('li', null, h('div', null, 'Gere o arquivo de resposta ao lado e copie para a raiz do pendrive com o nome autounattend.xml.')),
        h('li', null, h('div', null, 'Inicie pelo pendrive, escolha o disco manualmente e deixe o instalador seguir sozinho.')),
        h('li', null, h('div', null, 'No primeiro boot, instale o driver de vídeo e o chipset, abra o NitroTune e aplique um perfil.')))),
    h('div', { class: 'card stack' }, h('h3', null, 'Arquivo de resposta'),
      h('label', { class: 'field' }, 'Nome da conta local', user),
      h('label', { class: 'field' }, 'Teclado', kb),
      h('label', { class: 'check' }, local, 'Criar conta local e pular a conta Microsoft'),
      h('label', { class: 'check' }, priv, 'Recusar as opções de coleta de dados da instalação'),
      h('button', { class: 'btn', onclick: async () => {
        const r = await api.saveUnattend({ user: user.value.trim(), keyboard: kb.value, localAccount: local.checked, privacy: priv.checked });
        if (r.ok) toast(`Salvo em ${r.path}`); else if (!r.cancelled) toast(r.error, true);
      } }, 'Gerar autounattend.xml'),
      h('p', { class: 'muted small' }, 'O arquivo só automatiza idioma, teclado e a primeira conta (sem senha — defina uma depois). Ele não particiona nem apaga discos: essa etapa continua sendo sua.'))));
}

// ======================= Navegação =======================
const PAGES = [
  { id: 'painel', name: 'Painel', sub: 'Uso em tempo real e resumo do computador', render: pagePainel },
  { id: 'otimizacoes', name: 'Otimizações', sub: 'Catálogo de ajustes: cada um mostra o que muda e pode ser revertido', render: pageOtimizacoes },
  { id: 'perfis', name: 'Perfis', sub: 'Conjuntos prontos de ajustes, do conservador ao agressivo', render: pagePerfis },
  { id: 'bios', name: 'BIOS', sub: 'O que dá para verificar pelo Windows e o que conferir no firmware', render: pageBios },
  { sep: 'Sistema' },
  { id: 'limpeza', name: 'Limpeza', sub: 'Temporários, caches e lixeira', render: pageLimpeza },
  { id: 'inicializacao', name: 'Inicialização', sub: 'Programas que abrem junto com o Windows', render: pageInicializacao },
  { id: 'apps', name: 'Apps do Windows', sub: 'Aplicativos pré-instalados da Microsoft Store', render: pageApps },
  { sep: 'Instalar' },
  { id: 'essenciais', name: 'Apps essenciais', sub: 'Lojas, dependências e ferramentas de monitoramento', render: pageEssenciais },
  { id: 'drivers', name: 'Drivers', sub: 'Versão e idade dos drivers instalados', render: pageDrivers },
  { id: 'formatacao', name: 'Formatação', sub: 'Assistente para uma instalação limpa do Windows', render: pageFormatacao },
];

function go(id) {
  const p = PAGES.find((x) => x.id === id);
  if (!p) return;
  clearInterval(S.timer);
  S.timer = null;
  S.page = id;
  const token = ++S.token;
  document.querySelectorAll('#nav button').forEach((b) => b.classList.toggle('on', b.dataset.id === id));
  $('#page-title').textContent = p.name;
  $('#page-sub').textContent = p.sub;
  const root = $('#page');
  root.replaceChildren();
  root.scrollTop = 0;
  Promise.resolve(p.render(root, token)).catch((err) => { window.__errors.push(String(err)); if (S.token === token) root.replaceChildren(h('div', { class: 'empty' }, `Erro ao abrir a página: ${err.message || err}`)); });
}
window.__go = go;

async function boot() {
  $('#nav').append(...PAGES.map((p) => (p.sep ? h('div', { class: 'sep' }, p.sep) : h('button', { 'data-id': p.id, onclick: () => go(p.id) }, p.name))));
  S.admin = (await api.isAdmin()) === true;
  const badge = $('#admin-badge');
  badge.textContent = S.admin ? 'Administrador' : 'Usuário padrão';
  badge.className = `badge ${S.admin ? 'ok' : 'warn'}`;
  const el = $('#elevate');
  el.hidden = S.admin;
  el.onclick = elevate;
  go('painel');
}
boot();
