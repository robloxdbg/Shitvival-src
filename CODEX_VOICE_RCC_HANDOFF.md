# Continue here: native client proximity voice

User request: rebuild and deploy the RCC client integration so eligible, opted-in players see the native voice controls and can use proximity voice. A friend enabled voice on the website and saw no voice UI in the client. Do the work, not just a plan. Preserve newer/concurrent changes. Do not confuse website opt-in or browser audio tests with working native voice.

## Current evidence and corrections

Read AGENTS.md, server/voice/README.md (especially its FINAL "RCC integration" section), docs/native-voice-reference.md, and ryzontemp/HANDOFF.md. Older notes and the README introduction are stale: Claude subsequently wrote VoiceBridge and GameServer dispatch. Do not overwrite that newer work with the old codec-only patch.

Current local files include:
- rcc-src/include/Network/VoiceBridge.hpp and src/Network/VoiceBridge.cpp
- rcc-src/include/Network/NativeVoice.hpp and src/Network/NativeVoice.cpp
- rcc-src/src/Network/GameServer.cpp: optional networkSchemaDefinition(true, nativeVoice), global metadata, native voice service properties and dispatch
- server/voice: relay.mjs, native-room.mjs, turn.mjs, browser-engine.mjs, bridge.test.mjs, test.mjs
- API VoiceController/VoicePermissions and verified join-ticket eligibility

Claude's appended report says ClangCL compilation and native-voice/join/replication/coregui/runtime/local-physics checks plus the real C++ bridge test passed. This session did NOT rerun or independently establish those build results. No native client acceptance result exists. Reported loopback-regression accessory failure also occurs without voice changes. Inspect actual current source/build output before deciding what remains.

The website toggle alone is insufficient. Trace the actual deployed executable, effective RCC job settings, relay service, voice schema/initialization, and native-client handshake. Do not assert which is missing until checked. Voice was originally disabled and no persistent relay was started in the original implementation; later deployment by another agent must be audited.

## Paths and native build

Workspace: C:/Users/Administrator/ryzon
Current RCC work: rcc-src (historically NOT tracked in GitHub; do not assume git pull captures it).
Verified recovered complete dependency tree: C:/Users/Administrator/Downloads/ryzonrcc-recovered/RyzonRCC
Original archive: C:/Users/Administrator/Downloads/ryzonrcc.zip
Existing isolated full tree/build: ryzontemp/runtime/rcc-full/src and ryzontemp/runtime/rcc-full/build
That build's CMakeCache currently names Visual Studio 17 2022, empty toolset (MSVC), and RCCTHING_LEGACY_ROOT equal to its src directory. It contains native-voice-regression.exe, but this session did not find a full RyzonRccService.exe in its Release directory. Do NOT deploy an arbitrary partial build.

CMake was found in the existing cache at:
C:/Program Files (x86)/Microsoft Visual Studio/2022/BuildTools/Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin/cmake.exe
Check that it exists. Older claims that no Build Tools are installed predate Claude's update. Use installed tools if available. MSVC cl hits C2026 on Prelude.cpp/PreludeMedia.cpp long string literals. Full build needs ClangCL (or the existing verified MinGW setup). Use a NEW short build directory for -T ClangCL; do not switch generator toolset in an existing MSVC cache.

1. Inventory source differences between rcc-src, the recovered baseline and any newer full build. Preserve VoiceBridge, networking, branding and other changes. Assemble a full build tree with recovered third_party/Luau and current sources, keeping old Verity runtimes out of live paths.
2. Configure that full source tree with CMake, -G "Visual Studio 17 2022" -A x64 -T ClangCL, -DBUILD_TESTING=ON and its correct RCCTHING_LEGACY_ROOT. Use a short writable build directory. Verify the actual available compiler/toolset first.
3. Build Release targets RyzonRccService, native-voice-regression, voice-bridge-driver, join-regression, replication-regression and relevant coregui/runtime/local-physics targets present in CMakeLists.txt. Run matching ctest checks and investigate any NEW failures. Do not silently excuse a failure as pre-existing without a baseline comparison.
4. From workspace run:
   $env:PLAYWRIGHT_BROWSERS_PATH='C:\ms-playwright'
   node server/voice/test.mjs
   & C:\dotnet\dotnet.exe run --project server/voice/tests/VoicePermissions.csproj -c Release
   node server/voice/bridge.test.mjs <actual-build>/Release/voice-bridge-driver.exe
These use generated audio, not real microphones. Passing them does not establish native-client integration.

