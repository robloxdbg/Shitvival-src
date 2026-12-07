
"""
Builds the Group page templates from the newest raw capture:
  reference/captures/arquivo-2024/group/page.html  (Arquivo.pt raw id_ copy of /groups/6734135/Parlo-Fan-Group, 2024-05-22)
The page body is one Angular mount point (<div group-base>, module "group"); the GroupDetails bundle reads the group id
from the URL and loads everything (info, shout, roles, members, wall, games, store, affiliates) from the groups API.
Outputs (pages/group/):
  main.tpl.html       the capture's <main>: the third-party Arkose captcha loader is dropped; the right ad slot is cut out to
                      ad-right.tpl.html and replaced by [[RBX:ADRIGHT]] (hidden until an ad system exists, as on the game page)
  head.tpl.html       the capture's stylesheets the 2025 shell lacks + its page___ stylesheet
  scripts.tpl.html    the capture's scripts after the Footer, Captcha..SystemFeedback (the page's own bundles + translations)
  legacy-page.tpl.html  the capture's legacy 'page' bundle (single-quoted), put in the shell's 'page' slot before 'pageEnd'
  templates.tpl.html  the capture's <div ng-modules="pageTemplateApp"> block
Run: python3 -I tools/build_group_template.py
"""
import re, pathlib

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / 'reference/captures/arquivo-2024/group/page.html'
SHELL = ROOT / 'pages/home/index.html'
OUT = ROOT / 'pages/group'
BN = r"data-bundlename=['\"]([^'\"]+)"
FIRST, LAST = 'Captcha', 'SystemFeedback'
CAPTURED_ID, CAPTURED_NAME = '6734135', 'Parlo Fan Group'


def main():
    d = SRC.read_text(encoding='utf8')
    shell = set(re.findall(BN, SHELL.read_text(encoding='utf8')))
    OUT.mkdir(parents=True, exist_ok=True)

    css = [t for t in re.findall(r'<link[^>]*>', d) if 'stylesheet' in t and (bn := re.search(BN, t)) and bn.group(1) not in shell]
    page_css = re.findall(r'<link[^>]*static\.rbxcdn\.com/css/page___[0-9a-f]+_m\.css/fetch[^>]*>', d)
    (OUT / 'head.tpl.html').write_text('\n'.join(css + page_css) + '\n', encoding='utf8')

    foot = [m.start() for m in re.finditer(r"data-bundlename=['\"]Footer['\"]", d)][-1]
    tail = d[foot:d.find('</body>')]
    a = tail.rfind('<script', 0, tail.find(f'data-bundlename="{FIRST}"'))
    b = tail.find('</script>', tail.find(f'data-bundlename="{LAST}"')) + len('</script>')
    scripts = re.findall(r'<script[\s\S]*?</script>', tail[a:b])
    (OUT / 'scripts.tpl.html').write_text('\n'.join(scripts) + '\n', encoding='utf8')
    legacy = re.search(r"<script[^>]*data-bundlename='page'[^>]*>\s*</script>", d).group(0)
    (OUT / 'legacy-page.tpl.html').write_text(legacy + '\n', encoding='utf8')

    ti = d.find('<div ng-modules="pageTemplateApp">')
    te = d.find('</div>', d.find('</script>', ti)) + len('</div>')
    (OUT / 'templates.tpl.html').write_text(d[ti:te] + '\n', encoding='utf8')

    m = d[d.find('<main'):d.find('</main>') + len('</main>')]
    m = re.sub(r'\s*<script src="https://roblox-api\.arkoselabs\.com/fc/api/" async></script>', '', m)
    ad = re.search(r'<div id="Skyscraper-Abp-Right"[\s\S]*?</iframe>\s*</div>', m).group(0)
    (OUT / 'ad-right.tpl.html').write_text(ad + '\n', encoding='utf8')
    m = m.replace(ad, '[[RBX:ADRIGHT]]')
    (OUT / 'main.tpl.html').write_text(m, encoding='utf8')
    left = [w for w in (CAPTURED_ID, CAPTURED_NAME) if w in m]
    print('built', OUT, '| css', len(css) + len(page_css), '| scripts', len(scripts), '| leftover captured values:', left)


if __name__ == '__main__':
    main()
