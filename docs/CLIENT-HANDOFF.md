# Client handoff (for Claude CLI)

**Server session scope: endpoints only.** The server side only adds the HTTP endpoints the stock Roblox engine
calls. All client work (installer, launcher, AppSettings, URL protocol, signing, Android/iOS patching) is yours.

## How Rokori does it (what we mimic)
- The engine **file on disk** is stock Roblox (Windows `RobloxPlayerBeta` v742, Android 2.742.0.1059; it still contains 46 `roblox.com` strings),
  **but Rokori's launcher runtime-patches the running process** (see "Rokori launcher: runtime patching" below); BaseUrl alone is not enough. The base URL change:
  - Windows: `<BaseUrl>` in `AppSettings.xml` next to `RobloxPlayerBeta.exe` (value like `https://<domain>/`).
  - Android: `InitParams` baseUrl; iOS (Rokori.ipa) same idea.
- The engine derives `<service>.<domain>` hosts from that (apis, auth, users, games, gamejoin, thumbnails,
  clientsettings, clientsettingscdn, assetdelivery, assetgame, ...). Ryzon's site-domain middleware already rewrites those to `/_h/<service><path>`,
  so every endpoint here is registered as `/_h/<service>/...`.
- Own launcher (`RokoriPlayerBeta.exe`-style) registers a URL protocol and starts the engine with the join args.
- Installer downloads a manifest `files.json` (`{name, md5, size}`) from `setup.<domain>` and the files from `dl.<domain>`;
  also needs WebView2 runtime, a custom `ssl/cacert.pem` containing our CA, and (Android) trusting our signing key.
  Ryzon already has `setup` (`DeployController`: `/_h/setup/v2/client-version/WindowsPlayer`) and `tools/windows-package`.

## What the server already served
join (`/_h/gamejoin/v1/join-game*`, leave, verify-ticket), authentication-ticket + redeem, `users/v1/users/authenticated/app-launch-info`,
`clientsettings(cdn)` settings/client-version/mobile-client-version/ota-version/user-channel, assetdelivery v1/v2/batch, player-policy-client,
browser-tracker-api/device/initialize, rotating-client-service, etc.

## Added this session: `Site/ClientEndpointsController.cs`
| Area | Endpoints |
|---|---|
| Legacy launcher | `GET/POST /Game/PlaceLauncher.ashx` on `assetgame`, `gamejoin`, www (delegates to join; returns `{jobId,status,joinScriptUrl,authenticationUrl,authenticationTicket,message,joinScript}`) |
| Join variants | `gamejoin/v2/join-game`, `join-game-instance`, `join-private-game`, `join-reserved-game`, v1 `join-private-party`, `play-with-party`, `play-with-user`, `join-team-test`; `join-party-voice` (refuses); `game-start-info` |
| Preload / session | `apis/experience-join-preloading/v1/places/{id}/dependencies`, `apis/heartbeat-session/v1/{start,heartbeat,end}`, `streaming-presence-service/v1/presence` |
| In-game chat | `universe-chat-api/v1/universe-chat-settings`, `universe-chat-messaging-api/{v1,v2}/{allocate-channel,channel-heartbeat(s),get-messages,ingest-messages}`, `preset-chat/v1/*` (stubs; chat is off/empty) |
| Links | `sharelinks/v1/resolve-link`, `deeplinks/v2/{resolve,rcc/expiring}` (stubs) |
| Policy probes | `access-management/v1/{pairwise,user-owner}-feature-access`, `abuse-reporting/v1,v2`, `trade-screening-service/v1/assess`, `user-segmentation-api/.../segments`, `continuation-token-service/v1/tokens` |
| Client settings | `.../client-version/{name}/channel/{channel}`, `settings/application/{name}/bucket/{b}`, `settings/secured-settings/{name}[/bucket/{b}]` |
| Friends | `friends/v1/user/{id}/multiget-are-friends` (real), `friends/v1/users/{id}/friendsWhoPlayed` (empty) |

