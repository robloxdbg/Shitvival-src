"""Bakes the Ryzon branding into captured pages, page templates and cached localization bundles.

The site used to rename "Roblox" to "Ryzon" at request time (brand.js in the browser and
SiteRewrite.Brand/FooterLegal on the server).  This script does the same rename once, at rest:

  * reference/captures/2026-live/<name>/page.html
  * reference/captures/2026-live/manifest.json titles
  * pages/**/*.html (page templates and the legacy shell)
  * pages/cache/*.bin localization bundles (Roblox.Lang / Roblox.LangDynamic values)

Elements marked data-no-brand are left alone, as the runtime rewriter did; the
"Not affiliated with Roblox Corporation" disclaimer depends on it.

Only display strings are changed.  Identifiers and event names such as window.Roblox,
Roblox.BundleDetector, "Roblox.NotificationStream.*", "Roblox-Api-Key" and webpack source
maps are left alone, so the application keeps working.

    python tools/bake_brand.py --dry-run
    python tools/bake_brand.py
"""
import argparse
import json
import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CAPTURES = os.path.join(ROOT, "reference", "captures", "2026-live")
PAGES = os.path.join(ROOT, "pages")
CACHE = os.path.join(PAGES, "cache")

SKIP_DIRS = ("cache", "creator-hub", "creator-hub-old", "creator-hub-root")

FOOTER = re.compile(
    r"(?:©|\\u00[aA]9|&copy;|&#169;|c)\s?(?:\{\w+\}|\d{4}) Roblox Corporation\. "
    r"Roblox, the Roblox logo and Powering Imagination[^\"<\\]*"
)
WORD = re.compile(r"\bRoblox\b(?!\.[A-Za-z_$])")
CAPS = re.compile(r"\bROBLOX\b(?!\.[A-Za-z_$])")

BRAND_HEAD = (
    "<!--rbx-brand-->"
    "<style id=\"rbx-site-css\">li.age-bracket-label>a>section{display:flex;align-items:center;align-self:center}</style>"
    "<link rel=\"icon\" type=\"image/png\" href=\"/brand/favicon.png\">"
    "<link rel=\"apple-touch-icon\" href=\"/brand/icon.png\">"
    "<link rel=\"stylesheet\" href=\"/brand/brand.css\">"
    "<!--/rbx-brand-->"
)
BRAND_RE = re.compile(r"<!--rbx-brand-->.*?<!--/rbx-brand-->", re.S)
ICON_LINK = re.compile(r"<link\b[^>]*\brel=\"(?:shortcut )?(?:apple-touch-)?icon[^\"]*\"[^>]*>", re.I)
RAW = re.compile(r"(<(script|style|textarea|noscript)\b[^>]*>.*?</\2\s*>)", re.I | re.S)
ATTR = re.compile(r"(\b(?:title|alt|placeholder|aria-label)\s*=\s*)([\"'])(.*?)\2", re.I | re.S)
ASSIGN = re.compile(r"Roblox\.Lang(?:Dynamic)?\s*(?:\[[^\]]*\]|\.[A-Za-z0-9_$]+)\s*=\s*")
ESC_PAIR = re.compile(r"(\\\"[A-Za-z][\w]*(?:\.[\w.]+|:[\w]+)\\\"\s*:\s*\\\")((?:[^\\]|\\.)*?)(\\\")")
PAIR = re.compile(r"(\"[A-Za-z][\w]*(?:\.[\w.]+|:[\w]+)\"\s*:\s*\")((?:[^\"\\]|\\.)*)(\")")
AUTHOR = re.compile(r"(\bname=[\"']author[\"'][^>]*?\bcontent=[\"'])Roblox Corporation([\"'])", re.I)
AUTHOR_RSC = re.compile(r"(\\?\"name\\?\"\s*:\s*\\?\"author\\?\"\s*,\s*\\?\"content\\?\"\s*:\s*\\?\")Roblox Corporation(\\?\")")


def rename_words(text):
    text = FOOTER.sub("ryzon.wtf", text)
    text = CAPS.sub("RYZON", text)
    return WORD.sub("Ryzon", text)


