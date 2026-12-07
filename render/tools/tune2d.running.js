// Hillclimbs the 2D thumbnail camera against Roblox's real renders: silhouette IoU (alpha > 128) between our render and the
// reference PNG, averaged over the reference avatars. node tools/tune2d.js <type> <ref1.json:ref1.png> ...
const { chromium } = require('playwright'); const { PNG } = require('pngjs'); const fs = require('fs');
const B = 'http://127.0.0.1:5098';
const mask = buf => { const p = PNG.sync.read(buf); const m = new Uint8Array(p.width * p.height); for (let i = 0; i < m.length; i++) m[i] = p.data[i * 4 + 3] > 128; return m; };
const iou = (a, b) => { let i = 0, u = 0; for (let k = 0; k < a.length; k++) { i += a[k] & b[k]; u += a[k] | b[k]; } return i / u; };
(async () => {
  const [type, ...refs] = process.argv.slice(2);
  const cases = [];
  for (const r of refs) { const [j, png] = r.split(':'); const description = JSON.parse(fs.readFileSync(j));
    const { hash } = await (await fetch(B + '/v1/avatar-3d', { method: 'POST', body: JSON.stringify({ description }) })).json();
    cases.push({ hash, ref: mask(fs.readFileSync(png)), name: png }); }
  const b = await chromium.launch({ args: ['--use-gl=swiftshader', '--enable-webgl', '--ignore-gpu-blocklist'] });
  const page = await b.newPage({ viewport: { width: 420, height: 420 } });
  const score = async (P) => { let s = 0; for (const c of cases) {
    const qs = Object.entries(P).map(([k, v]) => k + '=' + v).join('&');
    await page.goto(`${B}/render2d?m=${c.hash}&type=${type}&s=420&${qs}`); await page.waitForFunction('window.__done', null, { timeout: 30000 });
    s += iou(mask(await page.locator('canvas').screenshot({ omitBackground: true })), c.ref); } return s / cases.length; };
  let P = JSON.parse(process.env.START || (type === 'AvatarHeadshot' ? '{"yaw":-20,"pitch":8,"fov":30,"fill":0.62,"cy":0}' : '{"yaw":-22,"pitch":12,"fov":30,"fill":0.86,"cy":0}'));
  const step = { yaw: 8, pitch: 6, fov: 8, fill: 0.08, cy: 0.3 };
  let best = await score(P); console.log('start', best.toFixed(4), JSON.stringify(P));
  for (let round = 0; round < 6; round++) {
    let improved = false;
    for (const k of Object.keys(step)) for (const dir of [1, -1]) {
      for (;;) { const Q = { ...P, [k]: +(P[k] + dir * step[k]).toFixed(4) }; const s = await score(Q);
        if (s > best + 1e-4) { best = s; P = Q; improved = true; console.log(round, k, best.toFixed(4), JSON.stringify(P)); } else break; }
    }
    if (!improved) for (const k of Object.keys(step)) step[k] /= 2;
  }
  console.log('BEST', best.toFixed(4), JSON.stringify(P)); await b.close();
})();
