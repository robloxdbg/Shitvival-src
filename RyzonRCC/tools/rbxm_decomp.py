"""Decompile a binary Roblox model (.rbxm/.rbxl) into a folder tree.

Every instance becomes a folder named after it; scripts get their Source written next to it as
<Name>.<Class>.lua, and every instance's string/bool/number properties go into _props.txt files.

Usage: python -I rbxm_decomp.py <file.rbxm> <outdir>
Needs: zstandard (pip install zstandard). LZ4 chunks are decoded by a small built-in decoder.
"""
import os
import re
import struct
import sys

import zstandard


def lz4_block(src, size):
    out = bytearray()
    i = 0
    while i < len(src):
        tok = src[i]; i += 1
        lit = tok >> 4
        if lit == 15:
            while True:
                b = src[i]; i += 1; lit += b
                if b != 255: break
        out += src[i:i + lit]; i += lit
        if i >= len(src): break
        off = src[i] | src[i + 1] << 8; i += 2
        ml = tok & 15
        if ml == 15:
            while True:
                b = src[i]; i += 1; ml += b
                if b != 255: break
        ml += 4
        start = len(out) - off
        for k in range(ml): out.append(out[start + k])
    return bytes(out[:size])


def read_chunks(data):
    assert data[:8] == b'<roblox!', 'not a binary roblox file'
    p = 32
    while p < len(data):
        name = data[p:p + 4]; clen, ulen = struct.unpack_from('<II', data, p + 4); p += 16
        if clen == 0:
            body = data[p:p + ulen]; p += ulen
        else:
            raw = data[p:p + clen]; p += clen
            body = zstandard.ZstdDecompressor().decompress(raw, max_output_size=ulen) if raw[:4] == b'\x28\xb5\x2f\xfd' else lz4_block(raw, ulen)
        yield name, body
        if name == b'END\x00': break


def deinterleave(b, n, width):
    return [bytes(b[j * n + i] for j in range(width)) for i in range(n)]


def read_refs(b, p, n):
    vals = deinterleave(b[p:p + 4 * n], n, 4)
    out, acc = [], 0
    for v in vals:
        u = int.from_bytes(v, 'big'); s = (u >> 1) ^ -(u & 1); acc += s; out.append(acc)
    return out, p + 4 * n


def ints(b, p, n):
    out = []
    for v in deinterleave(b[p:p + 4 * n], n, 4):
        u = int.from_bytes(v, 'big'); out.append((u >> 1) ^ -(u & 1))
    return out


def luau_strings(bc):
    """The constant string table of a Luau bytecode blob (after Roblox's 8-byte prefix)."""
    for skip in (8, 0):
        p = skip
        if p + 2 > len(bc) or not (3 <= bc[p] <= 7): continue
        p += 1
        if bc[skip] >= 4: p += 1  # types version
        def vi():
            nonlocal p
            v = s = 0
            while True:
                c = bc[p]; p += 1; v |= (c & 0x7F) << s; s += 7
                if c < 0x80: return v
        try:
            out = []
            for _ in range(vi()):
                n = vi(); out.append(bc[p:p + n]); p += n
            return out
        except IndexError:
            continue
    return []


def main(path, outdir):
    data = open(path, 'rb').read()
    classes, inst_class, props, parent = {}, {}, {}, {}
    for name, b in read_chunks(data):
        if name == b'INST':
            cid, = struct.unpack_from('<I', b, 0); ln, = struct.unpack_from('<I', b, 4)
            cname = b[8:8 + ln].decode(); p = 8 + ln + 1
            n, = struct.unpack_from('<I', b, p); p += 4
            refs, p = read_refs(b, p, n)
            classes[cid] = (cname, refs)
            for r in refs: inst_class[r] = cname; props.setdefault(r, {})
        elif name == b'PROP':
            cid, = struct.unpack_from('<I', b, 0); ln, = struct.unpack_from('<I', b, 4)
            pname = b[8:8 + ln].decode(); p = 8 + ln; t = b[p]; p += 1
            refs = classes[cid][1]; n = len(refs)
            if t == 0x01:  # String / ProtectedString
                for r in refs:
                    l, = struct.unpack_from('<I', b, p); p += 4
                    props[r][pname] = b[p:p + l]; p += l
            elif t == 0x1D:  # compiled Luau bytecode (8-byte hash prefix + bytecode)
                for r in refs:
                    l, = struct.unpack_from('<I', b, p); p += 4
                    props[r][pname] = ('bytecode', b[p:p + l]); p += l
            elif t == 0x02:
                for i, r in enumerate(refs): props[r][pname] = bool(b[p + i])
            elif t == 0x03:
                for r, v in zip(refs, ints(b, p, n)): props[r][pname] = v
            elif t == 0x12:
                for r, v in zip(refs, ints(b, p, n)): props[r][pname] = v
        elif name == b'PRNT':
            n, = struct.unpack_from('<I', b, 1)
            kids, p = read_refs(b, 5, n)
            pars, p = read_refs(b, p, n)
            for k, pa in zip(kids, pars): parent[k] = pa

    def safe(s):
        return re.sub(r'[<>:"/\\|?*\x00-\x1f]', '_', s).strip() or '_'

    paths = {}

    def path_of(r):
        if r in paths: return paths[r]
        nm = props[r].get('Name', b'').decode('utf-8', 'replace')
        base = outdir if parent.get(r, -1) == -1 else path_of(parent[r])
        p = os.path.join(base, safe(nm))
        paths[r] = p
        return p

    nscripts = 0
    for r, cname in inst_class.items():
        d = path_of(r)
        os.makedirs(d, exist_ok=True)
        pr = props[r]
        if 'Source' in pr and isinstance(pr['Source'], tuple):
            bc = pr['Source'][1]
            with open(os.path.join(d, f'_source.{cname}.luac'), 'wb') as f: f.write(bc)
            with open(os.path.join(d, '_strings.txt'), 'w', encoding='utf-8') as f:
                for s in luau_strings(bc): f.write(s.decode('utf-8', 'replace') + '\n')
            nscripts += 1
        elif 'Source' in pr:
            src = pr['Source']
            ext = 'lua' if not src[:1] or src[:1] not in (b'\x00', b'\x01', b'\x02', b'\x03', b'\x04', b'\x05', b'\x06') else 'luac'
            with open(os.path.join(d, f'_source.{cname}.{ext}'), 'wb') as f: f.write(src)
            nscripts += 1
        with open(os.path.join(d, '_props.txt'), 'w', encoding='utf-8') as f:
            f.write(f'ClassName = {cname}\n')
            for k, v in sorted(pr.items()):
                if k == 'Source': continue
                if isinstance(v, bytes): v = v.decode('utf-8', 'replace')[:200]
                f.write(f'{k} = {v}\n')
    print(f'{len(inst_class)} instances, {nscripts} scripts -> {outdir}')


if __name__ == '__main__':
    main(sys.argv[1], sys.argv[2])
