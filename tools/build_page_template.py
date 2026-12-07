
"""
Shared builder for captured pages whose content is drawn entirely by the page's own bundles (the server fills nothing in).
  python3 -I tools/build_page_template.py <name> <capture.html>
Outputs (pages/<name>/):
  main.tpl.html         the capture's <main>; the third-party Arkose captcha loader is dropped, ad slots (if any) are cut
                        to ad-*.tpl.html and replaced by [[RBX:AD...]] (hidden until an ad system exists)
  head.tpl.html         the capture's stylesheets the 2025 shell lacks, plus its page___ stylesheet(s)
  scripts.tpl.html      in capture order: the capture's scripts whose bundle the shell lacks (before or after the Footer;
                        bundles only in Home's removed page block count as lacking),
                        and every translation script after the Footer (the shell's Home-only ones are removed with Home's
                        page bundles, so the page brings its own)
  legacy-page.tpl.html  the capture's legacy 'page' bundle, put in the shell's 'page' slot before 'pageEnd'
  templates.tpl.html    the capture's <div ng-modules="pageTemplateApp"> block
"""
import re, sys, pathlib

ROOT = pathlib.Path(__file__).resolve().parent.parent
SHELL = ROOT / 'pages/home/index.html'
BN = r"data-bundlename=['\"]([^'\"]+)"


def build(name, src):
    d = pathlib.Path(src).read_text(encoding='utf8')
    sh = SHELL.read_text(encoding='utf8')
    
    
    a = sh.find('data-bundlename="AvatarShopHomepageRecommendations"'); b = sh.find('data-bundlename="DynamicLocalizationResourceScript_Feature.GamePage"')
    home_only = set(re.findall(BN, sh[a:b])) if a > 0 and b > a else set()
    shell = set(re.findall(BN, sh)) - home_only
    out = ROOT / 'pages' / name
    out.mkdir(parents=True, exist_ok=True)

    css = [t for t in re.findall(r'<link[^>]*>', d) if 'stylesheet' in t and (bn := re.search(BN, t)) and bn.group(1) not in shell]
    page_css = re.findall(r'<link[^>]*static\.rbxcdn\.com/css/page___[0-9a-f]+_m\.css/fetch[^>]*>', d)
    (out / 'head.tpl.html').write_text('\n'.join(css + page_css) + '\n', encoding='utf8')

    foot = [m.start() for m in re.finditer(r"data-bundlename=['\"]Footer['\"]", d)][-1]
    body = d[d.find('<body'):d.rfind('</body>')]
    foot_in_body = foot - d.find('<body')
    scripts = []
    for m in re.finditer(r'<script[^>]*' + BN + r'[^>]*>\s*</script>', body):
        b = m.group(1)
        if b in ('page', 'pageEnd'):
            continue
        if b not in shell or (m.start() > foot_in_body and b.startswith('DynamicLocalizationResourceScript_')):
            scripts.append(m.group(0))
    (out / 'scripts.tpl.html').write_text('\n'.join(scripts) + '\n', encoding='utf8')
    legacy = re.search(r"<script[^>]*data-bundlename='page'[^>]*>\s*</script>", d)
    (out / 'legacy-page.tpl.html').write_text((legacy.group(0) if legacy else '') + '\n', encoding='utf8')

    ti = d.find('<div ng-modules="pageTemplateApp">')
    te = d.find('</div>', d.find('</script>', ti)) + len('</div>')
    (out / 'templates.tpl.html').write_text(d[ti:te] + '\n', encoding='utf8')

    m = d[d.find('<main'):d.find('</main>') + len('</main>')]
    m = re.sub(r'\s*<script src="https://roblox-api\.arkoselabs\.com/fc/api/" async></script>', '', m)
    ads = []
    for ad in re.finditer(r'<div id="([A-Za-z-]+-Abp[A-Za-z-]*)"[\s\S]*?</iframe>\s*</div>', m):
        key = re.sub(r'[^A-Z]', '', ad.group(1).upper())[:12]
        (out / f'ad-{ad.group(1).lower()}.tpl.html').write_text(ad.group(0) + '\n', encoding='utf8')
        ads.append((ad.group(0), f'[[RBX:AD{key}]]'))
    for html, tok in ads:
        m = m.replace(html, tok)
    (out / 'main.tpl.html').write_text(m, encoding='utf8')
    print('built', out, '| css', len(css) + len(page_css), '| scripts', [re.search(BN, s).group(1) for s in scripts],
          '| legacy page', bool(legacy), '| ads', [t for _, t in ads])


if __name__ == '__main__':
    build(sys.argv[1], sys.argv[2])