def _matching_brace(s, start):
    depth = 0
    i = start
    quote = None
    while i < len(s):
        c = s[i]
        if quote:
            if c == "\\":
                i += 2
                continue
            if c == quote:
                quote = None
            i += 1
            continue
        if c in "\"'`":
            quote = c
        elif c == "{":
            depth += 1
        elif c == "}":
            depth -= 1
            if depth == 0:
                return i
        i += 1
    return -1


def rename_object_values(obj):
    out = []
    i = 0
    n = len(obj)
    while i < n:
        c = obj[i]
        if c not in "\"'":
            out.append(c)
            i += 1
            continue
        quote = c
        j = i + 1
        buf = []
        while j < n:
            ch = obj[j]
            if ch == "\\":
                buf.append(obj[j:j + 2])
                j += 2
                continue
            if ch == quote:
                break
            buf.append(ch)
            j += 1
        content = "".join(buf)
        k = j + 1
        while k < n and obj[k] in " \t\r\n":
            k += 1
        is_key = k < n and obj[k] == ":"
        out.append(quote)
        out.append(content if is_key else rename_words(content))
        out.append(quote)
        i = j + 1
    return "".join(out)


def bake_lang_sources(js):
    out = []
    pos = 0
    changed = 0
    for m in ASSIGN.finditer(js):
        if m.start() < pos:
            continue
        b = js.find("{", m.end())
        if b < 0:
            continue
        e = _matching_brace(js, b)
        if e < 0:
            continue
        obj = js[b:e + 1]
        new = rename_object_values(obj)
        if new != obj:
            out.append(js[pos:b])
            out.append(new)
            pos = e + 1
            changed += 1
    out.append(js[pos:])
    return "".join(out), changed


def bake_script(block):
    m = re.match(r"(<script\b[^>]*>)(.*)(</script\s*>)$", block, re.I | re.S)
    if not m:
        return block
    inner = FOOTER.sub("ryzon.wtf", m.group(2))
    inner, _ = bake_lang_sources(inner)
    inner = ESC_PAIR.sub(lambda x: x.group(1) + rename_words(x.group(2)) + x.group(3), inner)
    inner = PAIR.sub(lambda x: x.group(1) + rename_words(x.group(2)) + x.group(3), inner)
    inner = AUTHOR_RSC.sub(lambda x: x.group(1) + "Ryzon" + x.group(2), inner)
    return m.group(1) + inner + m.group(3)


def rename_attrs(tag):
    tag = ATTR.sub(lambda m: m.group(1) + m.group(2) + rename_words(m.group(3)) + m.group(2), tag)
    return AUTHOR.sub(lambda m: m.group(1) + "Ryzon" + m.group(2), tag)


NO_BRAND_OPEN = re.compile(r"<([a-zA-Z][\w:-]*)\b[^>]*\bdata-no-brand\b[^>]*>", re.I)


def no_brand_spans(markup):
    """Spans of elements marked data-no-brand, nested ones included."""
    spans = []
    pos = 0
    while True:
        m = NO_BRAND_OPEN.search(markup, pos)
        if not m:
            return spans
        tag = re.escape(m.group(1))
        open_re = re.compile(r"<%s\b[^>]*>" % tag, re.I)
        close_re = re.compile(r"</%s\s*>" % tag, re.I)
        depth, i, end = 1, m.end(), -1
        while True:
            nxt_open = open_re.search(markup, i)
            nxt_close = close_re.search(markup, i)
            if not nxt_close:
                break
            if nxt_open and nxt_open.start() < nxt_close.start():
                depth += 1
                i = nxt_open.end()
                continue
            depth -= 1
            if depth == 0:
                end = nxt_close.end()
                break
            i = nxt_close.end()
        if end < 0:
            pos = m.end()
            continue
        spans.append((m.start(), end))
        pos = end


def rename_markup(markup):
    parts = re.split(r"(<[^>]*>)", markup)
    for i, part in enumerate(parts):
        parts[i] = rename_attrs(part) if i % 2 else rename_words(part)
    return "".join(parts)


