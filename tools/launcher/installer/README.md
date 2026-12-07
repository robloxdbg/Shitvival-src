# Ryzon installer (`ryzon-setup.exe`)

One native exe replaces the patched Roblox bootstrapper. It is laid out like Roblox's own bootstrapper (borderless black window, big rotated mark, a thin grey line with a sliding white segment, footer with the wordmark and a Cancel button; errors are a normal Retry/Cancel message box) and
does what the bootstrapper does, without patching any Roblox binary:

1. `GET <setup>/version`, then `<version>-rbxPkgManifest.txt` (name / md5 / packed size / unpacked size per package).
2. Downloads every known package (md5-checked, 4 tries each, finished downloads are reused), unpacks them to
   `%LOCALAPPDATA%\Ryzon\Versions\<version>\` using the folder table from Roblox's bootstrapper, writes `AppSettings.xml`
   (`BaseUrl` = `http://www.` + `RyzonDomain.txt`) and a `.complete` marker last, so a half install is never started.
3. Installs the WebView2 runtime if missing (only if Microsoft-signed), registers the `ryzonx-player:` protocol, the Settings >
   Apps entry (`-uninstall`) and Start menu / Desktop shortcuts, deletes older versions.
4. Starts `RobloxPlayerBeta.exe` itself, with the proven logic of the old `launcherthingy.cpp` (no shim): suspended, ASCII `roblox.com` and the single-instance names rewritten to the 10-character domain from `RyzonDomain.txt`, resumed, then it only counts host strings until at least 9 exist and writes them once. A Play link becomes `-play -a "roblox://experiences/start?placeId=N"` (only the place id is taken); no link means `--app`. A plain install just says "Ryzon is successfully installed!" like Roblox's and does not start the engine.

```
ryzon-setup.exe                       install / update, then open the app
ryzon-setup.exe "ryzonx-player:1+launchmode:play+gameinfo:…"   Play link: update if needed, then join
ryzon-setup.exe -uninstall [-quiet]
ryzon-setup.exe --headless --no-launch [--force] [--setup-url=https://host/]   scripted test, progress on stdout
```
Everything is logged to `%LOCALAPPDATA%\Ryzon\setup.log` (the shim logs to `shim.log` beside it). Errors show the failing URL and reason
with Try again / Close instead of hanging; every network step has a timeout.

## Build (Linux, MinGW-w64) and publish

```
tools/launcher/installer/build.sh [https://setup1.ryzon.wtf/]    # -> ryzon-setup.exe (committed, ~400 KB)
powershell -File tools\launcher\installer\publish.ps1            # on the VPS: copies it into the deploy folder + updates the manifests
```
The setup URL is compiled in; `RYZON_SETUP_URL` / `--setup-url=` override it for tests.

## Tests

`core.hpp` (inflate, zip, manifest, link parsing) is portable and is checked against the real packages on Linux:
```
g++ -O2 -std=c++11 -I. tests/test_core.cpp -o /tmp/test_core
/tmp/test_core links                    # link + manifest parsing
/tmp/test_core RobloxApp.zip outdir     # unpack, CRC-checked, compare with python's zipfile
```

## Self-update

Every start (including a Play link) compares the running exe's md5 with `<version>-rbxInstallerPkgManifest.txt`. If they differ it downloads
`RobloxPlayerInstaller.exe`, checks it, replaces `%LOCALAPPDATA%\Ryzon\RyzonSetup.exe` and restarts with the same arguments. `--no-self-update`
turns this off (use it when testing an unpublished build). Copies installed before this was added must be downloaded again once.
So publish every new build with publish.ps1: whatever is published is what players end up running.

The committed exe of this change was built on the Windows host with Visual Studio's clang-cl (`/MT`), not with `build.sh`.
