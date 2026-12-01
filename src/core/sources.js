// Busca de drivers nas fontes dos próprios fabricantes.
//  1. Catálogo do fabricante do PC (Lenovo): cada pacote declara os IDs de hardware que atende.
//  2. NVIDIA: serviço público de consulta de drivers GeForce.
//  3. Página oficial de download do fabricante do chip (Intel, Realtek, AMD...).
//  4. Base pública de IDs PCI para dar nome a dispositivos que o Windows não reconhece.
// Só consulta e aponta o link oficial; nada é baixado nem instalado aqui.
const fs = require('node:fs');
const path = require('node:path');

const UA = { 'User-Agent': 'Mozilla/5.0 (Windows NT 10.0; Win64; x64)' };
const DAY = 86400000;
let cacheDir = null;
const init = (dir) => { cacheDir = dir; };

async function fetchText(url, ttl = DAY) {
  const file = cacheDir ? path.join(cacheDir, Buffer.from(url).toString('base64url').slice(-120) + '.txt') : null;
  if (file) {
    try {
      const st = fs.statSync(file);
      if (Date.now() - st.mtimeMs < ttl) return fs.readFileSync(file, 'utf8');
    } catch { /* sem cache */ }
  }
  const r = await fetch(url, { headers: UA, redirect: 'follow', signal: AbortSignal.timeout(30000) });
  if (!r.ok) throw new Error(`HTTP ${r.status}`);
  const text = await r.text();
  if (file) {
    try { fs.mkdirSync(cacheDir, { recursive: true }); fs.writeFileSync(file, text); } catch { /* cache é opcional */ }
  }
  return text;
}

async function pool(items, size, fn) {
  const out = new Array(items.length);
  let i = 0;
  await Promise.all(Array.from({ length: Math.min(size, items.length) }, async () => {
    while (i < items.length) {
      const n = i++;
      try { out[n] = await fn(items[n]); } catch { out[n] = null; }
    }
  }));
  return out;
}

const tag = (xml, name) => { const m = new RegExp(`<${name}[^>]*>([\\s\\S]*?)</${name}>`).exec(xml); return m ? m[1].trim() : null; };
const unxml = (s) => String(s || '').replace(/<!\[CDATA\[([\s\S]*?)\]\]>/g, '$1').replace(/&amp;/g, '&').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').trim();

// ---------- base de IDs PCI ----------
let pciDb = null;
async function loadPci() {
  if (pciDb) return pciDb;
  const text = await fetchText('https://pci-ids.ucw.cz/v2.2/pci.ids', 30 * DAY);
  const db = new Map();
  let cur = null;
  for (const line of text.split('\n')) {
    if (!line || line[0] === '#') continue;
    if (line.startsWith('C ')) break; // seção de classes: fim da lista de fabricantes
    if (line[0] !== '\t') {
      cur = { name: line.slice(6).trim(), devs: new Map() };
      db.set(line.slice(0, 4).toUpperCase(), cur);
    } else if (line[1] !== '\t' && cur) {
      cur.devs.set(line.slice(1, 5).toUpperCase(), line.slice(7).trim());
    }
  }
  pciDb = db;
  return db;
}

function pciName(db, id) {
  const m = /^PCI\\VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})/i.exec(id || '');
  if (!m || !db) return null;
  const v = db.get(m[1].toUpperCase());
  if (!v) return null;
  return { vendor: v.name.replace(/ (Corporation|Co\., Ltd\.|Inc\.|Semiconductor.*|Technology.*)$/i, ''), device: v.devs.get(m[2].toUpperCase()) || null };
}