Most are Roblox-shaped safe defaults (stubs), not full features. If the client you build shows a feature silently missing, check
the engine's request in `api.log` and flesh out the stub here.

## Not done (RCC/Studio-side, later)
`ums-service`, `datastores/persistence`, `game-transactions`, `universe-history`, `creator-configs-api`, `assets/user-auth` multipart uploads,
`recommendation-api`, `content-captures`, `rm3-evidence-filter`, `moderation-screenshot`, `ads*`. The full engine path list is the
extracted strings from RobloxPlayerBeta; ask the owner if you need it again (it lives outside the repo).

## Notes
- Needs a redeploy (AGENTS.md "Deploying a release"); no migrations. Don't restart the API without owner approval.
- Rokori's real `files.json`/CDN layout and binaries are NOT in this repo.

## Request/response accuracy (read this)
Shapes come from field names in the engine's own strings (RobloxPlayerBeta 742), not captured live traffic, so only some are exact:
- **Evidence-backed:** `universe-chat-settings` (`globalChatEnabled`, `presetChatStatus:"Enabled"`); `heartbeat-session` is the ScreenTime client
  (start sends `startedDateTime`, heartbeat sends `lastDateTime`/`durationInSeconds`; it expects a status and a `notifications` array); `streaming-presence-service`
  is the heatmap client (needs `heatmapType`, `heatmapName`, `bins`, `normDivisor`, `placeVersion`), so we 404 it.
- **Unverified stubs:** `game-start-info`, `experience-join-preloading`, chat channel allocation, deeplinks/sharelinks, abuse-reporting, access-management.
  If the engine logs a parse error for one in `api.log`/client logs, fix the shape there. A real capture (alt account, read-only) would settle all of them.

## Second reference: Banland-Installer-1.0.2.18.exe (studied)
A different method from Rokori's; it needs **no extra server endpoints**, only that we serve the normal Roblox API surface:
- The installer is a .NET stub with a zip64 payload (offset 6828, 2765 entries) that installs an MSIX (`Banland.LanPlayer`) with
  `client/RobloxPlayerBeta.exe` (stock engine + content), `client/ssl/cacert.pem` (stock Mozilla bundle, no custom CA),
  `ClientSettings/ClientAppSettings.json` (FFlag overrides only) and a stub launcher.
- `AppSettings.xml` keeps `<BaseUrl>https://www.roblox.com:53119</BaseUrl>` (real roblox.com host, custom port: their LAN/cloud proxy answers it).
- The launcher (`assetdeliverylauncherRelease.exe`) starts `RobloxPlayerBeta.exe -play -a "roblox://experiences/start?placeId=N"` **suspended**,
  then **patches the process memory**, replacing the string `roblox.com` with the same-length `rbolock.tk` (and `assetdelivery.roblox.com`
  in follow-up passes while the process runs), then resumes. Same length is required, so the replacement domain must be exactly 10 chars.
  Ryzon's `ryzon.wtf` is 9, so this method would need a 10-char domain or a padded string; BaseUrl (Rokori) avoids that entirely.
- Discovery is a text file (`.../client/gateway-v1.txt`) holding the gateway IP; the proxy listens on 53119 (web) and 53120 (login).
- Takeaway for us: the Rokori BaseUrl route is cleaner. If a client build can't honor BaseUrl for some hosts (assetdelivery was patched
  separately by Banland), mirror those hosts under our domain: `assetdelivery.<domain>` is already served at `/_h/assetdelivery`.

