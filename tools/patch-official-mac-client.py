
"""Builds Ryzon.app from Roblox's official Mac player (rbxcdn) for ryzon.wtf.

    python3 -I patch-official-mac-client.py <official RobloxPlayer.app> <new Ryzon.app>

Used with 0.712.0.7120919 (setup.rbxcdn.com/mac/arm64/version-32eefca77f3c4d1f-RobloxPlayer.zip), the version the game
server is built for. The input is left alone. Changes: the domain (asset link prefixes keep roblox.com so asset ids in
places still parse), DataModel:Shutdown open to scripts, bundle identifier, URL schemes, app name, no self-updater; then an ad-hoc signature.
"""
import importlib.util
import pathlib
import plistlib
import re
import shutil
import struct
import subprocess
import sys
import tempfile

spec = importlib.util.spec_from_file_location("base", pathlib.Path(__file__).with_name("patch-mac-client.py"))
base = importlib.util.module_from_spec(spec)
spec.loader.exec_module(base)

OLD, NEW = b"roblox.com", b"ryzon.wtf"
ASSET_PREFIXES = {b"https://www.roblox.com/", b"http://www.roblox.com/", b"https://www.roblox.com/asset/?"} | {
    scheme + host + path for scheme in (b"http://", b"https://")
    for host, path in ((b"www.roblox.com", b"/asset/?id="), (b"assetgame.roblox.com", b"/asset/?id="),
                       (b"assetdelivery.roblox.com", b"/v1/asset/?id="))}
CFSTRINGS = {
    b"roblox": b"ryzonx",
    b"Roblox.app": b"Ryzon.app",
    b"com.roblox.RobloxPlayer": b"com.ryzon.RyzonPlayer",
    b"com.roblox.RobloxPlayerChannel": b"com.ryzon.RyzonPlayerChannel",
}


SHARED = {b"roblox"}
SCHEMES = [(b"roblox-player", b"ryzonx-player"), (b"roblox://", b"ryzonx://")]


def patch_binary(data):
    assert data[:4] == b"\xcf\xfa\xed\xfe", "expected a single-architecture 64-bit Mach-O"
    m = bytearray(data)
    
    count, p, sections = struct.unpack_from("<I", m, 16)[0], 32, {}
    for _ in range(count):
        cmd, size = struct.unpack_from("<II", m, p)
        if cmd == 0x19:
            for q in range(p + 72, p + 72 + 80 * struct.unpack_from("<I", m, p + 64)[0], 80):
                addr, length = struct.unpack_from("<QQ", m, q + 32)
                sections[bytes(m[q:q + 16]).rstrip(b"\0")] = (addr, length, struct.unpack_from("<I", m, q + 48)[0])
        p += size
    done = []
    if b"__cfstring" in sections:
        _, cf_len, cf_off = sections[b"__cfstring"]
        s_addr, s_len, s_off = sections[b"__cstring"]
        spare = s_off + s_len + 1  
        for entry in range(cf_off, cf_off + cf_len, 32):
            pointer, length = struct.unpack_from("<QQ", m, entry + 16)
            target = pointer & 0xFFFFFFFFF
            if target < s_addr:
                target += 0x100000000
            if not s_addr <= target < s_addr + s_len:
                continue
            start = s_off + target - s_addr
            old = bytes(m[start:start + length])
            if old in CFSTRINGS:
                new = CFSTRINGS[old]
                if old in SHARED:
                    assert not any(m[spare - 1:spare + len(new) + 1]), "no room for a copy of " + old.decode()
                    m[spare:spare + len(new)] = new
                    struct.pack_into("<Q", m, entry + 16, pointer + (spare - start))
                    spare += len(new) + 1
                else:
                    m[start:start + length] = new + b"\0" * (len(old) - len(new))
                struct.pack_into("<Q", m, entry + 24, len(new))
                done.append(old.decode())
    out = bytes(m)
    for old, new in SCHEMES:
        out = out.replace(old, new)

    def domain(match):
        start = out.rfind(b"\0", 0, match.start()) + 1
        end = out.find(b"\0", match.end())
        return OLD if out[start:end] in ASSET_PREFIXES else NEW

    return re.sub(re.escape(OLD), domain, out), done


