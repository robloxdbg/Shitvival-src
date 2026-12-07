
"""Download the media the 2026 roblox.com pages load from assetdelivery: the landing page (/): the hero videos (HLS, served by assetdelivery v2) and
the poster / still images (assetdelivery v1 redirects). Asset ids come from the recorded page visits
(research/2026-api/*.json). Output: pages/landing-assets/<assetId>/...  (served by LandingAssetsController).
Videos are stored as tokenless HLS: master.m3u8 -> <variant>/playlist.m3u8 -> <variant>/NNNN.webm.
Usage: python3 -I tools/fetch_landing_assets.py [--variants 1080,720]"""
import json, os, re, sys, gzip, urllib.request, urllib.error, urllib.parse
from urllib.parse import urljoin
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, 'pages', 'landing-assets')
CK = os.environ.get('RBX_COOKIE_FILE', os.path.join(ROOT, 'render', '.secrets', 'alt.cookie'))
VARIANTS = (sys.argv[sys.argv.index('--variants') + 1] if '--variants' in sys.argv else '1080,720').split(',')

class _NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *a): return None
NOREDIR = urllib.request.build_opener(_NoRedirect)

def get(u, auth=False):
    h = {'User-Agent': 'Mozilla/5.0', 'Accept-Encoding': 'gzip'}
    if auth and os.path.exists(CK) and urllib.parse.urlparse(u).hostname == 'assetdelivery.roblox.com':
        h['Cookie'] = '.ROBLOSECURITY=' + open(CK).read().strip()
    try: r = NOREDIR.open(urllib.request.Request(u, headers=h), timeout=60)
    except urllib.error.HTTPError as e:
        if e.code in (301, 302, 303, 307, 308): return get(urljoin(u, e.headers['Location']))  
        raise
    b = r.read()
    return (gzip.decompress(b) if b[:2] == b'\x1f\x8b' else b), r.headers.get('content-type', '')

def fill(line, params):
    for k, v in params.items(): line = line.replace('{$' + k + '}', v)
    return line

def strip_tokens(text):  
    out = []
    for l in text.splitlines():
        if l.startswith('#EXT-X-DEFINE:QUERYPARAM'): continue
        out.append(l.split('?', 1)[0] if not l.startswith('#') else l)
    return '\n'.join(out) + '\n'

def video(aid, url):
    d = json.loads(get(url, True)[0]); loc = d['locations'][0]['location']
    params = dict(p.split('=', 1) for p in loc.split('?', 1)[1].split('&'))
    master = get(loc)[0].decode(); dst = os.path.join(OUT, aid); os.makedirs(dst, exist_ok=True)
    lines = master.splitlines(); keep = []; i = 0
    while i < len(lines):
        l = lines[i]
        if l.startswith('#EXT-X-STREAM-INF') and i + 1 < len(lines):
            var = lines[i + 1].split('/', 1)[0]
            if var in VARIANTS:
                keep += [l, lines[i + 1]]
                pl = get(urljoin(loc, fill(lines[i + 1], params)))[0].decode(); vdir = os.path.join(dst, var); os.makedirs(vdir, exist_ok=True)
                purl = urljoin(loc, fill(lines[i + 1], params))
                for s in pl.splitlines():
                    if s and not s.startswith('#'):
                        name = s.split('?', 1)[0]; f = os.path.join(vdir, name)
                        if not re.fullmatch(r'[\w.-]+', name): raise SystemExit('unexpected segment name ' + name)
                        if not os.path.exists(f): open(f, 'wb').write(get(urljoin(purl, fill(s, params)))[0])
                open(os.path.join(vdir, 'playlist.m3u8'), 'w').write(strip_tokens(pl))
            i += 2; continue
        keep.append(l); i += 1
    open(os.path.join(dst, 'master.m3u8'), 'w').write(strip_tokens('\n'.join(keep)))
    print('video', aid, sorted(os.listdir(dst)))

def image(aid, url):
    b, ct = get(url, True); dst = os.path.join(OUT, aid); os.makedirs(dst, exist_ok=True)
    ext = 'png' if b[:4] == b'\x89PNG' else 'jpg' if b[:2] == b'\xff\xd8' else 'webp' if b[8:12] == b'WEBP' else 'bin'
    open(os.path.join(dst, 'image.' + ext), 'wb').write(b); print('image', aid, ext, len(b))


import glob
recs = []
for f in sorted(glob.glob(os.path.join(ROOT, 'research', '2026-api', '*.json'))):
    try: d = json.load(open(f))
    except Exception: continue
    if isinstance(d, list): recs += [c for c in d if isinstance(c, dict) and 'url' in c]
seen = set(n for n in os.listdir(OUT) if n.isdigit()) if os.path.isdir(OUT) else set()
for c in recs:
    m = re.match(r'https://assetdelivery\.roblox\.com/(v1|v2)/asset/?\?[Ii]d=(\d+)', c['url'])
    if not m or m.group(2) in seen: continue
    seen.add(m.group(2))
    (video if m.group(1) == 'v2' else image)(m.group(2), c['url'])
open(os.path.join(OUT, 'SOURCE.md'), 'w').write(
    '# Landing page media\n\nDownloaded by `tools/fetch_landing_assets.py` from the asset ids the 2026 roblox.com landing page '
    '(signed out) requests from assetdelivery (recorded in `research/2026-api/landing-anon.json`). Roblox marketing media; '
    'videos re-stored as tokenless HLS. Served by `LandingAssetsController` at the assetdelivery v1/v2 routes.\n')
