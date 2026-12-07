/* Ryzon-specific reward policy; modal and subscription cards use the captured Roblox client. */
(() => {
  const path = location.pathname;
  const profile = /^\/users\/(\d+)\/profile\/?$/.exec(path);
  if (profile) { profileBoostMark(profile[1]); return; }
  const economy = /^\/(upgrades\/robux|robux|plus|premium\/membership)\/?$/.test(path);
  const isPlus = path === '/plus' || path === '/premium/membership';
  const TILE = '[data-testid^="subscription-tile-"],[data-testid^="plus-bundle-card-"]';
  const auth = ['/', '/login', '/newlogin', '/createaccount', '/signup'].includes(path.toLowerCase());
  if (!economy && !auth) return;
  if (auth) {
    if (!sessionStorage.getItem('ryzon-affiliation-v4')) affiliationGate();
    return;
  }

  // Plain DOM so the gate does not depend on the captured React bundles.
  function affiliationGate() {
    const gate = document.createElement('div');
    gate.className = 'ryzon-gate';
    gate.innerHTML = '<div class="ryzon-gate-card" role="dialog" aria-modal="true" aria-labelledby="ryzon-gate-title">'
      + '<h2 id="ryzon-gate-title">A quick heads-up</h2>'
      + '<p>Ryzon is a fan-built project and has no affiliation with, endorsement from, or connection to Roblox Corporation.</p>'
      + '<p>Use a password you have not used anywhere else, and do not enter your Roblox password or private details such as your real name, address or school.</p>'
      + '<p>Roblox and related names and logos are trademarks of Roblox Corporation.</p>'
      + '<label class="ryzon-gate-opt"><input type="checkbox" data-gate-private checked><span>I will keep private details to myself and use a unique password</span></label>'
      + '<label class="ryzon-gate-opt"><input type="checkbox" data-gate-unofficial><span>I understand Ryzon is unofficial and unaffiliated with Roblox</span></label>'
      + '<button class="ryzon-gate-accept loading" type="button" aria-disabled="true">'
      + '<svg aria-hidden="true" width="24" height="24" viewBox="0 0 20 20" fill="none">'
      + '<circle cx="10" cy="10" r="8" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-dasharray="38 12"/>'
      + '</svg><span>Continue</span></button>'
      + '</div>';
    document.body.appendChild(gate);
    const first = gate.querySelector('[data-gate-private]');
    const second = gate.querySelector('[data-gate-unofficial]');
    const accept = gate.querySelector('.ryzon-gate-accept');
    let ready = false;
    const sync = () => {
      const open = first.checked && second.checked;
      if (ready && open) accept.removeAttribute('aria-disabled');
      else accept.setAttribute('aria-disabled', 'true');
    };
    first.addEventListener('change', sync);
    second.addEventListener('change', sync);
    setTimeout(() => { ready = true; accept.classList.remove('loading'); sync(); }, 3000);
    accept.addEventListener('click', () => {
      if (!ready || !(first.checked && second.checked)) return;
      sessionStorage.setItem('ryzon-affiliation-v4', '1');
      gate.remove();
    });
  }
  const ready = setInterval(() => {
    if (!window.React || !window.ReactDOM || !window.ReactStyleGuide?.SimpleModal) return;
    clearInterval(ready);
    const R = window.React, D = window.ReactDOM, Modal = window.ReactStyleGuide.SimpleModal;
    const el = R.createElement;
    function dialog(title, body, seconds = 0, action = 'OK', onAction) {
      const host = document.createElement('div'); document.body.append(host);
      const root = D.createRoot ? D.createRoot(host) : {render: node => D.render(node, host), unmount: () => D.unmountComponentAtNode(host)};
      function Content() {
        const [left, setLeft] = R.useState(seconds);
        R.useEffect(() => { if (!left) return; const t = setTimeout(() => setLeft(left - 1), 1000); return () => clearTimeout(t); }, [left]);
        const close = () => { if (left > 0) return; root.unmount(); host.remove(); onAction?.(); };
        return el(Modal, {show:true, title, body, actionButtonShow:true, actionButtonText:left ? `Please wait (${left})` : action,
          disableActionButton:left > 0, closeable:false, onAction:close, size:'sm'});
      }
      root.render(el(Content));
    }
    if (auth) return;
    let csrf = document.querySelector('meta[name="csrf-token"]')?.dataset.token || '';
    async function request(url, data) {
      const options = data === undefined ? {} : {method:'POST', headers:{'content-type':'application/json','x-csrf-token':csrf}, body:JSON.stringify(data)};
      let response = await fetch(url, options);
      if (response.status === 403 && response.headers.get('x-csrf-token') && data !== undefined) {
        csrf = response.headers.get('x-csrf-token'); options.headers['x-csrf-token'] = csrf; response = await fetch(url, options);
      }
      const body = await response.json();
      if (!response.ok) throw new Error(body.errors?.[0]?.message || 'Please try again.');
      return body;
    }
    let state;
    async function claimPlus() {
      const result = await request('/v1/economy/plus/claim', {});
      dialog('Plus reward claimed', `${result.amount.toLocaleString()} Ryzon currency has been added to your account.`);
    }
    async function load() {
      state = await request('/v1/economy/status').catch(() => null);
    }
    // The hero "Subscribe" button claims Plus (it is free and verified through Discord)
    document.addEventListener('click', event => {
      const hero = isPlus && event.target.closest('button,a');
      if (!hero || hero.closest(TILE) || !/^(Subscribe|Claim Plus)$/.test(hero.textContent.trim())) return;
      event.preventDefault(); event.stopPropagation();
      claimPlus().catch(error => dialog('Plus membership', error.message));
    }, true);
    document.addEventListener('click', event => {
      const tile = event.target.closest(TILE);
      if (!tile || !event.target.closest('button,a')) return;
      event.preventDefault(); event.stopPropagation();
      if (tile.textContent.includes('Boost Plus') && !state?.booster) { dialog('Boost Plus', 'Boost the Ryzon Discord server, then use /refresh to verify your boost.'); return; }
      if (!isPlus) { location.assign('/plus'); return; }
      claimPlus().catch(error => dialog('Plus membership', error.message));
    }, true);
    load();
    // Plus is free: the tiles carry no price
    const hidePrices = () => document.querySelectorAll(TILE.split(',').map(x => x + ' *').join(',')).forEach(n => {
      if (!n.children.length && !n.closest('button,a') && /^(Free|[$€£]\s?\d[\d.,]*(\s*\/\s*\w+)?)$/i.test(n.textContent.trim())) n.style.display = 'none';
    });
    // Plus is free: no "Starts at $x/month" line, no billing text, and claim buttons instead of price buttons
    const tidyPlus = () => {
      if (!isPlus) return;
      document.querySelectorAll('span,p,div').forEach(n => {
        const t = n.textContent.trim();
        if (!n.children.length || n.children.length <= 1) {
          if (/^Starts at\b/.test(t) && n.closest('div')) n.style.display = 'none';
          if (/^By clicking "Subscribe"/.test(t)) n.style.display = 'none';
        }
      });
      document.querySelectorAll('[data-testid^="plus-bundle-card-"] span').forEach(n => {
        const t = n.textContent.trim();
        if (!n.children.length && t === 'Plus 150') n.textContent = 'Ryzon Plus';
        if (!n.children.length && t === 'Plus 2000') n.textContent = 'Boost Plus';
      });
      document.querySelectorAll('h1 > span').forEach(n => {
        const t = n.textContent.trim();
        if (t === 'Our best deal.') n.textContent = 'Free to join.';
        if (t === 'Unlock 20% off.') n.textContent = 'Boost for 10% off.';
      });
      document.querySelectorAll('button,a').forEach(b => {
        const t = b.textContent.trim(), inTile = b.closest(TILE);
        if (inTile && /^\$0(\.00)?\s*\/\s*month$/i.test(t)) { const leaf = [...b.querySelectorAll('*')].find(x => !x.children.length && x.textContent.trim() === t) || b; leaf.textContent = 'Claim'; }
        if (!inTile && t === 'Subscribe') { const leaf = [...b.querySelectorAll('*')].find(x => !x.children.length && x.textContent.trim() === 'Subscribe') || b; leaf.textContent = 'Claim Plus'; }
      });
    };
    hidePrices(); tidyPlus();
    new MutationObserver(() => { hidePrices(); tidyPlus(); }).observe(document.body, { childList: true, subtree: true });
    // The plan marks in front of each tile's name: the Plus icon (Ryzon Plus) and the Boost Plus glyph (behind Features:BoostIcon)
    fetch('/brand/flags.json').then(r => r.json()).catch(() => ({})).then(flags => {
      const mark = () => document.querySelectorAll(TILE).forEach(tile => {
        if (tile.querySelector('.rz-boost, .rz-plus-mark')) return;
        const title = [...tile.querySelectorAll('*')].find(n => !n.children.length && /^(Boost|Ryzon) Plus$/.test(n.textContent.trim()));
        if (!title) return;
        const icon = document.createElement('i'); icon.setAttribute('aria-hidden', 'true');
        if (title.textContent.trim() === 'Boost Plus') {
          if (!flags.boostIcon) return;
          icon.className = 'rz-boost'; icon.style.marginRight = '6px'; icon.style.fontSize = '1.15em';
        } else icon.className = 'icon icon-regular-roblox-plus rz-plus-mark';
        title.insertBefore(icon, title.firstChild);
      });
      mark(); new MutationObserver(mark).observe(document.body, { childList: true, subtree: true });
    });
  }, 100);
  setTimeout(() => clearInterval(ready), 60000);
})();

