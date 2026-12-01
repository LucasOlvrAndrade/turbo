const { app, BrowserWindow, ipcMain, shell, dialog } = require('electron');
const path = require('node:path');
const fs = require('node:fs');
const tweaks = require('./core/tweaks');
const sys = require('./core/system');
const tools = require('./core/tools');
const sources = require('./core/sources');
const os = require('node:os');

const SMOKE = process.argv.includes('--smoke');
let win;

// Preferências simples em %APPDATA%\turbo\settings.json
let settings = { alwaysAdmin: false };
const settingsFile = () => path.join(app.getPath('userData'), 'settings.json');
function loadSettings() {
  try { settings = { ...settings, ...JSON.parse(fs.readFileSync(settingsFile(), 'utf8')) }; } catch { /* primeira execução */ }
}
function saveSettings() {
  fs.mkdirSync(app.getPath('userData'), { recursive: true });
  fs.writeFileSync(settingsFile(), JSON.stringify(settings, null, 2));
}
const relaunchArgs = () => process.argv.slice(1).filter((a) => a !== '--smoke');

const ALLOWED_HOSTS = /(^|\.)(nvidia\.com|amd\.com|intel\.com|intel\.com\.br|lenovo\.com|dell\.com|hp\.com|asus\.com|gigabyte\.com|msi\.com|asrock\.com|acer\.com|realtek\.com|logitechg\.com|razer\.com|steelseries\.com|corsair\.com)$/i;

function createWindow() {
  win = new BrowserWindow({
    width: 1240, height: 800, minWidth: 980, minHeight: 640,
    backgroundColor: '#0d0f12', autoHideMenuBar: true, show: !SMOKE,
    webPreferences: { preload: path.join(__dirname, 'preload.js'), contextIsolation: true, nodeIntegration: false, sandbox: true },
  });
  win.loadFile(path.join(__dirname, 'renderer', 'index.html'));
  win.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  win.webContents.on('will-navigate', (e) => e.preventDefault());
  if (SMOKE) win.webContents.once('did-finish-load', smoke);
}

function handle(channel, fn) {
  ipcMain.handle(channel, async (_e, ...args) => {
    try {
      return await fn(...args);
    } catch (err) {
      return { ok: false, error: String(err && err.message ? err.message : err) };
    }
  });
}

app.whenReady().then(async () => {
  loadSettings();
  // "Sempre abrir como administrador": pede elevação antes de mostrar a janela.
  // Se o pedido do Windows for recusado, o app abre normalmente como usuário padrão.
  if (!SMOKE && settings.alwaysAdmin && !(await sys.isAdmin())) {
    const r = await sys.elevate(process.execPath, relaunchArgs());
    if (r.ok) { app.quit(); return; }
  }
  tweaks.init(app.getPath('userData'));
  sources.init(path.join(app.getPath('userData'), 'driver-cache'));

  handle('sys:info', (force) => sys.info(force));
  handle('sys:metrics', () => sys.metrics());
  handle('sys:isAdmin', () => sys.isAdmin());
  handle('sys:elevate', async () => {
    const r = await sys.elevate(process.execPath, relaunchArgs());
    if (r.ok) setTimeout(() => app.quit(), 300);
    return r;
  });
  handle('settings:get', () => settings);
  handle('settings:set', (patch) => {
    if (patch && typeof patch.alwaysAdmin === 'boolean') settings.alwaysAdmin = patch.alwaysAdmin;
    saveSettings();
    return settings;
  });
  handle('sys:restorePoint', () => sys.restorePoint());
  handle('sys:firmware', () => sys.firmware());
  handle('sys:openRestore', async () => ({ ok: (await sys.openSystemRestore()).ok }));
  handle('sys:rebootFirmware', async () => {
    const { response } = await dialog.showMessageBox(win, {
      type: 'warning', buttons: ['Cancelar', 'Reiniciar agora'], defaultId: 0, cancelId: 0,
      title: 'Reiniciar para a BIOS', message: 'O computador vai reiniciar em 5 segundos e abrir a configuração de firmware.',
      detail: 'Salve seu trabalho antes de continuar.',
    });
    if (response !== 1) return { ok: false, cancelled: true };
    const r = await sys.rebootToFirmware();
    return r.ok ? { ok: true } : { ok: false, error: 'O Windows recusou (precisa de administrador e de firmware UEFI).' };
  });

  handle('tweaks:list', () => tweaks.list());
  handle('tweaks:apply', (id) => tweaks.apply(String(id)));
  handle('tweaks:revert', (id) => tweaks.revert(String(id)));

  handle('clean:scan', () => tools.cleanScan());
  handle('clean:run', (ids) => tools.cleanRun(Array.isArray(ids) ? ids.map(String) : []));
  handle('startup:list', () => tools.startupList());
  handle('startup:toggle', (hive, name, enabled) => tools.startupToggle(String(hive), String(name), Boolean(enabled)));
  handle('appx:list', () => tools.appxList());
  handle('appx:remove', (fulls) => tools.appxRemove(Array.isArray(fulls) ? fulls.map(String) : []));
  handle('apps:list', () => tools.ESSENTIALS);
  handle('apps:install', (id) => tools.wingetInstall(String(id), (line) => win && win.webContents.send('apps:progress', { id, line })));
  let inventory = null;
  handle('drivers:list', async () => { inventory = await tools.drivers(); return inventory; });
  handle('drivers:search', async () => {
    if (!inventory || inventory.error) inventory = await tools.drivers();
    if (inventory.error) return { ok: false, error: inventory.error };
    return sources.search(inventory, Number(os.release().split('.')[2]) || 0);
  });

  handle('open:external', (url) => {
    const u = new URL(String(url));
    if (u.protocol !== 'https:' || !ALLOWED_HOSTS.test(u.hostname)) return { ok: false, error: 'Link não permitido' };
    shell.openExternal(u.toString());
    return { ok: true };
  });

  createWindow();
});

