# Changes

## Current status (2026-11-30)

- Signed-out visitors only get the login page; every other page 302s to `/?returnUrl=...`.
- "Roblox -> Ryzon" branding is baked into captures, page templates, manifest titles and
  cached localization bundles, not renamed at runtime. Re-run after new captures/cache:
  `python C:\Users\Administrator\ryzon\tools\bake_brand.py`.

## 2026-11-30 - Trim footer and sidebar, rebrand page titles

Requested: drop About Us, Jobs, Newsroom, Parents, Buy Gift Cards, Help, Terms,
Accessibility, Privacy and Sitemap from the footer but keep "Your Privacy Choices",
centred. Drop Newsroom, Official Store, Buy Gift Cards and The Great Build from the
sidebar, keeping the event card as a template for future game events. Fix page titles
that still read "Roblox".

### What changed

- Footer link arrays (`Q` and `J` in the cached footer bundle) now hold only
  `your-privacy-choices`. The other nine entries are gone from the markup, not hidden.
- `.container-footer ul{justify-content:center !important}` appended to the cached
  stylesheets that define `container-footer`.
- Left-nav config: the `blog` (Newsroom), `shop` (Official Store) and `giftcards`
  (Buy Gift Cards) entries are deleted.
- `Mt` (The Great Build card) now starts with `return null;` behind a comment. Delete
  that line to bring the event card back for a game event.
- `reference/captures/2026-live/manifest.json`: page titles rebranded Roblox -> Ryzon.

### Follow-up: sidebar items that were rendered in code

Newsroom, Official Store and Buy Gift Cards also existed as JSX nodes in the
Navigation bundle (`C6` links and the `C7` shop button), so removing the config
entries alone left them on screen. `tools/patch-chrome.ps1` step 4 deletes those
JSX nodes; the shop component `C7` and the giftcards link are gone from the list.

The privacy panel (`Feature.Privacy` strings) now reads "Ryzon doesn't use your
data" with a short "we don't sell or share your personal information" body
instead of the Global Privacy Control copy.
### Cache busting

ryzon.wtf sits behind a Cloudflare tunnel that caches js/css for four hours keyed
on the URL alone, so editing a cached bundle is invisible until the URL changes.
`tools/patch-chrome.ps1 -Bust` increments `?v=N` on every `js.rbxcdn.com` /
`css.rbxcdn.com` reference in the captures. `CdnController` strips `v=` from its
cache key and from the upstream URL, so the bust only affects Cloudflare.

Run `tools\patch-chrome.ps1 -Bust` after any bundle edit, then commit the captures.
### Sidebar event card

Where "The Great Build" promo used to sit, the left nav now shows one of two
looped clips picked at random on each page load (`Math.random()`), muted, with
`aspect-ratio:1/1` and `object-fit:cover` so it occupies exactly the square the
original banner did. The Great Build component is kept below the new `return`
and is unreachable, so a future game event only needs that line deleted.

Clips live in `pages/archived-static/js/` and are served by the `/cdn/js/{file}`
fallback in `CdnController` (`/cdn/js/event-a.mp4`, `/cdn/js/event-b.mp4`).
`tools/media/` holds the source files; the patcher copies them into place.
### Navigation bundle repair

The first attempt at the event card closed the component early and left the
original body outside it, so the bundle stopped parsing and the whole left nav
disappeared. The capture was rebuilt from the pristine `*.bak` copy and every
edit re-applied as an exact string replacement, then checked with `node --check`
before it was written back.

Rules for editing these bundles: never use a regex across JSX nodes, and never
close a component you are only prefixing. `tools/patch-chrome.ps1 -Verify` prints
a bracket balance for the navigation bundle as a cheap smoke test.
### Account menu

`settingsUrl` in the Navigation bundle lists the dropdown entries; removing
`quickLogin` and `safetySupport` drops "Quick Sign In" and "Help & Safety"
without touching the translation bundles that still carry the strings.

