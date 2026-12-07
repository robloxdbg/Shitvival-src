// Reference suite for the native renderer: every refs/u<id>.json, full body (u<id>.png) and headshot (h<id>.png), scored
// against Roblox's own PNGs. node tools/native-suite.js [extra query for both shots] ; NATIVE_TYPES=Avatar limits the shots.
const fs = require('fs'), path = require('path'); const { chromium } = require('playwright'); const { shot } = require('./native-shot');
(async () => {
  const extra = process.argv[2] || '', types = (process.env.NATIVE_TYPES || 'Avatar,AvatarHeadshot').split(',');
  const ids = fs.readdirSync(path.join(__dirname, '..', 'refs')).map(f => /^u(\d+)\.json$/.exec(f)?.[1]).filter(Boolean).sort((a, b) => a - b);
  const browser = await chromium.launch({ args: ['--enable-webgl', '--ignore-gpu-blocklist'] }); const page = await browser.newPage();
  await page.goto('http://127.0.0.1:5098/native'); await page.waitForFunction('window.__ready', null, { timeout: 30000 });
  const sums = {};
  for (const id of ids) for (const type of types) {
    try {
      const s = await shot(page, id, type, extra); (sums[type] ||= []).push(s.score);
      console.log(type.padEnd(14), id.padStart(8), 'iou', s.iou.toFixed(4), 'colour', s.colour.toFixed(4), 'score', s.score.toFixed(4));
    } catch (e) { console.log(type.padEnd(14), id.padStart(8), 'FAILED', e.message.slice(0, 120)); }
  }
  for (const [t, v] of Object.entries(sums)) console.log('mean', t, (v.reduce((a, b) => a + b, 0) / v.length).toFixed(4), `(${v.length})`);
  await browser.close();
})().catch(e => { console.error(e); process.exit(1); });