## Rokori base-URL route + join flow, as now implemented server-side
Rokori's launcher (`RokoriPlayerBeta.exe`) registers `rokori://`, refuses to start unless `AppSettings.xml` `<BaseUrl>` is one of its own sites
(and the engine build matches), takes the `placeId` / `placelauncherurl` / `gameinfo` (= auth ticket) from the link, and starts the stock
`RobloxPlayerBeta.exe` with `roblox://experiences/start?placeId=N`-style args. Server flow (all verified to route; the final step needs RCC):
1. Page Play button: `POST /_h/auth/v1/authentication-ticket/` -> header `rbx-authentication-ticket` (single-use, 5 min).
2. Client launcher starts the engine, roughly `RobloxPlayerBeta.exe --play -a https://www.<domain>/Login/Negotiate.ashx -t <ticket> -j "https://www.<domain>/Game/PlaceLauncher.ashx?request=RequestGame&placeId=N&..." -b <btid> --launchtime=<ms> --rloc en_us --gloc en_us` (exact arg set is the client's job; confirm against Roblox's own `roblox-player:` link).
3. Engine -> `GET /Login/Negotiate.ashx?suggest=<ticket>` (also served on `auth.<domain>`): redeems the ticket and sets the session cookie.
4. Engine -> `GET /Game/PlaceLauncher.ashx?request=RequestGame&placeId=N` (served on www and `assetgame.`): returns
   `{jobId,status,joinScriptUrl,authenticationUrl,authenticationTicket,message}`; status 1 = loading (engine polls), 2 = ready, 12 = refused with `message`.
5. Engine -> `GET joinScriptUrl` (`/Game/Join.ashx?t=<token>`, single use, 2 min): the join script JSON (same data `gamejoin/v1/join-game` returns inline).
   **Not signed.** A stock engine may require a `--rbxsig%` signature or the RakPeer public key (`ClientPublicKeyData` is included when
   `Rcc:PublicKeyFile` is set); verifying a stock client actually accepts the unsigned script is a client-side/RCC task, flag it if the engine rejects it.
Local check: negotiate sets the cookie, PlaceLauncher resolves the user and runs the join logic (returned "This experience has no server" with no RCC running).


