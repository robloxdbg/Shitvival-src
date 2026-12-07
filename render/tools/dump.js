// Dumps a Roblox model's instance tree: node tools/dump.js <file|assetId> [classFilterRegex]
const { parse } = require('../src/rbxm'); const fs = require('fs'); const assets = require('../src/assets');
(async () => {
  const a = process.argv[2]; const buf = fs.existsSync(a) ? fs.readFileSync(a) : await assets.get(a);
  const m = parse(buf); const skip = process.argv[3] ? new RegExp(process.argv[3]) : /Script|Animation|Sound|Value$/;
  const f = v => v && v.p ? '[' + v.p.map(x => +x.toFixed(3)) + ' | ' + v.r.map(x => +x.toFixed(3)) + ']' : v && v.ClassName ? '<' + v.Name + '>' : Array.isArray(v) ? JSON.stringify(v.map(x => typeof x === 'number' ? +x.toFixed(3) : x)) : typeof v === 'number' ? +v.toFixed(4) : v;
  const keys = ['Size', 'size', 'CFrame', 'C0', 'C1', 'Part0', 'Part1', 'MeshType', 'Scale', 'Offset', 'MeshId', 'MeshID', 'TextureID', 'TextureId', 'Texture', 'ShirtTemplate', 'PantsTemplate', 'Graphic', 'Face', 'Color3uint8', 'Color', 'Transparency', 'BrickColor', 'Position', 'Orientation', 'AttachmentPoint', 'Value', 'InitialSize'];
  const walk = (x, d) => { if (skip.test(x.ClassName) && d > 0) return; const p = x.props;
    console.log(' '.repeat(d) + x.ClassName + ' "' + x.Name + '" ' + keys.filter(k => p[k] !== undefined && p[k] !== '').map(k => k + '=' + f(p[k])).join(' '));
    x.children.forEach(c => walk(c, d + 2)); };
  m.roots.forEach(r => walk(r, 0));
})();