// ---------- catálogo Lenovo ----------
async function lenovo(machineType, build) {
  const order = build >= 22000 ? ['Win11', 'Win10'] : ['Win10', 'Win11'];
  let entries = [];
  let os = null;
  for (const o of order) {
    const xml = await fetchText(`https://download.lenovo.com/catalog/${machineType}_${o}.xml`);
    entries = [...xml.matchAll(/<package>([\s\S]*?)<\/package>/g)].map((m) => ({ location: tag(m[1], 'location'), category: unxml(tag(m[1], 'category')) })).filter((e) => e.location && /^https:\/\/download\.lenovo\.com\//.test(e.location));
    if (entries.length) { os = o; break; }
  }
  const pkgs = await pool(entries, 6, async (e) => {
    const xml = await fetchText(e.location, 7 * DAY);
    const installer = /<Installer>[\s\S]*?<Name>([^<]+)<\/Name>/.exec(xml);
    if (!installer) return null;
    const head = /<Package[^>]*\bversion="([^"]*)"/.exec(xml);
    return {
      title: unxml(tag(tag(xml, 'Title') || '', 'Desc')).replace(/\s*-\s*(10|11)\s*\[64\]\s*$/i, '').replace(/\s*\[64\]\s*$/, ''),
      version: head ? head[1] : null,
      date: tag(xml, 'ReleaseDate'),
      category: e.category,
      pnp: [...xml.matchAll(/<_PnPID>([\s\S]*?)<\/_PnPID>/g)].map((m) => unxml(m[1]).toUpperCase()).filter(Boolean),
      url: e.location.slice(0, e.location.lastIndexOf('/') + 1) + installer[1].trim(),
      mb: Math.round(Number(/<Installer>[\s\S]*?<Size>(\d+)<\/Size>/.exec(xml)?.[1] || 0) / 104857.6) / 10,
    };
  });
  return { os, packages: pkgs.filter(Boolean) };
}

// ---------- NVIDIA ----------
async function nvidia(gpuName, build) {
  const want = gpuName.replace(/nvidia|\(r\)|\(tm\)/gi, '').replace(/\s+/g, ' ').trim().toLowerCase();
  const xml = await fetchText('https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=3', 7 * DAY);
  const list = [...xml.matchAll(/<LookupValue ParentID="(\d+)">\s*<Name>([^<]+)<\/Name>\s*<Value>(\d+)<\/Value>/g)].map((m) => ({ psid: m[1], name: unxml(m[2]).toLowerCase(), pfid: m[3] }));
  // Notebook e desktop têm produtos distintos; prefere o nome exato.
  const hit = list.find((p) => p.name === want) || list.find((p) => p.name === want.replace(/ laptop gpu$/, '')) || list.filter((p) => want.includes(p.name)).sort((a, b) => b.name.length - a.name.length)[0];
  if (!hit) return null;
  const os = build >= 22000 ? 135 : 57;
  const raw = await fetchText(`https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php?func=DriverManualLookup&psid=${hit.psid}&pfid=${hit.pfid}&osID=${os}&languageCode=1046&beta=0&isWHQL=1&dltype=-1&dch=1&upCRD=0&numberOfResults=1`, DAY / 4);
  const info = JSON.parse(raw).IDS?.[0]?.downloadInfo;
  if (!info || !info.DownloadURL) return null;
  return { title: decodeURIComponent(info.Name || 'Driver GeForce'), version: info.Version, date: decodeURIComponent(info.ReleaseDateTime || ''), url: info.DownloadURL, details: info.DetailsURL };
}

