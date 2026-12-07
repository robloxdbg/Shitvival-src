// Global (grid) fit of a straight-on headshot camera (fov fixed) to Roblox's real headshot: coarse-to-fine over (ty, dist).
// Score = 0.5 silhouette IoU + 0.5 edge-map correlation (lighting-independent). node tools/gridcam.js <manifestHash> <ref.png> [fov]
const { chromium } = require('playwright'); const { PNG } = require('pngjs'); const fs = require('fs');
const src = fs.readFileSync(__dirname + '/tune2d.js', 'utf8');
eval(src.slice(src.indexOf('function edges'), src.indexOf('(async () =>'))); // edges, ncc, score1
process.env.EDGE = '1';
(async () => {
  const [m, refPath, fov = '30'] = process.argv.slice(2); const ref = PNG.sync.read(fs.readFileSync(refPath)); const S = ref.width;
  const b = await chromium.launch({ args: ['--use-gl=swiftshader', '--enable-webgl', '--ignore-gpu-blocklist'] }); const page = await b.newPage({ viewport: { width: S, height: S } });
  const score = async (ty, dist) => { await page.goto(`http://127.0.0.1:5098/render2d?m=${m}&type=AvatarHeadshot&s=${S}&fov=${fov}&ty=${ty}&dist=${dist}`); await page.waitForFunction('window.__done', null, { timeout: 30000 });
    return score1(PNG.sync.read(await page.locator('canvas').screenshot({ omitBackground: true })), ref); };
  let best = { s: -1 };
  const grid = async (t0, t1, ts, d0, d1, ds) => { for (let t = t0; t <= t1 + 1e-9; t += ts) for (let d = d0; d <= d1 + 1e-9; d += ds) { const s = await score(+t.toFixed(4), +d.toFixed(4)); if (s > best.s) best = { s, ty: +t.toFixed(4), dist: +d.toFixed(4) }; } };
  await grid(104.0, 105.6, 0.2, 1.5, 9, 0.5);
  await grid(best.ty - 0.2, best.ty + 0.2, 0.05, best.dist - 0.5, best.dist + 0.5, 0.1);
  await grid(best.ty - 0.05, best.ty + 0.05, 0.0125, best.dist - 0.1, best.dist + 0.1, 0.025);
  console.log(JSON.stringify(best)); await b.close();
})();
