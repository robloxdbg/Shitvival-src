
"""
Builds the Friends page templates from the newest raw capture of a Friends page:
  reference/captures/arquivo-2024/friends/page.html  (Arquivo.pt raw id_ copy of /users/34135928/friends, 2023-03-09)
Newer captures checked: /users/friends 2024-01-25 and 2024-06-07 are only the login redirect (crawler signed out);
no other /users/*/friends capture exists on Arquivo.pt for 2024 or 2025.
The page body is a single Angular mount point (<div friends-page-base>); the Friends bundle reads the user id from the
URL and draws everything from the friends/presence/thumbnail APIs, so nothing is filled in by the server.
Outputs (pages/friends/):
  main.tpl.html       the capture's <main>, unchanged except the third-party captcha loader is dropped
  head.tpl.html       the capture's Friends stylesheet + its page___ stylesheet
  scripts.tpl.html    the Friends bundle, its translation scripts, and the capture's Captcha/ReactCaptcha bundles
                      (ReactCaptcha defines Roblox.CaptchaService, which every friend card calls on mount)
  templates.tpl.html  the capture's <div ng-modules="pageTemplateApp"> block
  styleguide.scoped.css  the capture's own StyleGuide stylesheet (2023), every selector limited to #friends-container
                      with :where() (no added specificity). The 2025 shell's StyleGuide restyles shared classes
                      (e.g. .btn-control-md filled instead of outlined); this puts the page's own 2023 look back inside
                      the page without touching the 2025 navbar/sidebar. Rules and values are Roblox's, unchanged;
                      rules aimed only at html/body/the theme class (page background, base font) are left to the shell.
Run (API running, so the stylesheet is fetched through /cdn/): python3 -I tools/build_friends_template.py
"""
import re, pathlib, urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / 'reference/captures/arquivo-2024/friends/page.html'
OUT = ROOT / 'pages/friends'
SCOPE = ':where(#friends-container)'
LOCAL = 'http://localhost:5080'
JS = ['Captcha', 'ReactCaptcha', 'Friends', 'DynamicLocalizationResourceScript_Feature.Friends', 'DynamicLocalizationResourceScript_Feature.FriendRecommendations']


def bundle_tags(d, names, kind):
    pat = r'<link[^>]*>' if kind == 'css' else r'<script[^>]*>\s*</script>'
    out = []
    for m in re.finditer(pat, d):
        t = m.group(0)
        bn = re.search(r'data-bundlename=[\'"]([^\'"]+)', t)
        if bn and bn.group(1) in names and (kind != 'css' or 'stylesheet' in t):
            out.append(t)
    return out


def _blocks(css):
    """Yields (prelude, body) for each top-level block, honouring strings, comments and nested braces."""
    i, n = 0, len(css)
    while i < n:
        j = i
        while j < n and css[j] != '{':
            if css[j] in '"\'':
                q = css[j]; j += 1
                while j < n and css[j] != q: j += 2 if css[j] == '\\' else 1
            elif css.startswith('/*', j):
                j = css.find('*/', j) + 1
            j += 1
        if j >= n: return
        depth, k = 1, j + 1
        while k < n and depth:
            c = css[k]
            if c in '"\'':
                q = c; k += 1
                while k < n and css[k] != q: k += 2 if css[k] == '\\' else 1
            elif c == '{': depth += 1
            elif c == '}': depth -= 1
            k += 1
        yield css[i:j].strip(), css[j + 1:k - 1]
        i = k


def _split_selectors(sel):
    out, depth, cur = [], 0, ''
    for c in sel:
        if c == '(': depth += 1
        elif c == ')': depth -= 1
        if c == ',' and depth == 0: out.append(cur); cur = ''
        else: cur += c
    return out + [cur]


ROOTS = re.compile(r'^(?:html|body|:root|\.dark-theme|\.light-theme)(?=$|[\s>+~.:\[#])(?:[.:#\[][^\s>+~]*)?')


def _scope_selector(s):
    """Returns the selector limited to the page, or None for a rule aimed at the page root itself (html, body, the theme
    class alone): the page background/fonts belong to the 2025 shell, so those rules are left out."""
    s = s.strip()
    m = ROOTS.match(s)
    if m and not s[m.end():].strip():
        return None
    if m:  
        rest = s[m.end():].strip()
        return f'{m.group(0)} {SCOPE}' + (f' {rest}' if rest else '')
    return f'{SCOPE} {s}'


def scope_css(css):
    css = re.sub(r'/\*[\s\S]*?\*/', '', css)
    out = []
    for pre, body in _blocks(css):
        low = pre.lower()
        if low.startswith(('@media', '@supports', '@document')):
            out.append(f'{pre}{{{scope_css(body)}}}')
        elif low.startswith('@'):
            out.append(f'{pre}{{{body}}}')  
        else:
            sels = [x for x in (_scope_selector(x) for x in _split_selectors(pre)) if x]
            if sels:
                out.append(','.join(sels) + '{' + body + '}')
    return ''.join(out)


def main():
    d = SRC.read_text(encoding='utf8')
    OUT.mkdir(parents=True, exist_ok=True)
    page_css = re.search(r'<link[^>]*static\.rbxcdn\.com/css/page___[0-9a-f]+_m\.css/fetch[^>]*>', d).group(0)
    sg = re.search(r'data-bundlename="StyleGuide"[^>]*href="https://css\.rbxcdn\.com/([0-9a-f]+\.css)"', d).group(1)
    raw = urllib.request.urlopen(f'{LOCAL}/cdn/css/{sg}', timeout=60).read().decode('utf8')
    scoped = scope_css(raw)
    (OUT / 'styleguide.scoped.css').write_text(f'/* Roblox StyleGuide {sg} (Friends capture, 2023-03), selectors limited to #friends-container by tools/build_friends_template.py */\n' + scoped, encoding='utf8')
    own = '<link rel="stylesheet" data-bundlename="StyleGuide" data-source="friends-capture-2023-scoped" href="/_site/friends/styleguide.scoped.css" />'
    (OUT / 'head.tpl.html').write_text('\n'.join([own] + bundle_tags(d, ['Friends'], 'css') + [page_css]) + '\n', encoding='utf8')
    (OUT / 'scripts.tpl.html').write_text('\n'.join(bundle_tags(d, JS, 'js')) + '\n', encoding='utf8')
    ti = d.find('<div ng-modules="pageTemplateApp">')
    te = d.find('</div>', d.find('</script>', ti)) + len('</div>')
    (OUT / 'templates.tpl.html').write_text(d[ti:te] + '\n', encoding='utf8')
    m = d[d.find('<main'):d.find('</main>') + len('</main>')]
    
    m = re.sub(r'\s*<script src="https://roblox-api\.arkoselabs\.com/fc/api/" async></script>', '', m)
    (OUT / 'main.tpl.html').write_text(m, encoding='utf8')
    print('built', OUT, '| scripts:', len(bundle_tags(d, JS, 'js')), '| main bytes:', len(m), '| styleguide', len(raw), '->', len(scoped))


if __name__ == '__main__':
    main()
