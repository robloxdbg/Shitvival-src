"""X25519 (RFC 7748), written from the RFC's pseudocode, for development experiments.
python -I tools/x25519.py keygen <dir>   -> <dir>/server.key (private, base64) and <dir>/server.pub (public, base64)"""
import base64, os, sys

P = 2**255 - 19
A24 = 121665


def _clamp(k: bytes) -> int:
    b = bytearray(k); b[0] &= 248; b[31] &= 127; b[31] |= 64
    return int.from_bytes(b, 'little')


def x25519(k: bytes, u: bytes) -> bytes:
    x1 = int.from_bytes(u, 'little') & ((1 << 255) - 1)
    x2, z2, x3, z3, swap = 1, 0, x1, 1, 0
    kk = _clamp(k)
    for t in reversed(range(255)):
        kt = (kk >> t) & 1
        swap ^= kt
        if swap: x2, x3, z2, z3 = x3, x2, z3, z2
        swap = kt
        a, b = (x2 + z2) % P, (x2 - z2) % P
        aa, bb = a * a % P, b * b % P
        e = (aa - bb) % P
        c, d = (x3 + z3) % P, (x3 - z3) % P
        da, cb = d * a % P, c * b % P
        x3 = (da + cb) ** 2 % P
        z3 = x1 * (da - cb) ** 2 % P
        x2 = aa * bb % P
        z2 = e * (aa + A24 * e) % P
    if swap: x2, x3, z2, z3 = x3, x2, z3, z2
    return (x2 * pow(z2, P - 2, P) % P).to_bytes(32, 'little')


BASE = (9).to_bytes(32, 'little')


def public(k: bytes) -> bytes: return x25519(k, BASE)


if __name__ == '__main__':
    # RFC 7748 section 6.1 test vector, so a wrong implementation never produces keys
    a = bytes.fromhex('77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a')
    assert public(a).hex() == '8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a'
    if len(sys.argv) == 3 and sys.argv[1] == 'keygen':
        os.makedirs(sys.argv[2], exist_ok=True)
        k = os.urandom(32)
        open(os.path.join(sys.argv[2], 'server.key'), 'w').write(base64.b64encode(k).decode())
        open(os.path.join(sys.argv[2], 'server.pub'), 'w').write(base64.b64encode(public(k)).decode())
        print('public', base64.b64encode(public(k)).decode())
    else:
        print('RFC 7748 test vector ok')
