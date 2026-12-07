'use strict';
// Bakes the 2016-18 avatar editor room (the "Old ROBLOX Avatar Editor Background" place) into static files for the web
// avatar studio's classic theme (the mobile app's content/places/AvatarEditor.rbxl, from a 2018 iOS build): every visible part's geometry in world space (blocks, cylinders, spheres, wedges, file
// meshes; unions as boxes), its colour, plus the camera/stand position and the place's Lighting. Scripts and the rig are skipped.
//   node tools/bake-classic-scene.js <place.rbxlx> <outDir> [--unions]
const fs = require('fs'); const path = require('path');
const { parseXml } = require('../src/rbxmx');
const { parse } = require('../src/rbxm');
const mesh = require('../src/mesh');
const assets = require('../src/assets');
const [, , placeFile, outDir, ...flags] = process.argv;
if (!placeFile || !outDir) { console.error('usage: bake-classic-scene.js <place.rbxlx> <outDir> [--unions]'); process.exit(1); }
const hex = c => '#' + c.map(v => Math.round(Math.max(0, Math.min(1, v)) * 255).toString(16).padStart(2, '0')).join('');
const apply = (r, v) => [r[0] * v[0] + r[1] * v[1] + r[2] * v[2], r[3] * v[0] + r[4] * v[1] + r[5] * v[2], r[6] * v[0] + r[7] * v[1] + r[8] * v[2]];

// unit geometries centred on the origin, sized 1x1x1 (cylinders along `axis`)
function box() {
  const P = [], N = [], I = [];
  const faces = [[[1, 0, 0], [0, 1, 0], [0, 0, 1]], [[-1, 0, 0], [0, 1, 0], [0, 0, -1]], [[0, 1, 0], [0, 0, 1], [1, 0, 0]], [[0, -1, 0], [0, 0, 1], [-1, 0, 0]], [[0, 0, 1], [1, 0, 0], [0, 1, 0]], [[0, 0, -1], [-1, 0, 0], [0, 1, 0]]];
  for (const [n, u, v] of faces) {
    const b = P.length / 3;
    for (const [a, c] of [[-1, -1], [1, -1], [1, 1], [-1, 1]]) { for (let k = 0; k < 3; k++) P.push(n[k] * 0.5 + u[k] * a * 0.5 + v[k] * c * 0.5); N.push(...n); }
    I.push(b, b + 1, b + 2, b, b + 2, b + 3);
  }
  return { P, N, I };
}
function sphere(seg = 16) {
  const P = [], N = [], I = [];
  for (let y = 0; y <= seg; y++) for (let x = 0; x <= seg * 2; x++) {
    const t = y / seg * Math.PI, p = x / (seg * 2) * Math.PI * 2, n = [Math.sin(t) * Math.cos(p), Math.cos(t), Math.sin(t) * Math.sin(p)];
    P.push(n[0] * 0.5, n[1] * 0.5, n[2] * 0.5); N.push(...n);
  }
  for (let y = 0; y < seg; y++) for (let x = 0; x < seg * 2; x++) { const a = y * (seg * 2 + 1) + x, b = a + seg * 2 + 1; I.push(a, b, a + 1, a + 1, b, b + 1); }
  return { P, N, I };
}
function cylinder(axis, seg = 24) { // axis 0 = X (Part cylinders), 1 = Y (CylinderMesh)
  const P = [], N = [], I = [];
  const at = (h, a, r) => { const c = [Math.cos(a) * r, h, Math.sin(a) * r]; return axis === 1 ? c : [c[1], c[0], c[2]]; };
  const nrm = (v) => axis === 1 ? v : [v[1], v[0], v[2]];
  for (let i = 0; i <= seg; i++) {
    const a = i / seg * Math.PI * 2;
    for (const h of [-0.5, 0.5]) { P.push(...at(h, a, 0.5)); N.push(...nrm([Math.cos(a), 0, Math.sin(a)])); }
  }
  for (let i = 0; i < seg; i++) { const a = i * 2; I.push(a, a + 1, a + 2, a + 2, a + 1, a + 3); }
  for (const s of [1, -1]) {
    const c = P.length / 3; P.push(...at(0.5 * s, 0, 0)); N.push(...nrm([0, s, 0]));
    for (let i = 0; i <= seg; i++) { P.push(...at(0.5 * s, i / seg * Math.PI * 2, 0.5)); N.push(...nrm([0, s, 0])); }
    for (let i = 0; i < seg; i++) I.push(c, c + 1 + i + (s > 0 ? 1 : 0), c + 1 + i + (s > 0 ? 0 : 1));
  }
  return { P, N, I };
}
function wedge() { // slope rises toward -Z (Roblox WedgePart)
  const v = [[-.5, -.5, -.5], [.5, -.5, -.5], [.5, -.5, .5], [-.5, -.5, .5], [-.5, .5, .5], [.5, .5, .5]];
  const tri = [[0, 1, 2], [0, 2, 3], [3, 2, 5], [3, 5, 4], [0, 4, 5], [0, 5, 1], [0, 3, 4], [1, 5, 2]];
  const P = [], N = [], I = [];
  for (const t of tri) {
    const [a, b, c] = t.map(i => v[i]); const e1 = b.map((x, k) => x - a[k]), e2 = c.map((x, k) => x - a[k]);
    let n = [e1[1] * e2[2] - e1[2] * e2[1], e1[2] * e2[0] - e1[0] * e2[2], e1[0] * e2[1] - e1[1] * e2[0]]; const l = Math.hypot(...n) || 1; n = n.map(x => x / l);
    const base = P.length / 3; for (const p of [a, b, c]) { P.push(...p); N.push(...n); } I.push(base, base + 1, base + 2);
  }
  return { P, N, I };
}
const SHAPES = { box: box(), sphere: sphere(), cylX: cylinder(0), cylY: cylinder(1), wedge: wedge() };

