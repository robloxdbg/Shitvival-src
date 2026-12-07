// Renders refs/u<id>.json with the native renderer (native/native.html on the running service) and scores it against
// Roblox's own PNG, the same metric as tools/score-refs.js.
//   node tools/native-shot.js <id> [Avatar|AvatarHeadshot] [extra query, e.g. "lamp0=1,1,1&ambient=0.2,0.2,0.2"]
// Writes refs/native/<type>_<id>.png. Prints the score; NATIVE_JSON=1 prints it as JSON (for fitting tools).
const fs = require('fs'), path = require('path'); const { chromium } = require('playwright'); const { PNG } = require('pngjs');
const B = 'http://127.0.0.1:5098', REFS = path.join(__dirname, '..', 'refs');
function score(a, b) {
  let i = 0, u = 0, d = 0;
  for (let k = 0; k < a.width * a.height; k++) {
    const A = a.data[k * 4 + 3] > 128, Bv = b.data[k * 4 + 3] > 128;
    if (A && Bv) { i++; for (let c = 0; c < 3; c++) d += Math.abs(a.data[k * 4 + c] - b.data[k * 4 + c]); }
    if (A || Bv) u++;
  }
  return { iou: i / u, colour: 1 - d / (i * 765), score: 0.5 * i / u + 0.5 * (1 - d / (i * 765)) };
}
async function shot(page, id, type, extra) {
  let description = JSON.parse(fs.readFileSync(path.join(REFS, `u${id}.json`)));
  if (type === 'AvatarHeadshot') description = { ...description, assets: description.assets.filter(a => ![19, 51].includes(a.assetType.id)) };
  // same export the service draws: R15 full-body shots are posed and dollied back (server.js build2d)
  const posed = type === 'Avatar' && description.playerAvatarType === 'R15';
  const { hash } = await (await fetch(B + '/v1/avatar-3d', { method: 'POST', body: JSON.stringify({ description, posed }) })).json();
  if (posed && !/dolly=/.test(extra)) extra = 'dolly=1.0' + (extra ? '&' + extra : ''); // native draws the posed export at its own camera distance
  const ref = PNG.sync.read(fs.readFileSync(path.join(REFS, (type === 'AvatarHeadshot' ? 'h' : 'u') + id + '.png')));
  const hbFile = path.join(__dirname, '..', 'out', 'index', hash + '.headbox');
  const hb = fs.existsSync(hbFile) ? '&hb=' + fs.readFileSync(hbFile, 'utf8') : '';
  const url = await page.evaluate(q => window.renderNative(q), `m=${hash}&type=${type}&s=${ref.width}${hb}${extra ? '&' + extra : ''}`);
  const png = Buffer.from(url.slice(url.indexOf(',') + 1), 'base64');
  fs.mkdirSync(path.join(REFS, 'native'), { recursive: true }); fs.writeFileSync(path.join(REFS, 'native', `${type}_${id}.png`), png);
  return score(PNG.sync.read(png), ref);
}
module.exports = { shot, score };
if (require.main === module) (async () => {
  const [id, type = 'Avatar', extra = ''] = process.argv.slice(2);
  const browser = await chromium.launch({ args: ['--enable-webgl', '--ignore-gpu-blocklist'] }); const page = await browser.newPage();
  page.on('console', m => m.type() === 'error' && console.error('[page]', m.text()));
  await page.goto(B + '/native'); await page.waitForFunction('window.__ready || window.__error', null, { timeout: 30000 });
  const err = await page.evaluate('window.__error'); if (err) throw new Error(err);
  const s = await shot(page, id, type, extra);
  console.log(process.env.NATIVE_JSON ? JSON.stringify(s) : `${type} ${id} iou ${s.iou.toFixed(4)} colour ${s.colour.toFixed(4)} score ${s.score.toFixed(4)}`);
  await browser.close();
})().catch(e => { console.error(e.message); process.exit(1); });
