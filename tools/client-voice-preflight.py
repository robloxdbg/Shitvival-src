"""Read-only voice readiness report. Never includes raw log lines or settings secrets."""
import argparse
from collections import Counter
import hashlib
import json
from pathlib import Path
import re


SIGNATURES = {
    "voice_initialization": r"VoiceChat.*(?:initializ|startup)",
    "voice_permission_failure": r"(?:voice.*(?:permission|eligib).*(?:denied|false|fail)|microphone.*(?:denied|not permitted))",
    "voice_transport_failure": r"(?:voice|webrtc|ice|turn|sdp).*(?:fail|error|timeout)",
    "voice_publish_handshake": r"PublishingHandshake",
    "voice_subscription_handshake": r"SubscriptionHandshake",
    "voice_turn_auth": r"(?:UserTurnAuth|TurnAuthInfo)",
    "voice_connected": r"(?:VoiceChatState.*Joined|voice.*connection established)",
    "legacy_chat_missing_connections": r"legacy chat has not registered CoreGuiChatConnections",
    "disconnect": r"(?:disconnected|ID_DISCONNECT_NOTIFICATION|Kicked by moderators)",
}
FLAGS = (
    "DFFlagVoiceChat4", "FFlagTurnOffVoiceChatRccService",
    "FFlagOnlyEnableJoinVoiceInVoiceEnabledUniversesV2",
    "FFlagVoiceChatUseV3VoiceApiController", "FFlagCallVoiceLeaveOnNetworkDisconnect",
)


def summarize_log(path):
    """Only return signature counts, even if a matched line contains credentials."""
    counts = Counter()
    patterns = {name: re.compile(pattern, re.I) for name, pattern in SIGNATURES.items()}
    with path.open(encoding="utf-8", errors="replace") as stream:
        for line in stream:
            for name, pattern in patterns.items():
                if pattern.search(line):
                    counts[name] += 1
    return dict(counts)


def read_text(path):
    return path.read_text(encoding="utf-8", errors="replace") if path.is_file() else ""


def report(root, client, logs):
    prelude = read_text(root / "rcc-src/src/Runtime/Prelude.cpp")
    lua = read_text(root / "rcc/ExtraContent/ServerRuntime/60_ads_capture_voice.lua")
    network = read_text(root / "rcc-src/src/Network/GameServer.cpp")
    settings_path = root / "pages/client-settings/PCDesktopClient.json"
    settings = json.loads(read_text(settings_path) or "{}")
    settings = settings.get("applicationSettings", settings)
    if not isinstance(settings, dict):
        settings = {}
    # Extract only explicitly allowlisted boolean flags, never arbitrary settings.
    flags = {}
    for key in FLAGS:
        value = settings.get(key)
        if isinstance(value, bool):
            flags[key] = value
        elif isinstance(value, str) and value.lower() in ("true", "false"):
            flags[key] = value.lower() == "true"
        else:
            flags[key] = None
    binary = {"present": client.is_file()}
    if client.is_file():
        digest = hashlib.sha256()
        with client.open("rb") as stream:
            for chunk in iter(lambda: stream.read(1024 * 1024), b""):
                digest.update(chunk)
        binary["sha256"] = digest.hexdigest()
    stub = r"IsVoiceEnabledForUserIdAsync\s*=\s*function\([^)]*\)\s*return false"
    return {
        "formatVersion": 1,
        "scope": "in-game proximity voice",
        "audioVerified": False,
        "client": binary,
        "sourceChecks": {
            "runtimeVoicePermissionAlwaysFalse": bool(re.search(stub, prelude)),
            "luaVoicePermissionAlwaysFalse": bool(re.search(stub, lua)),
            "networkMentionsPublishingHandshake": "PublishingHandshake" in network,
            "networkMentionsSubscriptionHandshake": "SubscriptionHandshake" in network,
            "relaySourcePresent": (root / "server/voice/relay.mjs").is_file(),
            "nativeEventAdapterSourcePresent": (root / "server/voice/native-room.mjs").is_file(),
            "nativeSettingsControllerSourcePresent": (root / "server/src/Rbx.Api/Site/VoiceController.cs").is_file(),
        },
        "allowlistedFlags": flags,
        "logs": [{"index": i, "signatureCounts": summarize_log(path)} for i, path in enumerate(logs)],
        "limitations": [
            "Source checks describe this checkout, not the running RCC binary.",
            "Signature counts are diagnostic hints, not proof of successful audio or complete event coverage.",
            "The client protocol requires a compatible room/media backend; enabling flags alone is insufficient.",
            "No microphone access, audio capture, raw log output, or eligibility changes are performed.",
        ],
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    parser.add_argument("--client", type=Path, default=Path(r"C:\ryzon-local\client-source\RobloxPlayerBeta.exe"))
    parser.add_argument("--log", type=Path, action="append", default=[])
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    result = report(args.root, args.client, args.log)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print("Voice preflight saved. Audio remains unverified; no running services were changed.")


if __name__ == "__main__":
    main()
