// Two-light fit from Roblox's renders (users 23, 156): median lighting factor per normal bin (0.2 grid), then
//   factor = amb + s1*max(0,n.L1) + s2*max(0,n.L2)    (white lights; amb free) — grid over L1, L2 directions, LSQ for amb,s1,s2
const { PNG } = require('pngjs'); const fs = require('fs');
const bins = {};
for (const u of [23, 156]) {
  const R = PNG.sync.read(fs.readFileSync(`../research/rendering/refs/u${u}-hs150.png`)), A = PNG.sync.read(fs.readFileSync(`out/halb${u}.png`)), N = PNG.sync.read(fs.readFileSync(`out/hnrm${u}.png`));
  for (let i = 0; i < R.data.length; i += 4) {
    if (R.data[i + 3] < 255 || A.data[i + 3] < 255) continue;
    let n = [0, 1, 2].map(k => N.data[i + k] / 127.5 - 1); const l = Math.hypot(...n); if (l < 0.5) continue; n = n.map(v => v / l);
    const key = n.map(v => Math.round(v * 5) / 5).join(',');
    for (let c = 0; c < 3; c++) { if (A.data[i + c] < 60) continue; (bins[key] ||= []).push(R.data[i + c] / A.data[i + c]); }
  }
}
const S = Object.entries(bins).filter(([, a]) => a.length >= 8).map(([k, a]) => { a.sort((x, y) => x - y); const n = k.split(',').map(Number); const l = Math.hypot(...n); return { n: n.map(v => v / l), f: a[a.length >> 1], w: Math.sqrt(a.length) }; });
console.log('normal bins', S.length);
const dir = (az, el) => [Math.cos(el * Math.PI / 180) * Math.sin(az * Math.PI / 180), Math.sin(el * Math.PI / 180), -Math.cos(el * Math.PI / 180) * Math.cos(az * Math.PI / 180)];
function solve3(rows, ys, ws) { const M = [[0, 0, 0, 0], [0, 0, 0, 0], [0, 0, 0, 0]]; rows.forEach((r, k) => { for (let a = 0; a < 3; a++) { for (let b = 0; b < 3; b++) M[a][b] += ws[k] * r[a] * r[b]; M[a][3] += ws[k] * r[a] * ys[k]; } });
  for (let i = 0; i < 3; i++) { let p = i; for (let j = i + 1; j < 3; j++) if (Math.abs(M[j][i]) > Math.abs(M[p][i])) p = j; [M[i], M[p]] = [M[p], M[i]]; if (Math.abs(M[i][i]) < 1e-9) return null; for (let j = 0; j < 3; j++) if (j !== i) { const f = M[j][i] / M[i][i]; for (let k = i; k < 4; k++) M[j][k] -= f * M[i][k]; } } return M.map((r, i) => r[3] / r[i]); }
const dirs = []; for (let az = -180; az < 180; az += 10) for (let el = -60; el <= 90; el += 10) dirs.push([az, el]);
let best = [];
for (const [a1, e1] of dirs) { const L1 = dir(a1, e1); for (const [a2, e2] of dirs) { if (a2 < a1) continue; const L2 = dir(a2, e2);
  const rows = S.map(s => [1, Math.max(0, s.n[0] * L1[0] + s.n[1] * L1[1] + s.n[2] * L1[2]), Math.max(0, s.n[0] * L2[0] + s.n[1] * L2[1] + s.n[2] * L2[2])]);
  const x = solve3(rows, S.map(s => s.f), S.map(s => s.w)); if (!x || x[1] < 0 || x[2] < 0) continue;
  let e = 0, W = 0; rows.forEach((r, k) => { const p = r[0] * x[0] + r[1] * x[1] + r[2] * x[2]; e += S[k].w * (p - S[k].f) ** 2; W += S[k].w; });
  best.push({ rms: Math.sqrt(e / W), a1, e1, a2, e2, amb: x[0], s1: x[1], s2: x[2] }); } }
best.sort((a, b) => a.rms - b.rms); for (const b of best.slice(0, 5)) console.log(JSON.stringify(Object.fromEntries(Object.entries(b).map(([k, v]) => [k, +v.toFixed(3)]))));
// single light reference
const one = best.filter(b => b.s2 < 0.01 || b.s1 < 0.01); console.log('best single-light', JSON.stringify(one[0]));
