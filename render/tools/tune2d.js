// Hillclimbs the 2D thumbnail camera AND lighting against Roblox's real renders. Score per reference (averaged):
//   0.5 * silhouette IoU (alpha > 128)  +  0.5 * colour similarity (1 - mean |RGB difference| over pixels both cover)
// node tools/tune2d.js <type> <desc.json:ref.png> ...   (START='{...}' to resume; output size = the reference's size)
const { chromium } = require('playwright'); const { PNG } = require('pngjs'); const fs = require('fs');
const B = 'http://127.0.0.1:5098';
const read = buf => PNG.sync.read(buf);
// edge map: Sobel magnitude of luminance (alpha-composited on white), so interior lines (torso edge, face, brim) count
function edges(img) {
  const W = img.width, H = img.height, L = new Float32Array(W * H), E = new Float32Array(W * H);
  for (let i = 0; i < W * H; i++) { const a = img.data[i * 4 + 3] / 255; L[i] = a * (0.3 * img.data[i * 4] + 0.59 * img.data[i * 4 + 1] + 0.11 * img.data[i * 4 + 2]) + (1 - a) * 255; }
  for (let y = 1; y < H - 1; y++) for (let x = 1; x < W - 1; x++) { const g = (dx, dy) => L[(y + dy) * W + x + dx];
    const gx = g(1, -1) + 2 * g(1, 0) + g(1, 1) - g(-1, -1) - 2 * g(-1, 0) - g(-1, 1), gy = g(-1, 1) + 2 * g(0, 1) + g(1, 1) - g(-1, -1) - 2 * g(0, -1) - g(1, -1);
    E[y * W + x] = Math.hypot(gx, gy); }
  return E;
}
function ncc(a, b) { let ma = 0, mb = 0; const n = a.length; for (let i = 0; i < n; i++) { ma += a[i]; mb += b[i]; } ma /= n; mb /= n;
  let num = 0, da = 0, db = 0; for (let i = 0; i < n; i++) { const x = a[i] - ma, y = b[i] - mb; num += x * y; da += x * x; db += y * y; } return num / Math.sqrt(da * db + 1e-9); }
function score1(a, b) {
  if (process.env.EDGE) { // camera fitting: silhouette + interior edge alignment, lighting-independent
    let i = 0, u = 0; for (let k = 0; k < a.width * a.height; k++) { const A = a.data[k * 4 + 3] > 128, Bv = b.data[k * 4 + 3] > 128; if (A && Bv) i++; if (A || Bv) u++; }
    return 0.5 * (i / u) + 0.5 * ncc(edges(a), edges(b));
  }
  let i = 0, u = 0, d = 0;
  for (let k = 0; k < a.width * a.height; k++) {
    const A = a.data[k * 4 + 3] > 128, Bv = b.data[k * 4 + 3] > 128;
    if (A && Bv) { i++; d += Math.abs(a.data[k * 4] - b.data[k * 4]) + Math.abs(a.data[k * 4 + 1] - b.data[k * 4 + 1]) + Math.abs(a.data[k * 4 + 2] - b.data[k * 4 + 2]); }
    if (A || Bv) u++;
  }
  if (process.env.IOU_ONLY) return i / u; // camera fitting: silhouette only
  return 0.5 * (i / u) + 0.5 * (1 - (i ? d / (i * 3 * 255) : 1));
}
(async () => {
  const [type, ...refs] = process.argv.slice(2); const cases = [];
  for (const r of refs) { const [j, png] = r.split(':'); // j = avatar description file, or a 32-hex manifest hash
    const hash = /^[0-9a-f]{32}$/.test(j) ? j : (await (await fetch(B + '/v1/avatar-3d', { method: 'POST', body: JSON.stringify({ description: JSON.parse(fs.readFileSync(j)) }) })).json()).hash;
    const ref = read(fs.readFileSync(png)); const hf = 'out/index/' + hash + '.head'; cases.push({ hash, ref, refEdges: null, size: ref.width, head: (fs.existsSync(hf) ? '&head=' + fs.readFileSync(hf, 'utf8') : '') + (fs.existsSync(hf + 'box') ? '&hb=' + fs.readFileSync(hf + 'box', 'utf8') : '') }); }
  const b = await chromium.launch({ args: ['--use-gl=swiftshader', '--enable-webgl', '--ignore-gpu-blocklist'] });
  const page = await b.newPage();
  const score = async P => { let s = 0; for (const c of cases) {
    const qs = (process.env.EXTRA ? process.env.EXTRA + '&' : '') + Object.entries(P).map(([k, v]) => k + '=' + v).join('&');
    await page.setViewportSize({ width: c.size, height: c.size });
    await page.goto(`${B}/render2d?m=${c.hash}&type=${type}&s=${c.size}${c.head}&${qs}`); await page.waitForFunction('window.__done', null, { timeout: 30000 });
    s += score1(read(await page.locator('canvas').screenshot({ omitBackground: true })), c.ref); } return s / cases.length; };
  let P = JSON.parse(process.env.START);
  const step = JSON.parse(process.env.STEP || '{"yaw":8,"pitch":6,"fov":8,"fill":0.08,"cy":0.3,"amb":0.4,"sun":0.4,"az":20,"el":15,"shin":8,"spec":0.4}');
  for (const k of Object.keys(step)) if (!(k in P)) delete step[k];
  let best = await score(P); console.log('start', best.toFixed(4), JSON.stringify(P));
  if (process.env.GRID) { // coarse grid over the sun direction first
    for (let az = -180; az < 180; az += 30) for (let el = -30; el <= 90; el += 15) {
      const Q = { ...P, az, el }; const s = await score(Q); if (s > best) { best = s; P = Q; console.log('grid', best.toFixed(4), JSON.stringify(P)); } }
  }
  for (let round = 0; round < 8; round++) {
    let improved = false;
    for (const k of Object.keys(step)) for (const dir of [1, -1]) for (;;) {
      const Q = { ...P, [k]: +(P[k] + dir * step[k]).toFixed(4) }; if (['amb', 'sun', 'shin', 'spec', 'fill', 'fov', 'dist'].includes(k) && Q[k] <= 0) break;
      const s = await score(Q); if (s > best + 1e-4) { best = s; P = Q; improved = true; console.log(round, k, best.toFixed(4), JSON.stringify(P)); } else break;
    }
    if (!improved) for (const k of Object.keys(step)) step[k] /= 2;
  }
  console.log('BEST', best.toFixed(4), JSON.stringify(P)); await b.close();
})().catch(e => { console.error('Error', e); process.exit(1); });
