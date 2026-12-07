
"""Extract the protobuf descriptors of the 2026 pre-auth landing page API (landing-page-api/pre-auth-landing) from the
cached www bundle that embeds them (protobuf-es fileDesc base64), into research/2026-api/landing-proto.desc
(a serialized FileDescriptorSet, dependencies first). LandingProto.cs encodes responses with it.
Usage: python3 -I tools/extract_landing_proto.py <bundle.js>"""
import re, sys, base64, os
from google.protobuf import descriptor_pb2
src = open(sys.argv[1], encoding='utf-8', errors='replace').read()
files = {}
for m in re.finditer(r'lR\("([A-Za-z0-9+/=_-]+)"', src):
    b = m.group(1); pad = b + '=' * (-len(b) % 4)
    try: fd = descriptor_pb2.FileDescriptorProto.FromString(base64.b64decode(pad))
    except Exception: continue
    if fd.name: files[fd.name] = fd
root = next(n for n in files if n.endswith('preauthlanding/v1beta1/pre_auth_landing_page.proto'))


owner = {}
def index(f):
    def msgs(prefix, ms):
        for m in ms:
            owner[prefix + '.' + m.name] = f.name; msgs(prefix + '.' + m.name, m.nested_type)
            for e in m.enum_type: owner[prefix + '.' + m.name + '.' + e.name] = f.name
    msgs('.' + f.package, f.message_type)
    for e in f.enum_type: owner['.' + f.package + '.' + e.name] = f.name
for f in files.values(): index(f)
def refs(f):
    out = set()
    def walk(ms):
        for m in ms:
            for fl in m.field:
                if fl.type_name: out.add(fl.type_name)
            walk(m.nested_type)
    walk(f.message_type); return out
out, seen = [], set()
def add(n):
    if n in seen: return
    seen.add(n); f = files[n]; deps = []
    for t in sorted(refs(f)):
        o = owner.get(t)
        if o is None:
            if t.startswith('.google.protobuf.'): o = 'google/protobuf/' + {'Struct': 'struct', 'Value': 'struct', 'ListValue': 'struct', 'NullValue': 'struct', 'Timestamp': 'timestamp', 'Duration': 'duration', 'Any': 'any', 'Empty': 'empty'}.get(t.split('.')[-1], 'wrappers') + '.proto'
            else: raise SystemExit('unresolved type ' + t + ' in ' + n)
        if o != n and o not in deps: deps.append(o)
    del f.dependency[:]; f.dependency.extend(deps)
    for d in deps:
        if not d.startswith('google/protobuf/'): add(d)
    out.append(f)
add(root)
s = descriptor_pb2.FileDescriptorSet()
from google.protobuf import struct_pb2, timestamp_pb2, wrappers_pb2, duration_pb2, any_pb2, empty_pb2
wk = {'google/protobuf/' + x: m for x, m in [('struct.proto', struct_pb2), ('timestamp.proto', timestamp_pb2), ('wrappers.proto', wrappers_pb2), ('duration.proto', duration_pb2), ('any.proto', any_pb2), ('empty.proto', empty_pb2)]}
for f in out:
    for d in f.dependency:
        if d in wk and all(x.name != d for x in s.file):
            p = descriptor_pb2.FileDescriptorProto(); wk[d].DESCRIPTOR.CopyToProto(p); s.file.append(p)
s.file.extend(out)
dst = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'research', '2026-api', 'landing-proto.desc')
open(dst, 'wb').write(s.SerializeToString())
print(len(s.file), 'files ->', dst); [print(' ', f.name, [m.name for m in f.message_type][:6]) for f in s.file]
