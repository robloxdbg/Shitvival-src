# Ryzon: project notes

Everything known about this project as of **2026-11-29**: how it is laid out, how to build, deploy and debug it,
what works, what does not, and what was learned the hard way. Times are the server's local time (UTC+8) unless
marked otherwise. Mac client logs use UTC.

No passwords, cookies, keys or tokens are written here. Where one is needed, this file says where it lives.

---

## Contents

1. [What this is](#1-what-this-is)
2. [Where everything lives](#2-where-everything-lives)
3. [How the pieces talk](#3-how-the-pieces-talk)
4. [The live server](#4-the-live-server)
5. [Operating it: start, stop, logs, backups](#5-operating-it)
6. [Deploying changes](#6-deploying-changes)
7. [Testing](#7-testing)
8. [Website API (`server/`)](#8-website-api)
9. [Render service (`render/`)](#9-render-service)
10. [Game server (`veritycc/`)](#10-game-server)
11. [Mac client](#11-mac-client)
12. [Windows client](#12-windows-client)
13. [Creator Hub](#13-creator-hub)
14. [Network, DNS and Cloudflare](#14-network-dns-and-cloudflare)
15. [Data on the live server](#15-data-on-the-live-server)
16. [Current status](#16-current-status)
17. [Lessons learned and traps](#17-lessons-learned-and-traps)
18. [Security notes](#18-security-notes)
19. [History](#19-history)
20. [What is not in the repository](#20-what-is-not-in-the-repository)
- [Appendix A: database tables](#appendix-a-database-tables)
- [Appendix B: API routes](#appendix-b-api-routes)

---

## 1. What this is

A self-hosted Roblox revival called **Ryzon**, served on the domain **pekora.lat**. It targets the Roblox client
**version 0.712 (0.712.0.7120919)**. The game server refuses to be useful to other client versions: its network
schema was built for 0.712 (a 0.742 client was tried once and abandoned).

Parts:

| Part | Tech | Folder in the repo |
|---|---|---|
| Website and platform APIs | ASP.NET Core 8, EF Core, PostgreSQL | `server/` |
| Captured/rebuilt web pages and assets | static files served by the API | `pages/` |
| Avatar and thumbnail renderer | Node, headless Chromium, native shader renderer | `render/` |
| Game server (RCC replacement, "VerityCC") | C++20 with embedded Luau 0.712 | `veritycc/` |
| Creator Hub (copy of create.roblox.com) | SvelteKit | `creator-hub/` |
| Client patchers, launchers, tools | Python, C++, PowerShell | `tools/` |
| Reference material | captures, supplied PHP webserver | `reference/` |

The default `README.md` and `AGENTS.md` at the repo root are placeholders; this file is the real documentation.
`server/README.md`, `render/README.md` and `veritycc/README.md` / `CHANGES.md` go deeper per component.

## 2. Where everything lives

### GitHub

- Repo: `github.com/ratemyavatar/ryzon` (**private**).
- Working branch: **`vancys-sHIT`**.
- The repo root mirrors the local `roblox-source/` folder, plus `veritycc/` and `creator-hub/`.
- Other people push to this repository too (the native renderer work came from the branch). **Fetch and merge
  first; never copy a local tree over it blindly.**

### The development Mac

| Path | What it is |
|---|---|
| `/Users/maidar/PROJECTS/ecs/` | Main working folder. **Not a git checkout.** |
| `…/ecs/roblox-source/` | Local source of server, render, pages, tools, reference |
| `…/ecs/VerityCC-main/VerityCC-main/` | Game server source used for builds (repo folder `veritycc/`) |
| `…/ecs/VerityCC-release/` | Release copy of VerityCC (reference) |
| `…/ecs/RyzonMac/Ryzon.app` | The patched and branded Mac client in daily use |
| `…/ecs/RokoriMac/` | The Rokori client studied early on |
| `…/ecs/dist/RyzonPlayer-Windows.zip` | Windows installer package (about 203 MB, not in git) |
| `…/ecs/roblox-source/backups/` | Originals kept before destructive edits (not in git) |
| `/Users/maidar/PROJECTS/CreatorHub/` | Creator Hub source (repo folder `creator-hub/`) |
| `~/Library/Logs/Roblox/` | Client logs (UTC) |
| `~/Library/Roblox/rbx-storage*` | Client asset cache, **shared with official Roblox** |
| `~/Library/Roblox/rbx-storage-backup-20261129`, `cache-backup-201827` | Old caches moved aside during debugging |

Publishing to git is done from a separate clone: copy the changed files into the clone, then commit and push.

Mac tool versions: system Python 3.9 (run as `python3 -I` from a clean folder), Node 24 at
`/opt/homebrew/opt/node@24/bin/node`, `mingw-w64` and `zstd` from Homebrew, .NET 6 only (the API is built on the
Windows server, which has .NET 8).

### The Windows server

- SSH: `ssh xbox3@192.168.1.25` (the Windows profile folder is `C:\Users\Vancy`, different from the login name).
- Everything is under `C:\Users\Vancy\rbx`.

| Path under `rbx\` | What it is |
|---|---|
| `roblox-source\server` | API source and `uploads\` |
| `roblox-source\render` | Live renderer (`render\content` is not in git) |
| `roblox-source\pages` | Served pages, including `creator-hub\` |
| `VerityCC\` | Live game server exe, `ExtraContent\`, `RCCSettings\`, `logs\` |
| `rcc-new\` | Staging folder for new game server builds and regression exes |
| `render-next\` | Staging copy of the renderer (port 5199) for testing changes |
| `test-copy\` | Separate source copy the API tests build in |
| `logs\` | `api.log`, `render.log` |
| `db-backups\` | PostgreSQL dumps |
| `bak-*\` | Backups taken before each install (see [History](#19-history)) |
| `start-rbx.ps1`, `stop-rbx.ps1` | Start and stop scripts. **`start-rbx.ps1` holds the database password.** |
| `client-0712\`, `client-2026E\` | Windows clients used for early tests |

## 3. How the pieces talk

```
Ryzon client (Mac/Windows)
   |  HTTPS  https://{service}.pekora.lat
   v
Cloudflare tunnel "aasd"  ---->  Rbx.Api on :12000  ---->  PostgreSQL (db "rbx", localhost:5432)
                                   |        \----------->  render service on 127.0.0.1:5098
                                   |        \----------->  Roblox public asset delivery (fallback for assets)
                                   |  starts one process per game server job
                                   v
                              VerityRccService.exe  (UDP 53640-53655, LAN only)
                                   ^
Ryzon client  ---- UDP game traffic (direct to 192.168.1.25) ----+
```

- A host `{svc}.pekora.lat` is rewritten by the API to the internal path `/_h/{svc}/…`.
- Join flow: client asks the API to join a place → API finds or starts a job → hands out address, port and a
  signed join ticket → client connects over UDP → game server verifies the ticket with the API
  (`/_h/gamejoin/v1/verify-ticket`) → looks up the profile and avatar → builds the join data.
- The game server reports players back with `/_h/gamejoin/v1/job-heartbeat` every 10 s; idle jobs are stopped.
- The website's Play button opens a `ryzonx-player` link; the client signs in with a one-time launch ticket
  (single use, five minutes, only while signed in on the site).

## 4. The live server

| Item | Value |
|---|---|
| OS | Windows 11 IoT Enterprise LTSC |
| CPU / RAM | Intel i5-3337U 1.8 GHz / 8 GB |
| Disk | about 887 GB free |
| .NET SDKs | 6.0.428, 8.0.428 |
| Node | 22.17.1 at `C:\node22\node.exe` |
| PostgreSQL | 16, tools in `C:\pgsql\bin`, service `postgresql-16`, listens on localhost only |
| Browser for thumbnails | Playwright in `C:\ms-playwright` |
| Services | `Cloudflared`, `CloudflareWARP` (both automatic) |
| Scheduled task | `Rbx`, runs `start-rbx.ps1` at boot |
| Ports | API `0.0.0.0:12000`, render `127.0.0.1:5098`, game UDP `53640-53655` |

The API is run with `dotnet run --project src\Rbx.Api --no-launch-profile --no-build` (Debug build).
`start-rbx.ps1` sets: `ConnectionStrings__Default`, `Database__MigrateOnStartup=true`, `Pages__Root`,
`Uploads__Dir`, `ASPNETCORE_URLS=http://0.0.0.0:12000`, `Admin__AllowAnyHost=false`, `Api__LogRequests=1`.
A sanitised copy is in [`tools/ops/start-rbx.example.ps1`](tools/ops/start-rbx.example.ps1).

## 5. Operating it

All commands run on the server (over SSH).

```powershell
# stop website, renderer and all game servers (drops players)
powershell -File C:\Users\Vancy\rbx\stop-rbx.ps1
# start everything
Start-ScheduledTask Rbx
# health
curl.exe http://localhost:12000/health
```

**Before any restart, check whether someone is playing.** Each game server writes
`VerityCC\logs\jobs\<placeId>\joins.log`; a `JOIN` without a later `LEAVE` for that user means they are in (or the
client vanished without telling the server). `tools/ops/who.ps1` prints the last line per running job.

### Logs

| Log | Where | Contents |
|---|---|---|
| API | `rbx\logs\api.log` | requests (with `Api__LogRequests`), "unimplemented platform call" lines |
| Renderer | `rbx\logs\render.log` | asset and render errors |
| Game server, per place | `VerityCC\logs\jobs\<placeId>\server_*.log` | startup, remotes, scripts, errors (may flush late) |
| Joins | `…\<placeId>\joins.log` | ticket, profile, avatar summary, JOIN/LEAVE with datagram counts |
| In-game menu | `…\<placeId>\coregui.log` | CoreGui output; abuse reports are marked `abuse` |
| Client reports | `…\<placeId>\client_reports.log` | camera state and script errors sent by the client |
| Mac client | `~/Library/Logs/Roblox/*Player*.log` | everything client-side, UTC |

An avatar line looks like
`avatar: R15 rig=R15 colors=6 shirt=… pants=… accessories=4/4 head=… bodyParts=3/3`.

`api.log` is held open; `tools/ops/cplog.ps1` takes a readable copy.

### Database

- Live database: `rbx`. **Never run tests against it** (tests truncate tables).
- Run SQL from the Mac: `sh tools/ops/sql.sh query.sql` (reads the password from `start-rbx.ps1` on the server).
- Backup: `tools/ops/db-backup-windows.ps1`. One backup exists from before the P1 migration
  (`rbx-before-p1-20261129.dump`). There is **no scheduled backup** on the Windows server.
- `tools/db-backup.sh` / `db-restore.sh` are the Linux/R2 versions that came with the source.
- Migrations apply automatically on start. Latest: `20261129010000_MessagesAndBlocks`.

## 6. Deploying changes

The helper scripts in [`tools/ops/`](tools/ops/) were written to run from a working folder on the Mac. They use
`$(dirname "$0")` for their temporary files and hard-code the local path `/Users/maidar/PROJECTS/ecs/roblox-source`,
so adjust those paths on another machine.

### API

`deploy.sh <tag> <files relative to roblox-source>`:

1. Compares each existing server file with a saved pre-edit copy in `orig3/<path without server/src/Rbx.Api/>`
   next to the script; aborts if the server copy differs. **Copy the current version into `orig3` before editing.**
   New files are not checked.
2. Backs up to `rbx\bak-<tag>`, runs `stop-rbx.ps1`, extracts, builds `src\Rbx.Api`.
3. Rolls back if the build fails; starts the `Rbx` task; waits for `/health`.

Pages (`pages/…`) and files under `uploads/` are read at run time. CDN bundles are cached **already rewritten**, so a
new `SiteRewrite` rule also needs the server's `pages` cache patched.

### Renderer

Copy changed files to `rbx\roblox-source\render` and restart. For risky changes use `rbx\render-next` on port 5199
first. Bump `RENDERER_VERSION` in `render/server.js` (currently `r15-64`) when output changes, or cached images are
reused (cache index in `render\out\index`).

### Game server

```bash
# on the Mac, from the VerityCC source folder (needs third_party/luau at tag 0.712)
bash /Users/maidar/PROJECTS/ecs/roblox-source/tools/build-rcc.sh      # -> build/mingw/VerityRccService.exe
bash /path/to/tools/ops/build-regressions.sh /tmp/reg                 # four regression exes
scp /tmp/reg/*.exe build/mingw/VerityRccService.exe xbox3@192.168.1.25:rbx/rcc-new/
ssh xbox3@192.168.1.25 'powershell -File C:\Users\Vancy\rbx\t.ps1'    # all four must say "exit 0" (t.ps1 = tools/ops/rcc-regressions.ps1)
```

Then run `tools/ops/install-rcc.ps1` on the server. It refuses while anyone is in a game, stops idle jobs, backs up
the old exe and copies the new one. No website restart is needed: jobs start on demand.

Note: `tools/build-rcc.sh` in the repo finds the source at `../veritycc`; the local copy differs in that one line.

`ExtraContent` Lua scripts are read **when a game server starts**, so copying a script affects only new jobs.

### Game server settings

`VerityCC\RCCSettings\RCCSettingsApp.json`. **Do not rewrite it with PowerShell `ConvertTo-Json`**: it turns `&`
into `\u0026`, which the C++ parser does not unescape, and the avatar and asset URLs break. Edit it as text.

### Creator Hub

`npm run build` in `/Users/maidar/PROJECTS/CreatorHub`, copy the output to `roblox-source/pages/creator-hub`, then to
the server. Served at `/creator-hub`.

### Publishing a place by hand

Place files are `server\uploads\places\<universeId>\v<n>.rbxlx` (sub-places add a `<placeId>` level). The record is
`server\uploads\creator\<universeId>.json`: `Published` (version the servers run) and `Versions[]`
(`Number`, `Bytes`, `UserId`, `Created`). The API reads the JSON on each use, so no restart is needed. Back both up
first, add a new version rather than overwriting, and stop a running job for that place.

## 7. Testing

### API tests

- Project: `server/tests/Rbx.Api.Tests` (xUnit). Needs `ConnectionStrings__Test` pointing at a **disposable**
  database; tables are truncated.
- `sh tools/ops/test.sh [TestClassName]` copies local `src` and `tests` to `rbx\test-copy` and runs them against
  `rbx_test`. Full run takes about 7 to 15 minutes.
- Last full run: 156 of 157 passed; the one failure was a wrong assertion, fixed, and that class then passed.
  Later changes were checked per class, not with the full suite.
- The task list mentions flaky failures from tests racing on a shared database; there is no CI.
- The copies of `server\tests` on the live source tree are stale (deploys copy only what is listed). The repo and
  the Mac are current. Live `server\src` and `render\src` matched the repo on 2026-11-29.

### Game server tests

Four regressions in `veritycc/tests`: `join`, `replication`, `runtime`, `loopback`. All passed on the current build.
`rccthing-cpp: libzstd.dll is not next to the executable` in test output is expected from the staging folder.
There are also `coregui_bundle_regression.cpp` and `local_physics_regression.cpp`, not part of this routine.

### Checking the client

- Computer-control clicks **in the background do not register inside the Ryzon engine**; screenshots work.
  Clicking through the game needs full-screen control, approved by the owner each time.
- The client logs `[VerityMedia] movement:` (first two minutes) and `[VerityMedia] click` lines, which show what was
  pressed and the character's state.

## 8. Website API

`server/src/Rbx.Api`: `Controllers/` (core REST), `Site/` (pages and platform emulation), `Infrastructure/`
(sessions, jobs, tickets, privacy, creator store), `Data/` (EF entities, migrations, dev seed, operator commands),
`Catalog/`, `Notifications/`, `Premium/`, `Realtime/`.

### Configuration (`appsettings.json`)

| Key | Value / meaning |
|---|---|
| `Cookies:Secure` | `false` |
| `Groups:CreateCostRobux`, `Groups:MaxMemberships` | 100, 100 |
| `Database:MigrateOnStartup` | `false` in the file, set `true` by the start script |
| `Rcc:Port`, `Rcc:Address` | 53640, `192.168.1.25` |
| `Rcc:Root` | the RyzonRCC project folder; the API only ever starts its Release build (`bin\Release\net8.0\RyzonRCCService.exe`) |
| `Rcc:FirstJobPort`, `Rcc:IdleMinutes`, `Rcc:MaxJobs` | 53640, 3, 6 |
| `Rcc:PublicAddress`, `Rcc:PublicPort`, `Rcc:LocalClients` | for a future relay; unset |
| `Site:Domain` | `pekora.lat` |
| `Assets:RobloxFallback` | ask Roblox's public asset delivery for unknown assets (only the id is sent) |
| `Assets:Substitutes` | map of asset id replacements |
| `Uploads:Dir`, `Pages:Root` | set by the start script |

### Security model

- Session cookie `rbx_session`: random 256 bits, HttpOnly, SameSite=Lax; only its SHA-256 is stored.
- CSRF: signed-in writes need `x-csrf-token`; a wrong one returns 403 with the right one in the header.
- Passwords: ASP.NET Identity PBKDF2; failed logins limited to 5 per minute per username (in memory).
- Balances, ownership, roles and moderation are decided server-side only.
- Errors `{ "errors": [{ "code", "message" }] }`; paged lists `{ previousPageCursor, nextPageCursor, data }`.
- Most response shapes are reconstructions that work with this client, not verified against real Roblox.

### Features

| Area | State |
|---|---|
| Sign up, login, sessions, profile, friends, follows, search | working |
| Groups (create, roles, wall, join requests) | working |
| Catalog, inventory, purchases, favourites, bundles | working |
| Limiteds: listing, buying copies, serials, stock, RAP, collectibles | deployed; not exercised in a browser; no new test limiteds seeded (Dominus Aureus and Bling $$ Necklace exist) |
| Trades | present |
| Messages: compose, reply, inbox/sent, privacy, blocks | deployed |
| Account settings: password, username (1000 Robux, needs an email), display name, email, gender, birthday, sessions | deployed, checked partly in the app |
| Email | **no mail service**: any added address counts as verified |
| Privacy settings (inventory, trade, message, join) and "turn off purchases" | enforced server-side |
| 2FA, phone, passkeys, password reset, deactivation, other parental controls | **not built** |
| Notifications, badges, subscriptions/premium, chat (Party) | present |
| Admin panel (own host only), including "Profile Background Copy" | present |
| Profile backgrounds (asset type 92, worn item) | tested in API tests, not seen on a live profile |
| Report abuse queue | **not built** (in-game reports only reach `coregui.log`) |
| Voice chat | **not implemented** (endpoints answer "disabled") |

### Notable files

- `Controllers/AccountController.cs`, `Infrastructure/Privacy.cs`, `Site/BlocksController.cs`: account settings,
  privacy and blocks.
- `Infrastructure/GameJobs.cs`: game server jobs. `JoinTickets.cs`, `LaunchTickets.cs`: join security.
- `Infrastructure/CreatorStore.cs`: per-experience JSON records and place files.
- `Site/GameJoinController.cs`: join, heartbeat, ticket verification, leave.
- `Site/Creator*Controller.cs`: Creator Hub backend. `Site/PrivateServersController.cs`: private servers (free).
- `Site/ClientSettingsController.cs`: fast flags for clients (`pages/client-settings`), including the compressed
  `.dcz` files the 0.712 clients require ("Failed to download or apply critical settings" when missing).
- `Site/BrandController.cs` + `Site/brand/`: logos and a script that renames visible "Roblox" text on pages.
- `Site/ProfileBackgrounds.cs`: backgrounds and copying them from Roblox (falls back to the 768x432 preview).

### Assets

- Local copies live in `uploads\assets\<id>`. Some items need **two shapes**: `<id>` and `<id>.mpha`, the second
  being what the app receives for `assetResolutionMode=MPHA` (dynamic heads differ).
- `assetdelivery v1/asset` must **302 to our own unpacked copy and pass the player's options** to Roblox, otherwise
  items vanish from avatars ("ill-formed XML").
- The server holds **no Roblox account cookie**. Non-public assets cannot be fetched by it. The eleven items for the
  owner's avatar were copied once using signed CDN links obtained through the owner's signed-in browser.
- Uploads (shirts, pants, T-shirts, decals, audio, models) are **not moderated**.

### The app's quirks the API works around

- The app only draws marketplace "widgets" of types it knows; an unknown type shows as three grey tiles. Our app
  route sends an `OrganicContent` heading widget.
- It sends `UserIds` with capital letters in places.
- `/my/account` is served with a Content-Security-Policy that blocks Stripe (otherwise the app shows the
  "leaving Roblox" prompt).
- Avatar rules must not return an empty default clothing list (the editor crashes).
- It asks old `.aspx` addresses for the Robux page.
- It asks `develop.pekora.lat` for a head's saved versions (route implemented, hostname missing in Cloudflare).

## 9. Render service

`node server.js`, `127.0.0.1:5098`. Called by `Site/AvatarRender.cs` and by the game server.

Routes: `/health`, `/v1/avatar-3d`, `/v1/avatar-2d`, `/v1/animated-3d`, `/v1/asset-3d`, `/v1/asset-2d`,
`/v1/image`, `/v1/accessory-model`, `/v1/character-model`, `/v1/convert-place`, `/native`, `/native/shader`,
`/native/sky`, `/native/brdf`, `/render2d`, `/files/…`, `/three/…`.

Environment variables: `RBX_CLIENT_DIR`, `RBX_COOKIE_FILE`, `RENDER_ASSET_BASE`, `RENDER_ASSET_BOTAUTH`,
`RENDER_CACHE`, `RENDER_CONTENT`, `RENDER_NATIVE`, `RENDER_OUT`, `RENDER_POOL`, `RENDER_PORT`.

| File | Role |
|---|---|
| `src/assets.js` | asset download and cache |
| `src/rbxm.js`, `src/rbxmx.js`, `src/mesh.js`, `src/draco.js`, `src/dds.js` | file formats |
| `src/avatar.js`, `src/compositor.js` | R6 assembly and clothing atlas; exports `r15Helpers` |
| `src/r15.js` | R15 rig solving (`solveWorld`, `JOINTS`, `ORDER`) |
| `src/layered.js` | layered clothing (asset types 64 to 72) by cage UV fit: an **approximation**, skipped in animated previews |
| `src/mannequin.js` | Roblox's thumbnail scripts ported: body parts on the grey mannequin with checker highlight |
| `src/charmodel.js` | the R15 character the game server spawns |
| `src/accessory.js` | accessory models for the game server |
| `src/shaderpack.js`, `native/native.html` | native renderer running the client's own shader programs |
| `src/place2xml.js` | binary `.rbxl` to XML (zstd via `fzstd`) |
| `src/export3d.js`, `src/exportAnimated.js` | Roblox's avatar-3d output format |

- `render/content/` (mannequins, the Mac app's shader pack in `content/native-0712`, client content) is **not in
  git**. A fresh checkout needs it for body part thumbnails and native rendering; `tools/fetch-client-content.sh`
  under `render/` fetches Roblox client content.
- Headshot gloss was fixed by changing the native renderer's roughness byte from 220 to 20.
- Bundle thumbnails are close but not exact: Roblox's bundle camera code was not found, so it was fitted to their
  pictures.

### `/v1/character-model`

Query: `assets=id:type,…&colors=<6 hex: head,torso,rightArm,leftArm,rightLeg,leftLeg>&scales=h,w,head,depth`.
Returns XML for a `Model "Rig"`: a `Humanoid` (RigType R15, HipHeight, health), `HumanoidRootPart`, `Head`
(`SpecialMesh`, face `Decal`), 14 `AvatarMeshPart` items with `Attachment`s and `Motor6D`s, all with scales applied
and CFrames relative to the root.

## 10. Game server

VerityCC: a from-scratch C++20 replacement for Roblox's RCC service, with embedded Luau.

```
src/Base         Settings, Log
src/RCCService   main
src/Network      GameServer, Replication (wire schema), JoinData, Protocol, Crypto, Compress,
                 PlaceFile, PlayerGui, CoreGuiBundle, Avatar, Http
src/Runtime      Runtime, Prelude, PreludeMedia (server Lua environment), Rbxm, Zstd
src/CoreGui      Backend (remote registry)
ExtraContent     client and server Lua, client content (mostly not in git)
```

### Command line (as started by the API)

`-gameport:<p> -controlport:<p+11500> -placeid:<id> -place:<file> -logdir:logs\jobs\<id>`

### Settings keys

`serverName, placeId, placeFile, gamePort, controlPort, bindAddress, upstreamAddress, userApiUrl, avatarApiUrl,
assetDeliveryUrl, accessoryModelUrl, characterModelUrl, ticketVerifyUrl, jobHeartbeatUrl, logDirectory,
verityCoreGui, serverCoreGui, serverCoreGuiDelaySeconds, serverScripts, serverSky, dayLengthMinutes,
playerListCreatorBadge, playerListAdminBadge`

Live: server CoreGui on, Verity CoreGui off, server scripts and sky on, 20-minute day, and all URLs pointing at
`127.0.0.1`. Removing `characterModelUrl` makes characters R6 again.

**Keep `ticketVerifyUrl` set whenever the port is reachable by others.** Without it the server believes whatever
user id a client sends.

### Jobs and ports

- Nothing runs until someone joins. One job per place or private server, another when full, stopped after 3 idle
  minutes. At most 6.
- Ports are the first free ones from 53640 (search range covers 53640 to 53655).
- The Windows firewall rule `VerityCC RCC UDP 53640` now allows **UDP 53640-53655**. It used to allow only 53640,
  so a second concurrent game showed "Failed to connect to experience" / "no response" in the client.
- A place whose server quits right after starting is not retried until a new version is published.

### Places

XML `.rbxlx` is loaded directly; binary `.rbxl` is converted by the render service on upload (200 MB limit in the
API; Cloudflare tunnels may stop uploads above 100 MB, not tested).

"Public LvaH" (about 62k Workspace instances) takes the Mac client 2 to 3 minutes to load (a hot loop in an engine
hash lookup, cause unknown). The server therefore waits 300 s for a loading client.

### Wire protocol knowledge

- Class ids are in `classId()` and the **positional** class list in `networkSchemaDefinition`
  (`Replication.cpp`). Added: `CharacterMesh = 69`, `AvatarMeshPart = 70` (wire name `MeshPart`; MeshParts from a
  place file are still sent as `Part = 2`).
- `Int` / `Int64` values are **zigzag** encoded.
- The enum table `kSchemaEnumNames` is positional (15 entries, last `BodyPart`); inserting in the middle breaks
  other enums. The replication test asserts the list.
- `BasePart.Color` floats are big-endian; the Lighting family is not.
- A part's colour on screen comes from **`Color3uint8`**. Sending only the float `Color` on a MeshPart left bodies
  without their colours.
- `AvatarMeshPart` property order: Name, CFrame, size, InitialSize, MeshId, TextureID, Anchored, CanCollide, Color,
  Color3uint8, Transparency.

### R15 characters

- `Avatar.cpp` fetches the avatar and, for R15, the rig from `characterModelUrl`.
- `GameServer::sendCharacter` has an R15 branch: Humanoid record, root height = offset + HipHeight + 1.5, rig parts
  with attachments and Motor6D joints, no R6 RootJoint, accessories welded to the rig parts, the
  `humanoidAnimateR15.rbxm` animate script.
- `Runtime::spawnCharacter(playerId, r15)` and the prelude create the matching server-side character.
- Confirmed by a real join, including animations. R6 players keep the old character.
- Not applied in game: layered clothing, facial animation, emotes.
- R6 players get worn static heads and classic `CharacterMesh` body parts.

### Injected client scripts (`ExtraContent`)

| Script | Role |
|---|---|
| `Multiplayer/VerityMultiplayer.client.lua` | other players, movement sync, server clock |
| `Multiplayer/VerityChat.client.lua` | chat |
| `Multiplayer/VerityCamera.client.lua` | rescues a stuck camera, reports camera state and script errors |
| `Multiplayer/VerityRemote.lua` | remote relay |
| `ClientMedia/VerityMedia.client.lua` | sounds, animations, ViewportFrame avatars, movement/click diagnostics |
| `ServerSky/VeritySky.client.lua` | applies the server's clock and sky |
| `ServerCoreGui/Loader.client.lua` | runs Roblox's CoreGui as a LocalScript, with stand-ins for restricted APIs |
| `ServerCoreGui/Overrides/` | module replacements for that CoreGui |
| `ServerRuntime/*.lua` | server-side API stand-ins and flag defaults |

Only **`Loader.client.lua`** and **`VeritySky.client.lua`** (the two changed here) are in git; the rest of
`ExtraContent` is VerityCC's and Roblox's original content.

### CoreGui behaviour that was fixed

- The menu runs without RobloxScript permission. Stand-ins that returned nothing caused real bugs: the settings menu
  went full width because `GuiService:GetHardwareSafeViewport` returned zero (fixed in the loader).
- Greyed-out menus came from `RobloxGui.ZIndexBehavior = Global` (now `Sibling`).
- The client's built-in CoreGui runs **underneath** the server's one: duplicated UI means disabling the built-in
  item (player list done in the loader). The chat window is lowered below the top bar.
- Shift lock: a source rewrite of the `ControlMode == MouseLockSwitch` test in `Replication.cpp` plus the
  `RyzonShiftLock` player attribute. Places can ship their own PlayerModule, so editing `ExtraContent` player
  scripts does nothing. Shift lock is available by default.
- Escape is grabbed by something else first; the server menu also opens on the cancelled key.
- Leave: a LocalScript may not call `game:Shutdown()`. The Mac patch opens that permission; unpatched clients are
  disconnected with `Player:Kick()` (no message).
- Client player scripts wait for `ReplicatedStorage.VerityGuiTemplates`, built by the PlayerGui builder.

### Sky

The server keeps the clock; the client sets `Lighting.ClockTime` in steps of 1/150 hour (about 0.1 degree of sun)
instead of every frame.

### Fast flags

Do not strip flags to fix UI. With none the client shows "Connection Failed (Error Code: 2)"; bulk removal broke the
new top bar. All original flags were restored.

### Place parts (fixed 2026-11-29 evening, not yet seen in a client)

`WedgePart`, `CornerWedgePart`, `TrussPart`, `UnionOperation` and `MeshPart` from a place travel as `Part`. They
used to get no CFrame, name, shape, CanCollide or Transparency, so they piled up at the origin. Wedges now send
`Shape` 3 / 4, and parts send `Material` (Part property 16, SpawnLocation 12; spawns also CanCollide 13,
Transparency 14). Unions, trusses and MeshParts are still plain blocks. `dayLengthMinutes` is now 0, so places keep
their own time. Rollback: `rbx\bak-rcc-20261129-194155` and `rbx\bak-places`.
The launcher also switches off saved `PerformanceStatsVisible` and `OnScreenProfilerEnabled` before each start.

### Ragdoll Engine investigation (2026-11-29 night)

Place: "Ragdoll Engine Voice Chat", universe 9, place 1000009 (6664 instances; 5571 Part, 188 WedgePart,
104 CornerWedgePart, 12 UnionOperation, 9 TrussPart; no MeshParts or Texture instances; materials mostly Brick 848,
Plastic 256, WoodPlanks 528, Metal 1088). Uploaded through the server's `/v1/convert-place` and added by SQL plus
`creator/9.json`.

Reported by the owner: a huge part blocking half the map, textures gone, a day/night cycle that should not exist,
no scripts, cannot ragdoll, bombs do nothing.

| Symptom | Cause | State |
|---|---|---|
| Huge parts in the middle | wedges sent without CFrame | fixed and installed, see "Place parts" above; not confirmed |
| Day/night cycle | `dayLengthMinutes` 20 | set to 0; not confirmed |
| Smooth parts, no materials | texture pack downloads fail (below) | **not fixed** |
| Bombs, ragdoll | no server physics (below) | **not fixed, large project** |
| Voice chat | not implemented | not fixed |

After the first fix the owner joined again (19:56, from 192.168.1.7, for 32 s) and reported no materials, no working
scripts, no ragdoll and no explosions. So parts now sending `Material` did not make materials appear, which fits the
texture finding.

#### Material textures

- Both the Mac and Windows packages ship only `PlatformContent/pc/textures/plastic` (plus sky, water, studs). Other
  materials are downloaded as **TexturePack** assets (about 20 ids seen, 75466xxxxx to 75473xxxxx).
- The client posts to `/_h/assetdelivery/v1/assets/batch` with `assetType: TexturePack`,
  `doNotFallbackToBaselineRepresentation: true` and a base64 `contentRepresentationPriorityList` asking for
  `ktx2`, `majorVersion "6"`, `fidelity` `QQA=` or `QgA=`.
- The server forwards that to `assetdelivery.roblox.com`, which answers **404** ("Could not find TexturePack with
  ACR PriorityList", or "Request asset was not found" in strict mode).
- Probed with asset 7547177270 on 2026-11-29: `ktx2` v5, v6, v7 and all `dds` v5 to v8 are 404; **`ktx2` v8 with
  `QQA=` returns a location** (`QgA=` does not). Without a priority list Roblox returns the baseline XML
  (`texturepack_version 2` with `color`, `normal`, `roughness` image ids), which downloads publicly.
- Relevant client flags (`pages/client-settings/PCDesktopClient.json`): `FStringTM2UncompressedMajorVersion` `6a`,
  `FFlagKtx2Support4`, `FFlagTM2AllowBaselineFix`, `DFFlagTexturePacksWaitingUseColorMapFallback`,
  `FFlagTexturePackUseACR4`. The live Windows and Mac settings are the compressed `.dcz` files.
- Separate, smaller case: asset 16763710962 (from the owner's imported avatar) has a local XML copy in
  `uploads/assets`, so the client gets XML when it asked for `ktx2` and logs "Invalid image or texture".
- **Untried ideas:** (a) in `LandingAssetsController.FromRoblox`, rewrite `majorVersion` 6 to 8 and ask for `QQA=`
  (whether the 0.712 transcoder reads v8 is unknown; it could crash); (b) turn off `FFlagKtx2Support4` so the client
  uses baseline textures. Test one at a time with a real client and keep a rollback.

#### Physics, bombs and ragdoll

- VerityCC does **no server physics**. `Touched` / `TouchEnded` exist only as event names in `Runtime.cpp`; nothing
  fires them. `Physics/LocalPhysics` is an experimental gravity/box-contact simulator whose results are not
  replicated.
- Constraints (BallSocket, Hinge, Rope), `Explosion` and server-created joints are not simulated or replicated.
- Server-side R15 characters (`Runtime/PreludeMedia.cpp`) have no attachments or Motor6Ds. Ragdoll Engine's
  `ServerScriptService/Ragdoll/RagdollJoints` warns "Cannot find attachments", and a script waits forever for
  `UpperTorso.NeckRigAttachment`. The client's copy of the character does have them.
- The place's server scripts do start ("server scripts running: 38 replicated instances"); its character scripts
  `Controls`, `Local Ragdoll` and `State Handler` are sent to the client. Whether those run correctly in the client
  was not verified.
- Making these games work needs: touch detection (or accepting client-reported touches), attachments and joints on
  the server character, replication of constraints and runtime-created instances, and explosion handling.

#### Windows client, same evening (untested on a real PC)

- Leave keeps the window open with a blank kick message (anti-tamper protected code was deliberately not patched).
- The launcher no longer defaults to place 1000000 (`--app` without a link), sets `ryzon.ico`, and switches off the
  saved `PerformanceStatsVisible` and `OnScreenProfilerEnabled`.
- These changes, the place-part fixes and the Loader change were pushed after `d9ec0a9`, still untested on a PC.

## 11. Mac client

Built from Roblox's official arm64 player:
`setup.rbxcdn.com/mac/arm64/version-32eefca77f3c4d1f-RobloxPlayer.zip` (0.712.0.7120919).

```bash
python3 -I tools/patch-official-mac-client.py <official RobloxPlayer.app> <new Ryzon.app>
python3 -I tools/brand-client.py <Ryzon.app> <backup folder>      # logos, icon, translated text; needs Pillow
```

What the patcher changes:

- domain strings to `pekora.lat` (same length as `roblox.com`; asset link prefixes keep `roblox.com` so asset ids
  in places still parse);
- `DataModel:Shutdown` callable by scripts (so Leave works);
- bundle id `com.ryzon.RyzonPlayer`, name Ryzon, URL schemes `ryzonx-player` and `ryzonx`, `RbxBaseUrl`,
  `RbxInstallHost`, self-updater off;
- ad-hoc signature (macOS Gatekeeper needs "Open Anyway" for a downloaded, ad-hoc signed app).

Pitfall: renaming the shared `roblox` C string also renamed the XML reader's root tag, which blanked the Avatar
preview. Fixed in the patcher.

`tools/patch-mac-client.py` is the older Rokori-to-Ryzon converter (client 0.742, not used).

Still showing "Roblox": the window title and possibly some in-app images.

### Debugging the app's screens

- Temporarily serve MacDesktopClient settings with `FStringDebugLuaLogLevel=trace` and read the logs. The live Mac
  settings file is dictionary-compressed (`c90a….dcz`); a plain zstd JSON can be served in its place for a test.
  Restore it afterwards.
- App Lua is compiled: decompress `Contents/Resources/ExtraContent/models/UniversalApp/UniversalApp.rbxm`; a
  script's `Source` is an 8-byte header followed by Luau bytecode, where `opcode = byte * 203 & 255`.
- `reference/webserver` (the supplied PHP server) holds working response shapes.
- To retest assets, move `~/Library/Roblox/rbx-storage*` aside (shared with official Roblox).
- Clicking a `ryzonx://experiences/start` link did not start a join.

### Normal noise in client logs

DNS failures for `ephemeralcounters.api.pekora.lat`; `IXP - Failed to parse JSON`; connection refused to
`localhost:5051`; `Insufficient permissions to set SavedQualityLevel`; `Infinite yield possible on …WaitForChild`
(a Roblox warning, **not** the Infinite Yield script); a burst of failed animation and sound assets at join (private
assets the server cannot fetch).

## 12. Windows client

- Package: `dist/RyzonPlayer-Windows.zip`, built by `tools/windows-package/build.sh <2026E.7z> <out.zip>`.
  Install with `Install.cmd` (no admin), uninstall from Settings or `Uninstall.cmd`. Installs to
  `%LOCALAPPDATA%\Ryzon\Player`. Needs Edge WebView2.
- `tools/launcher/launcherthingy.cpp` patches the player's memory to point at pekora.lat (antivirus may complain),
  opens the place from a Play link (without a link it starts the
  player with `--app`), and sets the Ryzon icon (`ryzon.ico`) on the player's windows while it runs.
- The original archive contained **someone's browser profile (history, cookies, logins)** and prebuilt launchers
  aimed at another domain; the build leaves both out.
- Branded with `tools/brand-client.py` (logos and translated text); installer shortcuts use `ryzon.ico`.
- Leave (changed 2026-11-29 evening, owner's choice): the window stays open and the player shows the disconnect
  box with the kick message blanked in the client's translations. A real Leave needs `DataModel:Shutdown`, which on
  Windows sits in encrypted, anti-tamper protected code (`.byfron`); it was deliberately not patched.
- None of the evening changes are tested on a real PC.

## 13. Creator Hub

SvelteKit app at `/creator-hub` (the site's Create button goes there). Source: `creator-hub/`.

Working against real data: Home, Creations (create, edit, delete), experience Overview, Configurations, Publish
settings with version history, private servers, sub-places, game passes and developer products (creating only),
badges, server monitoring with job ids and shutdown, audience, bans, social links, activity history, Analytics (only
what the database records), Store, Avatar and Development items, Transactions, asset upload.

Placeholder pages showing the cat GIF: Learn, Forum, Updates, DevEx, Ads and other unbuilt areas. Not built: API
keys, OAuth apps, share links, translation, custom dashboards, age ratings, purchase of passes/products. It is not an
exact copy of Roblox's APIs. The original project with its mock API is saved locally in
`roblox-source/backups/CreatorHub-original.tar.gz`.

## 14. Network, DNS and Cloudflare

- The home router is behind the provider's **CGNAT** (WAN address 10.184.x) and the server runs **Cloudflare
  WARP**, so port forwarding cannot work.
- The website works from anywhere through the Cloudflare tunnel. **The game (UDP) works on the home network only.**
- To open it up: a UDP relay (for example playit.gg, or a VPS) pointing at `127.0.0.1:53640`, then set
  `Rcc:PublicAddress`, `Rcc:PublicPort` and `Rcc:LocalClients`. One relay port covers only the first game port, so
  concurrent games need more.
- Tunnel **`aasd`** is token-managed: hostnames can only be added in the Cloudflare dashboard, each pointing to
  `http://localhost:12000`.
- Added during this work: `realtime-signalr, gameinternationalization, accountsettings, notifications,
  usermoderation, privatemessages, economy, metrics, presence, contacts, avatar, games, voice, catalog, inventory,
  groups, badges, followings` (plus the ones that existed before).
- **Missing:** `develop.pekora.lat` (needed for dynamic head saved versions) and
  `ephemeralcounters.api.pekora.lat` (two levels deep, needs Cloudflare's paid certificate option; harmless).

## 15. Data on the live server

### Experiences (2026-11-29)

| Universe | Root place | Name | Creator (user id) |
|---|---|---|---|
| 1 | 1000000 | test place | 1 |
| 2 | 1000001 | test | 51 |
| 4 | 1000003 | dertfgh | 51 |
| 5 | 1000004 | a | 53 |
| 7 | 1000007 | Public LvaH | 51 |
| 8 | 1000008 | Test game 2 AB38BX (Tower of Slippery Slopes) | 51 |
| 9 | 1000009 | Ragdoll Engine Voice Chat | 51 |

Published place files exist for universes 1, 6 (with a sub-place), 7, 8 and 9.

### Accounts

- User **1**: the main site account, renamed from "Roblox" to **"Ryzon"** (sign in with the new name).
- User **51** `vancy`: the owner. Avatar imported from Roblox user 57610117 (R15, white body colour, dynamic head,
  three body parts, hair, bangs, bow, belt, shirt, pants, lace cuffs). The previous look was just the Mohawk with
  grey body colours. Two emotes are in the inventory but cannot be equipped.
- About 55 Roblox-made items and 25 classic clothes are listed at 0 Robux.

### Test game 2 and Infinite Yield

- Published **version 2** adds a `LocalScript` named `InfiniteYield` in `StarterPlayerScripts`
  (EdgeIY/infiniteyield v6.4.2, `source` file, 506,526 bytes,
  SHA-256 `b96ed9adee6d885b8d0d53ff6755c94bd5bde0852af426f061605c37b9819798`).
- It runs **only for UserId 51**, and its `COREGUI` is changed to `PlayerGui` because a game script may not use
  CoreGui. Without exploit functions many commands do nothing, and effects stay on that player's client.
- It compiles and the place loads on a test server. **It has not been confirmed to appear in a real client.**
- It exists only in the server's place file, not in git. `tools/ops/add-infinite-yield.py` rebuilds it.
- Roll back: restore `rbx\bak-iy\8.json` (publishes version 1 again).

## 16. Current status

### Confirmed by the owner in a real client

Joining from the Mac app and the website; Leave (first session); leaderboard duplicate fixed; grey marketplace row
gone; dynamic head in the app; R15 character in game with animations.

### Deployed, not yet confirmed

- R15 body colours (verified in the encoded data for the owner's avatar: 248, 248, 248).
- Infinite Yield in Test game 2.
- Joining a second concurrent game after the firewall change.
- Heads and body parts for R6 players; profile backgrounds on a live profile; background copy form.
- Limiteds, messaging and most settings from a browser.
- Private servers and sub-places with a real client.

### Camera lag

Reported as "laggy and glitchy". A temporary recorder measured three drags at a steady 60 fps (worst frame 23 ms),
with the camera turning on every frame the mouse moved. The owner concluded **it is their Mac** and it is fine. The
recorder has been removed. The sky clock throttle stays.

### Broken games

Physics-based games (bombs, ragdoll, anything relying on `Touched`) do not work, and materials other than plastic do
not load. Details: "Ragdoll Engine investigation" in section 10.

### Known bugs

| Bug | Detail |
|---|---|
| Leave can stick | Second game joined in one app session: pressing Leave did not leave (no `leaveUGCGameInternal` in the log). First session worked. Not investigated. Cmd+Q closes it. |
| Test game 2 script errors | `PlayerScripts.Initializer:71` index nil with `Clone`; `WeldConstraint is not a valid member of Part "_HITBOX.RootPart"` (`CharacterManager:421`); `Insufficient permissions to set ControlMode` |
| Test game 2 music | `ServerScriptService.Music.Insert:1` `require` with invalid arguments (loads by Roblox asset id) |
| test place | `GamepassShop`: `MouseButton1Click` used on a Frame; `GetOwnedPresets` gets no answer |
| Report page | choices are limited ("Experience", "Inappropriate Content"), closes on submit without a confirmation; reports only logged |
| Asset delivery | private Roblox assets fail (no cookie) |
| LvaH | very slow to load; VR script errors; gamepass checks and badge awards unimplemented |
| Settings "Shift Lock Switch" | check it still toggles as expected |

### Not built (from the task list `message_4.txt`)

- **P0** (done): join never advertises an unreachable address, on-demand servers, main server buttons, versioned
  publishing, binary places, leave endpoint, R15 default avatar.
- **P1**: limiteds, messaging, blocks, account and privacy settings are done. Open: 2FA, phone, deactivation, other
  parental controls; in-game chat coverage and report hooks; complete Creator Hub; voice chat; reporting and
  moderation queue; assets and thumbnails; seeding test limiteds.
- **P2**: remaining client endpoints, missing pages and 301s, password reset, email verification, passkeys,
  deterministic tests and CI.
- Also: in-game teleporting, layered clothing/face animation/emotes in game, Windows client branding, outside-network
  play.

## 17. Lessons learned and traps

- Ask before restarting; a restart drops everyone.
- `RCCSettingsApp.json`: never `ConvertTo-Json`.
- Odd CoreGui behaviour: check the loader's faked restricted members before touching fast flags.
- The app silently ignores or crashes on response shapes it does not expect. Read its bytecode instead of guessing.
- Binary patching: only same-length string replacement or updated length fields, then re-sign. Watch for shared
  strings.
- Dynamic heads and other items need both asset variants.
- PowerShell over SSH: put anything with quotes or `$` into a `.ps1`, copy it, run with `-File`.
- Reading binary files as text in PowerShell corrupts hash comparisons.
- Mac Python imports modules from the script's folder: a scratch file called `dis.py` broke the standard library.
- Deploy script aborts on drifted server files; that is deliberate.
- Server log files can show 0 bytes while the job runs.
- When "it does not work", check **which place** was joined and **which port** the job got before blaming the change.

## 18. Security notes

- **The PostgreSQL password is a very weak, guessable one.** It only listens on localhost, but change it (in
  PostgreSQL and in `start-rbx.ps1`). Development defaults and test files in the repo contain placeholder passwords.
- `render/.secrets/alt.cookie` (if ever created) is a real account session. Use it only through `RBX_COOKIE_FILE`;
  never copy, print or commit it. `.secrets/` and `*.token` are git-ignored.
- The supplied `webserver.zip` contains a **certificate authority with its private key**: never trust it. Hardcoded
  session tokens in the PHP copy under `reference/` were replaced with `REDACTED`; the original zip still has them.
- Supplied launchers and binaries from third parties were not run or were removed.
- Uploads are unmoderated; sort that before inviting strangers.
- Email addresses count as verified; username changes need only a signed-in session.
- Keep join ticket verification on.
- The site mimics Roblox. Keep its login pages clearly branded Ryzon so nobody types a real Roblox password.
- Infinite Yield's owner check is client side, like the script itself.

## 19. History

All work below happened 2026-11-28 and 2026-11-29.

| Commit on `vancys-sHIT` | Contents |
|---|---|
| `11ccf96` | imported site source (base of the merge) |
| `fad462b` … `f7272aa` | native renderer work already on the branch |
| `f4148a2` | client support, Creator Hub, game server jobs, join verification |
| `b3c1fbd` | app avatar preview and items, private servers, sub-places, hub media |
| `878a6cd` | on-demand servers, Leave, binary and larger places |
| `2f42eed` | limiteds, messaging, blocking, account settings; join, CoreGui and renderer fixes |
| `94b01b3` | app settings, Party chat and Robux pages |
| `468ea84` | grey marketplace tiles |
| `f0fa927` | layered clothing; correct asset variants |
| `3c524fb` | heads and body parts in game; saved-versions lookup |
| `8af5157` | Ryzon branding, profile backgrounds, matte headshots |
| `15f64a3` | R15 characters with body colours; throttled sky clock |
| the commit adding this file | `notes.md` and `tools/ops/` |

Order of the early work: client settings and Android support integrated; Windows client made to join; avatar fix;
Verity icon removed; Rokori Mac client analysed; official 0.712 Mac client patched; backend APIs for the app;
Creator Hub; Windows installer; join tickets; per-experience game servers; Public LvaH and Test game 2 uploaded.

Server backup folders worth knowing: `bak-r15` (pre-R15 exe, settings, renderer files), `bak-color` (exe and sky
script), `bak-camprobe` (original camera script), `bak-iy` (experience 8 record), `bak-heads`, plus one `bak-*` per
earlier install.

## 20. What is not in the repository

- Secrets, databases, dumps, uploads and place files.
- Client binaries: Mac app, Windows client, `launcherthingy.exe`, `dist/` (over GitHub's size limit).
- Roblox content: `render/content`, VerityCC `content/` and most of `ExtraContent`, `third_party/luau`, build output.
- VerityCC's place folder, some of its upstream extras (`ClientMods`, `tools/ext`, music, old readme).
- `reference` extras left out of earlier pushes, and `roblox-source/backups`.
- Infinite Yield (third-party code, only in the server's place file).

To rebuild from a fresh clone you additionally need: Luau 0.712 in `veritycc/third_party/luau`, the VerityCC
`ExtraContent` and `content` trees, `render/content`, PostgreSQL, .NET 8, Node 22+, Playwright's Chromium, and a
start script with your own database password.

---

## Appendix A: database tables

`__EFMigrationsHistory, admin_audit, badges, bundle_items, catalog_items, chat_messages, conversation_participants,
conversations, experience_favorites, experience_follows, experience_plays, experience_votes, experiences, follows,
friend_requests, friendships, group_images, group_join_requests, group_members, group_roles, group_wall_posts,
groups, item_favorites, moderation_actions, notifications, premium_memberships, resale_sales, sessions,
system_messages, trade_items, trades, transactions, user_aliases, user_assets, user_avatars, user_badges,
user_blocks, user_outfits, user_social_links, user_worn_items, users`

`experiences` columns: `Id, RootPlaceId, Name, Description, Genre, CreatorType, CreatorTargetId, IsPublic,
MaxPlayers, Visits, CreatedAt, UpdatedAt, Source`.

## Appendix B: API routes

Generated from the route attributes in `server/src/Rbx.Api`. Paths beginning `/_h/<name>/` are the
`<name>.pekora.lat` host. Class-level prefixes may not be expanded.

#### Controllers/AccountController.cs (30)

```
POST /_h/auth/v2/user/passwords/change
POST /v2/user/passwords/change
POST /_h/auth/v2/username
POST /v2/username
POST /_h/auth/v1/username
POST /v1/username
GET /_h/users/v1/users/{id:long}/display-names/validate
GET /v1/users/{id:long}/display-names/validate
PATCH /_h/users/v1/users/{id:long}/display-names
PATCH /v1/users/{id:long}/display-names
GET /_h/accountsettings/v1/email
GET /_h/accountsettings/v1/emails
POST /_h/accountsettings/v1/email
PATCH /_h/accountsettings/v1/email
GET /_h/users/v1/gender
POST /_h/users/v1/gender
GET /_h/users/v1/birthdate
POST /_h/users/v1/birthdate
GET /_h/apis/hba-service/v1/getServerNonce
GET /_h/accountinformation/v1/phone
GET /_h/auth/v1/xbox/connection
GET /_h/auth/v1/palisades-live/is-live
GET /_h/apis/transfer/v1/robux-transfer/user-transfer-limit
GET /_h/apis/payments-gateway/v1/payment-profiles
GET /_h/apis/payments-gateway/v1/stripe/enabled-for-user
GET /_h/apis/credit-balance/v1/get-credit-balance
GET /_h/apis/token-metadata-service/v1/sessions
POST /_h/apis/token-metadata-service/v1/logout
POST /_h/auth/v1/logoutfromallsessionsandreauthenticate
POST /_h/auth/v2/logoutfromallsessionsandreauthenticate
```

#### Controllers/AuthController.cs (15)

```
POST /v1/signup
POST /_h/auth/v2/signup
POST /_h/auth/v1/usernames/validate
POST /_h/auth/v2/passwords/validate
GET /_h/auth/v2/metadata
POST /v2/login
POST /_h/auth/v2/login
POST /v2/logout
POST /_h/auth/v2/logout
POST /_h/auth/v1/authentication-ticket/
POST /_h/auth/v1/authentication-ticket/redeem
GET /v1/users/authenticated
GET /_h/users/v1/users/authenticated
GET /_h/users/v1/users/authenticated/app-launch-info
GET /_h/users/v1/users/authenticated/roles
```

#### Controllers/BundlesController.cs (4)

```
GET /_h/catalog/v1/bundles/details
GET /_h/catalog/v1/bundles/{id:long}/details
GET /_h/catalog/v2/recommendations/bundles
GET /_h/thumbnails/v1/bundles/thumbnails
```

#### Controllers/CatalogController.cs (9)

```
GET /v1/catalog/categories
GET /v1/asset-to-category
GET /v1/asset-to-subcategory
GET /v1/search/items
GET /v1/catalog/items/{id:long}/details
GET /_h/catalog/v1/catalog/items/{id:long}/details
POST /v1/catalog/items/details
POST /_h/catalog/v1/catalog/items/details
POST /v1/catalog/items/{id:long}/sale
```

#### Controllers/EconomyController.cs (5)

```
GET /v1/users/{id:long}/currency
GET /v2/users/{id:long}/transactions
GET /v2/users/{id:long}/transaction-totals
GET /v1/not-approved
POST /v1/not-approved/reactivate
```

#### Controllers/FriendsController.cs (17)

```
GET /v1/users/{id:long}/friends
GET /_h/friends/v1/users/{id:long}/friends
GET /v1/users/{id:long}/friends/count
GET /v1/my/friends/requests
POST /v1/users/{id:long}/request-friendship
POST /_h/friends/v1/users/{id:long}/request-friendship
POST /v1/users/{id:long}/accept-friend-request
POST /_h/friends/v1/users/{id:long}/accept-friend-request
POST /v1/users/{id:long}/decline-friend-request
POST /_h/friends/v1/users/{id:long}/decline-friend-request
POST /_h/friends/v1/user/friend-requests/decline-all
POST /v1/users/{id:long}/unfriend
POST /_h/friends/v1/users/{id:long}/unfriend
POST /v1/users/{id:long}/follow
POST /_h/friends/v1/users/{id:long}/follow
POST /v1/users/{id:long}/unfollow
POST /_h/friends/v1/users/{id:long}/unfollow
```

#### Controllers/GroupsController.cs (16)

```
POST /v1/groups/create
GET /v1/groups/{id:long}
GET /v1/groups/search
GET /v1/groups/{id:long}/roles
GET /v1/groups/{id:long}/users
GET /v1/users/{userId:long}/groups/roles
GET /_h/groups/v1/users/{userId:long}/groups/roles
GET /v1/groups/{id:long}/membership
POST /v1/groups/{id:long}/users
DELETE /v1/groups/{id:long}/users/{userId:long}
GET /v1/groups/{id:long}/join-requests
POST /v1/groups/{id:long}/join-requests/users/{userId:long}
DELETE /v1/groups/{id:long}/join-requests/users/{userId:long}
GET /v2/groups/{id:long}/wall/posts
POST /v2/groups/{id:long}/wall/posts
DELETE /v1/groups/{id:long}/wall/posts/{postId:long}
```

#### Controllers/InventoryController.cs (13)

```
POST /v1/purchases/products/{itemId:long}
POST /_h/economy/v1/purchases/products/{itemId:long}
POST /_h/apis/marketplace-sales/v1/item/{collectibleItemId}/purchase-item
POST /_h/apis/marketplace-sales/v1/item/{collectibleItemId}/purchase-resale
POST /_h/marketplace-sales/v1/item/{collectibleItemId}/purchase-item
POST /_h/marketplace-sales/v1/item/{collectibleItemId}/purchase-resale
GET /v2/users/{userId:long}/inventory
GET /v1/users/{userId:long}/assets/collectibles
GET /_h/inventory/v1/users/{userId:long}/assets/collectibles
GET /v1/users/{userId:long}/items/{itemType}/{itemId:long}/is-owned
GET /v1/users/{userId:long}/categories
GET /v2/assets/{itemId:long}/owners
POST /v1/inventory-privacy
```

#### Controllers/MarketplaceSalesController.cs (11)

```
GET /_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resellable-instances
GET /_h/marketplace-sales/v1/item/{collectibleItemId}/resellable-instances
GET /marketplace-sales/v1/item/{collectibleItemId}/resellable-instances
GET /_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resale-data
GET /_h/marketplace-sales/v1/item/{collectibleItemId}/resale-data
GET /marketplace-sales/v1/item/{collectibleItemId}/resale-data
GET /_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resellable-copies
GET /_h/marketplace-sales/v1/item/{collectibleItemId}/resellable-copies
GET /marketplace-sales/v1/item/{collectibleItemId}/resellable-copies
GET /_h/apis/marketplace-sales/v1/item/{collectibleItemId}/resellers
GET /_h/marketplace-sales/v1/item/{collectibleItemId}/resellers
```

#### Controllers/NotificationsPremiumController.cs (17)

```
GET /v2/stream-notifications/metadata
GET /_h/notifications/v2/stream-notifications/metadata
GET /v2/stream-notifications/unread-count
GET /v2/stream-notifications/get-recent
GET /_h/notifications/v2/stream-notifications/get-recent
GET /v2/stream-notifications/get-latest-game-updates
GET /_h/notifications/v2/stream-notifications/get-latest-game-updates
POST /v2/stream-notifications/mark-interacted
POST /_h/notifications/v2/stream-notifications/mark-interacted
POST /v2/stream-notifications/clear-unread
POST /_h/notifications/v2/stream-notifications/clear-unread
POST /v2/stream-notifications/{id:long}/read
POST /_h/notifications/v2/stream-notifications/{id:long}/read
GET /v1/users/{userId:long}/validate-membership
GET /_h/premiumfeatures/v1/users/{userId:long}/validate-membership
GET /v1/users/{userId:long}/subscriptions
POST /v1/users/{userId:long}/subscriptions/cancel-renewal
```

#### Controllers/PagesController.cs (5)

```
GET /home
GET /login
GET /
GET /_site/{page:regex(^[[a-z0-9-]]+$)}/{file:regex(^[[a-z0-9.-]]+\\.css$)}
GET /home/original
```

#### Controllers/ResaleController.cs (4)

```
GET /_h/economy/v1/assets/{id:long}/resale-data
GET /_h/economy/v1/assets/{id:long}/resellers
GET /_h/economy/v1/assets/{id:long}/users/{userId:long}/resale-copies
PATCH /_h/economy/v1/assets/{id:long}/resellable-copies/{userAssetId:long}
```

#### Controllers/TradesController.cs (14)

```
GET /_h/trades/v1/trades/metadata
GET /_h/trades/v2/users/me/can-trade
GET /_h/trades/v1/users/{id:long}/can-trade-with
GET /_h/trades/v2/users/{id:long}/can-trade-with
GET /_h/trades/v1/trades/{type}/count
GET /_h/trades/v1/trades/{type:regex(^[[A-Za-z]]+$)}
POST /_h/trades/v1/trades/expire-outdated
GET /_h/trades/v2/trades/{id:long}
GET /_h/trades/v1/trades/{id:long}
GET /_h/trades/v2/users/{id:long}/tradableItems
POST /_h/trades/v2/trades/send
POST /_h/trades/v2/trades/{id:long}/counter
POST /_h/trades/v1/trades/{id:long}/decline
POST /_h/trades/v1/trades/{id:long}/accept
```

#### Controllers/UsersController.cs (12)

```
GET /v1/users/{id:long}
GET /_h/users/v1/users/{id:long}
POST /v1/usernames/users
POST /_h/users/v1/usernames/users
POST /v1/users
POST /_h/users/v1/users
POST /v1/users/status
GET /_h/accountinformation/v1/description
GET /v1/users/{id:long}/profile-counts
POST /v1/description
POST /_h/accountinformation/v1/description
GET /v1/users/search
```

#### Program.cs (1)

```
GET /health
```

#### Site/AdminController.cs (13)

```
GET /__admin/static/{file}
GET /__admin
GET /__admin/{**path}
POST /__admin/api/login
POST /__admin/api/logout
GET /__admin/api/me
GET /__admin/api/headshot
GET /__admin/api/overview
GET /__admin/api/tickets
GET /__admin/api/tickets/{id:long}/image
POST /__admin/api/tickets/{id:long}
GET /__admin/api/history
POST /__admin/api/ops/{op}
```

#### Site/AvatarController.cs (11)

```
GET /_h/avatar/v1/users/{id:long}/avatar
GET /_h/avatar/v1/users/{id:long}/currently-wearing
GET /_h/thumbnails/v1/users/avatar-3d
GET /_h/thumbnails/v1/users/avatar
GET /_h/thumbnails/v1/users/avatar-bust
GET /_h/thumbnails/v1/users/avatar-headshot
GET /_h/thumbnails/v1/assets
GET /_h/thumbnails/v1/asset-thumbnail-animated
GET /_h/thumbnails/v1/users/outfit-3d
GET /_h/thumbnails/v1/assets-thumbnail-3d
GET /thumbs/3d/{hash}
```

#### Site/AvatarEditorApiController.cs (18)

```
GET /_h/avatar/v1/avatar-rules
GET /_h/avatar/v1/avatar/metadata
GET /_h/apis/access-management/v1/feature-access
GET /_h/avatar/v1/emotes
POST /_h/avatar/v1/avatar/redraw-thumbnail
GET /_h/avatar/v4/avatar
PATCH /_h/avatar/v4/avatar
POST /_h/avatar/v1/avatar/set-body-colors
POST /_h/avatar/v1/avatar/assets/{id:long}/wear
POST /_h/avatar/v1/avatar/assets/{id:long}/remove
POST /_h/avatar/v2/avatar/set-wearing-assets
POST /_h/avatar/v1/avatar/set-wearing-assets
POST /_h/avatar/v2/avatar/set-body-colors
POST /_h/avatar/v1/avatar/set-scales
POST /_h/avatar/v2/avatar/set-scales
POST /_h/avatar/v1/avatar/set-player-avatar-type
POST /_h/avatar/v2/avatar/set-player-avatar-type
GET /_h/avatar/v1/avatar-inventory
```

#### Site/AvatarOutfitsController.cs (4)

```
POST /_h/avatar/v4/outfits/create
PATCH /_h/avatar/v4/outfits/{id:long}
POST /_h/avatar/v1/outfits/{id:long}/delete
GET /_h/avatar/v4/outfits/{id:long}/details
```

#### Site/AvatarPageController.cs (2)

```
GET /my/avatar
GET /my/character.aspx
```

#### Site/AvatarRenderController.cs (1)

```
POST /_h/avatar/v1/avatar/render
```

#### Site/BadgesController.cs (6)

```
GET /_h/badges/v1/badges/{id:long}
GET /_h/badges/v1/universes/{universeId:long}/badges
GET /_h/badges/v1/users/{userId:long}/badges
GET /_h/badges/v1/users/{userId:long}/badges/awarded-dates
DELETE /_h/badges/v1/user/badges/{badgeId:long}
GET /_h/thumbnails/v1/badges/icons
```

#### Site/BlocksController.cs (6)

```
POST /_h/apis/user-blocking-api/v1/users/{id:long}/block-user
POST /_h/apis/user-blocking-api/v1/users/{id:long}/unblock-user
GET /_h/apis/user-blocking-api/v1/users/{id:long}/is-blocked
GET /_h/apis/user-blocking-api/v1/users/get-blocked-users
GET /_h/accountsettings/v1/users/get-detailed-blocked-users
POST /_h/apis/user-blocking-api/v1/users/batch-check-reciprocal-block
```

#### Site/BrandController.cs (1)

```
GET /brand/{name}
```

#### Site/Catalog2026Controller.cs (6)

```
GET /_h/catalog/v1/search/navigation-menu-items
GET /_h/catalog/v2/search/items/details
GET /_h/apis/marketplace-widgets/v1/widgets/web
GET /_h/apis/marketplace-widgets/v1/widgets
POST /_h/apis/marketplace-widgets/v1/widgets/hydrate
GET /_h/apis/marketplace-sales/v1/offers
```

#### Site/CatalogPageController.cs (5)

```
GET /catalog
GET /catalog/{id:long}
GET /catalog/{id:long}/{slug}
GET /bundles/{id:long}
GET /bundles/{id:long}/{slug}
```

#### Site/CatalogWebController.cs (20)

```
POST /_h/catalog/v1/topic/get-topics
GET /_h/catalog/v1/catalog/metadata
GET /_h/catalog/v1/recommendations/metadata
GET /_h/catalog/v1/asset-to-category
GET /_h/catalog/v1/asset-to-subcategory
GET /_h/catalog/v1/categories
GET /_h/catalog/v1/subcategories
GET /_h/catalog/v1/favorites/users/{userId:long}/assets/{id:long}/favorite
GET /_h/catalog/v1/favorites/users/{userId:long}/bundles/{id:long}/favorite
POST /_h/catalog/v1/favorites/users/{userId:long}/assets/{id:long}/favorite
POST /_h/catalog/v1/favorites/users/{userId:long}/bundles/{id:long}/favorite
DELETE /_h/catalog/v1/favorites/users/{userId:long}/assets/{id:long}/favorite
DELETE /_h/catalog/v1/favorites/users/{userId:long}/bundles/{id:long}/favorite
GET /_h/catalog/v1/favorites/assets/{id:long}/count
GET /_h/catalog/v1/favorites/bundles/{id:long}/count
GET /_h/inventory/v1/users/{userId:long}/items/{itemType}/{id:long}/is-owned
GET /_h/develop/v1/assets/{id:long}/saved-versions
GET /_h/catalog/v1/catalog/sponsored-items
GET /_h/catalog/v1/search/items
GET /_h/catalog/v2/recommendations/assets
```

#### Site/CdnController.cs (5)

```
GET /cdn/{h}/{**path}
GET /js/{**path}
GET /css/{**path}
GET /worker-resources/{**path}
GET /images/{**path}
```

#### Site/ChartsPageController.cs (2)

```
GET /discover
GET /charts
```

#### Site/ChatController.cs (17)

```
GET (class route )
GET /_h/apis/platform-chat-api/v2/chat-settings
GET (class route )
GET (class route )
POST (class route )
POST (class route )
POST (class route )
POST (class route )
POST (class route )
POST (class route )
GET (class route )
POST (class route )
POST (class route )
POST (class route )
POST (class route )
POST /_h/apis/platform-chat-api/v2/get-modal-sequence
POST /_h/apis/platform-chat-api/v1/record-modal-sequence-response
```

#### Site/ClientSettingsController.cs (14)

```
GET /_h/clientsettings/v2/settings/application/{name}
GET /_h/clientsettingscdn/v2/settings/application/{name}
GET /_h/clientsettings/v2/settings-compressed/application/{name}/{hash}.dcz
GET /_h/clientsettingscdn/v2/settings-compressed/application/{name}/{hash}.dcz
GET /_h/clientsettings/v2/client-version/{name}
GET /_h/clientsettingscdn/v2/client-version/{name}
GET /_h/clientsettings/v1/mobile-client-version/{name}
GET /_h/clientsettingscdn/v1/mobile-client-version/{name}
GET /_h/clientsettings/v1/mobile-client-version
GET /_h/clientsettingscdn/v1/mobile-client-version
GET /_h/clientsettings/v2/ota-version/{name}
GET /_h/clientsettingscdn/v2/ota-version/{name}
GET /_h/clientsettings/v2/user-channel
GET /_h/clientsettingscdn/v2/user-channel
```

#### Site/ContactsController.cs (3)

```
GET /_h/contacts/v1/contacts/metadata
POST /_h/contacts/v1/user/get-tags
POST /_h/contacts/v1/user/tag
```

#### Site/CreatorExperienceController.cs (22)

```
GET places
POST subplaces
DELETE subplaces/{placeId:long}
POST places
POST places/{number:int}/publish
GET places/{number:int}/file
PUT private-servers
GET {kind:regex(^(game-passes|developer-products)$)}
POST {kind:regex(^(game-passes|developer-products)$)}
PATCH {kind:regex(^(game-passes|developer-products)$)}/{productId:long}
GET badges
POST badges
PATCH badges/{badgeId:long}
GET servers
POST servers/{jobId:guid}/shutdown
GET audience
GET activity
GET bans
POST bans
DELETE bans/{userId:long}
GET social-links
PUT social-links
```

#### Site/CreatorHubController.cs (14)

```
GET /creator-hub
GET /creator-hub/{**path}
GET /_h/create
GET /_h/create/{**path}
GET /creator-hub/api/session
GET /creator-hub/api/projects
GET /creator-hub/api/projects/{id:long}
POST /creator-hub/api/projects
PATCH /creator-hub/api/projects/{id:long}
DELETE /creator-hub/api/projects/{id:long}
GET /creator-hub/api/assets
GET /creator-hub/api/transactions
GET /creator-hub/api/summary
GET /creator-hub/api/analytics/{id:long}
```

#### Site/CreatorUploadController.cs (2)

```
POST /creator-hub/api/uploads
PATCH /creator-hub/api/assets/{id:long}
```

#### Site/ExploreApiController.cs (2)

```
GET /_h/apis/explore-api/v1/get-sorts
GET /_h/apis/explore-api/v1/get-sort-content
```

#### Site/FriendsListsController.cs (4)

```
GET /_h/friends/v1/users/{id:long}/followers
GET /_h/friends/v1/users/{id:long}/followings
GET /_h/friends/v1/my/friends/requests
GET /_h/friends/v1/users/{id:long}/friends/recommendations
```

#### Site/FriendsPageController.cs (2)

```
GET /users/friends
GET /users/{id:long}/friends
```

#### Site/GameJoinController.cs (8)

```
POST /_h/gamejoin/v1/join-game
POST /_h/gamejoin/v1/join-game-instance
POST /_h/gamejoin/v1/join-play-together-game
POST /_h/gamejoin/v1/join-private-game
POST /_h/gamejoin/v1/leave-game
POST /_h/gamejoin/v1/verify-ticket
POST /_h/gamejoin/v1/job-heartbeat
GET /_h/apis/universes/v1/places/{placeId:long}/universe
```

#### Site/GamePageController.cs (6)

```
GET /games/{placeId:long}
GET /games/{placeId:long}/{slug}
GET /games/votingservice/{placeId:long}
POST /voting/vote
GET /games/getgamepassesinnerpartial
POST /favorite/toggle
```

#### Site/GameServicesController.cs (18)

```
GET /_h/apis/game-passes/v1/game-passes:batchGetOwnership
GET /_h/apis/game-passes/v1/game-passes:batchGet
GET /_h/apis/developer-products/v1/developer-products/batch
GET /_h/apis/developer-products/v2/universes/{universeId:long}/developerproducts
GET /_h/apis/developer-products/v1/universes/{universeId:long}/price-levels
POST /_h/apis/asset-permissions-api/v1/assets/check-permissions
GET /_h/friends/v1/user/{userId:long}/multiget-are-trusted-friends
DELETE /_h/friends/v1/my/new-friend-requests
GET /_h/games/v1/private-servers/enabled-in-universe/{universeId:long}
GET /_h/apis/community-links/v1/universes/{universeId:long}/community
GET /_h/apis/game-passes/v1/universes/{universeId:long}/game-passes
GET /_h/apis/v1/subscriptions/active-subscription-products
GET /_h/voice/v1/settings
GET /_h/voice/v1/settings/user-opt-in
GET /_h/games/v1/games/{universeId:long}/votes
POST /_h/apis/event-subscription/v1/subscribe
GET /_h/gameinternationalization/v1/user-localization-settings/player-choice/{universeId:long}
GET /_h/voice/v1/settings/verify/show-age-verification-overlay/{universeId:long}
```

#### Site/GamesApiController.cs (23)

```
GET /_h/games/v1/games
GET /_h/games/v1/games/multiget-playability-status
GET /_h/games/v1/games/multiget-place-details
GET /_h/games/v2/games/{universeId:long}/media
GET /_h/games/v1/games/{universeId:long}/social-links/list
GET /_h/games/v1/games/recommendations/game/{universeId:long}
GET /_h/games/v1/games/{placeId:long}/servers/{serverType}
GET /_h/games/v1/games/votes
GET /_h/games/v1/games/{universeId:long}/votes/user
PATCH /_h/games/v1/games/{universeId:long}/user-votes
GET /_h/games/v1/games/{universeId:long}/favorites
POST /_h/games/v1/games/{universeId:long}/favorites
GET /_h/games/v1/games/{universeId:long}/favorites/count
GET /_h/followings/v1/users/{userId:long}/universes/{universeId:long}/status
POST /_h/followings/v1/users/{userId:long}/universes/{universeId:long}
DELETE /_h/followings/v1/users/{userId:long}/universes/{universeId:long}
POST /_h/apis/matchmaking-api/v1/client-status
GET /_h/apis/matchmaking-api/v1/client-status
GET /_h/apis/developer-products/v1/universes/{universeId:long}/store
GET /_h/apis/developer-products/v1/game-transactions
GET /_h/apis/virtual-events/v1/universes/{universeId:long}/virtual-events
GET /_h/voice/v1/settings/universe/{universeId:long}
POST /_h/apis/experience-guidelines-api/experience-guidelines/get-age-recommendation
```

#### Site/GroupPageController.cs (5)

```
GET /groups/create
GET /groups/{id:long}
GET /groups/{id:long}/{slug}
GET /communities/{id:long}
GET /communities/{id:long}/{slug}
```

#### Site/GroupsWebController.cs (25)

```
GET (class route )
GET (class route )
GET (class route )
GET (class route )
GET (class route )
GET (class route )
GET (class route )
GET (class route )
GET /_h/economy/v1/groups/{id:long}/currency
POST (class route )
GET /group-images/{file:regex(^[[0-9a-f]]{{32}}\\.(png|jpg)$)}
PATCH (class route )
POST (class route )
DELETE (class route )
POST (class route )
DELETE (class route )
GET (class route )
GET (class route )
POST (class route )
POST (class route )
DELETE (class route )
DELETE (class route )
GET /_h/apis/ads-management-api/v1/metadata
GET /_h/accountsettings/v1/app-chat-privacy
GET /_h/games/v2/groups/{id:long}/games
```

#### Site/LandingAssetsController.cs (9)

```
GET /_h/assetdelivery/v1/asset
GET /_h/assetdelivery/v2/assetId/{id:long}
GET /_h/assetdelivery/asset-content/{id:long}
POST /_h/assetdelivery/v1/assets/batch
GET /_h/assetdelivery/v2/asset
GET /_h/assetdelivery.robloxlabs.com/v2/asset
GET /uploaded-assets/{id:long}
GET /_h/{service}/uploaded-assets/{id:long}
GET /landing-assets/{id:long}/{**path}
```

#### Site/Live2026Controller.cs (58)

```
GET /
GET /_h/apis/landing-page-api/pre-auth-landing
GET /login
GET /newlogin
GET /_404
GET /signup
GET /CreateAccount
GET /account/signupredir
GET /premium
GET /login/forgot-password-or-username
GET /home
GET /charts
GET /games
GET /discover
GET /catalog
GET /marketplace
GET /users/friends
GET /users/{id:long}/friends
GET /my/avatar
GET /my/character.aspx
GET /trades
GET /trade
GET /trades/{tradeId:long}/counter
GET /search/communities
GET /communities
GET /my/communities
GET /my/groups
GET /communities/create
GET /groups/create
GET /search/users
GET /transactions
GET /my/account
GET /my/messages
GET /upgrades/robux
GET /robux
GET /upgrades/robux.aspx
GET /plus
GET /premium/membership
GET /redeem
GET /giftcards
GET /download
GET /users/{id:long}/profile
GET /users/profile
GET /users/{id:long}/inventory
GET /users/inventory
GET /users/{id:long}/favorites
GET /users/{id:long}/trade
GET /catalog/{id:long}
GET /catalog/{id:long}/{slug}
GET /bundles/{id:long}
GET /bundles/{id:long}/{slug}
GET /badges/{id:long}
GET /badges/{id:long}/{slug}
GET /games/{placeId:long}
GET /games/{placeId:long}/{slug}
GET /communities/{id:long}
GET /communities/{id:long}/{slug}
GET /groups/{id:long}/{slug?}
```

#### Site/MessagesController.cs (10)

```
GET /_h/privatemessages/v1/messages
GET /_h/privatemessages/v1/messages/{id:long}
GET /_h/privatemessages/v1/messages/{id:long}/can-message
GET /_h/privatemessages/v1/messages/unread/count
POST /_h/privatemessages/v1/messages/mark-read
POST /_h/privatemessages/v1/messages/mark-unread
POST /_h/privatemessages/v1/messages/archive
POST /_h/privatemessages/v1/messages/unarchive
POST /_h/privatemessages/v1/messages/send
GET /_h/privatemessages/v1/announcements
```

#### Site/Pages2026ApiController.cs (33)

```
GET /_h/inventory/v1/users/{id:long}/categories
GET /_h/inventory/v1/users/{id:long}/categories/favorites
GET /_h/inventory/v2/users/{id:long}/inventory/{assetTypeId:int}
GET /_h/catalog/v1/favorites/users/{id:long}/favorites/{assetTypeId:int}/assets
GET /_h/catalog/v2/recommendations/user-inventory
GET /_h/itemconfiguration/v1/collectibles/check-item-configuration-access
GET /_h/adconfiguration/v2/sponsored-campaigns/multi-get-can-user-sponsor
GET /_h/apis/showcases-api/v1/users/profile/robloxcollections-json
GET /_h/avatar/v2/avatar/avatar
GET /_h/avatar/v2/avatar/avatar-fetch
GET /_h/avatar/v2/avatar/users/{userId:long}/avatar
GET /_h/avatar/v2/avatar/users/{userId:long}/outfits
GET /_h/groups/v1/groups/search/metadata
GET /_h/groups/v1/groups/configuration/metadata
GET /_h/groups/v1/groups/{id:long}/product-features
GET /_h/apis/virtual-events/v1/virtual-events/groups/{id:long}
GET /_h/games/v2/groups/{id:long}/gamesv2
GET /_h/apis/music-discovery/v1/experience-songs
GET /_h/apis/explore-api/v1/get-sort-ids
GET /_h/apis/asset-text-filter-settings/public/universe/{universeId:long}
GET /_h/apis/experience-store/v1/universes/{universeId:long}/store
GET /_h/apis/search-api/omni-search
GET /_h/apis/games-autocomplete/v1/get-suggestion/{prefix}
GET /_h/apis/autocomplete-avatar/v2/suggest
GET /_h/accountsettings/v1/account/settings/account-country
GET /my/settings/json
GET /_h/apis/transaction-records/v1/users/{id:long}/transaction-types
GET /_h/apis/transaction-records/v1/users/{id:long}/transaction-totals
GET /_h/apis/account-management-api/graphql/AccountSettingsQuery/{hash}
GET /_h/apis/fiat-paid-access-service/v1/purchase/check-by-user
POST /_h/auth/v1/passkey/ListCredentials
GET /_h/groups/v1/groups/search
GET /_h/friends/v1/my/trusted-friends/{id:long}/status
```

#### Site/Platform2026Controller.cs (52)

```
GET /_h/apis/guac-v2/v1/bundles/{name}
GET /_h/apis/realtime-replay-api/v1/config
GET /_h/apis/upsellCard/type
GET /_h/apis/credit-balance/v1/get-credit-balance-for-navigation
GET /_h/apis/robuxbadge/v1/robuxbadge
GET /_h/usermoderation/v1/reminder
GET /_h/apis/subscriptions/v2/referrals
GET /_h/privatemessages/v1/announcements/metadata
GET /_h/apis/gift-card/v1/get-local-credit-redemption-consent
GET /_h/apis/credit-balance/v1/get-conversion-metadata
GET /_h/billing/v1/gamecard/redeem/metadata
GET /_h/apis/payments-gateway/v1/get-quick-pay-metadata
GET /_h/apis/test-pilot-api/v1/beta-programs
GET /_h/apis/parental-controls-api/v1/parental-controls/get-linked-parents
GET /_h/auth/v1/username/change/price
GET /_h/auth/v1/metadata
GET /_h/economy/v2/metadata
GET /_h/apis/user-settings-api/v1/user-settings/metadata
GET /_h/apis/user-settings-api/v1/user-settings/settings-and-options
GET /_h/apis/user-settings-api/v2/user-settings/settings-and-options-subset
GET /_h/apis/age-verification-service/v1/age-verification/undo-age-verification-eligibility
POST /_h/apis/payments-gateway/v1/payment-sessions
GET /_h/apis/payments-gateway/v1/feature/metadata
GET /_h/apis/otp-service/v1/metadata
GET /_h/apis/auth-token-service/v1/login/metadata
GET /_h/apis/phone-number-api/v1/phone-prefix-list
GET /_h/apis/modals-api/v1/prompts
POST /_h/apis/account-security-service/v1/metrics/record
POST /_h/apis/experience-signals-ingest/{**rest}
POST /_h/apis/modals-api/v1/prompts/impression
POST /_h/tracing/v1/traces
POST /_h/lms/report
POST /_h/metrics/v1/games/report-event
POST /_h/metrics/v1/bundle-metrics/report
POST /_h/apis/rotating-client-service/v1/submit
GET /_h/apis/rotating-client-service/v1/heartbeat
POST /_h/ecsv2/client/pbe
POST /_h/ecsv2/mobile/pbe
POST /_h/ecsv2/timespent/pbe
POST /_h/apis/attribution/v1/events/post-authentication
POST /_h/apis/user-heartbeats-api/action-report
POST /_h/metrics/v1/performance/measurements
GET /_h/ecsv2/pe
GET /_h/apis/challenge-dialog-service/v1/dialogs
POST /_h/apis/profile-insights-api/v1/multiProfileInsights
POST /_h/apis/platform-chat-api/v1/clear-global-unread-count
POST /_h/apis/validate-machine
GET /_h/apis/modals-api/v1/modal
GET /_h/apis/player-policy-service/v1/player-policy-client
GET /_h/apis/maintenance-status/v1/alerts/alert-info
POST /_h/apis/browser-tracker-api/device/initialize
POST /_h/apis/rotating-client-service/v1/register
```

#### Site/PlatformController.cs (39)

```
GET /_h/economy/v1/user/currency
GET /_h/economy/v1/users/null/currency
GET /_h/economy/v1/users/{id:long}/currency
GET /_h/friends/v1/user/friend-requests/count
GET /_h/friends/v1/users/{id:long}/friends/count
GET /_h/friends/v1/users/{id:long}/friends/find
GET /_h/friends/v1/my/new-friend-requests/count
GET /_h/notifications/v2/stream-notifications/unread-count
POST /_h/apis/user-profile-api/v1/user/profiles/get-profiles
GET /_h/locale/v1/locales
GET /_h/locale/v1/locales/user-localization-locus-supported-locales
POST /_h/thumbnails/v1/batch
GET /thumbs/default/{name}
GET /_h/thumbnails/v1/games/icons
GET /_h/thumbnails/v1/places/gameicons
GET /_h/thumbnails/v1/games/multiget/thumbnails
GET /_h/thumbnails/v1/games/{universeId:long}/thumbnails
GET /_h/thumbnails/v1/groups/icons
GET /_h/apis/captcha/v1/metadata
GET /_h/metrics/v1/thumbnails/metadata
POST /_h/apis/discovery-api/omni-recommendation
GET /_h/apis/universal-app-configuration/v1/behaviors/{name}/content
GET /_h/apis/rotating-client-service/v1/prelude/latest
GET /_h/apis/rotating-client-service/v1/metadata
GET /_h/apis/user-agreements/v1/agreements-resolution/{client}
GET /_h/apis/account-security-service/v1/prompt-assignments
POST /_h/apis/product-experimentation-platform/v1/projects/{p:int}/values
GET /_h/apis/product-experimentation-platform/v1/projects/{p:int}/layers/{layer}/values
GET /_h/ecsv2/www/e.png
GET /_h/ecsv2.robloxlabs.com/www/e.png
GET /_h/lms/recipe
GET /_h/ns1p/p.js
GET /_h/www/js/hsts.js
POST /_h/metrics/v1/performance/send-measurement
POST /_h/thumbnails/v1/measurements
POST /_h/assetgame/game/report-event
POST /_h/sentry/{**rest}
POST /_h/apis/beacon-api/v1/measurements
POST /_h/apis/realtime-replay-api/{**rest}
```

#### Site/PresenceController.cs (7)

```
POST /_h/presence/v1/presence/users
POST /_h/presence/v1/presence/last-online
POST /_h/apis/user-heartbeats-api/pulse
POST /_h/presence/user-heartbeats-api/pulse
POST /_h/presence/v1/presence/register-app-presence
POST /_h/presence/v1/presence/set-invisibility-status
GET /_h/friends/v1/users/{id:long}/friends/online
```

#### Site/PrivateServersController.cs (8)

```
GET /_h/games/v1/games/{placeId:long}/private-servers
POST /_h/games/v1/games/vip-servers/{universeId:long}
GET /_h/games/v1/vip-servers/{id:long}
PATCH /_h/games/v1/vip-servers/{id:long}
PATCH /_h/games/v1/vip-servers/{id:long}/permissions
DELETE /_h/games/v1/vip-servers/{id:long}
GET /_h/games/v1/vip-server/can-invite/{userId:long}
GET /_h/games/v1/private-servers/my-private-servers
```

#### Site/ProductInfoController.cs (1)

```
GET /_h/economy/v2/assets/{id:long}/details
```

#### Site/ProfileApiController.cs (6)

```
GET /users/profile/robloxcollections-json
GET /users/profile/playerassets-json
GET /_h/apis/showcases-api/v1/users/profile/playerassets-json
GET /_h/games/v2/users/{id:long}/games
GET /_h/groups/v1/groups/metadata
POST /_h/groups/v1/groups/policies
```

#### Site/ProfileHeaderApiController.cs (6)

```
GET /_h/friends/v1/metadata
GET /_h/friends/v1/users/{id:long}/followers/count
GET /_h/friends/v1/users/{id:long}/followings/count
GET /_h/friends/v1/users/{id:long}/friends/statuses
POST /_h/friends/v1/user/following-exists
GET /_h/apis/access-management/v1/upsell-feature-access
```

#### Site/ProfilePageController.cs (1)

```
GET /users/{id:long}/profile
```

#### Site/ProfilePlatformController.cs (1)

```
POST /_h/apis/profile-platform-api/v1/profiles/get
```

#### Site/RobloxBadgesController.cs (6)

```
GET /_h/accountinformation/v1/users/{id:long}/roblox-badges
GET /v1/users/{id:long}/roblox-badges
GET /_h/accountinformation/v1/users/{id:long}/promotion-channels
GET /v1/users/{id:long}/promotion-channels
POST /v1/promotion-channels
POST /_h/accountinformation/v1/promotion-channels
```

#### Site/SubscriptionsController.cs (6)

```
GET /_h/apis/subscriptions/v2/products
GET /_h/apis/subscriptions/v2/user/subscriptions
GET /_h/apis/subscriptions/v2/subscriptions/{id}/plan-changes
GET /_h/apis/subscriptions/v2/referral-eligibility
GET /_h/apis/roblox-subscriptions/v1/roblox-plus/benefits
GET /upgrades/paymentmethods
```

#### Site/TradesPageController.cs (5)

```
GET /trades
GET /trade
GET /my/money.aspx
GET /trades/{tradeId:long}/counter
GET /users/{userId:long}/trade
```

#### Site/UserSettings2026Controller.cs (4)

```
GET /_h/apis/user-settings-api/v1/user-settings
POST /_h/apis/user-settings-api/v1/user-settings
GET /_h/accountsettings/v1/themes/{consumerType}/{id:long}
GET /_h/apis/user-settings-api/v1/account-insights/age-group
```