(async () => {
  const m = /\.rbxl$|\.rbxm$/i.test(placeFile) ? parse(fs.readFileSync(placeFile)) : parseXml(fs.readFileSync(placeFile, 'utf8'));
  const ws = m.all.find(i => i.ClassName === 'Workspace');
  const out = { parts: [], lights: [] }; const chunks = []; let offset = 0;
  const push = arr => { const b = Buffer.from(arr.buffer, arr.byteOffset, arr.byteLength); const pad = (4 - (b.length % 4)) % 4; chunks.push(b, Buffer.alloc(pad)); const o = offset; offset += b.length + pad; return o; };
  const inside = (n, name) => { for (let p = n.parent; p; p = p.parent) if (p.Name === name) return true; return false; };
  let skipped = 0;
  const texDir = path.join(outDir, 'classic-tex'); fs.mkdirSync(texDir, { recursive: true });
  const texCache = new Map();
  // an image asset saved next to the scene; a Decal/Texture asset is resolved to the image it points at
  const texFile = async (url, depth = 0) => {
    const id = String(url || '').match(/(\d+)\s*$/)?.[1]; if (!id) return null;
    if (texCache.has(id)) return texCache.get(id);
    let file = null;
    try {
      const b = await assets.get(id);
      const ext = b[0] === 0x89 ? 'png' : b[0] === 0xff ? 'jpg' : b.slice(8, 12).toString() === 'WEBP' ? 'webp' : null;
      if (ext) { file = id + '.' + ext; fs.writeFileSync(path.join(texDir, file), b); }
      else if (depth < 1) { const inner = parse(b).all.find(i => /^(Decal|Texture)$/.test(i.ClassName)); if (inner) file = await texFile(inner.props.Texture, depth + 1); }
    } catch (e) { console.warn('texture', id, e.message); }
    texCache.set(id, file); return file;
  };
  const emit = (name, color, g, size, cf, extra = {}) => {
    const n = g.P.length / 3, pos = new Float32Array(n * 3), nor = new Float32Array(n * 3);
    for (let i = 0; i < n; i++) {
      const l = [g.P[i * 3] * size[0], g.P[i * 3 + 1] * size[1], g.P[i * 3 + 2] * size[2]], w = apply(cf.r, l);
      for (let k = 0; k < 3; k++) pos[i * 3 + k] = w[k] + cf.p[k];
      const ln = [g.N[i * 3] / (size[0] || 1), g.N[i * 3 + 1] / (size[1] || 1), g.N[i * 3 + 2] / (size[2] || 1)], wn = apply(cf.r, ln), len = Math.hypot(...wn) || 1;
      for (let k = 0; k < 3; k++) nor[i * 3 + k] = wn[k] / len;
    }
    const idx = new Uint32Array(g.I);
    const e = { name, color: hex(color), position: push(pos), normal: push(nor), index: push(idx), vertices: n, triangles: idx.length / 3 };
    if (g.UV) { e.uv = push(new Float32Array(g.UV)); e.tex = extra.tex; e.alpha = !!extra.alpha; }
    out.parts.push(e);
  };
  // NormalId faces (Right, Top, Back, Left, Bottom, Front): outward normal, image-right and image-up as seen from outside
  const FACES = [[[1, 0, 0], [0, 0, -1], [0, 1, 0], 2], [[0, 1, 0], [1, 0, 0], [0, 0, -1], 1], [[0, 0, 1], [1, 0, 0], [0, 1, 0], 0], [[-1, 0, 0], [0, 0, 1], [0, 1, 0], 2], [[0, -1, 0], [1, 0, 0], [0, 0, 1], 1], [[0, 0, -1], [-1, 0, 0], [0, 1, 0], 0]];
  // Decals stretch over a face; Textures tile every StudsPerTile studs. One quad per child, floated just off the surface.
  const faceQuads = async (p, size, cf) => {
    for (const t of p.children.filter(c => /^(Decal|Texture)$/.test(c.ClassName))) {
      if (t.props.Transparency >= 0.9 || t.props.Face === undefined) continue;
      const file = await texFile(t.props.Texture); if (!file) continue;
      const [nrm, right, up, axis] = FACES[t.props.Face];
      const along = v => Math.abs(v[0]) * size[0] + Math.abs(v[1]) * size[1] + Math.abs(v[2]) * size[2]; // size along an axis vector
      const sn = along(nrm) / 2 + 0.01, sr = along(right), su = along(up);
      const P = [], N = [], UV = [];
      for (const [a, b] of [[-1, -1], [1, -1], [1, 1], [-1, 1]]) {
        for (let k = 0; k < 3; k++) P.push((nrm[k] * sn + right[k] * a * sr / 2 + up[k] * b * su / 2) / (size[k] || 1));
        N.push(...nrm);
        const tile = t.ClassName === 'Texture';
        UV.push(tile ? (a * sr / 2 + sr / 2 + (t.props.OffsetStudsU || 0)) / (t.props.StudsPerTileU || 2) : (a + 1) / 2, tile ? (b * su / 2 + su / 2 + (t.props.OffsetStudsV || 0)) / (t.props.StudsPerTileV || 2) : (b + 1) / 2);
      }
      emit(p.Name + '#' + t.ClassName, t.props.Color3 || [1, 1, 1], { P, N, I: [0, 1, 2, 0, 2, 3], UV }, size, cf, { tex: file, alpha: t.ClassName === 'Decal' });
    }
  };
  for (const p of ws.descendants ? ws.descendants() : m.all.filter(i => inside(i, 'Workspace'))) {
    if (!['Part', 'WedgePart', 'MeshPart', 'UnionOperation', 'SpawnLocation'].includes(p.ClassName)) continue;
    if (inside(p, 'Droidud3') || inside(p, "Kohl's Admin Infinite") || inside(p, 'Scene_PFX') || p.props.Transparency >= 0.9) continue;
    if (/Spawn|Light-Cone|Lighting|Sign|Teleport|OutsideTerrain|BlobShadow|ShadowCeiling|CenterLight|Handle|Hat$/.test(p.Name) && p.ClassName !== 'MeshPart') continue;
    if (p.ClassName === 'SpawnLocation') continue;
    const cf = p.props.CFrame, size = p.props.size; if (!cf || !size) continue;
    const color = p.props.Color3uint8 || [0.64, 0.64, 0.64];
    const sub = p.children.find(c => /Mesh$/.test(c.ClassName));
    try {
      if (p.ClassName === 'MeshPart') {
        const mp = await mesh.parse(await assets.get(String(p.props.MeshId).match(/(\d+)\s*$/)[1]));
        const n = mp.positions.length / 3, min = [1e9, 1e9, 1e9], max = [-1e9, -1e9, -1e9];
        for (let i = 0; i < n; i++) for (let k = 0; k < 3; k++) { const v = mp.positions[i * 3 + k]; if (v < min[k]) min[k] = v; if (v > max[k]) max[k] = v; }
        const mid = [0, 1, 2].map(k => (min[k] + max[k]) / 2), ext = [0, 1, 2].map(k => (max[k] - min[k]) || 1);
        const file = p.props.TextureID ? await texFile(p.props.TextureID) : null;
        emit(p.Name, color, { P: Array.from(mp.positions, (v, i) => (v - mid[i % 3]) / ext[i % 3]), N: Array.from(mp.normals || new Float32Array(n * 3), (v, i) => v), I: Array.from(mp.indices), UV: file && mp.uvs ? Array.from(mp.uvs, (v, i) => i % 2 ? 1 - v : v) : null }, size, cf, { tex: file });
      } else if (p.ClassName === 'UnionOperation') { if (flags.includes('--unions')) { emit(p.Name, color, SHAPES.box, size, cf); await faceQuads(p, size, cf); } }
      else if (sub?.ClassName === 'SpecialMesh' && sub.props.MeshType === 5) { skipped++; }
      else {
        const sc = sub?.props.Scale || [1, 1, 1], sz = size.map((v, k) => v * sc[k]);
        let g = SHAPES.box;
        if (sub?.ClassName === 'CylinderMesh') g = SHAPES.cylY;
        else if (sub?.ClassName === 'SpecialMesh') g = { 3: SHAPES.sphere, 4: SHAPES.cylY, 2: SHAPES.wedge }[sub.props.MeshType] || SHAPES.box;
        else if (p.ClassName === 'WedgePart') g = SHAPES.wedge;
        else if (p.props.shape === 0) g = SHAPES.sphere; else if (p.props.shape === 2) g = SHAPES.cylX;
        emit(p.Name, color, g, sz, cf);
        if (g === SHAPES.box) await faceQuads(p, sz, cf);
      }
    } catch (e) { skipped++; console.warn('skip', p.Name, e.message); }
  }
  // The editor's own values: CameraController.lua (page view position/focus) and the LightPart the character stands under
  const lp = m.all.find(i => i.Name === 'LightPart' && i.ClassName === 'Part');
  const L = m.all.find(i => i.ClassName === 'Lighting').props;
  out.stand = [lp.props.CFrame.p[0], lp.props.CFrame.p[1] + 0.1, lp.props.CFrame.p[2]];
  out.camera = { position: [7.2618074, 4.74155569, -22.701086], focus: [15.2762003, 3.28499985, -16.8211994], fov: 70 };
  for (const l of m.all.filter(i => /^(PointLight|SurfaceLight)$/.test(i.ClassName) && i.props.Enabled !== false)) {
    const cf = l.parent.props.CFrame; if (!cf) continue;
    out.lights.push({ type: l.ClassName, color: hex(l.props.Color), brightness: l.props.Brightness, range: l.props.Range, position: cf.p, face: l.props.Face, rotation: cf.r });
  }
  out.lighting = { ambient: hex(L.Ambient), outdoorAmbient: hex(L.OutdoorAmbient), brightness: L.Brightness, latitude: L.GeographicLatitude, timeOfDay: L.TimeOfDay };
  fs.mkdirSync(outDir, { recursive: true });
  fs.writeFileSync(path.join(outDir, 'classic-scene.json'), JSON.stringify(out));
  fs.writeFileSync(path.join(outDir, 'classic-scene.bin'), Buffer.concat(chunks));
  console.log('parts', out.parts.length, 'skipped', skipped, 'bytes', offset);
})();
