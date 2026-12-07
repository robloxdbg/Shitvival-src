// Imports Roblox's own avatar-3d export of a user (reference data for tuning the renderer): manifest, OBJ, MTL, textures,
// re-stored under md5 names in out/files with the MTL/manifest rewritten. Prints the new manifest hash.
// node tools/import-roblox-3d.js <userId> | asset:<assetId>      (session cookie from RBX_COOKIE_FILE, sent only to thumbnails.roblox.com)
const fs = require('fs'); const zlib = require('zlib'); const crypto = require('crypto'); const path = require('path');
const DIR = path.join(__dirname, '..', 'out', 'files');
const host = h => { let t = 31; for (const c of h) t ^= c.charCodeAt(0); return `https://t${t % 8}.rbxcdn.com/${h}`; };
const get = async u => { const r = await fetch(u); if (!r.ok) throw new Error(u + ' ' + r.status); let b = Buffer.from(await r.arrayBuffer()); if (b[0] === 0x1f && b[1] === 0x8b) b = zlib.gunzipSync(b); return b; };
const store = b => { const h = crypto.createHash('md5').update(b).digest('hex'); fs.writeFileSync(path.join(DIR, h), b); return h; };
(async () => {
  const cookie = fs.readFileSync(process.env.RBX_COOKIE_FILE, 'utf8').trim();
  const arg = process.argv[2]; // <userId> or asset:<assetId>
  const api = arg.startsWith('asset:') ? 'https://thumbnails.roblox.com/v1/assets-thumbnail-3d?assetId=' + arg.slice(6) : 'https://thumbnails.roblox.com/v1/users/avatar-3d?userId=' + arg;
  const p = await (await fetch(api, { headers: { Cookie: '.ROBLOSECURITY=' + cookie } })).json();
  const man = JSON.parse(await get(p.imageUrl));
  const map = {}; for (const t of man.textures) map[t] = store(await get(host(t)));
  let mtl = (await get(host(man.mtl))).toString(); for (const [a, b] of Object.entries(map)) mtl = mtl.split(a).join(b);
  const out = { ...man, mtl: store(Buffer.from(mtl)), obj: store(await get(host(man.obj))), textures: Object.values(map) };
  console.log(store(Buffer.from(JSON.stringify(out))), JSON.stringify(man.camera));
})().catch(e => { console.error(e.message); process.exit(1); });