def bake_markup(markup):
    out, pos = [], 0
    for start, end in no_brand_spans(markup):
        out.append(rename_markup(markup[pos:start]))
        out.append(markup[start:end])
        pos = end
    out.append(rename_markup(markup[pos:]))
    return "".join(out)


def bake_html(html):
    out = []
    pos = 0
    for m in RAW.finditer(html):
        out.append(bake_markup(html[pos:m.start()]))
        out.append(bake_script(m.group(1)) if m.group(2).lower() == "script" else m.group(1))
        pos = m.end()
    out.append(bake_markup(html[pos:]))
    html = "".join(out)
    html = ICON_LINK.sub("", html)
    html = BRAND_RE.sub("", html)
    if "</head>" in html:
        html = html.replace("</head>", BRAND_HEAD + "</head>", 1)
    return html


def read_text(path):
    try:
        with open(path, "rb") as f:
            return f.read().decode("utf-8")
    except UnicodeDecodeError:
        return None


def write_text(path, text):
    with open(path, "wb") as f:
        f.write(text.encode("utf-8"))


def is_text_html(path):
    return path.lower().endswith((".html", ".htm")) and not any(
        os.sep + d + os.sep in path for d in SKIP_DIRS)


def html_files():
    files = []
    for dirpath, dirnames, filenames in os.walk(PAGES):
        dirnames[:] = [d for d in dirnames if d not in SKIP_DIRS]
        for name in filenames:
            if name.lower().endswith((".html", ".htm")):
                files.append(os.path.join(dirpath, name))
    return sorted(files)


def bake_file(path, dry):
    text = read_text(path)
    if text is None:
        return None
    new = bake_html(text)
    if new != text and not dry:
        write_text(path, new)
    return new != text


def bake_manifest(dry):
    path = os.path.join(CAPTURES, "manifest.json")
    if not os.path.exists(path):
        return 0
    man = json.load(open(path, encoding="utf-8"))
    changed = 0
    for meta in man.values():
        if isinstance(meta, dict) and isinstance(meta.get("title"), str):
            new = rename_words(meta["title"])
            if new != meta["title"]:
                meta["title"] = new
                changed += 1
    if changed and not dry:
        with open(path, "w", encoding="utf-8") as f:
            json.dump(man, f, indent=1)
    return changed


def cache_files():
    if not os.path.isdir(CACHE):
        return []
    return sorted(os.path.join(CACHE, n) for n in os.listdir(CACHE) if n.endswith(".bin"))


def bake_cache(path, dry):
    meta = path[:-4] + ".type"
    if not os.path.exists(meta):
        return None
    ctype = read_text(meta) or ""
    if not any(t in ctype for t in ("javascript", "ecmascript", "json")):
        return None
    text = read_text(path)
    if text is None or "Roblox.Lang" not in text:
        return None
    new = FOOTER.sub("ryzon.wtf", text)
    new, n = bake_lang_sources(new)
    if new != text and not dry:
        write_text(path, new)
    return new != text


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--cache-only", action="store_true")
    ap.add_argument("--html-only", action="store_true")
    args = ap.parse_args()

    print("root:", ROOT)
    if not args.cache_only:
        files = []
        if os.path.isdir(CAPTURES):
            for name in sorted(os.listdir(CAPTURES)):
                page = os.path.join(CAPTURES, name, "page.html")
                if os.path.exists(page):
                    files.append(page)
        files += [f for f in html_files() if f not in files]
        changed = sum(1 for f in files if bake_file(f, args.dry_run))
        print(f"html: {changed}/{len(files)} changed")
        print(f"manifest titles: {bake_manifest(args.dry_run)} changed")

    if not args.html_only:
        files = cache_files()
        changed = 0
        scanned = 0
        for f in files:
            r = bake_cache(f, args.dry_run)
            if r is not None:
                scanned += 1
                changed += 1 if r else 0
        print(f"cache: {changed}/{scanned} localization bundles changed (of {len(files)} files)")


if __name__ == "__main__":
    sys.exit(main())
