// Gera build/icon.png (512x512) a partir do desenho da turbina.
// Uso: npx electron build/make-icon.js
const { app, BrowserWindow } = require('electron');
const fs = require('node:fs');
const path = require('node:path');

const blades = Array.from({ length: 10 }, (_, i) => `<use href="#b" transform="rotate(${i * 36} 50 50)"/>`).join('');
const svg = `<svg xmlns="http://www.w3.org/2000/svg" viewBox="-6 -6 124 124" width="512" height="512">
<defs>
<linearGradient id="m" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#6a6a73"/><stop offset="1" stop-color="#222226"/></linearGradient>
<linearGradient id="h" x1="0" y1="0" x2="1" y2="1"><stop offset="0" stop-color="#ff8a4c"/><stop offset="1" stop-color="#ff3d0a"/></linearGradient>
<path id="b" d="M50 50C56 42 57 32 51 22C47 31 46 41 50 50Z"/>
</defs>
<g transform="translate(3 6)">
<path d="M50 6A44 44 0 1 0 94 50V30h18V8H50Z" fill="url(#m)"/>
<path d="M96 12h14v14H96z" fill="#0b0b0d"/>
<circle cx="50" cy="50" r="33" fill="#0b0b0d" stroke="url(#h)" stroke-width="2.5"/>
<g fill="url(#h)">${blades}</g>
<circle cx="50" cy="50" r="8" fill="#0b0b0d" stroke="#8a8a93" stroke-width="2.5"/>
<circle cx="50" cy="50" r="2.5" fill="#8a8a93"/>
</g></svg>`;

app.disableHardwareAcceleration();
app.whenReady().then(async () => {
  const win = new BrowserWindow({ width: 512, height: 512, show: false, frame: false, transparent: true, useContentSize: true, webPreferences: { offscreen: true } });
  await win.loadURL('data:text/html;charset=utf-8,' + encodeURIComponent(`<html><body style="margin:0;background:transparent;overflow:hidden">${svg}</body></html>`));
  await new Promise((r) => setTimeout(r, 800));
  const img = await win.webContents.capturePage();
  const out = path.join(__dirname, 'icon.png');
  fs.writeFileSync(out, img.resize({ width: 512, height: 512 }).toPNG());
  console.log('icon', img.getSize(), out);
  app.exit(0);
});