app.on('window-all-closed', () => app.quit());

// Teste de fumaça: só leitura. Não aplica nenhum ajuste.
async function smoke() {
  const out = {};
  try {
    const shotDir = process.env.TURBO_SHOT_DIR;
    const list = await tweaks.list();
    out.tweaks = list.tweaks.length;
    out.active = list.tweaks.filter((t) => t.active).map((t) => t.id);
    out.admin = await sys.isAdmin();
    const info = await sys.info();
    out.info = info.error ? info : { cpu: info.cpu, gpus: info.gpus.length, ram: info.ram.length, board: info.board };
    out.metrics = await sys.metrics();
    out.firmware = (await sys.firmware()).checks?.map((c) => `${c.id}:${c.state}`);
    out.startup = (await tools.startupList()).length;
    out.clean = (await tools.cleanScan()).map((c) => `${c.id}:${Math.round(c.bytes / 1048576)}MB`);
    out.appx = (await tools.appxList()).length;
    const drv = await tools.drivers();
    out.drivers = drv.error ? drv : { ...drv.summary, groups: drv.groups.map((g) => `${g.id}:${g.devices.length}`), flagged: drv.groups.flatMap((g) => g.devices).filter((d) => d.status !== 'ok').map((d) => `${d.status}: ${d.name}`) };
    if (process.env.TURBO_SMOKE_SEARCH && !drv.error) {
      const s = await sources.search(drv, Number(os.release().split('.')[2]) || 0);
      const all = drv.groups.flatMap((g) => g.devices);
      out.search = { notes: s.notes, extras: s.extras.map((e) => e.title), found: all.map((d) => `${d.status} | ${d.name} | ${s.names[d.id] ? `${s.names[d.id].vendor} ${s.names[d.id].device}` : '-'} => ${(s.found[d.id] || []).map((x) => `[${x.kind}${x.newer ? ' NOVO' : ''}] ${x.provider}: ${x.title} ${x.version || ''} ${x.date || ''}`).join(' || ') || 'nada'}`) };
    }
    if (shotDir) {
      // Fora da área visível: a janela de teste não deve receber cliques do usuário.
      win.setBounds({ x: -4000, y: -4000, width: 1240, height: 800 });
      win.setSkipTaskbar(true);
      win.showInactive();
      for (const page of (process.env.TURBO_SHOT_PAGES || 'painel').split(',')) {
        await win.webContents.executeJavaScript(`window.__go(${JSON.stringify(page)})`);
        await new Promise((r) => setTimeout(r, Number(process.env.TURBO_SHOT_WAIT) || 6000));
        if (page === 'drivers' && process.env.TURBO_SMOKE_SEARCH) {
          await win.webContents.executeJavaScript("document.querySelector('.spot .btn')?.click()");
          await new Promise((r) => setTimeout(r, 20000));
          await win.webContents.executeJavaScript("document.querySelector('#page').scrollTop = Number(" + (Number(process.env.TURBO_SHOT_SCROLL) || 0) + ')');
          await new Promise((r) => setTimeout(r, 500));
        }
        fs.writeFileSync(path.join(shotDir, `${page}.png`), (await win.webContents.capturePage()).toPNG());
      }
    }
    out.rendererErrors = await win.webContents.executeJavaScript('window.__errors || []');
  } catch (err) {
    out.fatal = String(err && err.stack ? err.stack : err);
  }
  process.stdout.write(`SMOKE ${JSON.stringify(out)}\n`);
  app.exit(out.fatal ? 1 : 0);
}