## Required runtime wiring and deployment

The latest README lists these RCC options:
- ticketVerifyUrl -> website /_h/gamejoin/v1/verify-ticket
- voiceStateUrl -> website /_h/gamejoin/v1/voice-state (loopback only)
- voiceControlUrl -> private relay, e.g. http://127.0.0.1:5210
- env RYZON_VOICE_CONTROL_KEY -> shared private 32+ character key, never printed or committed
- API Voice:NativeEnabled -> true only when the integration is configured and ready for the intended test/deployment

Inspect actual option parsing and GameJobs spawning; configure both standalone RCC and dynamically spawned jobs. Ensure verified join ticket voiceEnabled reaches identity, optional schema and client permissions. Keep account eligibility, explicit opt-in and microphone permission enforced; do not force everyone eligible or enable native debug microphone bypass flags.

Relay startup: node server/voice/relay.mjs, PLAYWRIGHT_BROWSERS_PATH=C:/ms-playwright. Default HTTP control port5210 is PRIVATE loopback. Persist it using the host's service/task conventions with restart recovery and private environment configuration. Do not expose its control API/key. TURN address must advertise the real reachable IPv4 address, not127.0.0.1, and fixed configured UDP ports must be reachable by testers. Verify the relay's actual TURN allocation/port-range behavior and networking before modifying firewall rules. Current transport supports IPv4 UDP; TCP/TLS TURN is not implemented.

Test isolated RCC first on free game/control ports; preserve production binary/config and record hashes. Follow AGENTS.md for deployment and existing user authorization. User explicitly requested rebuilding/deploying this integration in the latest turn. If a required action remains blocked by host/tool approval policy, state the exact blocked action and provide the ready-to-run command; do not use an elevation workaround. Back up the existing RCC binary/config before replacement; stop and replace only intended jobs/tasks. Main API deployment must use CURRENT main source, not this checkout's stale AuthController. Never deploy the test API as the live website. No DB migration is presumed necessary; verify changes.

A complete deployment needs the matching rebuilt RCC executable/runtime dependencies, relay service/config, API eligibility endpoints/feature configuration, RCC job-spawner settings and necessary matching core scripts/client flags. Do not repackage the desktop player unless runtime evidence shows a client-side change is necessary. Commit/push actual code changes, including a reproducible patch or tracked source for currently untracked C++; leave secrets/binaries/dependency archives out of Git. Provide exact commit, installed binary SHA256, service state, health and rollback path.

## Native acceptance: required before claiming voice works

Use two consenting eligible opted-in native0.712 clients. Confirm native microphone controls appear, OS permission prompt behaves normally, native join/TURN/publish/subscribe/ICE succeeds, bidirectional audio works, distance attenuation/cutoff, global and individual mute, block, opt-out revocation, disconnect, rejoin and room isolation work. Inspect BOTH client and RCC/relay logs with credentials/SDP secrets redacted. If no tester is available, finish build/deployment/preflight and clearly label end-to-end audio unverified. Website opt-in is NOT acceptance.

Known protocol gaps from docs: compressed-only SDP; V2 native variants; triggerSubscriptionFeedStartedEvent/onSignalSubscriptionInitialBatchEmpty handling may be incomplete. Validate against the actual0.712 handshake. Mac Studio0.735 symbols are only reference, not proof of0.712 ABI compatibility. No IDA/Ghidra needed: tools/extract-native-voice-reference.py reads Downloads/RobloxStudioSymbols2026.i64 using C:/ryzon-local/pyidbutil and Capstone; C exports in Downloads/0.735-full/rbx.

## Other open user requests: preserve, do not call fixed

- Client old R15 animations: source GameServer.cpp hardcodes humanoidAnimateR15.rbxm. Parsed shipped native files: that script embeds legacy RunAnim507767714, WalkAnim540798782; content/avatar/animations/humanoidR15AnimateChildren.rbxm has RunAnim913376220, WalkAnim913402848 and newer sit/swim IDs. ScaledV4 script is also shipped. Investigate native script selection plus default children and equipped animation-pack overrides; don't guess FFlags or just change fallback IDs. No animation fix written yet.
- Profile backgrounds: user says image does not stretch; wants Roblox's actual sizing code. Current cached native ProfilePlatform CSS has background-size:auto250%, background-position:50%64%, avatar panel height300px. Inspect exact rules and actual image delivery; don't invent a new design. Equipped background132 resolves to ImageId8000000000000132, but stored image is432x432, whereas Roblox background documentation specifies2560x1440. ProfileBackgrounds.FromAsset parses XML ImageId only and falls back to thumbnail, so investigate binary RBXM resolving/wrong thumbnail imports. No sizing/import fix written yet.
- /my/avatar/profile-picture still appears2D to user. Previous camera fixes do NOT establish this resolved. Browser on CDP9235 is at local login; public browser network denied. Deployed assets replayed with a fixture show3D, not the user's authenticated page. Live renderer5098 returns anim; OLD TEST renderer5108 does not. Updated local tools/tests/test-studio-workflow.js now retains anim and checks movement; passes against5098, fails5108. Do not misdiagnose the stale test renderer as live. User's actual broken view still needs reproduction.