// Boost Plus members get the original, full-colour mark beside their name on the profile (Features:BoostIcon).
function profileBoostMark(userId) {
  Promise.all([
    fetch('/brand/flags.json').then(r => r.json()).catch(() => ({})),
    fetch('/v1/users/' + userId + '/boost-plus', { credentials: 'same-origin' }).then(r => r.ok ? r.json() : {}).catch(() => ({})),
  ]).then(([flags, who]) => {
    if (!flags.boostIcon || !who.isBoostPlus) return;
    const place = () => {
      if (document.querySelector('.rz-boost-badge')) return;
      // the profile header's badge group (verified / Plus / staff), right after the name; every icon in it is 24x24 with a 4px gap
      const name = document.getElementById('profile-header-title-container-name');
      const row = name && name.nextElementSibling && name.nextElementSibling.classList.contains('inline-flex') ? name.nextElementSibling : null;
      if (!row) return;
      const img = document.createElement('img');
      img.className = 'rz-boost-badge'; img.src = '/brand/boost-plus.png'; img.alt = 'Boost Plus'; img.title = 'Boost Plus';
      img.style.cssText = 'width:24px;height:24px;object-fit:contain;flex:none;display:block;margin:0';
      row.appendChild(img);
    };
    place(); new MutationObserver(place).observe(document.body, { childList: true, subtree: true });
  });
}