The sidebar clip is now wrapped in `<a href="/communities/1/Ryzon">`, so clicking
it opens the Ryzon community page.
### Locale switcher

`Site/LocaleController.cs` implements the three routes the footer's language
select calls (`get-supported-locales`, `user-localization-locus-supported-locales`,
`set-user-supported-locale`). The choice is stored in the `RobloxLocale` cookie and
in a `user_locales` table. `SiteLocale.Apply` stamps `<html lang>` and swaps the
`TranslationResources` hash when `pages/locales.json` has an entry for the locale.

The endpoints are exempted from the anonymous GET gate in `Program.cs`.

Per-locale `TranslationResources` hashes are not derivable from public Roblox pages
(the login page ignores `RobloxLocale` and `Accept-Language`), so `locales.json` is
empty for now and only the document language changes.
### Translation layer

Roblox resolves UI strings through one call:

```js
getTranslationResource(ns) -> {...LangDynamicDefault[ns], ...Roblox.Lang[ns], ...LangDynamic[ns]}
```

So instead of swapping bundles, `SiteLocale.Apply` injects a small
`window.Roblox.LangDynamic` catalogue before `</head>` when the `RobloxLocale`
cookie is set. `LangDynamic` is the last merge, so our values win over the English
catalogs baked into the bundles. The footer `<select id="language-switcher">` is
Roblox's own component and needs no changes.

Catalogues live in `pages/i18n/<locale>.json` as
`{"<Namespace>": {"<Key>": "<translation>"}}`. A locale with no file falls back to
English. `i18n/de-de.json` is the first one and covers navigation, the account
menu and the common button labels.

Verified: `Cookie: RobloxLocale=de-de` returns `lang="de-de"` plus the injected
catalogue; without the cookie the page is untouched.
### Locale switch payload

The footer dropdown is Roblox's `useMutation` hook, which posts:

```js
postUntyped(localeApi + "/v1/locales/set-user-supported-locale",
            { supportedLocaleCode: localeToLowercaseUnderscore(code) }, { credentials: "include" })
postUntyped(authApi + "/v2/session/refresh", "", { credentials: "include" })
```

Note the field name `supportedLocaleCode` and the underscore form (`de_de`, not
`de-de`). `LocaleController` normalises both, sets the `RobloxLocale` cookie and
returns `{"success":true}`. `/v2/session/refresh` must answer 200 or the client
aborts before reloading, so it is stubbed to an empty 200.
### Locale list shape

`localeDataStore.getLocalesWithCache` resolves the response **body** and the
switcher then reads `t.data`:

```js
localeDataStore.getLocalesWithCache(6e5).then(t => setState({supportedLocales: sort(t.data)}))
```

so `get-supported-locales` returns the list under both `supportedLocales` and
`data`. The user endpoint also returns `ugc.locale` because signed-in callers read
`t.data.ugc.locale` while anonymous ones read `t.data.signupAndLogin.locale`.
Without these the sort throws, `supportedLocales` stays empty and the `<select>`
is not rendered at all (`n.length > 0` guard).
### Locale object shape

The switcher filters on `locale.language.languageCode` (nested), not a flat
`languageCode`:

```js
e.filter(x => x.isEnabledForFullExperience && 2 === x.locale.language.languageCode.length)
```

`LocaleDto` therefore exposes a nested `language` object alongside the flat
fields. With only the flat field the filter throws and the list collapses to the
current locale.
### Locale list cache

`getLocalesWithCache` stores the list in web storage for ten minutes under
`Roblox.Api.Locales.getLocales`. An entry written by an older build keeps the
dropdown empty even after the API is fixed, so every served page drops that key
before the app boots.
### Switcher fallback

`pages/i18n/switcher.js` is inlined before `</body>` on every page. If Roblox's component renders the select empty it fills it with the 18 locales. It never creates a control of its own. Changing
it posts `supportedLocaleCode` and reloads.

This exists because the React data path could not be made to populate the control
reliably; the API and the catalogue are independent of it.
### Locale middleware