// ---------- páginas oficiais por fabricante do chip ----------
const INTEL = 'https://www.intel.com/content/www/us/en/download/';
const PAGES = [
  { maker: /intel/i, cls: 'DISPLAY', name: /arc|iris xe|uhd graphics 7\d\d/i, title: 'Intel Arc & Iris Xe Graphics', url: INTEL + '785597/intel-arc-iris-xe-graphics-windows.html' },
  { maker: /intel/i, cls: 'DISPLAY', name: /(u?hd) graphics 6\d\d|iris plus/i, title: 'Intel 7th–10th Gen Processor Graphics', url: INTEL + '776137/intel-7th-10th-gen-processor-graphics-windows.html' },
  { maker: /intel/i, cls: 'DISPLAY', title: 'Intel Driver & Support Assistant (detecta o driver gráfico certo)', url: 'https://www.intel.com/content/www/us/en/support/detect.html' },
  { maker: /intel/i, cls: 'NET', name: /wi-?fi|wireless|centrino|\bax\d|\bac \d|\bbe\d/i, title: 'Intel Wireless Wi-Fi Drivers', url: INTEL + '19351/intel-wireless-wi-fi-drivers-for-windows-10-and-windows-11.html' },
  { maker: /intel/i, cls: 'NET', title: 'Intel Ethernet Adapter Complete Driver Pack', url: INTEL + '15084/intel-ethernet-adapter-complete-driver-pack.html' },
  { maker: /intel/i, cls: 'BLUETOOTH', title: 'Intel Wireless Bluetooth Drivers', url: INTEL + '18649/intel-wireless-bluetooth-drivers-for-windows-10-and-windows-11.html' },
  { maker: /intel/i, cls: 'MEDIA', name: /display|tela|sst|smart sound/i, title: 'Intel Driver & Support Assistant (áudio de vídeo vem com o driver gráfico)', url: 'https://www.intel.com/content/www/us/en/support/detect.html' },
  { maker: /intel/i, cls: 'SYSTEM', title: 'Intel Chipset INF Utility', url: INTEL + '19347/chipset-inf-utility.html' },
  { maker: /intel/i, title: 'Intel Driver & Support Assistant', url: 'https://www.intel.com/content/www/us/en/support/detect.html' },
  { maker: /realtek/i, cls: 'MEDIA', title: 'Realtek High Definition Audio Codecs', url: 'https://www.realtek.com/Download/List?cate_id=593' },
  { maker: /realtek/i, cls: 'NET', title: 'Realtek PCIe FE / GbE / 2.5G Family Controller', url: 'https://www.realtek.com/Download/List?cate_id=584' },
  { maker: /^amd|advanced micro/i, cls: 'DISPLAY', title: 'AMD Software: Adrenalin Edition', url: 'https://www.amd.com/en/support/download/drivers.html' },
  { maker: /^amd|advanced micro/i, title: 'AMD Chipset Drivers', url: 'https://www.amd.com/en/support/download/drivers.html' },
  { maker: /lenovo/i, title: 'Suporte Lenovo (drivers por modelo)', url: 'https://pcsupport.lenovo.com/' },
  { maker: /nvidia/i, title: 'Drivers NVIDIA', url: 'https://www.nvidia.com/pt-br/drivers/' },
  { maker: /logitech/i, title: 'Logitech G HUB', url: 'https://www.logitechg.com/pt-br/innovation/g-hub.html' },
  { maker: /razer/i, title: 'Razer Synapse', url: 'https://www.razer.com/synapse-4' },
  { maker: /steelseries/i, title: 'SteelSeries GG', url: 'https://steelseries.com/gg' },
  { maker: /corsair/i, title: 'Corsair iCUE', url: 'https://www.corsair.com/us/en/s/downloads' },
];
// Fabricantes de chip que não publicam drivers: só o fabricante do PC ou da placa distribui.
const OEM_ONLY = /qualcomm|atheros|mediatek|broadcom|asmedia|marvell/i;

// Compara versões pontilhadas (31.0.101.2111). Retorna null quando não dá para comparar.
function cmpVer(a, b) {
  const ok = (v) => /^\d+(\.\d+){1,3}$/.test(String(v || ''));
  if (!ok(a) || !ok(b)) return null;
  const x = a.split('.').map(Number);
  const y = b.split('.').map(Number);
  for (let i = 0; i < Math.max(x.length, y.length); i++) {
    if ((x[i] || 0) !== (y[i] || 0)) return (x[i] || 0) > (y[i] || 0) ? 1 : -1;
  }
  return 0;
}

