# Proximity voice backend

This is an isolated, tested audio/signalling backend. **The desktop client is not
connected to it yet.** RCC still needs native VoiceChatService replication,
event dispatch, authenticated membership, position updates and disconnect hooks.
Keep the API's `Voice:NativeEnabled` setting off until that integration is tested.

The backend uses the already installed Playwright/Chromium from `render/` for
WebRTC/Opus and includes a restricted UDP TURN server. It has no user interface,
microphone capture or audio recording. Audio is decoded and re-encoded in memory;
this is a small-room prototype, not a benchmarked production SFU.

## Checks

From the repository root on this VPS:

```powershell
$env:PLAYWRIGHT_BROWSERS_PATH = 'C:\ms-playwright'
node server/voice/test.mjs
& C:\dotnet\dotnet.exe run --project server/voice/tests/VoicePermissions.csproj -c Release
```

The transport test sends generated 440/880 Hz tones through two actual WebRTC
connections, forces TURN, and checks the decoded frequency and signal level.
It exercises native-shaped capability, TURN-auth, publish/subscribe, packed user
IDs, early trickled ICE and mute events. Retry/rejoin rotates TURN credentials
and replaces audio routes, verified with decoded tones. It verifies server distance cutoff,
individual mute, blocking, opt-out, cleanup, rejected cross-room requests,
authorization, malformed TURN packets and credential revocation. It does not
launch Roblox, use a microphone, or establish compatibility with a running RCC.

The C# check links the actual API permission implementation. Consent must be an
explicit boolean true; under-13 accounts, missing/malformed settings and a
disabled native feature remain ineligible.

## Local standalone run

Supply a strong private control key in `RYZON_VOICE_CONTROL_KEY` without printing
or committing it. Then:

```powershell
$env:PLAYWRIGHT_BROWSERS_PATH = 'C:\ms-playwright'
node server/voice/relay.mjs
```

The HTTP control service binds `127.0.0.1:5210`. It authenticates every request
with `Authorization: Bearer <control key>` and rejects browser-origin requests.
The key belongs to trusted server processes and must never enter client scripts,
join data, URLs or public settings. Optional variables:

| Variable | Default | Purpose |
| --- | --- | --- |
| `RYZON_VOICE_PORT` | `5210` | Private HTTP control port |
| `RYZON_CHROMIUM_PATH` | Playwright default | Existing Chromium executable |
| `RYZON_VOICE_TURN_BIND` | `127.0.0.1` | UDP bind address |
| `RYZON_VOICE_TURN_PORT` | `0` | UDP control port; zero selects a free port |
| `RYZON_VOICE_TURN_ADDRESS` | `127.0.0.1` | IPv4 address advertised in TURN candidates |

External-network deployment is unverified. TURN is IPv4/UDP only; TCP/TLS TURN,
firewall/NAT reachability, capacity and long-session client recovery remain to
be tested. No firewall rules or live services were changed by this work.

## Trusted control protocol

Use an opaque game-job room ID and connection-bound participant IDs. The server
must derive user identity, authorization and consent from its verified join and
account state; never accept a client's own assertion of these fields.

| Method/path | Input or result |
| --- | --- |
| `POST /rooms/{job}` | Create room |
| `PATCH /rooms/{job}` | Renew room and TURN credentials; heartbeat before five minutes |
| `DELETE /rooms/{job}` | Close room and revoke credentials |
| `POST /rooms/{job}/participants/{connection}` | `{userId, authorized:true, consented:true, position:[x,y,z], muted, blocked:[]}`; returns temporary ICE configuration |
| `PATCH /rooms/{job}/participants/{connection}` | Authoritative position/mute/block updates; `consented:false` or `authorized:false` removes the participant |
| `DELETE /rooms/{job}/participants/{connection}` | Leave and revoke TURN allocations |
| `POST /rooms/{job}/native/participants/{connection}/events` | `{event, args}` decoded from that authenticated native connection |
| `POST /rooms/{job}/native/tick` | Advance connection completion and subscription offers |

Native requests return `{events:[{participantId,event,args}]}`. RCC must deliver
each event solely to the indicated authenticated connection, using its declared
native event schema. Poll tick while clients are active; HTTP work must run off
the game loop. Direct `publish`, `subscribe`, `answer`, `ice`, `turn` and `status`
participant endpoints also exist for the adapter and diagnostics.

Missing positions are silent; the current server cutoff is 80 studs. Native
spatial emitters still need client-side attenuation/position verification.
Default publishing is muted. Blocked pairs are silent in both directions;
individual subscriber mute is one-way. Rooms and revoked TURN credentials expire
and allocations are bounded. TURN forwards only to the relay's registered media
candidate endpoints, never arbitrary destinations.

## Native contract evidence

The existing 0.735 C reference and matching symbol DB can be read without an IDA
or Ghidra runtime. `tools/extract-native-voice-reference.py` uses the installed
pyidbutil/Capstone to verify symbols and extract bounded annotated assembly.
Recovered assembly strings corrected damaged C-output string labels for
`uris`, `username`, `password` and `ttl`.

* `UserTurnAuth` is `[sessionId, username, password, ttlSeconds, uris]`.
* `PublishingHandshakeInitiated` is `[offerSdp, muteState, sessionId]`.
* `PublishingHandshakeAcked` is `[answerSdp, sessionId]`.
* `SubscriptionHandshakeInitiated` is
  `[offerSdp, feedStateJson, newConnection, sessionId, tag]`.
