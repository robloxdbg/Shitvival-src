"""List every RemoteEventDesc<Class, signature> in a Roblox Windows binary, from its RTTI type names."""
import re, mmap, sys, collections

path = sys.argv[1]
with open(path, "rb") as f:
    data = mmap.mmap(f.fileno(), 0, access=mmap.ACCESS_READ)
    found = collections.defaultdict(set)
    for m in re.finditer(rb"\.\?AV\?\$RemoteEventDesc@V(\w+)@RBX@@\$\$A6AX([\x20-\x7e]*?)@Z", data):
        cls = m.group(1).decode()
        sig = m.group(2).decode()
        found[cls].add(sig)

simple = {"_N": "bool", "M": "float", "N": "double", "H": "int", "I": "uint", "_J": "int64", "X": "void"}
def pretty(sig):
    s = sig
    s = re.sub(r"V\?\$shared_ptr@V(\w+)@RBX@@@std@@", r"Instance<\1>,", s)
    s = re.sub(r"AEBV\?\$basic_string@D[^@]*@std@@@std@@|V\?\$basic_string@D[\w@?$]*?@std@@@std@@", "string,", s)
    s = re.sub(r"W4(\w+)@(RBX@@|2@|\d@)", r"enum \1,", s)
    s = re.sub(r"V(\w+)@(RBX@@|2@|\d@|Reflection@RBX@@|G3D@@)", r"\1,", s)
    out = []
    i = 0
    while i < len(s):
        if s[i:i+2] in simple: out.append(simple[s[i:i+2]]); i += 2; continue
        if s[i] in simple: out.append(simple[s[i]]); i += 1; continue
        j = s.find(",", i)
        if j < 0: out.append(s[i:]); break
        out.append(s[i:j]); i = j + 1
    return ", ".join(x for x in out if x)

for cls in sorted(found):
    for sig in sorted(found[cls]):
        print(f"{cls}: ({pretty(sig)})")
print("classes:", len(found), "events:", sum(len(v) for v in found.values()), file=sys.stderr)