const dateOf = (s) => { const t = Date.parse(s || ''); return Number.isNaN(t) ? null : t; };

async function search(inv, build) {
  const notes = [];
  const devices = inv.groups.flatMap((g) => g.devices);
  const found = {};
  const add = (d, s) => { (found[d.id] = found[d.id] || []).push(s); };

  let pci = null;
  try { pci = await loadPci(); } catch { notes.push('Base de IDs PCI indisponível: dispositivos sem nome ficaram sem identificação.'); }
  const names = {};
  for (const d of devices) {
    const n = pciName(pci, d.id);
    if (n) names[d.id] = n;
  }

  // 1. catálogo do fabricante do PC
  const extras = [];
  const sys = inv.system;
  if (/lenovo/i.test(sys.maker || '') && /^[0-9A-Z]{4}/i.test(sys.rawModel || '')) {
    try {
      const cat = await lenovo(sys.rawModel.slice(0, 4).toUpperCase(), build);
      if (!cat.packages.length) notes.push('A Lenovo não publica catálogo de drivers para este modelo.');
      else if (cat.os === 'Win10' && build >= 22000) notes.push('A Lenovo só publica drivers de Windows 10 para este modelo; eles costumam funcionar no Windows 11.');
      for (const p of cat.packages) {
        const hits = devices.filter((d) => p.pnp.some((id) => String(d.id).toUpperCase().includes(id) || String(d.hwid || '').toUpperCase().includes(id)));
        const src = { kind: 'oem', provider: 'Lenovo', title: p.title, version: p.version, date: p.date, url: p.url, direct: true, mb: p.mb };
        for (const d of hits) {
          const mine = dateOf(d.date);
          const theirs = dateOf(p.date);
          const byVer = cmpVer(p.version, d.version);
          const newer = d.status === 'missing' || d.status === 'generic' ? true : byVer != null ? byVer > 0 : mine && theirs ? theirs > mine + 30 * DAY : null;
          add(d, { ...src, newer, older: newer !== true && byVer != null && byVer < 0 });
        }
        if (!hits.length) extras.push({ ...src, category: p.category });
      }
    } catch (e) { notes.push(`Catálogo da Lenovo não respondeu (${e.message}).`); }
  }

  // 2. NVIDIA
  for (const d of devices.filter((x) => x.cls === 'DISPLAY' && /nvidia/i.test(`${x.maker} ${x.name}`))) {
    try {
      const n = await nvidia(d.name, build);
      if (n) add(d, { kind: 'vendor', provider: 'NVIDIA', title: n.title, version: n.version, date: n.date, url: n.url, direct: true, newer: d.friendly ? Number(n.version) > Number(d.friendly) : null });
    } catch (e) { notes.push(`Serviço de drivers da NVIDIA não respondeu (${e.message}).`); }
  }

  // 3. página oficial do fabricante do chip
  for (const d of devices) {
    const maker = d.maker || names[d.id]?.vendor || '';
    if (found[d.id]?.some((s) => s.kind === 'vendor')) continue;
    const page = PAGES.find((p) => p.maker.test(maker) && (!p.cls || p.cls === d.cls) && (!p.name || p.name.test(d.name)));
    if (page) add(d, { kind: 'page', provider: maker.split(' ')[0], title: page.title, url: page.url, direct: false, newer: null });
    else if (OEM_ONLY.test(maker) && !found[d.id]) {
      add(d, { kind: 'oem-only', provider: sys.supportName || 'fabricante do PC', title: `A ${maker} não distribui drivers ao público: baixe pelo suporte ${sys.supportName ? `da ${sys.supportName}` : 'do fabricante do PC ou da placa-mãe'}.`, url: sys.supportUrl || null, direct: false, newer: null });
    }
  }

  return { ok: true, found, names, extras, notes };
}

module.exports = { init, search };
