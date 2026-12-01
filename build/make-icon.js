// Gera build/icon.png (512x512) a partir de src/renderer/turbine.svg.
// Uso: npx electron build/make-icon.js
const { app, BrowserWindow } = require('electron');
const fs = require('node:fs');
const path = require('node:path');

const svg = fs.readFileSync(path.join(__dirname, '..', 'src', 'renderer', 'turbine.svg'), 'utf8');
const html = `<html><body style="margin:0;background:transparent;overflow:hidden;display:grid;place-items:center;width:512px;height:512px"><img style="width:480px" src="data:image/svg+xml;base64,${Buffer.from(svg).toString('base64')}"></body></html>`;

app.disableHardwareAcceleration();
app.whenReady().then(async () => {
  const win = new BrowserWindow({ width: 512, height: 512, show: false, frame: false, transparent: true, useContentSize: true, webPreferences: { offscreen: true } });
  await win.loadURL('data:text/html;charset=utf-8,' + encodeURIComponent(html));
  await new Promise((r) => setTimeout(r, 1000));
  const img = await win.webContents.capturePage();
  fs.writeFileSync(path.join(__dirname, 'icon.png'), img.resize({ width: 512, height: 512 }).toPNG());
  console.log('icon', img.getSize());
  app.exit(0);
});