def allow_leaving(data):
    """DataModel:Shutdown is what "Leave" calls. The game server's CoreGui runs as a LocalScript, which may not call it,
    so register it with no permission (mov w4, #2 -> mov w4, #0 next to the load of its name)."""
    m, sections = bytearray(data), {}
    p = 32
    for _ in range(struct.unpack_from("<I", m, 16)[0]):
        cmd, size = struct.unpack_from("<II", m, p)
        if cmd == 0x19:
            for q in range(p + 72, p + 72 + 80 * struct.unpack_from("<I", m, p + 64)[0], 80):
                addr, length = struct.unpack_from("<QQ", m, q + 32)
                sections[bytes(m[q:q + 16]).rstrip(b"\0")] = (addr, length, struct.unpack_from("<I", m, q + 48)[0])
        p += size
    s_addr, s_len, s_off = sections[b"__cstring"]
    t_addr, t_len, t_off = sections[b"__text"]
    name = s_addr + data.index(b"\0Shutdown\0", s_off, s_off + s_len) + 1 - s_off
    word = lambda at: struct.unpack_from("<I", m, at)[0]
    sites = []
    
    add = struct.pack("<I", 0x91000063 | (name & 0xfff) << 10)
    at = data.find(add, t_off, t_off + t_len)
    while at >= 0:
        adrp, pc = word(at - 4), t_addr + at - 4 - t_off
        if at % 4 == 0 and adrp & 0x9f00001f == 0x90000003:
            pages = (adrp >> 29 & 3) | (adrp >> 5 & 0x7ffff) << 2
            pages -= (pages & 1 << 20) << 1
            if (pc & ~0xfff) + (pages << 12) == name & ~0xfff:
                sites += [q for q in range(at + 4, at + 36, 4) if word(q) == 0x52800044]
        at = data.find(add, at + 1, t_off + t_len)
    assert len(sites) == 1, f"expected one Shutdown registration, found {len(sites)}"
    struct.pack_into("<I", m, sites[0], 0x52800004)
    return bytes(m)


def main(source, target):
    source, target = pathlib.Path(source), pathlib.Path(target)
    assert not target.exists(), f"{target} already exists"
    subprocess.run(["codesign", "--verify", "--deep", "--strict",
                    "-R=anchor apple generic and certificate leaf[subject.OU] = \"2CFABCH843\"", str(source)], check=True)
    shutil.copytree(source, target, symlinks=True)
    macos = target / "Contents" / "MacOS"
    shutil.rmtree(macos / "RobloxPlayerInstaller.app")  
    for name in ("RobloxPlayer", "RobloxCrashHandler"):
        out, done = patch_binary((macos / name).read_bytes())
        if name == "RobloxPlayer":
            out = allow_leaving(out)
        (macos / name).write_bytes(out)
        print(name, "constants:", done)

    plist = target / "Contents" / "Info.plist"
    info = plistlib.loads(plist.read_bytes())
    info.update(CFBundleIdentifier="com.ryzon.RyzonPlayer", CFBundleName="Ryzon", CFBundleDisplayName="Ryzon",
                RbxBaseUrl="https://www.ryzon.wtf/", RbxInstallHost="setup.ryzon.wtf")
    info["CFBundleURLTypes"][0].update(CFBundleURLName="Ryzon Player URL", CFBundleURLSchemes=["ryzonx-player", "ryzonx"])
    for key, value in info.items():
        if key.endswith("UsageDescription"):
            info[key] = value.replace("Roblox", "Ryzon")
    plist.write_bytes(plistlib.dumps(info))

    entitlements = subprocess.run(["codesign", "-d", "--entitlements", "-", "--xml", str(source)],
                                  check=True, capture_output=True).stdout
    with tempfile.NamedTemporaryFile(suffix=".plist") as f:
        f.write(entitlements)
        f.flush()
        for item in sorted(macos.glob("*.dylib")) + [macos / "RobloxCrashHandler"]:
            subprocess.run(["codesign", "--force", "--sign", "-", str(item)], check=True)
        subprocess.run(["codesign", "--force", "--sign", "-", "--entitlements", f.name, str(target)], check=True)
    subprocess.run(["codesign", "--verify", "--deep", "--strict", str(target)], check=True)
    print("signed", target)


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
