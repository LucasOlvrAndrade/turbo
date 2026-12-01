// Testa aplicar/reverter numa chave descartável (HKCU\Software\NitroTuneSelfTest).
// Não toca em nenhum ajuste real do catálogo. Uso: node test/engine.test.js
const os = require('node:os');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert');
const { TWEAKS } = require('../src/core/catalog');
const { ps } = require('../src/core/ps');

const KEY = 'HKCU:\\Software\\NitroTuneSelfTest';
TWEAKS.push({
  id: '__selftest', cat: 'desempenho', title: 't', desc: 'd', risk: 'baixo', admin: false,
  reg: [
    { p: KEY, n: 'Existing', t: 'String', v: 'novo', d: 'padrao' },
    { p: KEY + '\\Sub Key', n: 'Created', t: 'DWord', v: -1 },
    { p: KEY, n: "It's", t: 'DWord', v: 7, d: 1 },
  ],
});
const tweaks = require('../src/core/tweaks');

const read = async (sub, name) => (await ps(`try { (Get-Item -LiteralPath '${KEY}${sub}' -ErrorAction Stop).GetValue('${name.replace(/'/g, "''")}', '<ausente>') } catch { '<sem chave>' }`)).stdout;
const status = async () => (await tweaks.list()).tweaks.find((t) => t.id === '__selftest');

(async () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'nitrotune-test-'));
  tweaks.init(dir);
  try {
    await ps(`New-Item -Path '${KEY}' -Force | Out-Null; New-ItemProperty -LiteralPath '${KEY}' -Name Existing -PropertyType String -Value 'original' -Force | Out-Null`);
    assert.strictEqual((await status()).active, false, 'começa inativo');

    assert.deepStrictEqual(await tweaks.apply('__selftest'), { ok: true });
    assert.strictEqual(await read('', 'Existing'), 'novo');
    assert.strictEqual(await read('\\Sub Key', 'Created'), '-1');
    assert.strictEqual(await read('', "It's"), '7');
    const st = await status();
    assert.strictEqual(st.active, true, 'ativo depois de aplicar');
    assert.ok(st.appliedAt, 'registra a data');
    assert.strictEqual((await tweaks.apply('__selftest')).already, true, 'aplicar de novo não sobrescreve o backup');

    assert.deepStrictEqual(await tweaks.revert('__selftest'), { ok: true });
    assert.strictEqual(await read('', 'Existing'), 'original', 'volta ao valor anterior, não ao padrão');
    assert.strictEqual(await read('\\Sub Key', 'Created'), '<ausente>', 'valor que não existia é removido');
    assert.strictEqual(await read('', "It's"), '<ausente>');
    assert.strictEqual((await status()).active, false);

    // Sem backup salvo (estado perdido), reverter usa o padrão declarado.
    await tweaks.apply('__selftest');
    fs.rmSync(path.join(dir, 'state.json'));
    tweaks.init(dir);
    assert.deepStrictEqual(await tweaks.revert('__selftest'), { ok: true });
    assert.strictEqual(await read('', 'Existing'), 'padrao');
    assert.strictEqual(await read('', "It's"), '1');
    assert.strictEqual(await read('\\Sub Key', 'Created'), '<ausente>');

    assert.strictEqual((await tweaks.apply('nao-existe')).ok, false);
    console.log('OK: aplicar, reverter com backup e reverter para o padrão');
  } finally {
    await ps(`Remove-Item -LiteralPath '${KEY}' -Recurse -Force -ErrorAction SilentlyContinue`);
    fs.rmSync(dir, { recursive: true, force: true });
  }
})().catch((err) => { console.error('FALHOU:', err.message); process.exit(1); });