/* Footer links (Discord, Redeem): hard-coded DOM fallback so they appear even when the bundle patch doesn't apply. */
(function () {
  function ensure() {
    var uls = document.querySelectorAll('.footer ul.footer-links, footer ul.footer-links');
    for (var u = 0; u < uls.length; u++) {
      var ul = uls[u], priv = null, have = {}, items = ul.children;
      for (var i = 0; i < items.length; i++) {
        var txt = items[i].textContent.trim();
        if (/^Your Privacy Choices/.test(txt)) { priv = items[i]; items[i].style.display = ''; }
        else if (txt === 'Discord' || txt === 'Redeem') { have[txt] = items[i]; items[i].style.display = ''; }
        else if (items[i].style.display !== 'none') items[i].style.display = 'none';
      }
      function add(label, href, ext) {
        if (have[label]) return;
        var li = document.createElement('li'); li.className = 'footer-link';
        var a = document.createElement('a'); a.className = 'text-footer-nav'; a.href = href; a.rel = 'noreferrer'; a.target = ext ? '_blank' : '_self'; a.textContent = label;
        li.appendChild(a); ul.insertBefore(li, priv || null);
      }
      add('Discord', 'https://discord.gg/M2nr4J5VtQ', true); add('Redeem', '/redeem', false);
    }
  }
  var t = null; function sched() { if (t) return; t = setTimeout(function () { t = null; try { ensure(); } catch (e) { } }, 50); }
  new MutationObserver(sched).observe(document.documentElement, { childList: true, subtree: true }); sched();
})();

