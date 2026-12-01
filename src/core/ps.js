// Execução de PowerShell com saída em JSON. Nenhum texto vindo da interface
// entra em um script sem passar por q() (aspas simples escapadas).
const { execFile } = require('node:child_process');

const PRELUDE = [
  "$ProgressPreference='SilentlyContinue'",
  '[Console]::OutputEncoding=[Text.Encoding]::UTF8',
].join(';') + ';';

function ps(script, { timeout = 60000 } = {}) {
  const encoded = Buffer.from(PRELUDE + script, 'utf16le').toString('base64');
  return new Promise((resolve) => {
    execFile(
      'powershell.exe',
      ['-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', encoded],
      { timeout, windowsHide: true, maxBuffer: 32 * 1024 * 1024 },
      (err, stdout, stderr) => {
        resolve({
          ok: !err,
          code: err ? (err.code ?? 1) : 0,
          stdout: String(stdout || '').trim(),
          stderr: cleanErr(String(stderr || '')),
        });
      },
    );
  });
}

// Erros do PowerShell chegam como CLIXML quando a saída é redirecionada.
function cleanErr(s) {
  if (!s.includes('#< CLIXML')) return s.trim();
  const parts = [...s.matchAll(/<S S="Error">([\s\S]*?)<\/S>/g)].map((m) => m[1]);
  return parts.join('').replace(/_x000D__x000A_/g, '\n').replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&amp;/g, '&').trim();
}

async function psJson(script, opts) {
  const r = await ps(script, opts);
  if (!r.stdout) return { ...r, data: null };
  try {
    return { ...r, data: JSON.parse(r.stdout) };
  } catch {
    return { ...r, ok: false, data: null };
  }
}

const q = (s) => `'${String(s).replace(/'/g, "''")}'`;
const arr = (v) => (v == null ? [] : Array.isArray(v) ? v : [v]);

module.exports = { ps, psJson, q, arr };
