"""Rebrands and trims the mirrored Creator Hub bundle under pages/create/assets (idempotent; run after re-mirroring).

Everything here is a fixed edit of the shipped JavaScript, so the hub renders correctly from the first paint:
the left rail keeps only Creations, Analytics and Collaboration, Roblox's own links and glyph are replaced, and the
Share links / Shared With Me entries are removed from the menus.
"""
import glob, re, sys, os

root = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), 'pages', 'create', 'assets')
chunks = glob.glob(os.path.join(root, '*', '_next', 'static', 'chunks', '*.js'))
MAIN = 'location.origin.replace("//create.","//")'
LOGO = 'n.default.createElement("img",{src:"/_h/create-brand/system-mark-white.png",alt:"",style:{width:24,height:24,display:"block"}})'
changed = 0

def sub(s, old, new, count=1, must=False, label=''):
    if old not in s:
        if must: print('MISSING', label or old[:60]); sys.exit(1)
        return s
    return s.replace(old, new, count)

for path in chunks:
    s = open(path, encoding='utf-8').read(); o = s

    # Menus: drop Share links and Shared With Me wherever they are listed.
    s = re.sub(r',\{type:[\w$]+\.f\.SharedExperiences,nameKey:"Label\.SharedExperiences"\}', '', s)
    s = re.sub(r'\{type:[\w$]+\.f\.ShareLink,nameKey:"Label\.ShareLinks"\},', '', s)
    s = s.replace(',{key:"shareLinks",label:g("Heading.ShareLinks"),href:r.shareLinks}]', ']')

    if 'rR=e=>{let{pathname:t,isAuth:r' in s:
        # Left rail: only the items we keep.
        s = sub(s, ',ru=["Home","Creations","Learn","Store","Forum","Updates","MainDivider","Finances","Analytics","Collaboration","Ads","ToolsDivider"]', ',ru=["Creations","Analytics","Collaboration"]', must=True, label='ru')
        s = sub(s, ',rc=["Home","Creations","Analytics","Finances","Ads","MainDivider","Learn","Store","Forum","Updates","Collaboration","ToolsDivider"]', ',rc=["Creations","Analytics","Collaboration"]', must=True, label='rc')
        a = s.index('rR=e=>{let{pathname:t,isAuth:r'); b = s.index('ef=i||a,eh=', a)
        rail = s[a:b]
        # No "All tools" button, no Studio button.
        rail = sub(rail, 'r?n.default.createElement(rx,{enableAnimation:M&&P,compact:_,icon:n.default.createElement(e6.f,{name:"icon-regular-three-dots-horizontal"', 'r?null&&n.default.createElement(rx,{enableAnimation:M&&P,compact:_,icon:n.default.createElement(e6.f,{name:"icon-regular-three-dots-horizontal"', must=True, label='alltools')
        rail = sub(rail, '!J&&n.default.createElement(rx,{enableAnimation:M&&P,compact:_,icon:n.default.createElement(S.f,null)', '!1&&n.default.createElement(rx,{enableAnimation:M&&P,compact:_,icon:n.default.createElement(S.f,null)', must=True, label='studio')
        # The bottom link goes to our own site.
        rail = sub(rail, 'label:K("Label.RobloxWebsite")', 'label:"Ryzon"', must=True, label='sitelabel')
        rail = sub(rail, 'href:et.home', 'href:%s+"/"' % MAIN, must=True, label='sitehref')
        # Roblox glyph -> our mark.
        rail = rail.replace('n.default.createElement(v.f,null)', LOGO)
        s = s[:a] + rail + s[b:]
        # Footer.
        s = sub(s, 'a("Description.CopyrightMessage",{copyrightYear:"".concat((0,tc.O)())})', '"©".concat((0,tc.O)()," Ryzon. All rights reserved.")')
        for page in ('terms', 'privacy', 'accessibility', 'help'):
            s = sub(s, 'path:"https://www.roblox.com/info/%s"' % page, 'path:%s+"/info/%s"' % (MAIN, page))
        s = re.sub(r'aA=\[\{path:"https://x\.com/Roblox".*?,aI\],', 'aA=[],', s)
        s = sub(s, '"https://".concat(tM(d,u),"/my/account")', MAIN + '.concat("/my/account")')

    # Notifications bell.
    s = sub(s, 'return i?n.default.createElement(n.default.Fragment,null,n.default.createElement("div",{className:s.bellButtonContainer}', 'return !1?n.default.createElement(n.default.Fragment,null,n.default.createElement("div",{className:s.bellButtonContainer}')

    if s != o:
        open(path, 'w', encoding='utf-8').write(s); changed += 1
print('patched', changed, 'files')
