// node tools/build-avatar.js <avatar-description.json> [outDir]  -> writes avatar-3d files, prints the manifest hash
const fs = require('fs'); const avatar = require('../src/avatar'); const ex = require('../src/export3d');
(async () => {
  const desc = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
  const t = Date.now(); const a = await avatar.buildR6(desc);
  const out = ex.write(a, process.argv[3] || 'out/files');
  console.log(JSON.stringify({ ms: Date.now() - t, groups: a.groups.map(g => g.name), ...out }));
})().catch(e => { console.error(e); process.exit(1); });
