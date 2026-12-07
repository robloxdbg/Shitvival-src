(function () {
  var ICON = '<svg viewBox="0 0 127.14 96.36" width="20" height="20" fill="currentColor" aria-hidden="true" focusable="false">'
    + '<path d="M107.7,8.07A105.15,105.15,0,0,0,81.47,0a72.06,72.06,0,0,0-3.36,6.83A97.68,97.68,0,0,0,49,6.83,72.37,72.37,0,0,0,45.64,0,105.89,105.89,0,0,0,19.39,8.09C2.79,32.65-1.71,56.6.54,80.21h0A105.73,105.73,0,0,0,32.71,96.36,77.7,77.7,0,0,0,39.6,85.25a68.42,68.42,0,0,1-10.85-5.18c.91-.66,1.8-1.34,2.66-2a75.57,75.57,0,0,0,64.32,0c.87.71,1.76,1.39,2.66,2a68.68,68.68,0,0,1-10.87,5.19,77,77,0,0,0,6.89,11.1A105.25,105.25,0,0,0,126.6,80.22h0C129.24,52.84,122.09,29.11,107.7,8.07ZM42.45,65.69C36.18,65.69,31,60,31,53s5-12.74,11.43-12.74S54,46,53.89,53,48.84,65.69,42.45,65.69Zm42.24,0C78.41,65.69,73.25,60,73.25,53s5-12.74,11.44-12.74S96.23,46,96.12,53,91.08,65.69,84.69,65.69Z"/>'
    + '</svg>';

  function el(tag, cls, text) {
    var node = document.createElement(tag);
    if (cls) node.className = cls;
    if (text) node.textContent = text;
    return node;
  }

  // The login page switches between log in and sign up without reloading, so the
  // mode has to be read every time the button is painted, not once at startup.
  function isSignup() {
    var birthday = document.querySelector('#birthday');
    return document.body.classList.contains('signup')
      || /(^|[?&])mode=signup/.test(location.search)
      || /^\/(signup|CreateAccount)/i.test(location.pathname)
      || (birthday !== null && birthday.offsetParent !== null);
  }

  // Only the account page has this exact form; other pages have forms too (search,
  // settings) and used to get a stray Discord button.
  function isAuthPage() {
    return !!(document.getElementById('form') && document.getElementById('username') && document.getElementById('password'));
  }

  var box = null;
  var state = { verified: false };

  function paint() {
    if (!isAuthPage()) {
      if (box && box.parentNode) box.parentNode.removeChild(box);
      box = null;
      return;
    }
    if (!box || !box.parentNode) box = document.querySelector('.ryzon-discord-verify');
    if (!box) {
      box = el('div', 'ryzon-discord-verify');
      var form = document.getElementById('form');
      if (form && form.parentNode) form.parentNode.insertBefore(box, form);
      else return;
    }
    var signup = isSignup();
    box.textContent = '';

    var label = state.verified ? 'Discord verified' : (signup ? 'Verify with Discord' : 'Login with Discord');
    var button = el('a', 'ryzon-discord-btn');
    button.href = state.verified ? '#' : '/auth/discord';
    button.innerHTML = ICON + '<span>' + label + '</span>';
    if (state.verified) {
      button.classList.add('is-verified');
      button.setAttribute('aria-disabled', 'true');
    }
    box.appendChild(button);

  }

  function refresh() {
    return fetch('/auth/discord/verified?ts=' + Date.now(), { credentials: 'same-origin', cache: 'no-store' })
      .then(function (response) { return response.json(); })
      .then(function (next) { state = next || { verified: false }; paint(); })
      .catch(function () { state = { verified: false }; paint(); });
  }

  paint();
  refresh();
  addEventListener('pageshow', refresh);
  addEventListener('focus', refresh);
  addEventListener('popstate', paint);
  document.addEventListener('visibilitychange', function () { if (!document.hidden) refresh(); });
  // The tab links rewrite their own hrefs, so watch the body class instead.
  new MutationObserver(paint).observe(document.body, { attributes: true, attributeFilter: ['class'] });
  document.addEventListener('click', function (e) {
    var a = e.target && e.target.closest ? e.target.closest('a') : null;
    if (a && (a.id === 'tab-login' || a.id === 'tab-signup')) setTimeout(paint, 0);
  }, true);
})();