Only `Live2026Controller` used to call `SiteLocale.Apply`, so every page served by
`PagesController`, `CatalogPageController`, `GamePageController` and friends came
back untouched - no `<html lang>`, no `LangDynamic`, no switcher. `LocaleHtmlMiddleware`
now buffers HTML responses and applies the transform centrally, and `Apply` is
idempotent (guards on a `<!--loc-->` marker) so the controllers that already call
it are unaffected.
### Deploy was silently failing

`deploy.ps1` killed the process, ran robocopy, restarted the task - but the app
came back before robocopy could take the lock on `Rbx.Api.dll`, so the copy
failed with ERROR 32 and exit code 8 was ignored. `api-rel\Rbx.Api.dll` stayed at
an hours-old build while every build "succeeded" into staging.

`tools/deploy.ps1` waits for the process to actually exit, retries the copy, and
compares SHA256 of staging against api-rel before starting the task. That check is
what caught it.
### Reproducing

    powershell -File tools\patch-chrome.ps1

Idempotent; defaults to `C:\Users\Administrator\ryzon`. Re-run after new captures or a
rebuilt `pages/cache`. The bundle edits live in `pages/cache`, which is not tracked, so
this script is the source of truth for them.

## 2026-11-30 - Lock the site behind sign-in, remove signed-out page rendering

Requested: on ryzon, no page may be viewed while signed out; delete the signed-out
navbar / page rendering; only the sign-in/sign-up page stays reachable. Recorded here
so the next agent (Claude) knows what was done.

### Behaviour now

Anonymous visitors (no `rbx_session` / `.ROBLOSECURITY` cookie):

| Request | Result |
| --- | --- |
| `GET /` | 200 - the custom Log in / Sign up page |
| `GET /login`, `/newlogin` | 302 to `/` |
| `GET /signup`, `/CreateAccount`, `/account/signupredir` | 302 to `/?mode=signup` |
| `GET /home`, `/charts`, `/catalog`, `/games/...`, `/users/...`, `/download`, `/trade(s)`, etc. | 302 to `/?returnUrl=<original path+query>` |
| `GET /creator-hub`, `/creator-studio`, `/_h/create...` | 302 to `/?returnUrl=...` (on `create.*` hosts: 302 to `https://<apex>/`) |
| unknown path / `_404` | 302 to `/?returnUrl=...` (no 404 page leaks) |
| `/pages/*`, `/brand/*`, `/cdn/*`, `/js/*`, `/css/*`, `/fonts/*`, `/images/*`, `/thumbs/*`, `/uploaded-assets/*`, `/landing-assets/*`, `/group-images/*` | served (needed to render the login page) |
| `/_h/*` (APIs), `/__admin/*`, `/health`, `/download/client` | not gated |

Signed-in visitors still get every page exactly as before. The login page's
`returnUrl` query is honoured, so an anonymous deep link redirects back after login.

### Code changes

`server/src/Rbx.Api/Program.cs`
- Added an auth-gate middleware after `UseMiddleware<SessionMiddleware>()` (line ~136)
  and before `MapControllers()`. It only gates GET/HEAD; POST/PUT/etc. APIs are
  untouched. It redirects anonymous page requests as in the table above.
- Public path prefixes are listed in the middleware itself (`publicPath`). If a new
  static-asset prefix is added, add it there.

`server/src/Rbx.Api/Site/Live2026Controller.cs`
- `Serve(...)` no longer takes `requireAuth`; it always requires a signed-in user and
  redirects to `/` otherwise.
- Deleted the anonymous branch that stripped the `user-data` meta tag and rewrote
  `#wrap` to `class="wrap no-gutter-ads logged-out"` (this is what produced the
  signed-out navbar). Also deleted the `UserDataMeta` and `WrapClass` regexes.
- `PageNotFound()` now always serves the signed-in `notfound` capture (no
  `notfound-anon`).
