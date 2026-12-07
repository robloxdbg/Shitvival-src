'use strict';
// Bakes the desktop app's avatar stage (ReplicatedStorage/AvatarSceneNew in the client's ExtraContent/places/Mobile.rbxl)
// into static files for the web avatar studio: every MeshPart's mesh scaled to its Size and placed at its CFrame, in
// world space, plus the colours and lights the client sets. No UVs: the stage's Textures are a plain white tile, so a
// surface is just its Texture's Color3.
//   node tools/bake-avatar-scene.js <Mobile.rbxl> <outDir>
const fs = require('fs'); const path = require('path');
const { parse } = require('../src/rbxm');
const mesh = require('../src/mesh');
const assets = require('../src/assets');

const [, , placeFile, outDir] = process.argv;
if (!placeFile || !outDir) { console.error('usage: bake-avatar-scene.js <Mobile.rbxl> <outDir>'); process.exit(1); }

const hex = c => '#' + c.map(v => Math.round(v * 255).toString(16).padStart(2, '0')).join('');
const apply = (r, v) => [r[0] * v[0] + r[1] * v[1] + r[2] * v[2], r[3] * v[0] + r[4] * v[1] + r[5] * v[2], r[6] * v[0] + r[7] * v[1] + r[8] * v[2]];

(async () => {
  const place = parse(fs.readFileSync(placeFile));
  const stage = place.all.find(x => x.Name === 'AvatarSceneNew');
  const out = { parts: [], lights: [], lighting: {} };
  const chunks = []; let offset = 0;
  const push = arr => { const b = Buffer.from(arr.buffer, arr.byteOffset, arr.byteLength); chunks.push(b); const o = offset; offset += b.length; return o; };

  for (const p of stage.children.filter(c => c.ClassName === 'MeshPart')) {
    const m = await mesh.parse(await assets.get(String(p.props.MeshId)));
    const n = m.positions.length / 3; const min = [1e9, 1e9, 1e9], max = [-1e9, -1e9, -1e9];
    for (let i = 0; i < n; i++) for (let k = 0; k < 3; k++) { const v = m.positions[i * 3 + k]; if (v < min[k]) min[k] = v; if (v > max[k]) max[k] = v; }
    const size = p.props.size, cf = p.props.CFrame;
    const scale = [0, 1, 2].map(k => size[k] / ((max[k] - min[k]) || 1)), mid = [0, 1, 2].map(k => (min[k] + max[k]) / 2);
    const pos = new Float32Array(n * 3), nor = new Float32Array(n * 3);
    for (let i = 0; i < n; i++) {
      const l = [0, 1, 2].map(k => (m.positions[i * 3 + k] - mid[k]) * scale[k]);
      const w = apply(cf.r, l); for (let k = 0; k < 3; k++) pos[i * 3 + k] = w[k] + cf.p[k];
      const ln = [0, 1, 2].map(k => (m.normals ? m.normals[i * 3 + k] : 0) / scale[k]);
      const wn = apply(cf.r, ln); const len = Math.hypot(...wn) || 1; for (let k = 0; k < 3; k++) nor[i * 3 + k] = wn[k] / len;
    }
    const idx = new Uint32Array(m.indices);
    const tex = p.children.find(t => t.ClassName === 'Texture' && !(t.props.Transparency >= 1));
    out.parts.push({
      name: p.Name, color: hex(tex?.props.Color3 || p.props.Color3uint8),
      position: push(pos), normal: push(nor), index: push(idx), vertices: n, triangles: idx.length / 3,
    });
  }

  const base = stage.children.find(c => c.Name === 'Baseplate');
  out.baseplate = { color: hex(base.props.Color3uint8), size: base.props.size, position: base.props.CFrame.p };
  const blob = stage.children.find(c => c.Name === 'BlobShadow'); const decal = blob.children.find(c => c.ClassName === 'Decal');
  out.shadow = { size: blob.props.size, position: blob.props.CFrame.p, color: hex(decal.props.Color3), transparency: decal.props.Transparency };
  fs.writeFileSync(path.join(outDir, 'avatar-shadow.png'), await assets.get(String(decal.props.Texture)));

  for (const s of place.all.filter(x => x.ClassName === 'SpotLight' && x.parent?.parent === stage)) {
    const part = s.parent; const cf = part.props.CFrame;
    const face = [[1, 0, 0], [0, 1, 0], [0, 0, 1], [-1, 0, 0], [0, -1, 0], [0, 0, -1]][s.props.Face]; // Enum.NormalId: Right, Top, Back, Left, Bottom, Front
    out.lights.push({ name: part.Name, enabled: s.props.Enabled, color: hex(s.props.Color), brightness: s.props.Brightness, range: s.props.Range, angle: s.props.Angle, position: cf.p, direction: apply(cf.r, face) });
  }
  const L = place.all.find(x => x.ClassName === 'Lighting').props;
  out.lighting = { ambient: hex(L.Ambient), outdoorAmbient: hex(L.OutdoorAmbient), brightness: L.Brightness };
  const cc = place.all.find(x => x.ClassName === 'ColorCorrectionEffect' && x.parent?.ClassName === 'Lighting')?.props;
  if (cc) out.colorCorrection = { brightness: cc.Brightness, contrast: cc.Contrast, saturation: cc.Saturation };

  fs.writeFileSync(path.join(outDir, 'avatar-scene.bin'), Buffer.concat(chunks));
  fs.writeFileSync(path.join(outDir, 'avatar-scene.json'), JSON.stringify(out, (k, v) => typeof v === 'number' ? Math.round(v * 1e4) / 1e4 : v));
  console.log(out.parts.map(p => `${p.name} ${p.vertices}v ${p.triangles}t ${p.color}`).join('\n'), '\nbin', offset, 'bytes');
})().catch(e => { console.error(e); process.exit(1); });
