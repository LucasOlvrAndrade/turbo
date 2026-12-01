// Recorta o fundo branco da imagem da turbina e gera:
//   src/renderer/turbine.png  (logo, fundo transparente, aparada)
//   build/icon.png            (ícone 512x512)
// Uso: npx electron build/make-icon.js [caminho-da-imagem]
const { app, BrowserWindow } = require('electron');
const fs = require('node:fs');
const path = require('node:path');

const root = path.join(__dirname, '..');
const srcFile = process.argv.slice(2).find((a) => /\.(webp|png|jpe?g)$/i.test(a)) || path.join(root, 'turbo-62936179.webp');
const mime = { '.webp': 'image/webp', '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg' }[path.extname(srcFile).toLowerCase()];
const dataUrl = `data:${mime};base64,${fs.readFileSync(srcFile).toString('base64')}`;

// Roda dentro da página: preenche a partir das bordas tudo que é quase branco,
// preservando os brilhos brancos internos da peça.
async function cut(url) {
  const img = new Image();
  img.src = url;
  await img.decode();
  const w = img.naturalWidth;
  const h = img.naturalHeight;
  const c = document.createElement('canvas');
  c.width = w; c.height = h;
  const g = c.getContext('2d');
  g.drawImage(img, 0, 0);
  const d = g.getImageData(0, 0, w, h);
  const px = d.data;
  const light = (i) => Math.min(px[i * 4], px[i * 4 + 1], px[i * 4 + 2]);
  const seen = new Uint8Array(w * h);
  const stack = [];
  for (let x = 0; x < w; x++) { stack.push(x, x + (h - 1) * w); }
  for (let y = 0; y < h; y++) { stack.push(y * w, y * w + w - 1); }
  while (stack.length) {
    const i = stack.pop();
    if (seen[i] || light(i) < 238) continue;
    seen[i] = 1;
    px[i * 4 + 3] = 0;
    const x = i % w;
    if (x > 0) stack.push(i - 1);
    if (x < w - 1) stack.push(i + 1);
    if (i >= w) stack.push(i - w);
    if (i < w * (h - 1)) stack.push(i + w);
  }
  // suaviza a borda: pixels claros vizinhos do recorte ficam semitransparentes
  let x0 = w, y0 = h, x1 = 0, y1 = 0;
  for (let i = 0; i < w * h; i++) {
    if (seen[i]) continue;
    const x = i % w;
    const y = (i / w) | 0;
    const edge = (x > 0 && seen[i - 1]) || (x < w - 1 && seen[i + 1]) || (y > 0 && seen[i - w]) || (y < h - 1 && seen[i + w]);
    if (edge && light(i) > 170) px[i * 4 + 3] = Math.round(255 * (1 - (light(i) - 170) / 85));
    if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
  }
  g.putImageData(d, 0, 0);
  const tw = x1 - x0 + 1;
  const th = y1 - y0 + 1;
  const logo = document.createElement('canvas');
  logo.width = tw; logo.height = th;
  logo.getContext('2d').drawImage(c, x0, y0, tw, th, 0, 0, tw, th);
  const icon = document.createElement('canvas');
  icon.width = 512; icon.height = 512;
  const s = 480 / Math.max(tw, th);
  const ig = icon.getContext('2d');
  ig.imageSmoothingQuality = 'high';
  ig.drawImage(logo, (512 - tw * s) / 2, (512 - th * s) / 2, tw * s, th * s);
  return { logo: logo.toDataURL('image/png'), icon: icon.toDataURL('image/png'), size: [tw, th] };
}

app.disableHardwareAcceleration();
app.whenReady().then(async () => {
  const win = new BrowserWindow({ show: false, webPreferences: { offscreen: true } });
  await win.loadURL('data:text/html,<html><body></body></html>');
  const r = await win.webContents.executeJavaScript(`(${cut.toString()})(${JSON.stringify(dataUrl)})`);
  const save = (file, url) => fs.writeFileSync(file, Buffer.from(url.split(',')[1], 'base64'));
  save(path.join(root, 'src', 'renderer', 'turbine.png'), r.logo);
  save(path.join(__dirname, 'icon.png'), r.icon);
  console.log('ok', r.size);
  app.exit(0);
});
