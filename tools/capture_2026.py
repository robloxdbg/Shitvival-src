
"""Captures live (2026) roblox.com pages for the 2026 frontend, signed in as the owner's alt account.

    python3 tools/capture_2026.py [--anon] <name>=<path>[|<pageId>[|<pageName>[|<universeId>]]] [...]
        e.g.  home=/home  item='/catalog/1365767/Valkyrie-Helm|1365767|Valkyrie Helm'

--anon captures signed out (landing, login, signup). A page's subject (item, game, profile...) is real Roblox data, which
the site never serves: its id and name become [[RBX:PAGEID]] / [[RBX:PAGENAME]] (slug: [[RBX:PAGESLUG]]). The head's
SEO-only tags (description, og:/twitter: tags, canonical/alternate links, JSON-LD) are removed and <title> becomes
[[RBX:TITLE]]; the server fills these from its own data.

The cookie is read from RBX_COOKIE_FILE (default render/.secrets/alt.cookie) and sent only to www.roblox.com. The alt's
identity is replaced in the stored copy, never kept:
- user id, username and display name become [[RBX:USERID]], [[RBX:USERNAME]] and [[RBX:DISPLAYNAME]];
- the CSRF token in <meta name="csrf-token"> is blanked.
Only the scrubbed copy is written, to reference/captures/2026-live/<name>/page.html, with a manifest entry recording
the URL, time and sha256 of what was stored.
"""
import datetime, hashlib, json, os, re, sys, urllib.error, urllib.request
from bake_brand import bake_html, rename_words

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, 'reference', 'captures', '2026-live')
UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36'

def cookie():
    f = os.environ.get('RBX_COOKIE_FILE') or os.path.join(ROOT, 'render', '.secrets', 'alt.cookie')
    return open(f).read().strip().removeprefix('.ROBLOSECURITY=')

def get(url, c):
    h = {'User-Agent': UA, 'Accept-Language': 'en-US,en;q=0.9'}
    if c: h['Cookie'] = '.ROBLOSECURITY=' + c
    req = urllib.request.Request(url, headers=h)
    try:
        with urllib.request.urlopen(req, timeout=40) as r:
            return r.geturl(), r.read().decode('utf-8', 'replace')
    except urllib.error.HTTPError as e:  
        return e.geturl() or url, e.read().decode('utf-8', 'replace')

def scrub_head(html):
    html = re.sub(r'<title>.*?</title>', '<title>[[RBX:TITLE]]</title>', html, count=1, flags=re.S)
    html = re.sub(r'<script type="application/ld\+json">.*?</script>\s*', '', html, flags=re.S)
    html = re.sub(r'<meta (?:name|property)="(?:description|keywords|og:[^"]*|twitter:[^"]*)"[^>]*>\s*', '', html)
    html = re.sub(r'<link rel="(?:canonical|alternate)"[^>]*>\s*', '', html)
    return html

def main():
    args = sys.argv[1:]; anon = '--anon' in args; args = [a for a in args if a != '--anon']
    c = None if anon else cookie()
    if anon: uid = name = disp = None
    else:
        me = json.loads(urllib.request.urlopen(urllib.request.Request('https://users.roblox.com/v1/users/authenticated',
            headers={'Cookie': '.ROBLOSECURITY=' + c, 'User-Agent': UA}), timeout=30).read())
        uid, name, disp = str(me['id']), me['name'], me['displayName']
    os.makedirs(OUT, exist_ok=True)
    man_f = os.path.join(OUT, 'manifest.json')
    man = json.load(open(man_f)) if os.path.exists(man_f) else {}
    for arg in args:
        key, spec = arg.split('=', 1)
        path, page_id, page_name, universe_id = (spec.split('|') + [None, None, None])[:4]
        url = 'https://www.roblox.com' + (path.replace('{me}', uid) if uid else path)
        try: final, html = get(url, c)
        except Exception as e: print(key, 'FAILED', e); continue
        html = re.sub(r'(<meta name="csrf-token" data-token=")[^"]*"', r'\1"', html)
        title = (re.search(r'<title>(.*?)</title>', html, re.S) or [None, ''])[1].strip()
        html = scrub_head(html)
        
        if uid:
            html = re.sub(r'(<meta name="user-data"[^>]*?data-displayName=")[^"]*"', r'\1[[RBX:DISPLAYNAME]]"', html, flags=re.S)
            html = html.replace(uid, '[[RBX:USERID]]')
            
            for v, tok in ((name, '[[RBX:USERNAME]]'), (disp, '[[RBX:DISPLAYNAME]]')):
                html = re.sub(r'(?<![A-Za-z0-9_])' + re.escape(v) + r'(?![A-Za-z0-9_])', tok, html)
        if universe_id:  
            html = re.sub(r'(?<![0-9A-Za-z])' + re.escape(universe_id) + r'(?![0-9A-Za-z])', '[[RBX:UNIVERSEID]]', html)
        if page_id:
            html = re.sub(r'(?<![0-9A-Za-z])' + re.escape(page_id) + r'(?![0-9A-Za-z])', '[[RBX:PAGEID]]', html)
        if page_name:
            slug = page_name.replace(' ', '-')
            if slug != page_name: html = html.replace(slug, '[[RBX:PAGESLUG]]')  
            html = html.replace(page_name, '[[RBX:PAGENAME]]')
        
        if uid:
            title = title.replace(uid, '[[RBX:USERID]]')
            for v, tok in ((name, '[[RBX:USERNAME]]'), (disp, '[[RBX:DISPLAYNAME]]')):
                title = re.sub(r'(?<![A-Za-z0-9_])' + re.escape(v) + r'(?![A-Za-z0-9_])', tok, title)
        if page_name: title = title.replace(page_name, '[[RBX:PAGENAME]]')
        title = rename_words(title)
        html = bake_html(html)
        d = os.path.join(OUT, key); os.makedirs(d, exist_ok=True)
        open(os.path.join(d, 'page.html'), 'w', encoding='utf-8').write(html)
        man[key] = {'url': url.replace(uid, '{me}') if uid else url, 'final': final.replace(uid, '{me}') if uid else final, 'anon': anon, 'title': title, 'captured': datetime.datetime.now(datetime.timezone.utc).isoformat(),
                    'sha256': hashlib.sha256(html.encode()).hexdigest(), 'bytes': len(html)}
        print(key, man[key]['final'], len(html))
        json.dump(man, open(man_f, 'w'), indent=1)

if __name__ == '__main__':
    main()
