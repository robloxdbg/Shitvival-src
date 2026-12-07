// Solves Roblox's thumbnail lighting directly from its renders: for every interior pixel, lighting factor = real / unlit
// colour (from our albedo pass of Roblox's own geometry and camera); model per channel c:
//   factor_c = amb + sun * max(0, n.L) + ct * top_c * max(0, n.L) + cb * bottom_c * max(0, -n.L)
// Grid over sun directions L; linear least squares for (amb, sun, ct, cb) at each L. Prints the best fits.
const { PNG } = require('pngjs'); const fs = require('fs');
const top = [94, 100, 172].map(x => x / 255), bot = [108, 94, 66].map(x => x / 255);
const S = [];
for (const u of [23, 156, 24, 28]) {
  const R = PNG.sync.read(fs.readFileSync(`../research/rendering/refs/u${u}-420.png`)), A = PNG.sync.read(fs.readFileSync(`out/alb${u}.png`)), N = PNG.sync.read(fs.readFileSync(`out/nrm${u}.png`));
  const W = 420; const n = (x, y) => [0, 1, 2].map(k => N.data[(y * W + x) * 4 + k] / 127.5 - 1);
  for (let y = 2; y < W - 2; y += 1) for (let x = 2; x < W - 2; x += 1) {
    const i = (y * W + x) * 4; if (R.data[i + 3] < 255 || A.data[i + 3] < 255) continue;
    const nn = n(x, y); let flat = true; // interior: same normal over a 5x5 neighbourhood, opaque everywhere
    for (let dy = -2; dy <= 2 && flat; dy++) for (let dx = -2; dx <= 2; dx++) { const j = ((y + dy) * W + x + dx) * 4; const m = n(x + dx, y + dy); if (R.data[j + 3] < 255 || A.data[j + 3] < 255 || Math.abs(m[0] - nn[0]) + Math.abs(m[1] - nn[1]) + Math.abs(m[2] - nn[2]) > 0.06) { flat = false; break; } }
    if (!flat) continue;
    const l = Math.hypot(...nn); const nv = nn.map(v => v / l);
    for (let c = 0; c < 3; c++) { const al = A.data[i + c]; if (al < 40) continue; S.push({ n: nv, c, f: R.data[i + c] / al }); }
  }
}
console.log('samples', S.length);
function lsq(rows, ys) { // normal equations for 4 unknowns
  const M = Array.from({ length: 4 }, () => new Array(5).fill(0));
  rows.forEach((r, k) => { for (let a = 0; a < 4; a++) { for (let b = 0; b < 4; b++) M[a][b] += r[a] * r[b]; M[a][4] += r[a] * ys[k]; } });
  for (let i = 0; i < 4; i++) { let p = i; for (let j = i + 1; j < 4; j++) if (Math.abs(M[j][i]) > Math.abs(M[p][i])) p = j; [M[i], M[p]] = [M[p], M[i]]; if (Math.abs(M[i][i]) < 1e-12) return null; for (let j = 0; j < 4; j++) if (j !== i) { const f = M[j][i] / M[i][i]; for (let k = i; k < 5; k++) M[j][k] -= f * M[i][k]; } }
  return M.map((r, i) => r[4] / r[i]);
}
const sub = S.filter((_, i) => i % 7 === 0); const res = [];
for (let az = -180; az < 180; az += 5) for (let el = -60; el <= 90; el += 5) {
  const L = [Math.cos(el * Math.PI / 180) * Math.sin(az * Math.PI / 180), Math.sin(el * Math.PI / 180), -Math.cos(el * Math.PI / 180) * Math.cos(az * Math.PI / 180)];
  const rows = [], ys = [];
  for (const s of sub) { const d = s.n[0] * L[0] + s.n[1] * L[1] + s.n[2] * L[2]; rows.push([1, Math.max(0, d), top[s.c] * Math.max(0, d), bot[s.c] * Math.max(0, -d)]); ys.push(s.f); }
  const x = lsq(rows, ys); if (!x) continue; let e = 0; rows.forEach((r, k) => { const p = r[0] * x[0] + r[1] * x[1] + r[2] * x[2] + r[3] * x[3]; e += (p - ys[k]) ** 2; });
  res.push({ az, el, rms: Math.sqrt(e / ys.length), amb: x[0], sun: x[1], ct: x[2], cb: x[3] });
}
res.sort((a, b) => a.rms - b.rms); for (const r of res.slice(0, 6)) console.log(JSON.stringify(Object.fromEntries(Object.entries(r).map(([k, v]) => [k, +v.toFixed(4)]))));
// distinct normals present
const bins = {}; for (const s of S) { const k = s.n.map(v => Math.round(v * 4) / 4).join(','); bins[k] = (bins[k] || 0) + 1; } console.log('normal bins', Object.entries(bins).sort((a, b) => b[1] - a[1]).slice(0, 8));
// robust: median lighting factor per visible face direction and channel
const med = a => { a.sort((x, y) => x - y); return a[Math.floor(a.length / 2)]; };
for (const key of ['0,0,-1', '0,1,0', '-1,0,0']) {
  const per = [[], [], []]; for (const s of S) if (s.n.map(v => Math.round(v * 4) / 4).join(',') === key) per[s.c].push(s.f);
  console.log('face', key.padEnd(8), 'median factor RGB', per.map(a => a.length ? med(a).toFixed(4) : '-').join(' '), 'n', per.map(a => a.length).join('/'));
}