* Feed state is `[{userId,feed:{feedId,isMuted,tracks:[{mid,mediaType:"audio"}]}}]`.
* `SubscriptionHandshakeAcked` is
  `[tag, answerSdp, packedUserIds, sessionId]`.
* `PublishStateChange` is `[muteState, sessionId]`, with muted state `1`.
* `SubscribeStateChange` is `[muteState, packedUserIds, sessionId]`.
* Packed IDs are signed little-endian 64-bit integers, not JSON text. The trusted
  HTTP adapter represents binary strings as `{base64:"..."}`; RCC must preserve
  their bytes rather than passing them through UTF-8 conversion.
* `RelayCandidatesGathered` uses control path `0` for publishing and `1` for
  subscriptions; candidate JSON contains the standard `candidate`, `sdpMid`,
  `sdpMLineIndex` fields. Early candidates are queued until remote SDP exists.

Several newer V2 event names are absent from the searched 0.712 string inventory,
so this adapter uses the older forms. String presence and reference assembly do
not prove 0.712 ABI compatibility. The adapter implements ClientRetryJoinWithConfig;
native-client reconnect still needs testing. Compressed-only SDP remains unsupported.
The TURN implementation follows the UDP/legacy long-term-authentication flow in
[RFC 8656](https://www.rfc-editor.org/rfc/rfc8656.html) and
[RFC 5389](https://www.rfc-editor.org/rfc/rfc5389.html).

## RCC integration (not yet tested with a native client)

`rcc-src` now has `VoiceBridge` (one worker thread, all HTTP off the game loop) and
dispatch in `GameServer.cpp`. It is off unless all of these are set:

| Setting / option | Value |
| --- | --- |
| `ticketVerifyUrl` | website `/_h/gamejoin/v1/verify-ticket` (supplies `voiceEnabled`) |
| `voiceStateUrl` | website `/_h/gamejoin/v1/voice-state` (loopback only) |
| `voiceControlUrl` | this relay, e.g. `http://127.0.0.1:5210` |
| env `RYZON_VOICE_CONTROL_KEY` | the relay key, 32+ characters |

plus `Voice:NativeEnabled` on the website. Only eligible players get the voice schema.
Consent and blocks are re-read every 3 s; three failed reads remove everyone. A revoked
player stays out until they rejoin the game. Positions are the character CFrame its owner
last reported (as for what other players see), rounded to whole studs; dead or unknown
positions are silent.

Build: MSVC `cl` rejects the large string literals in `Prelude.cpp` / `PreludeMedia.cpp`
(C2026). Build the full RCC with `-T ClangCL` (VS component) or MinGW, which built the
current live executable. Use a short build path and a full recovered tree with `rcc-src`
copied over it.

Verified with ClangCL: native-voice, join, replication, coregui-bundle, runtime and
local-physics regressions pass. `loopback-regression` fails on a character accessory
check both with and without these changes, and stops before its later checks.

    node server/voice/bridge.test.mjs <build>\Release\voice-bridge-driver.exe

passes: the C++ bridge against the real relay (join, ineligible player, opt-out, leave,
fail-closed). **Not covered:** GameServer's packet dispatch and schema activation, and
anything with a real client. In-game voice must not be described as working until two
consenting native clients pass microphone, proximity, mute/block, reconnect and leave.

## Host deployment (2026-12-03, host GAME)

Voice code: API (`VoiceController`, `VoicePermissions`, `GameJoinController` voice-state), this relay, and the C++ game
server changes in `docs/patches/native-voice-codec.patch` (`git apply -p2` over the recovered `rcc-src`; verified to
match the sources of the deployed build). Built with ClangCL (`tools/build-rcc-voice.ps1`, removed in c5104ac: take it from history).

What was set up on the host (not in git; no secrets belong here):

* `C:\ryzon-local\voice\rcc` - the voice build with a copy of the standard server's content; its settings add
  `voiceControlUrl` = `http://127.0.0.1:5210` and `voiceStateUrl` = `http://127.0.0.1:12000/_h/gamejoin/v1/voice-state`.
* `C:\ryzon-local\voice\voice-key.txt` - shared control key (SYSTEM and Administrators only).
* Scheduled task `ryzon-voice` -> `C:\ryzon-local\voice\start-voice.cmd`: this relay, control on `127.0.0.1:5210`,
  `RYZON_VOICE_TURN_BIND`/`_ADDRESS` = the game server's public IPv4, `RYZON_VOICE_TURN_PORT` = 53700.
* Firewall rule `ryzon-voice-turn-udp` (inbound UDP 53700, node.exe).
* `start-api.cmd`: `Rcc__Executable` -> the voice build, `Voice__NativeEnabled=true`, `RYZON_VOICE_CONTROL_KEY` read
  from the key file. Previous file kept in `C:\ryzon-local\backups\start-api-pre-voice-*.cmd` (restore it to turn voice off).

Status: relay audio tests pass over the public address when run on the host. **No native client has used it.** Places in
`Rcc__PhysicsPlaces` run a different server without voice. Not known: whether the client shows a control that calls
`/v1/settings/user-opt-in`.

**RyzonRCC (C#) has no voice.** Once game servers run it (commit c5104ac "always run RyzonRCC"), the C++ voice build is
no longer used and voice has to be ported to RyzonRCC.
