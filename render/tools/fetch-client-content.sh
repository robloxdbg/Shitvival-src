#!/usr/bin/env bash
# Downloads Roblox's own client content for a 2025 Studio build from Roblox's public deployment CDN (setup.rbxcdn.com)
# into render/content/<version>/ (git-ignored; not redistributed). Default: version-c98e1b5b4dd94b96 = Studio 0.679.0.6790761,
# deployed 2025-06-24 (DeployHistory.txt), matching the site's 2025-06 shell.
set -euo pipefail
V=${1:-version-c98e1b5b4dd94b96}
DIR="$(cd "$(dirname "$0")/.." && pwd)/content/$V"; mkdir -p "$DIR"; cd "$DIR"
for p in content-avatar content-textures2 content-textures3 content-models extracontent-models; do
  [ -f "$p.zip" ] || curl -sfS -m 300 "https://setup.rbxcdn.com/$V-$p.zip" -o "$p.zip"
  python3 -I -c "import zipfile,sys,os
z=zipfile.ZipFile(sys.argv[1]); dst=sys.argv[2]
for n in z.namelist():
    p=n.replace('\\\\','/').lstrip('/')
    if not p or p.endswith('/'): continue
    out=os.path.join(dst,p); os.makedirs(os.path.dirname(out),exist_ok=True); open(out,'wb').write(z.read(n))" "$p.zip" "$DIR/$(echo $p | sed 's/^content-//;s/^extracontent-/extra-/')"
done
echo "$V" > "$(dirname "$DIR")/CURRENT"; echo "content ready: $DIR"