/* Account settings > Social Networks: Discord link status (avatar, name, Switch) or a Verify Discord button. */
(function () {
  if (!/^\/my\/account/i.test(location.pathname)) return;
  var info = null, busy = false, box = null;
  function load() {
    if (busy) return; busy = true;
    fetch('/auth/discord/me', { credentials: 'same-origin' }).then(function (r) { return r.json(); }).then(function (j) { info = j; busy = false; paint(true); }).catch(function () { busy = false; });
  }
  function h(tag, cls, text) { var e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; }
  function heading() {
    var act = document.querySelector('a.menu-option-content.active');
    if (!act || act.textContent.trim().indexOf('Account info') !== 0) return null;
    return document.querySelector('.tab-pane.active .settings-container-v2') || document.querySelector('.tab-pane.active');
  }
  function build() {
    var wrap = h('div', 'ryzon-social'); wrap.id = 'ryzon-social-networks';
    wrap.appendChild(h('div', 'ryzon-social-title', 'Social Networks'));
    wrap.appendChild(h('div', 'ryzon-social-label', 'Discord'));
    var row = h('div', 'ryzon-social-row');
    if (info && info.linked) {
      var img = h('img', 'ryzon-social-avatar'); img.alt = ''; img.src = info.avatarUrl || '/brand/discord.svg'; row.appendChild(img);
      var meta = h('div', 'ryzon-social-meta');
      meta.appendChild(h('div', 'ryzon-social-name', info.displayName || 'Discord account'));
      if (info.username) meta.appendChild(h('div', 'ryzon-social-user', '@' + info.username));
      var ok = h('div', 'ryzon-social-ok', 'Verified'); meta.appendChild(ok);
      row.appendChild(meta);
      var sw = h('button', 'ryzon-social-btn', 'Switch'); sw.type = 'button';
      sw.onclick = function () { location.href = '/auth/discord?return=' + encodeURIComponent('/my/account'); };
      row.appendChild(sw);
    } else {
      row.appendChild(h('div', 'ryzon-social-user', 'Your Discord account is not verified.'));
      var v = h('button', 'ryzon-social-btn ryzon-social-verify', 'Verify Discord'); v.type = 'button';
      v.onclick = function () { location.href = '/auth/discord?return=' + encodeURIComponent('/my/account'); };
      row.appendChild(v);
    }
    wrap.appendChild(row);
    return wrap;
  }
  function paint(force) {
    var hd = heading();
    var cur = document.getElementById('ryzon-social-networks');
    if (!hd) { if (cur) cur.remove(); return; }
    if (info == null) { load(); return; }
    var host = hd;
    if (cur && !force && cur.parentElement === host) return;
    if (cur) cur.remove();
    host.appendChild(build());
  }
  var t = null; function sched() { if (t) return; t = setTimeout(function () { t = null; try { paint(false); } catch (e) { } }, 100); }
  new MutationObserver(sched).observe(document.documentElement, { childList: true, subtree: true }); sched();
})();

