// Gets FRESH Roblox headshots (current renderer) for known R6 outfits on the owner's alt account (owner-approved), then
// restores the alt's original avatar. For each outfit: set R6 + wearing, request a redraw, wait for a new headshot URL,
// save it (research/rendering/alt/<name>-hs150.png) and import Roblox's 3D export (out/files). The session cookie goes only to
// *.roblox.com API hosts; CDN downloads never carry it.
// node tools/alt-headshots.js
const fs = require('fs'); const path = require('path'); const { execFileSync } = require('child_process');
const cookie = fs.readFileSync(path.join(__dirname, '..', '.secrets', 'alt.cookie'), 'utf8').trim();
const OUT = path.join(__dirname, '..', '..', 'research', 'rendering', 'alt');
let csrf = '';
async function api(url, method = 'GET', body) {
  for (let i = 0; i < 2; i++) {
    const r = await fetch(url, { method, headers: { Cookie: '.ROBLOSECURITY=' + cookie, 'content-type': 'application/json', 'x-csrf-token': csrf }, body: body ? JSON.stringify(body) : undefined });
    if (r.status === 403 && r.headers.get('x-csrf-token')) { csrf = r.headers.get('x-csrf-token'); continue; }
    const t = await r.text(); if (!r.ok) throw new Error(method + ' ' + url + ' ' + r.status + ' ' + t.slice(0, 200)); return t ? JSON.parse(t) : {};
  }
}
const sleep = ms => new Promise(r => setTimeout(r, ms));
(async () => {
  const me = await api('https://users.roblox.com/v1/users/authenticated');
  const original = JSON.parse(fs.readFileSync(path.join(OUT, 'original-avatar.json'), 'utf8'));
  const keep = original.assets.filter(a => ['Shirt', 'Pants'].includes(a.assetType.name)).map(a => a.id); // clothing stays on
  const outfits = { bare: [], palhair: [63690008], brownhair: [62234425], charmer: [376548738], spiked: [376524487] };
  const headshotUrl = async () => (await (await fetch(`https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds=${me.id}&size=150x150&format=Png`)).json()).data[0];
  try {
    await api('https://avatar.roblox.com/v1/avatar/set-player-avatar-type', 'POST', { playerAvatarType: 'R6' });
    for (const [name, ids] of Object.entries(outfits)) {
      const before = (await headshotUrl()).imageUrl;
      await api('https://avatar.roblox.com/v2/avatar/set-wearing-assets', 'POST', { assets: [...keep, ...ids].map(id => ({ id })) });
      await api('https://avatar.roblox.com/v1/avatar/redraw-thumbnail', 'POST', {}).catch(e => console.log('redraw:', e.message.slice(0, 80)));
      let d; for (let i = 0; i < 60; i++) { await sleep(3000); d = await headshotUrl(); if (d.state === 'Completed' && d.imageUrl && d.imageUrl !== before) break; }
      if (!d.imageUrl || d.imageUrl === before) { console.log(name, 'no fresh headshot', d.state); continue; }
      fs.writeFileSync(path.join(OUT, name + '-hs150.png'), Buffer.from(await (await fetch(d.imageUrl)).arrayBuffer()));
      const av = await api('https://avatar.roblox.com/v1/avatar'); fs.writeFileSync(path.join(OUT, name + '-avatar.json'), JSON.stringify(av));
      await sleep(5000);
      let m = null;
      for (let i = 0; i < 30 && !m; i++) { // the 3D export renders separately; retry until Roblox has it
        try { m = execFileSync('node', [path.join(__dirname, 'import-roblox-3d.js'), String(me.id)], { env: { ...process.env, RBX_COOKIE_FILE: path.join(__dirname, '..', '.secrets', 'alt.cookie') }, stdio: ['ignore', 'pipe', 'ignore'] }).toString().split(' ')[0]; } catch { await sleep(4000); }
      }
      if (!m) { console.log(name, 'headshot saved, 3D export not ready'); continue; }
      fs.writeFileSync(path.join(OUT, name + '-manifest.txt'), m);
      console.log(name, 'fresh headshot + 3D', m);
    }
  } finally {
    // restore: original avatar type, body colours and wearing list
    await api('https://avatar.roblox.com/v1/avatar/set-player-avatar-type', 'POST', { playerAvatarType: original.playerAvatarType }).catch(e => console.log('restore type failed', e.message));
    await api('https://avatar.roblox.com/v2/avatar/set-wearing-assets', 'POST', { assets: original.assets.map(a => a.meta ? { id: a.id, meta: a.meta } : { id: a.id }) }).catch(e => console.log('restore wearing failed', e.message));
    await api('https://avatar.roblox.com/v1/avatar/redraw-thumbnail', 'POST', {}).catch(() => {});
    const now = await api('https://avatar.roblox.com/v1/avatar');
    console.log('restored:', now.playerAvatarType, now.assets.map(a => a.id).sort().join(',') === original.assets.map(a => a.id).sort().join(',') ? 'wearing matches original' : 'WEARING DIFFERS');
  }
})().catch(e => { console.error('ERROR', e.message); process.exit(1); });