// ---- Passkeys by Discord ---------------------------------------------------------------------------------------------
// Roblox's passkey dialogs call navigator.credentials.create/get. Here the "authenticator" is the Ryzon bot: it DMs a six-digit
// code to the linked Discord account, the person types it in a small prompt, and the code travels back inside the credential
// object the dialogs already know how to serialise. The server (PasskeyController) checks it instead of a signature.
(function () {
  if (window.__ryzonPasskeys) return;
  window.__ryzonPasskeys = true;

  function b64url(bytes) {
    var s = ''; bytes = new Uint8Array(bytes);
    for (var i = 0; i < bytes.length; i++) s += String.fromCharCode(bytes[i]);
    return btoa(s).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  }
  function utf8(text) { return new TextEncoder().encode(text).buffer; }
  function cancelled() { var e = new Error('The prompt was cancelled.'); e.name = 'NotAllowedError'; e.code = 11; return e; }

  function post(path, body) {
    return fetch(path, {
      method: 'POST', credentials: 'include',
      headers: { 'content-type': 'application/json', 'x-csrf-token': (document.querySelector('meta[name="csrf-token"]') || {}).content || '' },
      body: JSON.stringify(body)
    }).then(function (r) {
      return r.text().then(function (t) {
        var j = null; try { j = JSON.parse(t); } catch (e) { }
        if (!r.ok) throw new Error((j && j.errors && j.errors[0] && j.errors[0].message) || 'Something went wrong.');
        return j;
      });
    });
  }

  var STYLE = '.ryz-pk{position:fixed;inset:0;z-index:100000;background:rgba(0,0,0,.6);display:flex;align-items:center;justify-content:center;font-family:inherit}'
    + '.ryz-pk-box{background:var(--ryz-pk-bg,#fff);color:var(--ryz-pk-fg,#191919);border-radius:12px;padding:24px;width:min(380px,calc(100vw - 32px));box-shadow:0 10px 40px rgba(0,0,0,.4)}'
    + '.dark-theme .ryz-pk-box{--ryz-pk-bg:#232527;--ryz-pk-fg:#fff}'
    + '.ryz-pk h3{margin:0 0 8px;font-size:20px;font-weight:700}.ryz-pk p{margin:0 0 14px;font-size:14px;opacity:.8}'
    + '.ryz-pk input{width:100%;box-sizing:border-box;font-size:24px;letter-spacing:8px;text-align:center;padding:10px;border-radius:8px;border:1px solid rgba(128,128,128,.5);background:transparent;color:inherit}'
    + '.ryz-pk-err{color:#e8503a;font-size:13px;min-height:18px;margin-top:8px}'
    + '.ryz-pk-row{display:flex;gap:8px;justify-content:flex-end;margin-top:14px}'
    + '.ryz-pk button{border:0;border-radius:8px;padding:10px 16px;font-size:14px;font-weight:600;cursor:pointer}'
    + '.ryz-pk-ok{background:#5865f2;color:#fff}.ryz-pk-no{background:rgba(128,128,128,.25);color:inherit}.ryz-pk button:disabled{opacity:.5;cursor:default}';

  // Sends the DM and asks for the code. Resolves with the code, rejects when the person cancels.
  function askCode(what) {
    return new Promise(function (resolve, reject) {
      if (!document.getElementById('ryz-pk-style')) { var st = document.createElement('style'); st.id = 'ryz-pk-style'; st.textContent = STYLE; document.head.appendChild(st); }
      var wrap = document.createElement('div'); wrap.className = 'ryz-pk';
      wrap.innerHTML = '<div class="ryz-pk-box" role="dialog" aria-modal="true"><h3></h3><p></p><input inputmode="numeric" maxlength="6" autocomplete="one-time-code" placeholder="000000"><div class="ryz-pk-err"></div>'
        + '<div class="ryz-pk-row"><button class="ryz-pk-no" type="button">Cancel</button><button class="ryz-pk-ok" type="button" disabled>Confirm</button></div></div>';
      var q = function (s) { return wrap.querySelector(s); };
      q('h3').textContent = 'Check your Discord';
      q('p').textContent = 'Sending a code to your Discord direct messages…';
      var input = q('input'), err = q('.ryz-pk-err'), ok = q('.ryz-pk-ok');
      function done(fn, v) { document.body.removeChild(wrap); fn(v); }
      q('.ryz-pk-no').onclick = function () { done(reject, cancelled()); };
      ok.onclick = function () { done(resolve, input.value.trim()); };
      input.oninput = function () { input.value = input.value.replace(/\D/g, ''); ok.disabled = input.value.length !== 6; };
      input.onkeydown = function (e) { if (e.key === 'Enter' && !ok.disabled) ok.click(); };
      document.body.appendChild(wrap);
      post('/v1/discord/dm-code/send', { purpose: 'passwordless' }).then(function () {
        q('p').textContent = 'Ryzon sent a 6-digit code to your Discord DMs. Enter it to ' + what + '.';
        input.focus();
      }).catch(function (e) {
        q('p').textContent = '';
        err.textContent = e.message;
      });
    });
  }

  function clientData(type, challenge, code) {
    return utf8(JSON.stringify({ type: type, challenge: b64url(challenge || new Uint8Array(0)), origin: location.origin, ryzonCode: code }));
  }

  // A browser without WebAuthn still gets the passkey cards: the bot is the authenticator.
  if (typeof window.PublicKeyCredential === 'undefined') {
    window.PublicKeyCredential = function PublicKeyCredential() { };
  }
  window.PublicKeyCredential.isUserVerifyingPlatformAuthenticatorAvailable = function () { return Promise.resolve(true); };
  window.PublicKeyCredential.isConditionalMediationAvailable = function () { return Promise.resolve(false); };

  var creds = navigator.credentials || {};
  try {
    Object.defineProperty(navigator, 'credentials', {
      configurable: true,
      value: {
        get: function (opts) {
          if (!opts || !opts.publicKey) return creds.get ? creds.get.apply(creds, arguments) : Promise.resolve(null);
          return askCode('confirm it is you').then(function (code) {
            var id = (opts.publicKey.allowCredentials && opts.publicKey.allowCredentials[0] && opts.publicKey.allowCredentials[0].id) || crypto.getRandomValues(new Uint8Array(16)).buffer;
            return {
              id: b64url(id), rawId: id, type: 'public-key', authenticatorAttachment: 'platform',
              response: { authenticatorData: new Uint8Array(37).buffer, clientDataJSON: clientData('webauthn.get', opts.publicKey.challenge, code), signature: new Uint8Array(0).buffer, userHandle: new Uint8Array(0).buffer },
              getClientExtensionResults: function () { return {}; }
            };
          });
        },
        create: function (opts) {
          if (!opts || !opts.publicKey) return creds.create ? creds.create.apply(creds, arguments) : Promise.resolve(null);
          return askCode('add this passkey').then(function (code) {
            var id = crypto.getRandomValues(new Uint8Array(16)).buffer;
            return {
              id: b64url(id), rawId: id, type: 'public-key', authenticatorAttachment: 'platform',
              response: {
                attestationObject: utf8('ryzon-discord'), clientDataJSON: clientData('webauthn.create', opts.publicKey.challenge, code),
                getTransports: function () { return ['internal']; }
              },
              getClientExtensionResults: function () { return {}; }
            };
          });
        },
        store: function () { return Promise.resolve(); },
        preventSilentAccess: function () { return Promise.resolve(); }
      }
    });
  } catch (e) { }
})();
