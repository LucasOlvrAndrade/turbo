const { app, BrowserWindow, ipcMain, shell, dialog } = require('electron');
const path = require('node:path');
const fs = require('node:fs');
const tweaks = require('./core/tweaks');
const sys = require('./core/system');
const tools = require('./core/tools');

const SMOKE = process.argv.includes('--smoke');
let win;

const ALLOWED_HOSTS = ['www.nvidia.com', 'www.amd.com', 'www.intel.com.br', 'www.microsoft.com', 'support.microsoft.com'];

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

app.whenReady().then(() => {
  tweaks.init(app.getPath('userData'));

  handle('sys:info', (force) => sys.info(force));
  handle('sys:metrics', () => sys.metrics());
  handle('sys:isAdmin', () => sys.isAdmin());
  handle('sys:elevate', async () => {
    const r = await sys.elevate(process.execPath, process.argv.slice(1).filter((a) => a !== '--smoke'));
    if (r.ok) setTimeout(() => app.quit(), 300);
    return r;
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
  handle('drivers:list', () => tools.drivers());

  handle('unattend:save', async (opts) => {
    const r = tools.unattend(opts || {});
    if (!r.ok) return r;
    const { canceled, filePath } = await dialog.showSaveDialog(win, { title: 'Salvar arquivo de resposta', defaultPath: 'autounattend.xml', filters: [{ name: 'XML', extensions: ['xml'] }] });
    if (canceled || !filePath) return { ok: false, cancelled: true };
    await fs.promises.writeFile(filePath, r.content, 'utf8');
    return { ok: true, path: filePath };
  });

  handle('open:external', (url) => {
    const u = new URL(String(url));
    if (u.protocol !== 'https:' || !ALLOWED_HOSTS.includes(u.hostname)) return { ok: false, error: 'Link não permitido' };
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
    out.drivers = drv.error ? drv : { gpus: drv.gpus.length, others: drv.others.length };
    out.unattend = tools.unattend({ user: 'Jogador', keyboard: 'abnt2', localAccount: true, privacy: true }).ok;
    if (shotDir) {
      // Fora da área visível: a janela de teste não deve receber cliques do usuário.
      win.setBounds({ x: -4000, y: -4000, width: 1240, height: 800 });
      win.setSkipTaskbar(true);
      win.showInactive();
      for (const page of (process.env.TURBO_SHOT_PAGES || 'painel').split(',')) {
        await win.webContents.executeJavaScript(`window.__go(${JSON.stringify(page)})`);
        await new Promise((r) => setTimeout(r, Number(process.env.TURBO_SHOT_WAIT) || 6000));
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
