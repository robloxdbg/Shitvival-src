"""Shared builder for pages that run one of Roblox's current (2026-era) React page bundles inside the 2025 shell.

Used by tools/build_avatar_2025.py and tools/build_trades_page.py. Writes pages/<name>/*.tpl.html:

- head.tpl.html: the page's own stylesheets, plus Foundation's generic `.icon` mask rule. The rule is copied verbatim
  from the current FoundationCss and scoped to the page's mount node, because the 2025 shell's FoundationCss predates it.
- scripts.tpl.html, in this order:
  1. translations the shell lacks;
  2. the current shared runtime (EnvironmentUrls, HeaderScripts, CoreUtilities, React, WebBlox, ReactUtilities,
     Experimentation, ReactStyleGuide, Thumbnails), run with every 2025 window global and Roblox namespace saved before
     and put back after, so only names the shell never had (RadixUI, TanstackQuery, core-lib...) stay;
  3. the page's own bundles;
  4. the restore step.
- main.tpl.html / templates.tpl.html: the friends page's 2025 <main> with the mount node swapped.
"""
import glob, os, re

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RUNTIME = ['EnvironmentUrls', 'HeaderScripts', 'CoreUtilities', 'React', 'WebBlox', 'ReactUtilities', 'Experimentation', 'ReactStyleGuide', 'Thumbnails']

def S(bn, src, source='Main'):
    return (f'<script type="text/javascript" onerror="Roblox.BundleDetector && Roblox.BundleDetector.reportBundleError(this)" '
            f'data-monitor="true" data-bundlename="{bn}" data-bundle-source="{source}" src="{src}"></script>\n')

def L(bn, href):
    return f'<link rel="stylesheet" onerror="Roblox.BundleDetector && Roblox.BundleDetector.reportBundleError(this)" data-bundlename="{bn}" data-bundle-source="Main" href="{href}" />\n'

def icon_rule(mount):
    return (f'#{mount} .icon{{width:1em;height:1em;-webkit-mask-image:var(--svg);mask-image:var(--svg);background-color:currentColor;'
            'background-image:none;display:inline-block;-webkit-mask-size:100% 100%;mask-size:100% 100%;-webkit-mask-repeat:no-repeat;mask-repeat:no-repeat}')

def build(name, research, mount, css, page_scripts, extra_css=''):
    """name: pages/<name>; research: dir with live-bundles/bundle-urls.txt and live-translation-bundles.txt;
    css: bundle names whose stylesheet the page loads; page_scripts: list of (bundlename, url) run after the runtime."""
    out = os.path.join(ROOT, 'pages', name); os.makedirs(out, exist_ok=True)
    urls = open(os.path.join(research, 'live-bundles', 'bundle-urls.txt')).read().split()
    def url(n, ext): return next(u for u in urls if u.endswith('-' + n + '.' + ext))
    style = f'<style>/* tools/current_runtime_page.py: FoundationCss .icon rule, scoped */{icon_rule(mount)}{extra_css}</style>\n'
    open(os.path.join(out, 'head.tpl.html'), 'w').write(''.join(L(c, url(c, 'css')) for c in css) + style)
    have = set()
    for f in glob.glob(os.path.join(ROOT, 'pages', '*', '*.html')):
        if os.path.basename(os.path.dirname(f)) == name: continue  
        have |= set(re.findall(r'DynamicLocalizationResourceScript_([A-Za-z0-9.]+)', open(f, encoding='utf-8', errors='ignore').read()))
    loc = ''.join(S('DynamicLocalizationResourceScript_' + ns, u, 'Unknown')
                  for ns, u in (l.split() for l in open(os.path.join(research, 'live-translation-bundles.txt')) if l.strip()) if ns not in have)
    save = ('<script type="text/javascript">/* 2025 shell globals saved (tools/current_runtime_page.py) */'
            'window.__rbx2025={w:{},r:{}};Object.getOwnPropertyNames(window).forEach(function(k){try{window.__rbx2025.w[k]=window[k]}catch(e){}});'
            'for(var k in window.Roblox)window.__rbx2025.r[k]=window.Roblox[k];</script>\n')
    restore = ('<script type="text/javascript">/* 2025 shell globals restored */(function(){var s=window.__rbx2025;delete window.__rbx2025;'
               'Object.keys(s.w).forEach(function(k){try{if(window[k]!==s.w[k])window[k]=s.w[k]}catch(e){}});'
               'var add={};for(var k in window.Roblox)if(!(k in s.r))add[k]=window.Roblox[k];var R=s.w.Roblox;'
               'for(var k2 in R)if(!(k2 in s.r))delete R[k2];for(var k3 in s.r)R[k3]=s.r[k3];for(var k4 in add)R[k4]=add[k4];window.Roblox=R;})();</script>\n')
    runtime = ''.join(S(n + 'Runtime2026', url(n, 'js')) for n in RUNTIME)
    open(os.path.join(out, 'scripts.tpl.html'), 'w').write(loc + save + runtime + ''.join(S(b, u) for b, u in page_scripts) + restore)
    friends_main = open(os.path.join(ROOT, 'pages', 'friends', 'main.tpl.html'), encoding='utf-8').read()
    open(os.path.join(out, 'main.tpl.html'), 'w').write(friends_main.replace('<div id="friends-web-app"></div>', f'<div id="{mount}"></div>'))
    open(os.path.join(out, 'templates.tpl.html'), 'w').write(open(os.path.join(ROOT, 'pages', 'friends', 'templates.tpl.html')).read())
    open(os.path.join(out, 'legacy-page.tpl.html'), 'w').write('')
    return url
