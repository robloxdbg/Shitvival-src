
"""Turns a Rokori Mac client into Ryzon on ryzon.wtf: domain, identifier, URL schemes and names (universal binaries).

    python3 -I patch-mac-client.py <Rokori.app>     # edits the app, renames it Ryzon.app, then re-signs it ad-hoc

Work on a fresh copy. Binary strings are overwritten in place; where the new one is shorter (com.rokori.* ->
com.ryzon.*, Rokori.app -> Ryzon.app) the rest is zero-filled and the length stored in the matching CFString constant
is updated. Names in text files are replaced, and in the two compiled menu files with their length fields rebuilt.
"""
import pathlib
import plistlib
import re
import struct
import subprocess
import sys

SAME_LENGTH = [(b"rokori-player", b"ryzonx-player"), (b"rokori://", b"ryzonx://"),
               (b"rokorimobile", b"ryzonxmobile"), (b"rokoriglobal", b"ryzonxglobal")]
for old, new in SAME_LENGTH:
    assert len(old) == len(new)


def renamed(text):
    return text.replace(b"com.rokori.RokoriPlayer", b"com.ryzon.RyzonPlayer").replace(b"com.rokori.", b"com.ryzon.")


NAMES = [(b"Rokori", b"Ryzon"), (b"ROKORI", b"RYZON")]


def named(value):
    for old, new in NAMES:
        value = value.replace(old, new)
    return value


def keyed_nib(data):
    """A binary-plist nib: every string object (including UTF-8 stored as bytes), re-serialised with correct lengths."""
    def walk(v):
        if isinstance(v, str):
            return v.replace("Rokori", "Ryzon").replace("ROKORI", "RYZON")
        if isinstance(v, bytes):
            return named(v)
        if isinstance(v, list):
            return [walk(x) for x in v]
        if isinstance(v, dict):
            return {k: walk(x) for k, x in v.items()}
        return v  
    return plistlib.dumps(walk(plistlib.loads(data)), fmt=plistlib.FMT_BINARY, sort_keys=False)


def nib_archive(data):
    """An NIBArchive: rewrite the data values and move the one table that follows them (class names)."""
    header = list(struct.unpack_from("<10I", data, 10))
    value_count, value_off, class_off = header[6], header[7], header[9]
    assert header[3] < value_off < class_off and header[5] < value_off

    def varint(p):
        n, shift = 0, 0
        while True:
            b = data[p]
            n |= (b & 0x7F) << shift
            p, shift = p + 1, shift + 7
            if b & 0x80:
                return n, p

    def encode(n):
        out = bytearray()
        while n > 0x7F:
            out.append(n & 0x7F)
            n >>= 7
        out.append(n | 0x80)
        return bytes(out)

    fixed = {0: 1, 1: 2, 2: 4, 3: 8, 4: 0, 5: 0, 6: 4, 7: 8, 9: 0, 10: 4}
    p, values = value_off, bytearray()
    for _ in range(value_count):
        _, q = varint(p)
        kind = data[q]
        if kind == 8:
            length, start = varint(q + 1)
            new = named(data[start:start + length])
            values += data[p:q + 1] + encode(len(new)) + new
            p = start + length
        else:
            end = q + 1 + fixed[kind]
            values += data[p:end]
            p = end
    assert p == class_off, "unexpected NIBArchive layout"
    header[9] = value_off + len(values)
    return data[:10] + struct.pack("<10I", *header) + data[50:value_off] + bytes(values) + data[class_off:]


def patch_slice(m):
    """One architecture of a Mach-O file: the CFString constants that need care."""
    count, p, sections = struct.unpack_from("<I", m, 16)[0], 32, {}
    for _ in range(count):
        cmd, size = struct.unpack_from("<II", m, p)
        if cmd == 0x19:  
            for q in range(p + 72, p + 72 + 80 * struct.unpack_from("<I", m, p + 64)[0], 80):
                name = bytes(m[q:q + 16]).rstrip(b"\0")
                addr, length = struct.unpack_from("<QQ", m, q + 32)
                sections[name] = (addr, length, struct.unpack_from("<I", m, q + 48)[0])
        p += size
    if b"__cfstring" not in sections or b"__cstring" not in sections:
        return 0
    cf_addr, cf_len, cf_off = sections[b"__cfstring"]
    s_addr, s_len, s_off = sections[b"__cstring"]
    changed = 0
    for entry in range(cf_off, cf_off + cf_len, 32):
        pointer, length = struct.unpack_from("<QQ", m, entry + 16)
        target = pointer & 0xFFFFFFFFF  
        if target < s_addr:
            target += 0x100000000
        if not s_addr <= target < s_addr + s_len:
            continue
        start = s_off + target - s_addr
        old = bytes(m[start:start + length])
        if old not in (b"rokori", b"Rokori.app") and b"com.rokori." not in old:
            continue
        new = b"ryzonx" if old == b"rokori" else named(renamed(old))
        m[start:start + length] = new + b"\0" * (len(old) - len(new))
        struct.pack_into("<Q", m, entry + 24, len(new))
        changed += 1
    return changed


def main(app):
    app = pathlib.Path(app)
    for path in sorted(p for p in app.rglob("*") if p.is_file() and not p.is_symlink() and "_CodeSignature" not in p.parts):
        data = path.read_bytes()
        out = bytearray(data)
        names = 0
        if data[:4] == b"\xca\xfe\xba\xbe":
            for i in range(struct.unpack_from(">I", data, 4)[0]):
                offset, size = struct.unpack_from(">II", data, 16 + 20 * i)
                piece = bytearray(out[offset:offset + size])
                names += patch_slice(piece)
                out[offset:offset + size] = piece
        out = bytes(out)
        if path.name == "Info.plist":
            out = renamed(out).replace(b"<string>rokori</string>", b"<string>ryzonx</string>")
        for old, new in SAME_LENGTH:
            out = out.replace(old, new)
        if data[:4] != b"\xca\xfe\xba\xbe" and re.search(rb"Rokori|ROKORI", out):
            if out.startswith(b"bplist00"):
                assert path.suffix == ".nib", path
                out = keyed_nib(out)
            elif out.startswith(b"NIBArchive"):
                out = nib_archive(out)
            else:
                assert path.suffix in (".plist", ".strings", ".csv"), f"unknown file type with the name: {path}"
                out.decode("utf-8")
                out = named(out)
        if out != data:
            path.write_bytes(out)
            print(f"patched {path.relative_to(app)} (identifier strings: {names})")
    textures = app / "Contents" / "Resources" / "content" / "textures"
    if (textures / "rokori").is_dir():
        (textures / "rokori").rename(textures / "ryzon")
    if app.name == "Rokori.app":
        target = app.with_name("Ryzon.app")
        assert not target.exists(), f"{target} already exists"
        app = app.rename(target) or target
    macos = app / "Contents" / "MacOS"
    for target in (macos / "libmimalloc.3.dylib", macos / "RobloxCrashHandler", app):
        subprocess.run(["codesign", "--force", "--sign", "-", str(target)], check=True)
    subprocess.run(["codesign", "--verify", "--deep", "--strict", "--verbose=2", str(app)], check=True)
    left = [str(p.relative_to(app)) for p in app.rglob("*")
            if "rokori" in p.name.lower() or (p.is_file() and re.search(rb"(?i)rokori", p.read_bytes()))]
    print("files or names still containing Rokori:", left or "none")


if __name__ == "__main__":
    main(sys.argv[1])