## Rokori launcher: runtime patching (answer to "do they patch at runtime?") — YES
Evidence from `RokoriPlayerBeta.exe` (2.5 MB, native): imports `CreateProcessW`, `NtQueryInformationProcess`, `ReadProcessMemory`, `WriteProcessMemory`,
`VirtualProtect`, `ResumeThread`, `BCryptHash`, `WinHTTP`, registry writes; log strings: `"%s: %d/%zu patched at %lld ms (%s), pid %lu"`,
`"only %d of %zu patches landed, the client won't trust %s"`, `"%d strings came back, patched again"`, `"trusts *.%s"`,
`"%s isn't the %s build (%d of %zu strings where expected)"`, `"art: %d swapped, %d already ours, %d not 742's, %d failed"`.
What it does:
1. Verifies `AppSettings.xml` `<BaseUrl>` is its own site, and that the engine is the expected build (checks N known strings in the exe; refuses a different build).
2. Starts `RobloxPlayerBeta.exe` **suspended**, rewrites hardcoded host strings in process memory (`*.roblox.com` / `.roblox.com` / `roblox.com` and the
   `www./apis./assetdelivery./assetgame.` hosts the engine's trusted-domain check and URL builders use) to its own domain, resumes, and keeps watching
   and **re-patches when the engine re-creates the strings**. If too few patches land it aborts (the engine would refuse to trust the host).
3. Separately swaps a few content files on disk (e.g. `InGameMenu/roblox_logo.png`, matched by sha256, only if still the stock 742 file) for its branding.
4. Takes `placeId` / `placelauncherurl` / `gameinfo` / `launchexp` from a `roblox-player:1+launchmode:play+gameinfo:...` or `rokori://` link, and launches the engine
   with `roblox://experiences/start?placeId=N` (+ `&gameInstanceId=` / `&accessCode=` / `&linkCode=` for specific servers).
5. Uses WebView2 (login UI) and `setup.<domain>` (update manifest: `sha256`, `size`, `version`).
Why the patch is needed: the engine hardcodes `roblox.com` hosts and a `*.roblox.com` trust list, so a BaseUrl swap alone is rejected.
**Constraint for Ryzon:** patches are in-place, so the replacement domain must be the **same length as `roblox.com` (10 chars)** — Rokori's `rokori.com`
is exactly 10; Banland used `rbolock.tk`. `ryzon.wtf` is 9 chars, so we need a 10-char domain (or a shorter string trick) before this route works.
Server impact: none beyond the endpoints already added; every `<service>.<domain>` host the engine derives must resolve and present a cert for `*.<domain>`
trusted by the engine's cacert bundle (Rokori ships its own `ssl/cacert.pem`).

## Discord Rich Presence ("Playing" card with game, icon, avatar, timer, Website/Discord buttons)
Modeled on Banland's `Banland.Presence.dll` (named pipe `discord-ipc-0..9`, `SET_ACTIVITY`, `large_image` = experience icon URL, `small_image` = avatar).
**Server:** `GET /_h/apis/discord-presence/v1/activity?placeId=N` (needs the session cookie) returns
`{ applicationId, activity:{ type:0, details:<experience name>, state:"Playing on the 2026 client", timestamps:{start:<unix s>}, assets:{large_image,large_text,small_image,small_text}, buttons:[{label:"Website",url},{label:"Discord",url}] } }`.
Config (appsettings / env): `Discord:RpcApplicationId` (falls back to `Discord:ClientId`; the app's *name* in the Discord developer portal is the bold title, e.g. "Okakii"),
`Discord:InviteUrl` (the "Discord" button; omitted if unset), `Presence:State`.
**Client (Claude CLI):** after the engine joins, GET that URL, open `\\.\pipe\discord-ipc-0` (try 0-9), send the handshake `{v:1,client_id:applicationId}` (opcode 0),
then a frame opcode 1 `{cmd:"SET_ACTIVITY",args:{pid:<engine pid>,activity:<activity>},nonce:<guid>}`; clear on exit (`activity:null`). Frames are `int32 op, int32 len, utf8 json`.
Large image is currently the default game icon (experiences have no custom icons yet). Image URLs must be publicly reachable absolute https URLs.

## Review of branch `temprepo` (current client, launcher, RCC)
- **Client**: Windows Player **0.712.0.7120919** (not Rokori's 742). Endpoints I derived from 742 strings (heartbeat-session, streaming-presence, universe-chat...) may not exist in 712; the join path this client uses is `gamejoin/v1/join-game` (inline `joinScript`, `ClientTicket`), which `GameJoinController` already serves. `PlaceLauncher.ashx`/`Join.ashx`/`Negotiate.ashx` are the legacy flow and unused by this client.
- **Launcher** (`tools/launcher/launcherthingy.cpp`, wrapped by `RyzonLauncher.cs`): starts `RobloxPlayerBeta.exe -play -a "roblox://experiences/start?placeId=N"` suspended, memory-replaces `roblox.com` (and renames `ROBLOX_singletonMutex/Event`), resumes, then keeps re-patching until >= 9 hits. Same technique as Banland's (same `launcherthingy` name). It carries **no ticket**: auth comes from the client's own session.
- **Patch target**: the launcher source replaces `roblox.com` with `pekora.lat`, which the owner says is the **gameserver** host (so it is not a stray placeholder); `rbolock.tk` in the RCC settings/README is the test web domain. Whatever string is patched in must be **exactly 10 chars** like `roblox.com`: this launcher NUL-pads a shorter one, which truncates mid-string URLs (e.g. `roblox.com/asset/?id=`), so `ryzon.wtf` (9) can't be the patched domain as-is.
- **RCC** (`rcc-src`, C++ remake, 0.712 wire protocol): reads the UserId from the client's RakNet `0x8A` ticket, then calls `POST users/v1/users` / `GET users/v1/users/{id}`, `avatar/v2/avatar/avatar?userId={id}` and `assetdelivery/v1/asset/?id={id}&dontRedirect=true`, plus `ticketVerifyUrl` (`gamejoin/v1/verify-ticket`) and `jobHeartbeatUrl` (`gamejoin/v1/job-heartbeat`). Checked locally: users, avatar and avatar-fetch answer; asset delivery routes exist (404 only for a missing asset).

## Client version: staying on 712 (0.712.0.7120919) — the 742 switch below was reverted by the owner
- Server: `client-settings/client-version/WindowsPlayer.json` now reports `0.742.0.7421053` (was 0.671). `clientVersionUpload` must still be set to the real deployed hash by `publish-deploy.ps1`.
- Endpoints derived from 742 strings (heartbeat-session, universe-chat, deeplinks, secured-settings, game-start-info, ...) now apply; the 712 notes above are superseded for the client.
- `settings/application/PCDesktopClient.json` is NOT regenerated: Roblox only serves its current flags (live is 749 now), not 742's. Keep the existing file or capture the settings Rokori's 742 build used; unknown flags are ignored by the engine.
- **RCC is still 0.712** and must be ported (not a server-endpoint task): Luau bytecode tag `0.712` -> `0.742`, `RobloxSchemaTables.inc`/`ClassMembers.inc` regenerated from the 742 API dump, the RakNet join/schema/ticket (`0x8A`) layout re-verified, and the bundled CoreGui/CorePackages for 742.
- The launcher's replacement domain must be exactly 10 characters (see above); Rokori's 742 launcher also verifies the engine build by string checks.

## Setup host (setup.<domain>) now mirrors Roblox's real one
Measured against the real `setup.rbxcdn.com` (S3 behind CloudFront) and the real 712 bootstrapper `version-b130242ed064436f-RobloxPlayerInstaller.exe`
(32-bit, 9.9 MB; real launcher/installer are fetched from `setup.rbxcdn.com`, not `setup.roblox.com`, which this sandbox cannot reach).
`DeployController` now answers:
- `/version`, `/versionQTStudio`, `/mac/version`, `/mac/versionQTStudio`, `/channel/<name>/version[QTStudio]`: `version-<16 hex>`, 24 bytes, no newline,
  `text/plain`, `Cache-Control: max-age=0, no-cache, no-store`, `Content-Disposition: inline; filename=<name>`, md5 ETag, range support.
- `/DeployHistory.txt` (`Deploy:Root\DeployHistory.txt` if present, else one generated line), `no-cache`.
- `version-<hash>-<file>` and `channel/<name>/version-<hash>-<file>`: `application/zip` / `text/plain` / `application/exe`, `Cache-Control: public, max-age=31536000`
  (no `immutable`), md5 ETag, Last-Modified, ranges. Exes are `inline; filename=<name>`; `?dummyToken=` (the /download/client redirect) keeps the `ryzoninstaller.exe` attachment.
- Unversioned `/RobloxPlayerInstaller.exe`, `/RobloxPlayerLauncher.exe` (and the Ryzon names) resolve to the current deployment's `RyzonPlayerInstaller.exe` / `RyzonPlayerLauncher.exe`, `no-cache`.
- Everything else (root, unknown names, any method that isn't a listed GET): **403 `application/xml` S3 `AccessDenied`** error body, not our old JSON 404s.
- `Deploy:ClientDownloads=false` (appsettings default) still blocks all `.exe`. `v2/client-version/WindowsPlayer` on the setup host still serves `current.json`.
Bootstrapper facts (from its strings): it asks `clientsettingscdn` for `/v2/client-version/{binary}` and `/v2/client-version/{binary}/channel/{channel}`,
`/v2/settings/application/{app}[/bucket/{bucket}]`; hardcodes `https://setup.rbxcdn.com` (16 chars) and `roblox.com`; protocol `roblox-player`; registry `SOFTWARE\ROBLOX Corporation\Environments\RobloxPlayer\Channel`; install dir `%LOCALAPPDATA%\Roblox\Versions`.
With a 10-char domain D, `setup.D` is exactly 16 chars, so an in-place patch `setup.rbxcdn.com` -> `setup.D` and `roblox.com` -> `D` both fit.

**Update:** the owner decided to stay on 712. `WindowsPlayer.json` reports `0.712.0.7120919` again; ignore the 742-specific RCC port notes above. The launcher/bootstrapper work already targets the 712 bootstrapper.
