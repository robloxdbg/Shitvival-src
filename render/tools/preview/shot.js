// node tools/preview/shot.js <manifestHash> <out.png> [yaw]
const { chromium } = require('playwright');
(async () => { const b = await chromium.launch({ args: ['--use-gl=swiftshader', '--enable-webgl', '--ignore-gpu-blocklist'] }); const p = await b.newPage({ viewport: { width: 420, height: 420 } });
  p.on('pageerror', e => console.log('ERR', e.message)); p.on('console', m => m.type() === 'error' && console.log('CONSOLE', m.text()));
  await p.goto(`http://localhost:5099/?m=${process.argv[2]}&yaw=${process.argv[4] || 0}&dbg=${process.env.DBG||""}`); await p.waitForFunction('window.__done', null, { timeout: 30000 }).catch(e => console.log('timeout'));
  await p.locator('canvas').screenshot({ path: process.argv[3] }); await b.close(); })();
