import re, mmap, sys

path = r"C:\ryzon-local\client-source\RobloxPlayerBeta.exe"
want = sys.argv[1].encode() if len(sys.argv) > 1 else b"VAnimator@RBX@@"
with open(path, "rb") as f:
    data = mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ)
    seen = set()
    for m in re.finditer(rb"\.\?A[VU][\x20-\x7e]{4,600}?\x00", data):
        s = m.group(0)[:-1]
        if want in s and (b"EventDesc" in s or b"remote_signal" in s or b"signal" in s) and s not in seen:
            seen.add(s)
            print(s.decode())
    print("matches:", len(seen))
