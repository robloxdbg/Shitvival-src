from pathlib import Path
import hashlib,json
root=Path(__file__).resolve().parents[2]
source=root/'pages/archived-static/js/8572bd95fd1c3e96b8ed7e644153460692e84098198b183a1c201a0f1e390bef-GroupDetails.js'
s=source.read_bytes().decode();source_hash=hashlib.sha256(source.read_bytes()).hexdigest()
assert source_hash == "46387b309b2fdf73cd52fb169b25839c52f47a34d4486ff7621c1e1ff071447f", "Capture changed: review group-label patches first."
patches=[]
for name,old,new in [('discovery-card w','t?y.members[a][o]:y.followers[a][o]','y.members[a][o]'),('community-header rd','t?nd.members[o][i]:nd.followers[o][i]','nd.members[o][i]'),('membership-list k','e?U.members[n][i]:U.followers[n][i]','U.members[n][i]')]:
 assert s.count(old)==1,(name,s.count(old));patches.append({'function':name,'old':old,'new':new});s=s.replace(old,new,1)
out=root/'server/src/Rbx.Api/Site/brand/GroupDetails.ryzon.js';out.write_bytes(s.encode())
(root/'docs/bundle-patches/group-details.json').write_text(json.dumps({'source':str(source.relative_to(root)),'sourceSha256':source_hash,'output':str(out.relative_to(root)),'outputSha256':hashlib.sha256(out.read_bytes()).hexdigest(),'patches':patches},indent=2)+'\n')
# Preserve the exact pre-edit label helper as a reviewable quote.
original=source.read_bytes().decode();start=original.index('rd=function(e){var t=e.hasSocialModules');end=original.index(',od=n(4364)',start)
(root/'docs/bundle-patches/before/community-label.js').write_bytes(original[start:end].encode())
print(source_hash)
