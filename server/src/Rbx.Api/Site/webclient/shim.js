// Runs first on /games/start and at the top of the engine's worker scripts (WebClientController prepends it to WebClient.js).
// Roblox's page and engine call *.roblox.com / *.rbxcdn.com directly; here those requests go to this site's /proxy/<url>,
// which the API maps onto its own /_h/<service> routes (same origin, so the session cookie is sent).
(() => {
  if (self.__ryzonShim) return;
  self.__ryzonShim = true;
  const origin = self.location.origin;
  const hostRe = /(^|\.)(roblox\.com|rbxcdn\.com|rbxinfra\.com|robloxlabs\.com)$/;
  const toProxy = (u) => origin + '/proxy/' + u;
  const rewrite = (u) => {
    try {
      const x = new URL(u, self.location.href);
      if (x.origin !== origin && hostRe.test(x.hostname)) return toProxy(x.href);
    } catch (e) {}
    return u;
  };
  // The play page's "leave for www.roblox.com" step (patched in by WebClientController). Sign-in goes to this site's login; any other
  // reason is shown on the page. A page that already came back with wasmRedirect=1 never redirects again (no loop).
  self.__ryzonRedirect = (reason, path) => {
    console.error('[Ryzon] web client refused to start:', reason, path);
    if (/^\/login/.test(path) && !/[?&]wasmRedirect=1/.test(self.location.search)) { self.location.replace(path); return; }
    const box = document.createElement('div');
    box.style.cssText = 'position:fixed;left:0;right:0;top:0;z-index:2147483647;background:#1b1d22;color:#fff;font:14px sans-serif;padding:14px 18px';
    box.textContent = 'The web client could not start (' + reason + '). Use the Ryzon app to play: ' + self.location.origin + '/games/' + (new URLSearchParams(self.location.search).get('placeId') || '');
    (document.body || document.documentElement).appendChild(box);
  };
  // Belt and braces: whatever else tries to send this page to Roblox's own site is cancelled and reported.
  if (self.navigation && self.navigation.addEventListener) self.navigation.addEventListener('navigate', (e) => {
    try {
      const u = new URL(e.destination.url);
      if (u.origin !== self.location.origin && hostRe.test(u.hostname) && e.cancelable) {
        e.preventDefault();
        self.__ryzonRedirect('navigation to ' + u.hostname, u.pathname + u.search);
      }
    } catch (x) {}
  });
  const proxy = { url: toProxy, authHeaders: () => ({}) };
  // WasmPlayer.js only takes this path off *.roblox.com. The session is the browser's own cookie on this origin (sent with every
  // /proxy/ request), so the engine's "auth cookie" is a placeholder; baseUrl keeps the engine building https://<service>.roblox.com URLs.
  self.__wasmDevSettings = Object.assign(self.__wasmDevSettings || {}, {
    apiProxy: proxy, cdnProxy: proxy, baseUrl: 'www.roblox.com', authCookie: 'ryzon-session',
    isCookieFromPool: () => false, allocateCookieFromPool: async () => null, setAuthCookie: () => {},
    getFlagOverrides: () => (self.__rbxLocalFlagOverrides || {}),
  });
  const nativeFetch = self.fetch && self.fetch.bind(self);
  if (nativeFetch) self.fetch = (input, init) => {
    if (typeof input === 'string' || input instanceof URL) return nativeFetch(rewrite(String(input)), init);
    if (input && input.url) { const u = rewrite(input.url); if (u !== input.url) return nativeFetch(new Request(u, input), init); }
    return nativeFetch(input, init);
  };
  if (self.XMLHttpRequest) {
    const open = XMLHttpRequest.prototype.open;
    XMLHttpRequest.prototype.open = function (m, u, ...rest) { return open.call(this, m, rewrite(String(u)), ...rest); };
  }
  if (self.navigator && navigator.sendBeacon) {
    const beacon = navigator.sendBeacon.bind(navigator);
    navigator.sendBeacon = (u, d) => beacon(rewrite(String(u)), d);
  }
  // The engine's local-relay transport (WebSocket -> UDP on the API host) is this site's /local-relay.
  const NativeWS = self.WebSocket;
  if (NativeWS) {
    self.WebSocket = function (url, protocols) {
      const s = String(url);
      if (s === 'wss://localhost/local-relay') url = (self.location.protocol === 'https:' ? 'wss' : 'ws') + '://' + self.location.host + '/local-relay';
      return protocols === undefined ? new NativeWS(url) : new NativeWS(url, protocols);
    };
    self.WebSocket.prototype = NativeWS.prototype;
    Object.assign(self.WebSocket, { CONNECTING: 0, OPEN: 1, CLOSING: 2, CLOSED: 3 });
  }
})();