// Avatar page: the desktop app's Accessory Adjustment (sliders) and Edit Profile Picture (person + camera) buttons,
// next to the 2D/3D toggle and styled like it, opening /my/avatar/adjust and /my/avatar/profile-picture
(function () {
  if (!/^\/my\/(avatar|character\.aspx)\/?$/i.test(location.pathname)) return;
  if (!document.getElementById('ryz-builder-icons')) {
    const st = document.createElement('style'); st.id = 'ryz-builder-icons';
    st.textContent = "@font-face{font-family:'BuilderIcons';src:url('/avatar-studio/BuilderIcons-Regular.woff2') format('woff2');font-display:block}"
      + '.ryz-avatar-tools{position:absolute;display:flex;gap:8px;z-index:2}'
      + ".ryz-avatar-tools button{min-width:0;width:40px;padding:0;display:inline-flex;align-items:center;justify-content:center}"
      + ".ryz-avatar-tools i{font-family:'BuilderIcons';font-style:normal;font-size:22px;line-height:1;font-feature-settings:'liga';-webkit-font-smoothing:antialiased}";
    document.head.appendChild(st);
  }
  const TOOLS = [['three-sliders-horizontal', '/my/avatar/adjust', 'Accessory Adjustment'], ['person-photo-camera', '/my/avatar/profile-picture', 'Edit Profile Picture']];
  function place() {
    const toggle = document.querySelector('#UserAvatar .toggle-three-dee');
    const holder = toggle && toggle.parentElement;
    if (!holder) return;
    if (holder.querySelector('.ryz-avatar-tools')) return align();
    const box = document.createElement('div'); box.className = 'ryz-avatar-tools';
    for (const [icon, href, label] of TOOLS) {
      const b = document.createElement('button'); b.type = 'button'; b.className = toggle.className.replace('toggle-three-dee', '').trim();
      b.title = label; b.setAttribute('aria-label', label);
      const i = document.createElement('i'); i.textContent = icon; b.appendChild(i);
      b.addEventListener('click', () => {
        const dark=document.body.classList.contains('dark-theme')||document.documentElement.classList.contains('dark-theme');
        const light=document.body.classList.contains('light-theme')||document.documentElement.classList.contains('light-theme');
        const theme=dark?'dark':light?'light':document.documentElement.dataset.theme;
        if(theme==='dark'||theme==='light'){try{sessionStorage.setItem('ryzon-avatar-theme',theme);}catch(e){}location.href=href+'?theme='+theme;}
        else location.href=href;
      });
      box.appendChild(b);
    }
    if (getComputedStyle(holder).position === 'static') holder.style.position = 'relative';
    holder.appendChild(box);
    align();
  }
  // same row as the toggle, at the left edge of the avatar thumbnail (the toggle sits at its right edge)
  function align() {
    const toggle = document.querySelector('#UserAvatar .toggle-three-dee'), box = document.querySelector('.ryz-avatar-tools'), frame = document.getElementById('UserAvatar');
    if (!toggle || !box || !frame) return;
    const h = box.parentElement.getBoundingClientRect(), t = toggle.getBoundingClientRect(), f = frame.getBoundingClientRect();
    box.style.top = (t.top - h.top) + 'px'; box.style.bottom = 'auto';
    box.style.left = Math.max(0, f.left - h.left + (f.right - t.right)) + 'px';
  }
  addEventListener('resize', align);
  new MutationObserver(place).observe(document.documentElement, { childList: true, subtree: true });
  place();
})();

// Keep standalone avatar screens consistent with the theme currently displayed by the site.
(function(){
 function remember(){
  const h=document.documentElement,b=document.body;
  const dark=h.classList.contains('dark-theme')||b?.classList.contains('dark-theme');
  const light=h.classList.contains('light-theme')||b?.classList.contains('light-theme');
  const theme=dark?'dark':light?'light':h.dataset.theme;
  if(theme==='dark'||theme==='light')try{sessionStorage.setItem('ryzon-avatar-theme',theme);}catch(e){}
 }
 const observer=new MutationObserver(remember);
 observer.observe(document.documentElement,{attributes:true,attributeFilter:['class','data-theme']});
 if(document.body)observer.observe(document.body,{attributes:true,attributeFilter:['class']});
 remember();document.addEventListener('DOMContentLoaded',()=>{if(document.body)observer.observe(document.body,{attributes:true,attributeFilter:['class']});remember();});
})();
