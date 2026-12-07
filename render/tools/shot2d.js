// node tools/shot2d.js <manifestHash> <type> <size> <out.png> [query overrides e.g. "yaw=0&pitch=5"]
const { chromium } = require('playwright');
(async () => { const [m, type, s, out, qs] = process.argv.slice(2);
  const b = await chromium.launch({ args: ['--use-gl=swiftshader', '--enable-webgl', '--ignore-gpu-blocklist'] }); const p = await b.newPage({ viewport: { width: +s, height: +s } });
  await p.goto(`http://127.0.0.1:5098/render2d?m=${m}&type=${type}&s=${s}&${qs || ''}`); await p.waitForFunction('window.__done', null, { timeout: 30000 });
  await p.locator('canvas').screenshot({ path: out, omitBackground: true }); await b.close(); })();
