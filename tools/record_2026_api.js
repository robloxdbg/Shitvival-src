





const { chromium } = require('playwright');
const fs = require('fs'); const path = require('path');
const ROOT = path.join(__dirname, '..'); const OUT = path.join(ROOT, 'research', '2026-api');
(async () => {
  const cookie = fs.readFileSync(process.env.RBX_COOKIE_FILE || path.join(ROOT, 'render', '.secrets', 'alt.cookie'), 'utf8').trim().replace(/^\.ROBLOSECURITY=/, '');
  const me = await (await fetch('https://users.roblox.com/v1/users/authenticated', { headers: { cookie: '.ROBLOSECURITY=' + cookie } })).json();
  const scrub = s => s == null ? s : String(s).split(String(me.id)).join('[[RBX:USERID]]').split(me.name).join('[[RBX:USERNAME]]').split(me.displayName).join('[[RBX:DISPLAYNAME]]');
  fs.mkdirSync(OUT, { recursive: true });
  const b = await chromium.launch();
  for (const arg of process.argv.slice(2)) {
    const [name, p] = arg.split(/=(.*)/s);
    const c = await b.newContext({ viewport: { width: 1280, height: 900 }, userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36' });
    if (!process.env.ANON) await c.addCookies([{ name: '.ROBLOSECURITY', value: cookie, domain: '.roblox.com', path: '/', secure: true, httpOnly: true }]); 
    const page = await c.newPage(); const log = [];
    page.on('response', async r => {
      const u = new URL(r.url()); if (!/\.roblox\.com$/.test(u.hostname) || r.request().resourceType() === 'document') return;
      if (/^(www\.)?roblox\.com$/.test(u.hostname) && /\.(js|css|png|svg|woff2?)$/.test(u.pathname)) return;
      let body = null; try { body = (await r.text()).slice(0, 200000); } catch {}
      log.push({ method: r.request().method(), url: scrub(r.url()), requestBody: scrub(r.request().postData()), status: r.status(), responseBody: scrub(body) });
    });
    try { await page.goto('https://www.roblox.com' + p.replace('{me}', me.id), { timeout: 60000 }); await page.waitForTimeout(10000); } catch (e) { console.log(name, 'nav error', e.message); }
    fs.writeFileSync(path.join(OUT, name + '.json'), JSON.stringify(log, null, 1));
    console.log(name, log.length, 'calls');
    await c.close();
  }
  await b.close();
})();