Last product commits from this agent: ebae859 (login2FA and live editor geometry), b9f18eb (camera aspect and relative asset delivery URLs). Other agents changed main afterward; preserve their work. Latest head observed earlier this session:8b0b3f3258e3e38929c37d1b699edc399880ff5a; fetch latest before committing. Existing handoff contains historical contradictory notes; prioritize actual current files and this status.

## ACTUAL NEW RESULT: full RCC build succeeded this session
ClangCL19.1.5 exists. Visual Studio generator failed in MSBuild FileTracker with E_ACCESSDENIED; standard Ninja build with explicit C/C++ clang-cl and INCLUDE/LIB paths succeeded. Reproducible script tools/build-native-voice-ninja.ps1; packaging delta docs/patches/rcc-voice-runtime-packaging.patch. Local rcc-src has patch applied. It uses current rcc runtime content and recovered Luau/zstd/xxhash; do not replace current content with an old unbranded runtime.
Built executable: ryzontemp/runtime/voice-ninja-build/RyzonRccService.exe; SHA256 B988FE5C08B1582CEF1A193970F593A8448272FC1C71B93412545A66B7F507A3. All tests recorded in runtime/native-voice-build-status.json passed, including real C++ voice bridge and isolated RCC startup with voice initialized, port53790, clean exit0. No real microphones/native clients tested.
Live audit: API voice-state endpoint exists and returns200 for empty read-only request. Actual API appsettings has no Voice:NativeEnabled; live RCCSettings lacks voiceControlUrl/voiceStateUrl. Thus website opt-in cannot activate native voice in this configuration. Persistent relay/key and effective job settings must be configured, with native eligibility enforced. NO production RCC replacement/APIrestart performed. Protected C:/ryzon-local is outside this session writable paths; no elevation or permission bypass attempted. Current build can be used for the next deployment attempt instead of rebuilding blindly.

## New native runtime permission fix
User says Claude already reverse engineered voice; reuse existing integration, do not restart RE. Found native VoiceDefault.lua already shipped in rcc/ExtraContent/scripts/CoreScripts/ServerCoreScripts (AudioDeviceInput -> Wire -> AudioEmitter parented to character, tagged RbxDefaultVoiceEmitter, gated by UseNewAudioApi/EnableDefaultVoice). Texture directory is only icons. Do not force new Audio API flags or fabricate audio class schema based on screenshots.
Removed hardcoded false IsVoiceEnabledForUserIdAsync from built-in Prelude and rcc/ExtraContent/ServerRuntime/60_ads_capture_voice.lua. New Runtime::setVoiceEligibility host-only callback delegates to VoiceBridge::authorized, a locked snapshot refreshed from actual API consent checks. Unknown users/defaults/errors fail closed; disconnect clears permission immediately, opt-out/revocation and API failures clear it. No account eligibility bypass.
Full rebuilt RCC and runtime/native-voice/join/replication regression checks pass. Real C++ bridge integration passes with new authorization assertions for eligible/ineligible/unknown/disconnected/revoked users and failed state refresh. Native client UI/audio still unverified, production feature remains off. Incremental C++ patch docs/patches/native-voice-runtime-permissions.patch is based on existing Claude integration in runtime/rcc-full/src (NOT pristine codec-only recovered baseline); inspect/check before applying elsewhere. Lua extension and bridge test are separate tracked files. Rebuilt executable SHA256: 9336aa1bc56a98727ac4151f02b2e37876360b84ba12fb097aa7ffabbd50a9ec.
Remaining: confirmed working native startup/schema/client service route; new Audio API emitters are not represented in current optional network schema (do not assume adding PNGs fixes it). Live config/relay/job wiring and two-native-client mic acceptance remain required.
