
"""
Builds the Charts page templates from the newest raw capture of the games-browsing page:
  reference/captures/arquivo-2024/charts/page.html  (Arquivo.pt raw id_ copy of /charts, 2024-11-21)
The older /discover capture (2024-06-07) is the same GameCarousel app under its earlier name; Roblox renamed Discover to
Charts in late 2024, so /discover redirects to /charts. The page body is one mount point (<div id="games-carousel-page">);
the GameCarousel bundle draws every sort from the explore API, so nothing is filled in by the server.
Outputs (pages/charts/):
  main.tpl.html       the capture's <main>, unchanged
  head.tpl.html       the capture's stylesheets the 2025 shell lacks + its page___ stylesheet (if any)
  scripts.tpl.html    the capture's scripts after the Footer that the shell lacks, with their translation scripts
  templates.tpl.html  the capture's <div ng-modules="pageTemplateApp"> block
  sorts.json          the Charts row catalogue: every sort of the archived explore-api get-sorts responses of 2025-02-24
                      (research/arquivo/explore-api; the closest after the 2024-11 page capture), in their order, with
                      their ids, display names, subtitles, layout data and filters. The archived games are dropped; the
                      server fills each row from its own experiences.
Run: python3 -I tools/build_charts_template.py
"""
import re, pathlib, json, glob

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / 'reference/captures/arquivo-2024/charts/page.html'
SHELL = ROOT / 'pages/home/index.html'
OUT = ROOT / 'pages/charts'
BN = r"data-bundlename=['\"]([^'\"]+)"


def main():
    d = SRC.read_text(encoding='utf8')
    shell = set(re.findall(BN, SHELL.read_text(encoding='utf8')))
    OUT.mkdir(parents=True, exist_ok=True)

    css = [t for t in re.findall(r'<link[^>]*>', d) if 'stylesheet' in t and (bn := re.search(BN, t)) and bn.group(1) not in shell]
    page_css = re.findall(r'<link[^>]*static\.rbxcdn\.com/css/page___[0-9a-f]+_m\.css/fetch[^>]*>', d)
    (OUT / 'head.tpl.html').write_text('\n'.join(css + page_css) + '\n', encoding='utf8')

    
    foot = [m.start() for m in re.finditer(r"data-bundlename=['\"]Footer['\"]", d)][-1]
    tail = d[foot:d.find('</body>')]
    keep = []
    for t in re.findall(r'<script[\s\S]*?</script>', tail):
        bn = re.search(BN, t)
        if bn and bn.group(1) not in shell:
            keep.append(t)
    (OUT / 'scripts.tpl.html').write_text('\n'.join(keep) + '\n', encoding='utf8')

    ti = d.find('<div ng-modules="pageTemplateApp">')
    te = d.find('</div>', d.find('</script>', ti)) + len('</div>')
    (OUT / 'templates.tpl.html').write_text(d[ti:te] + '\n', encoding='utf8')

    m = d[d.find('<main'):d.find('</main>') + len('</main>')]
    (OUT / 'main.tpl.html').write_text(m, encoding='utf8')

    sorts = []
    for f in sorted(glob.glob(str(ROOT / 'research/arquivo/explore-api/20250224*_get-sorts_*.json'))):
        for srt in json.load(open(f, encoding='utf8'))['sorts']:
            srt.pop('games', None); srt.pop('nextPageToken', None)
            if srt['sortId'] not in [x['sortId'] for x in sorts]:
                sorts.append(srt)
    (OUT / 'sorts.json').write_text(json.dumps({'source': 'research/arquivo/explore-api/20250224*_get-sorts_*.json (games removed)', 'sorts': sorts}, indent=1, ensure_ascii=False), encoding='utf8')
    print('sorts', [x['sortDisplayName'] for x in sorts])
    print('built', OUT, '| css', len(css) + len(page_css), '| scripts', [re.search(BN, t).group(1) for t in keep])


if __name__ == '__main__':
    main()
