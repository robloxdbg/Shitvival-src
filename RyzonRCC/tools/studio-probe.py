"""Black-box experiments against Studio's reference server (tools/studio-server.ps1): sends request 1 and a recorded
request 2 (or a variation of it) from a fresh UDP port, and prints what comes back. Nothing is decoded from Studio's
code; this only observes how its server reacts.
Usage: python -I tools/studio-probe.py <capture.jsonl> [port]"""
import json, os, socket, sys, time

port = int(sys.argv[2]) if len(sys.argv) > 2 else 53700
rows = [json.loads(l) for l in open(sys.argv[1], encoding='utf-8')]
req1 = bytes.fromhex(next(r['hex'] for r in rows if r['dir'] == 'c2s' and r['hex'].startswith('7B')))
req2 = bytes.fromhex(next(r['hex'] for r in rows if r['dir'] == 'c2s' and r['hex'].startswith('78')))


def exchange(r2, label, wait=0.6):
    s = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    s.bind(('127.0.0.1', 0)); s.settimeout(wait)
    s.sendto(req1, ('127.0.0.1', port))
    got = []
    try:
        got.append(s.recvfrom(4096)[0])
    except socket.timeout:
        pass
    s.sendto(r2, ('127.0.0.1', port))
    end = time.time() + wait
    while time.time() < end:
        try:
            got.append(s.recvfrom(4096)[0])
        except socket.timeout:
            break
    s.close()
    print(f'--- {label}: sent req2 {len(r2)}B, got {len(got)} datagram(s)')
    for g in got:
        print(f'    {len(g):4}B {g[:120].hex(" ")}')
    return got


def flip(b, i):
    b = bytearray(b); b[i] ^= 0xFF; return bytes(b)


meaningful = len(req2.rstrip(b'\0'))
base = exchange(req2, 'recorded req2')
again = exchange(req2, 'recorded req2 again (determinism)')
exchange(req2[:meaningful], f'req2 without padding ({meaningful}B)')
for i in (17, 18, 19, 20, 21, 22, 23, 40, 54, 60, 80, meaningful - 16, meaningful - 1):
    exchange(flip(req2, i), f'req2 with byte {i} flipped')
