# AGENTS.md

## Host

Windows Server 2022, `Administrator`, hostname GAME. Public traffic arrives through a
Cloudflare tunnel to `http://127.0.0.1:12000`.

## Server (ASP.NET Core, .NET 8)

* Source: `C:\Users\Administrator\ryzon\server\src\Rbx.Api`
* Build: `C:\dotnet\dotnet.exe build Rbx.Api.csproj -c Release`
* Run: scheduled task `ryzon-api` launches `C:\ryzon-local\api-rel\Rbx.Api.dll`
  (`schtasks /end /tn ryzon-api`, `schtasks /run /tn ryzon-api`)
* Log: `C:\ryzon-local\api-current.log`
* Health: `http://127.0.0.1:12000/health`

**Touch sources before building.** Files uploaded over SFTP keep the sender's
modification time, which can be older than the existing binary, and MSBuild then skips
the compile:

```powershell
Get-ChildItem "C:\Users\Administrator\ryzon\server\src\Rbx.Api" -Recurse -Filter *.cs |
  ForEach-Object { $_.LastWriteTime = (Get-Date).AddSeconds(5) }
```

Sub-domain requests are rewritten to `/_h/<service><path>` by the site-domain middleware
in `Program.cs`; only `www`, `admin`, `/_h`, `__admin` and `creator-hub` are exempt.

## Windows client

Sources in `tools/windows-package`, build/sign/publish scripts in `C:\ryzon-local`
(`build-exes.ps1`, `sign.ps1`, `publish-deploy.ps1`). See
`tools/windows-package/README.md` for the full flow.

Compile with the .NET Framework 4.0 compiler (`C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe`):
it only understands C# 5 — no string interpolation, `nameof`, `?.`, expression-bodied
members or pattern matching.

**Installer.** `tools/launcher/installer` is the native `ryzon-setup.exe` that replaces the patched Roblox bootstrapper (own
window, downloads and verifies the packages from the setup host, unpacks them, registers `ryzonx-player:`, starts
`RyzonxPlayerBeta.exe`). It is cross-compiled on Linux (`build.sh`, MinGW) and the exe is committed; on the host run
`powershell -File tools\launcher\installer\publish.ps1` to publish it. Log: `%LOCALAPPDATA%\Ryzon\setup.log`. See its README.

## Local test scripts

`C:\ryzon-local\test-flow.ps1` (clean install), `test-update2.ps1` (stale version
auto-update), `test-installer-noname.ps1` (download as `ryzoninstaller.exe`). They wipe
`%LOCALAPPDATA%\Ryzon`, run the installer, and report version, protocol, ARP entry,
shortcut and running processes.

## Gameserver (RCC)

The only game server is **RyzonRCC**, the C# server in this repo's `RyzonRCC` folder. The API
starts one per game job (`GameJobs.Start`) on the first free UDP port from `Rcc:FirstJobPort`,
always from `<Rcc:Root>\bin\Release\net8.0\RyzonRCCService.exe` (`Infrastructure/RyzonRcc.cs`;
`Rcc:Root` is `C:\Users\Administrator\ryzon\RyzonRCC` in `appsettings.json`). There is no other
executable setting, and the join script's server key is always `<Rcc:Root>\keys\server.pub`.

* Build: `C:\dotnet\dotnet.exe build RyzonRCC -c Release` (`tools\deploy.ps1` does it).
* Keys: `RyzonRCCService.exe --genkeys` makes `keys\server.key`/`server.pub` once (not in git).
* Logs: `RyzonRCC\bin\Release\net8.0\logs\jobs\<placeId>\`.
* The old standing C++ RCC (`C:\Users\Administrator\ryzon\rcc`, task `ryzon-rcc`) is retired:
  `deploy.ps1` stops and disables that task.

## TLS

Caddy (`C:\caddy\Caddyfile`, task `noVNC-caddy`) terminates TLS with certs from
`C:\ryzon-local\tls` (CA `ca.pem`/`ca.key`, also in `LocalMachine\Root`). Changing those
files needs a task restart — `caddy reload` keeps serving the old certificate.
`C:\ryzon-local\certissue` is a .NET 8 console app that issues a new leaf signed by that CA.

## Deploying a release

Run these on the host from `C:\Users\Administrator\ryzon`. Stop and ask the owner before any
step that touches the live database or restarts the API; never print passwords, connection
strings or cookie files (read them only through the env vars / files that reference them).
`tools/ops/*` is older tooling for a different machine (Mac to `Vancy`): do not use it here.

1. **Pull**: `git pull origin main` (fast-forward only; stop if the tree is dirty).
2. **Back up the database** first (`pg_dump -Fc` into a dated file). Take the host, database
   and user from the API's own settings; the password comes from `PGPASSWORD`, never inline.
3. **Touch the sources** (snippet under *Server*), then build and publish a Release copy to
   staging: `C:\dotnet\dotnet.exe publish server\src\Rbx.Api\Rbx.Api.csproj -c Release -o C:\ryzon-local\staging\site-fix`.
4. **Migrations**: `Database:MigrateOnStartup` is `false` in `appsettings.json`. A release with
   new files under `server\src\Rbx.Api\Data\Migrations` needs it on for one start
   (`Database__MigrateOnStartup=true` in the task's environment), then off again. The
   migrations are additive (new tables or columns); check `git log -- Data/Migrations`.
5. **Deploy**: `powershell -File tools\deploy.ps1`. It stops `ryzon-api` and every game server, builds RyzonRCC, copies staging to
   `C:\ryzon-local\api-rel` (keeping the host's `appsettings.json` and `web.config`), starts the
   task and waits for `/health`. Confirm it prints `match=True` and `health={"ok":true}`.
6. **Verify**: `http://127.0.0.1:12000/health`, the tail of `C:\ryzon-local\api-current.log` (no
   exceptions at startup), then load `/home`, `/plus` and the chat panel once.
7. **Roll back** if health fails: re-run `deploy.ps1` against the previous publish
   (keep the last one as `staging\site-fix.prev`), and restore the dump only if a migration
   was the cause.

Things a release does not need: `tools\patch-chrome.ps1` (the chrome trims are applied by the
server when it serves bundles) and re-baking `pages\cache` (gitignored; it lives on the host).
The Boost Plus discount needs the Discord bot posting to `/v1/discord/bot/verify`.

## Web client (play in the browser)

`/games/start?placeId=<id>` serves Roblox's own play page and WebAssembly engine from `WebClient:Root`
(default `<Pages:Root>/webclient`, gitignored, ~250 MB). Populate it on the host with `tools/fetch-webclient.sh`
(run from the repo; also re-run when Roblox ships a new build). The shim (`Site/webclient/shim.js`) points the page and
engine at `/proxy/<url>`, which `WebClientProxy` maps onto the API's own `/_h/<service>` routes; `/local-relay` is a
WebSocket-to-UDP relay to the game servers. Test over `http://localhost:12000` (cross-origin isolation needs a secure
context; production is https behind the tunnel). Known gap: joining needs a game server the browser can reach (relay or
WebTransport); `gamejoin` still answers in the desktop client's join-script shape.
