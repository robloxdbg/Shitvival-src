# Native voice reference notes (0.735 Mac Studio)

Source: `RobloxStudioSymbols2026.i64`, read with pyidbutil and Capstone. No IDA or Ghidra.
The shipped player is 0.712 Windows: **nothing here is verified against it.**

    python tools/analyze-native-voice.py --output ryzontemp/reference/client-voice/native-0735-expanded

That extracted 68 functions as annotated assembly with call/string traces. The pseudocode
below was reconstructed by hand from a few of them. It is not a decompilation, and the
other functions have not been reconstructed.

## Service entry points

`VoiceChat::joinVoice` (`0x10698549c`); `rejoinVoice` and `updateTurnAuthInfo` have the same
size and sit alongside it (not read individually):

    if FFlag::VoiceChatDomain_194846:
        ext = service lookup of VoiceChatExtension   -- crashes "Injector: missing binding" if absent
        if ext not initialised: VoiceChatExtension::init(ext, service)
        ext->joinVoice()
    else:
        service->joinVoice_flagged_cli_194846()

`initializeServerVoiceChatControlPlane` follows the same two-path pattern. The extension
path's own behaviour has not been reconstructed.

## SDP compression

`SessionConfig::clientSdpCompressionEnabled` (`0x1069d575e`):

    return (first_byte_of_config >> 7) & 1

So it is one bit of the session configuration. Which integer on the wire carries that
configuration (likely the argument of the `...WithConfig` capability events) is an
inference, not traced. The compressor itself was not located by the name patterns used.

## Microphone permission

`RobloxAudioDevice::CheckMicrophonePermissionAsync` (`0x10844b52a`):

    if already_granted_flag: return true
    if FFlag::DebugVoiceChatRobloxCli: mark granted; OnPermissionGranted()   -- debug bypass
    else: PermissionsProtocolCore::hasPermissions("MICROPHONE_ACCESS", callback)

`RequestMicrophonePermissionAsync` (`0x10844cb82`) returns early when already granted,
otherwise calls `PermissionsProtocolCore::requestPermissions("MICROPHONE_ACCESS", callback)`
and keeps the connection. The operating-system permission is the client's own; the server
integration does not touch it, and the debug flag must not be enabled.

## Server-side rate limits

`Player::checkVoiceChatService*Limiter` are per-player leaky buckets, each configured by a
`DFInt` capacity and duration: TurnAuth update, retry join, publish handshake, subscription
ack, ICE candidates, state change, subscribe state change and miscellaneous events. The
flag values were not recovered. RCC currently applies one coarser limit instead: 100 voice
events per player per 10 s (`VoiceBridge.cpp`).

## Seen but not handled by RCC

`triggerSubscriptionFeedStartedEvent`, `onSignalSubscriptionInitialBatchEmpty` (sent by our
relay), the V2 join/TURN signals and every `...WithCompressedSdp` variant.