- `Landing()` (`GET /`) now serves the `login` capture directly when signed out and
  redirects signed-in users to `/home`; it no longer goes through `Serve`.
- Removed every `requireAuth: false` call site (charts, catalog, communities, search,
  premium, giftcards, download, item, bundle, badge, game, community, profile, ...).
- Removed the `/login/forgot-password-or-username` route entirely (it was the only
  remaining captured page with a static signed-out navbar, and it had no working API).

`server/src/Rbx.Api/Controllers/PagesController.cs`
- Removed the old signed-out `/login` and `/` actions (`SignedOutPage`, arquivo-2025
  landing/login captures). `Live2026Controller` already shadowed these with
  `Order = -1`; deleting them removes the hidden anonymous fallback.

### Not deleted (intentionally)

Reference captures `reference/captures/2026-live/notfound-anon/` and
`.../forgot/` still exist on disk for historical reference, but nothing references or
serves them any more. Old 2025 controllers/templates remain in the tree; the global
middleware blocks them for anonymous visitors.

### Build / deploy

Built and deployed with:

```powershell
Get-ChildItem "C:\Users\Administrator\ryzon\server\src\Rbx.Api" -Recurse -Filter *.cs |
  ForEach-Object { $_.LastWriteTime = (Get-Date).AddSeconds(5) }
C:\dotnet\dotnet.exe build "C:\Users\Administrator\ryzon\server\src\Rbx.Api\Rbx.Api.csproj" -c Release
& C:\ryzon-local\publish_api.ps1        # publishes to C:\ryzon-local\staging\api-inst
& C:\ryzon-local\deploy_api.ps1
```

Deploy warning: `C:\ryzon-local\deploy_api.ps1` copies the new build **before** it
stops the `ryzon-api` task. If the old API is running, `robocopy` retries forever on
the locked `Rbx.Api.dll`. Stop it first:

```powershell
schtasks /end /tn ryzon-api
schtasks /change /tn ryzon-api /disable
# kill any dotnet.exe whose command line contains Rbx.Api
schtasks /change /tn ryzon-api /enable
# then robocopy staging\api-inst -> api-rel (exclude appsettings.json, web.config)
schtasks /run /tn ryzon-api
```

Deployment performed 2026-11-30 ~19:46 local. Backup of the previous `api-rel`:
`C:\ryzon-local\staging\api-rel-bak-20261130-194145`.

### Verified locally (http://127.0.0.1:12000)

- Anonymous `/` -> 200 login page (`<title>Log in</title>`, no navbar markup).
- Anonymous `/home`, `/charts`, `/catalog`, `/users/1/profile`, `/games/1`,
  `/creator-hub`, `/_h/create`, `/download`, `/login/forgot-password-or-username`,
  `/_404` -> 302 to `/?returnUrl=...`.
- Anonymous `/_h/create` on `Host: create.ryzon.wtf` -> 302 `https://ryzon.wtf/`.
- Anonymous static assets (`/brand/brand.css`, `/pages/assets/landing.jpg`) -> 200;
  `/health` -> 200.
- Signed in as `ryzon` via `POST /v2/login`: `/home`, `/charts`, `/catalog`,
  `/download`, `/users/1/profile`, `/creator-hub` -> 200.

## 2026-11-30 - Branding is baked into the files instead of renamed at runtime

Requested: the "Roblox -> Ryzon" rename must be hardcoded, not done while serving.

The rename used to happen in two runtime places: `SiteRewrite.Brand()` + `InjectSiteCss()`
(injected `/brand/brand.js`, favicon and `brand.css` into every page) and `brand.js`
itself, which walked the DOM and renamed text nodes / `title`/`alt`/`placeholder`/
`aria-label` with a `MutationObserver`. `SiteRewrite.Text()` also ran the footer-legal
replacement (`© ... Roblox Corporation ...` -> `ryzon.wtf`) on HTML and cached bundles.

Now the branding is written to disk once by `tools/bake_brand.py`:

- `reference/captures/2026-live/*/page.html`: static text nodes, the four brand
  attributes, inline translation maps (`Roblox.Lang`/`LangDynamic`, escaped Next.js RSC
  pairs such as `"Description.CopyRightMessage": "..."`), footer legal text, meta
  `author`, icon links removed, and a `<!--rbx-brand-->` block with
  `/brand/favicon.png`, `/brand/icon.png` and `/brand/brand.css` inserted before
  `</head>` (no `brand.js`).
- `reference/captures/2026-live/manifest.json`: every `title` renamed.
- `pages/**/*.html` (page templates + the legacy `home/index.html` shell): same bake.
- `pages/cache/*.bin` localization bundles: renames only the **values** of
  `Roblox.Lang[...]`/`Roblox.LangDynamic[...]` objects. Keys, identifiers
  (`var Roblox`, `window.Roblox`, `Roblox.BundleDetector`, `Roblox-Api-Key`,
  `"Roblox.NotificationStream.*"`, `RobloxPlayerInstaller.exe`) are untouched, so the
  apps keep working. Webpack source maps / non-text cache files are skipped.

The script is idempotent; running it twice reports `0 changed`. It also detects the
`c2026`/`©2026` footer forms seen in the 2026 Next.js downloads/giftcards captures.

### Code changes

`server/src/Rbx.Api/Site/SiteRewrite.cs`
- `Html()` is now just `CdnReference().Replace(Text(s), "$1?v=" + Stamp)`; removed
  `Brand()`, `IconLink`, `Title`, `SiteCss` and `InjectSiteCss()` (no more
  `/brand/brand.js` injection).
- Removed the `FooterLegal` regex and its replacement from `Text()` (host/API rewrites
  remain; those are routing, not branding).

`server/src/Rbx.Api/Site/Live2026Controller.cs`
- Fallback page title is `Ryzon` instead of `Roblox`.

`tools/bake_brand.py` (new)
- `python tools/bake_brand.py --dry-run` / `python tools/bake_brand.py`.
- Imported by `tools/capture_2026.py`, which now bakes each freshly captured
  `page.html` and its manifest title.

### Re-running after new captures / new cache bundles

```powershell
python C:\Users\Administrator\ryzon\tools\bake_brand.py --dry-run
python C:\Users\Administrator\ryzon\tools\bake_brand.py
```

Cache files are keyed by SHA-256 of the request path (`h + "/" + path`), not by
content, so rewriting a `.bin` does not invalidate its URL. A bundle fetched after the
bake (cache miss) bypasses branding until the script is run again.

### Backup / deploy

- Backup before the bake: `C:\ryzon-local\brand-bake-backup-20261130-201744`
  (`captures`, `cache`, `pages` HTML).
- `SiteRewrite.cs`/`Live2026Controller.cs` were published with
  `publish_api.ps1`, then the task was stopped, `dotnet Rbx.Api` killed, and
  `staging\api-inst` robocopied to `api-rel` (excluding `appsettings.json`/`web.config`).
- The API was restarted twice (once after deploy, once after the meta-author bake) so
  `Live2026Controller`'s in-memory page cache reloaded.

### Verified locally

- `/` (anon) -> 200, brand head present, no `/brand/brand.js`.
- Signed in: `/home` -> `<title>Home - Ryzon</title>`, `/charts` -> `Top Ryzon Games`,
  `/download` -> `Download Ryzon`, `/catalog` -> `Shop Ryzon Catalog...`; all have
  `brand.js=False` and `Roblox Corporation` count `0`.
- Cache bundle `BFB627...bin` (a translation bundle) now contains `Redeem Ryzon Cards`,
  `Ryzon Badges`, `Continue to Enjoy Ryzon`, while `var Roblox=Roblox||{}`,
  `Label.RedeemRobloxCards` and `RobloxPlayerInstaller.exe` are unchanged.
- `/brand/brand.css`, `/brand/favicon.png`, `/brand/icon.png` -> 200.
