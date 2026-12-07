// Compares our assembly of an avatar with Roblox's own avatar-3d export: per-group bounds, and the camera rule.
// node tools/cmp-roblox.js <desc.json> <robloxManifestHash>
const fs = require('fs'); const avatar = require('../src/avatar'); const CF = require('../src/cframe');
(async () => {
  const desc = JSON.parse(fs.readFileSync(process.argv[2])); const a = await avatar.buildR6(desc);
  const man = JSON.parse(fs.readFileSync('out/files/' + process.argv[3]));
  const G = {}; let g; for (const l of fs.readFileSync('out/files/' + man.obj, 'utf8').split('\n')) { const t = l.trim().split(/\s+/); if (t[0] === 'g') G[g = t[1]] = []; else if (t[0] === 'v') G[g].push(t.slice(1, 4).map(Number)); }
  const bb = vs => { const mn = [1e9, 1e9, 1e9], mx = [-1e9, -1e9, -1e9]; for (const v of vs) for (let k = 0; k < 3; k++) { mn[k] = Math.min(mn[k], v[k]); mx[k] = Math.max(mx[k], v[k]); } return [mn, mx]; };
  let worst = 0;
  for (const grp of a.groups) {
    const ours = []; for (let i = 0; i < grp.geometry.positions.length; i += 3) ours.push([...grp.geometry.positions.subarray(i, i + 3)]);
    const theirs = G[grp.name]; if (!theirs) { console.log(grp.name, 'missing in Roblox export'); continue; }
    const [a0, a1] = bb(ours), [b0, b1] = bb(theirs); const d = Math.max(...a0.map((x, k) => Math.abs(x - b0[k])), ...a1.map((x, k) => Math.abs(x - b1[k])));
    worst = Math.max(worst, d); console.log(grp.name.padEnd(9), 'verts', ours.length, theirs.length, 'max bound diff', d.toFixed(4));
  }
  // camera: Roblox's distance vs. part-box extents
  const mn = [1e9, 1e9, 1e9], mx = [-1e9, -1e9, -1e9];
  for (const p of a.parts) for (const sx of [-1, 1]) for (const sy of [-1, 1]) for (const sz of [-1, 1]) { const w = CF.point(p.cframe, [sx * p.size[0] / 2, sy * p.size[1] / 2, sz * p.size[2] / 2]); for (let k = 0; k < 3; k++) { mn[k] = Math.min(mn[k], w[k]); mx[k] = Math.max(mx[k], w[k]); } }
  const ext = mx.map((x, k) => x - mn[k]), ctr = mx.map((x, k) => (x + mn[k]) / 2), c = man.camera;
  const v = ['x', 'y', 'z'].map((k, i) => c.position[k] - ctr[i]); const dist = Math.hypot(...v);
  console.log('worst', worst.toFixed(4), '| part extents', ext.map(x => +x.toFixed(3)), 'diag/2', (Math.hypot(...ext) / 2).toFixed(4), 'roblox dist from extents centre', dist.toFixed(4), 'ratio', (dist / (Math.hypot(...ext) / 2)).toFixed(4));
})().catch(e => { console.error(e); process.exit(1); });
