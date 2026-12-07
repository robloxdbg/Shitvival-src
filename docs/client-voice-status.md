# In-game proximity voice status

The standalone backend passes real bidirectional WebRTC/Opus tests, forced
TURN, native-shaped signalling, early trickled ICE, global and individual mute,
distance cutoff, blocking, opt-out, retry/rejoin with fresh TURN credentials and
replacement audio routes, and cleanup. Tests use generated tones and
never access microphones. The API builds with zero errors; its shared consent,
age restriction and readiness policy passes nine cases.

**The desktop client is not connected yet.** An optional C++ schema/typed codec
is staged locally and in `docs/patches/native-voice-codec.patch`; its compilation
and regressions have not run. RCC still needs native service activation,
event dispatch, authoritative membership/position updates and
native permissions/UI startup. Compressed SDP, retry/rejoin and external-network
tests remain. Keep `Voice:NativeEnabled` off. No live services, database or
firewall changed.

See [the backend README](../server/voice/README.md) for code, commands, protocol,
limitations and remaining work. Source is under `server/voice/`, with no new UI.

Native investigation works without IDA/Ghidra: installed pyidbutil and Capstone
successfully read the downloaded matching symbol DB, verify function names and
extract annotated assembly. Run `tools/extract-native-voice-reference.py
--output <local-directory>` to reproduce bounded extraction. Assembly recovered
real TURN JSON keys where the supplied C output had damaged string labels. This
is the 0.735 reference build, not proof of 0.712 desktop ABI compatibility.

The shipped 0.712 EXE SHA256 is
`5b95dfde0af5cb1e93be5c05ff3238fa26a35247446e8d06ecccdfa412e98617`.
Its serialized `room_server.proto` starts at `0x5c37df0`, is 10579 bytes and
declares 55 top-level messages. Local evidence lives in
`ryzontemp/reference/client-voice/`; generated assembly, descriptors and the
original binary/database are excluded from the commit.

`tools/client-voice-preflight.py --output voice-preflight.json` provides a
read-only report. Repeat `--log <path>` for client/RCC logs from the same join.
It emits counts and allowlisted flags, never raw lines, cookies, tokens or audio.
It still correctly detects false RCC permission stubs and missing native
handshake code alongside the newly present backend source.

The owner cannot join today; a tester is expected tomorrow. A scoped search of
`C:\Users\Administrator\ryzon` found no C++ compiler or CMake. The newly downloaded
`Downloads\ryzonrcc.zip` is extracted separately under
`Downloads\ryzonrcc-recovered\RyzonRCC` and supplies the missing Luau sources,
zstd DLL and default place. Its baseline networking/CMake sources match the
original local RCC. The C++ patch applies cleanly to this baseline and reproduces
all seven changed files. `tools/build-rcc-voice.ps1` validates these dependencies
but currently stops because the C++ toolchain is missing. The old Verity
Downloads copies were deleted after replacement verification, as requested.
