// Scores the running service against Roblox's own thumbnails: node tools/score-refs.js [dir=refs]
// <dir>/u<id>.json = avatar.roblox.com/v1/users/<id>/avatar, u<id>.png = its 420 Avatar, h<id>.png = its 150 headshot.
// Score = 0.5 * silhouette IoU (alpha > 128) + 0.5 * (1 - mean |RGB diff| where both cover), as tools/tune2d.js.
const fs = require('fs'), path = require('path'); const { PNG } = require('pngjs');
const dir = process.argv[2] || path.join(__dirname, '..', 'refs');
function score(a, b) {
  let i = 0, u = 0, d = 0;
  for (let k = 0; k < a.width * a.height; k++) {
    const A = a.data[k * 4 + 3] > 128, B = b.data[k * 4 + 3] > 128;
    if (A && B) { i++; for (let c = 0; c < 3; c++) d += Math.abs(a.data[k * 4 + c] - b.data[k * 4 + c]); }
    if (A || B) u++;
  }
  return { iou: i / u, col: 1 - d / (i * 765), s: 0.5 * i / u + 0.5 * (1 - d / (i * 765)) };
}
(async () => {
  const sums = {};
  for (const f of fs.readdirSync(dir).filter(f => /^u\d+\.json$/.test(f))) {
    const id = f.slice(1, -5), description = JSON.parse(fs.readFileSync(path.join(dir, f)));
    for (const [type, size, ref] of [['Avatar', 420, 'u'], ['AvatarHeadshot', 150, 'h']]) {
      const refFile = path.join(dir, ref + id + '.png'); if (!fs.existsSync(refFile)) continue;
      const r = await fetch('http://127.0.0.1:5098/v1/avatar-2d', { method: 'POST', body: JSON.stringify({ description, type, size }) });
      const { hash } = await r.json();
      const ours = PNG.sync.read(Buffer.from(await (await fetch('http://127.0.0.1:5098/files/' + hash)).arrayBuffer()));
      const s = score(ours, PNG.sync.read(fs.readFileSync(refFile)));
      (sums[type] ||= []).push(s.s);
      console.log(type.padEnd(14), id.padStart(5), 'iou', s.iou.toFixed(4), 'colour', s.col.toFixed(4), 'score', s.s.toFixed(4));
    }
  }
  for (const [t, v] of Object.entries(sums)) console.log('mean', t, (v.reduce((a, b) => a + b, 0) / v.length).toFixed(4));
})().catch(e => { console.error(e); process.exit(1); });
