// Fits the engine's CPU-side lighting inputs (what Roblox derives from Lighting in C++) for the native renderer, by
// hillclimbing the mean score over reference avatars. Parameters are in Lighting terms (LightUtility's scene):
//   amb  * Ambient(124)^2      sun * white + top * ColorShift_Top^2      bot * ColorShift_Bottom^2      env (sky gradient tint)
//   rough (material byte)      az/el (sun direction, degrees; az 0 = from the character's front)
// node tools/native-fit.js <type> <id,id,...> [START json]
const path = require('path'); const { chromium } = require('playwright'); const { shot } = require('./native-shot');
const lin = c => c.map(x => (x / 255) ** 2);
function query(P) {
  const A = lin([124, 124, 124]), T = lin([94, 100, 172]), Bt = lin([108, 94, 66]);
  const az = P.az * Math.PI / 180, el = P.el * Math.PI / 180;
  const from = [Math.cos(el) * Math.sin(az), Math.sin(el), -Math.cos(el) * Math.cos(az)]; // toward the sun
  const f = v => v.map(x => +x.toFixed(5)).join(',');
  return `ambient=${f(A.map(x => x * P.amb))}&lamp0=${f(T.map(x => P.sun + x * P.top))}&lamp1=${f(Bt.map(x => x * P.bot))}` +
    `&skytop=${f([P.env, P.env, P.env])}&skybottom=${f([P.env, P.env, P.env])}&rough=${P.rough}&sundir=${f(from.map(x => -x))}`;
}
(async () => {
  const [type, ids, start] = process.argv.slice(2);
  let P = JSON.parse(start || '{"amb":1,"sun":1,"top":0,"bot":1,"env":0.2,"rough":200,"az":-125,"el":51}');
  const step = { amb: 0.3, sun: 0.3, top: 0.5, bot: 0.5, env: 0.1, rough: 40, az: 20, el: 12 };
  const browser = await chromium.launch({ args: ['--enable-webgl', '--ignore-gpu-blocklist'] }); const page = await browser.newPage();
  await page.goto('http://127.0.0.1:5098/native'); await page.waitForFunction('window.__ready', null, { timeout: 30000 });
  const score = async Q => { let s = 0; for (const id of ids.split(',')) s += (await shot(page, id, type, query(Q))).score; return s / ids.split(',').length; };
  let best = await score(P); console.log('start', best.toFixed(4), JSON.stringify(P));
  for (let round = 0; round < 6; round++) {
    let improved = false;
    for (const k of Object.keys(step)) for (const dir of [1, -1]) for (;;) {
      const Q = { ...P, [k]: +(P[k] + dir * step[k]).toFixed(4) };
      if (['amb', 'sun', 'bot', 'env', 'top'].includes(k) && Q[k] < 0) break;
      if (k === 'rough' && (Q[k] < 1 || Q[k] > 255)) break;
      const s = await score(Q); if (s > best + 1e-4) { best = s; P = Q; improved = true; console.log(round, k, best.toFixed(4), JSON.stringify(P)); } else break;
    }
    if (!improved) for (const k of Object.keys(step)) step[k] /= 2;
  }
  console.log('BEST', best.toFixed(4), JSON.stringify(P), '\nquery:', query(P)); await browser.close();
})().catch(e => { console.error(e); process.exit(1); });
