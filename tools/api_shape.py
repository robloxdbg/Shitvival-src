
"""Prints the recorded roblox.com response(s) for endpoints matching a regex (research/2026-api, tools/record_2026_api.js).
    python3 tools/api_shape.py <regex> [maxchars]"""
import glob, json, re, sys
pat = re.compile(sys.argv[1]); n = int(sys.argv[2]) if len(sys.argv) > 2 else 600; seen = set()
for f in sorted(glob.glob(__import__('os').path.join(__import__('os').path.dirname(__file__), '..', 'research', '2026-api', '*.json'))):
    for c in json.load(open(f)):
        u = c['url'].split('.roblox.com', 1)[-1]
        k = c['method'] + ' ' + re.sub(r'\?.*', '', u)
        if not pat.search(u) or k in seen: continue
        seen.add(k)
        print(f"== {c['status']} {c['method']} {u[:160]}  [{f.split('/')[-1]}]")
        if c.get('requestBody'): print('   REQ', c['requestBody'][:300])
        print('   RES', (c['responseBody'] or '')[:n])
