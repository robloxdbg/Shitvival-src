
"""Builds the 2025 Avatar Editor page (pages/avatar/*.tpl.html + a patched Avatar bundle).

No 2025 capture of /my/avatar exists in any reachable archive (see research/avatar-2025/SOURCE.md). Roblox's web avatar
editor is still the same React app ("Avatar" bundle, mounted on #avatar-web-app), so the page runs Roblox's own current
bundle, downloaded unchanged into research/avatar-2025/live-bundles/, with ONE change: its category menu table (the
array literal that starts `[{label:"Heading.Recent",name:"Recent"`) is replaced by the 2025 menu set.

2025 menus (evidence in research/avatar-2025/SOURCE.md):
  tab order          Recent, Characters, Clothing, Accessories, Head & Body, Animations   (user's 2025 reference image)
  Head & Body        Style, Skin Tone, Hair, Classic Heads, Classic Faces, Torso, Left Arms, Right Arms, Left Legs,
                     Right Legs, Scale                                                      (user's 2025 reference image)
  Characters         Purchased, Creations                                                  (Roblox wiki, 2024-2025)
  Clothing/Accessories/Animations   copied verbatim from the current table (no 2026-only entries in them)
  removed (2026-only) Makeup, Backgrounds, Expired, the "Avatars" tab name
  Recent submenu     RECONSTRUCTED: All, Accessories, Clothing, Body Parts, Animations, Characters (the 2021 set, with
                     Outfits shown as Characters as the current table does); not seen in a 2025 source.
Labels are Roblox's own translation keys (Feature.Avatar still ships Label.HeadBody "Head & Body", Label.Style,
Label.ClassicHeads, Label.ClassicFaces, Heading.Characters).
"""
import glob, hashlib, os, re, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RES = os.path.join(ROOT, 'research', 'avatar-2025')
OUT = os.path.join(ROOT, 'pages', 'avatar')
ARCH = os.path.join(ROOT, 'pages', 'archived-static', 'js')

def array_at(s, i):
    d = 0
    for k in range(i, len(s)):
        c = s[k]
        if c == '[': d += 1
        elif c == ']':
            d -= 1
            if d == 0: return k + 1
    raise SystemExit('unbalanced')

def top_objects(arr):
    out, d, st = [], 0, None
    for k, c in enumerate(arr):
        if c == '{':
            if d == 0: st = k
            d += 1
        elif c == '}':
            d -= 1
            if d == 0: out.append(arr[st:k + 1])
    return out

def tab(objs, name, label=None):
    for o in objs:
        if re.match(r'\{label:"[^"]+",(labelShort:"[^"]+",)?name:"%s"' % re.escape(name), o):
            return o
    raise SystemExit('tab not found: ' + name)

def asset(sub, n): return '{itemType:"Asset",itemSubType:%d}' % n

def main():
    src = glob.glob(os.path.join(RES, 'live-bundles', '*-Avatar.js'))[0]
    s = open(src, encoding='utf-8').read()
    i = s.find('[{label:"Heading.Recent",name:"Recent"')
    if i < 0: raise SystemExit('menu table not found in ' + src)
    j = array_at(s, i)
    objs = top_objects(s[i + 1:j - 1])

    recent = ('{label:"Heading.Recent",name:"Recent",subCategoryMenu:['
        '{name:"All",label:"Heading.All",avatarInventoryRequest:{sortOption:2,category:void 0,itemCategories:void 0}},'
        '{name:"Accessories",label:"Heading.Accessories",avatarInventoryRequest:{sortOption:"recentEquipped",category:"accessory",itemCategories:void 0}},'
        '{name:"Clothing",label:"Heading.Clothing",avatarInventoryRequest:{sortOption:"recentEquipped",category:"clothing",itemCategories:void 0}},'
        '{name:"BodyParts",label:"Heading.BodyParts",avatarInventoryRequest:{sortOption:"recentEquipped",category:"bodyPart",itemCategories:void 0,subTypeBlacklist:[76,77,79]}},'
        '{name:"AvatarAnimations",label:"Heading.Animations",avatarInventoryRequest:{sortOption:"recentEquipped",category:"animation",itemCategories:void 0,subTypeBlacklist:[49,56,78]}},'
        '{name:"Outfits",label:"Heading.Characters",avatarInventoryRequest:{sortOption:"recentEquipped",category:void 0,itemCategories:[{itemType:"Outfit",itemSubType:1}]}}'
        '],avatarInventoryRequest:{sortOption:2,category:void 0,itemCategories:void 0}}')
    characters = ('{label:"Heading.Characters",name:"Outfits",tabType:"Costumes",subCategoryMenu:['
        '{name:"PresetCostumes",label:"Label.Purchased",fullLabel:"Label.Purchased",bundleRecommendationType:1,avatarInventoryRequest:{sortOption:1,category:void 0,itemCategories:[{itemType:"Outfit",itemSubType:1}]}},'
        '{name:"MyCostumes",label:"Label.Creations",fullLabel:"Label.Creations",avatarInventoryRequest:{sortOption:1,category:void 0,itemCategories:[{itemType:"Outfit",itemSubType:3}]}}'
        '],visible:!0,avatarInventoryRequest:{sortOption:1,category:void 0,itemCategories:[{itemType:"Outfit",itemSubType:1},{itemType:"Outfit",itemSubType:3}]}}')
    body = tab(objs, 'Body')
    m = re.search(r'subCategoryMenu:\[', body); k = array_at(body, m.end() - 1)
    subs = {re.match(r'\{name:"([^"]+)"', o).group(1): o for o in top_objects(body[m.end():k - 1])}
    style = subs['DynamicHeads'].replace('label:"Label.Heads",fullLabel:"Label.Heads"', 'label:"Label.Style",fullLabel:"Label.Style"')
    classic_heads = '{name:"Heads",label:"Label.ClassicHeads",fullLabel:"Label.ClassicHeads",assetType:"Head",avatarInventoryRequest:{sortOption:1,category:void 0,itemCategories:[%s]}}' % asset(0, 17)
    classic_faces = '{name:"Faces",label:"Label.ClassicFaces",fullLabel:"Label.ClassicFaces",assetType:"Face",avatarInventoryRequest:{sortOption:1,category:void 0,itemCategories:[%s]}}' % asset(0, 18)
    order = [style, subs['BodyColors'], subs['Hair'], classic_heads, classic_faces] + [subs[n] for n in ('Torso', 'LeftArms', 'RightArms', 'LeftLegs', 'RightLegs', 'Scale')]
    headbody = body[:m.end()].replace('label:"Heading.Body",labelShort:"Heading.Body"', 'label:"Label.HeadBody",labelShort:"Label.HeadBody"') + ','.join(order) + body[k - 1:]
    table = '[' + ','.join([recent, characters, tab(objs, 'Clothing'), tab(objs, 'Accessories'), headbody, tab(objs, 'AvatarAnimations')]) + ']'

    patched = s[:i] + table + s[j:]
    
    assert patched.count('rI()("rbx-tab","seven-tab",') == 1
    patched = patched.replace('rI()("rbx-tab","seven-tab",', 'rI()("rbx-tab","six-tab",')
    data = patched.encode('utf-8')
    name = hashlib.sha256(data).hexdigest() + '-Avatar2025.js'
    os.makedirs(ARCH, exist_ok=True); os.makedirs(OUT, exist_ok=True)
    for old in glob.glob(os.path.join(ARCH, '*-Avatar2025.js')):
        if not old.endswith(name): os.remove(old)
    open(os.path.join(ARCH, name), 'wb').write(data)
    open(os.path.join(RES, 'tabs-config-2025.js'), 'w').write(table)

    import current_runtime_page as crp
    url = lambda n, ext: next(u for u in open(os.path.join(RES, 'live-bundles', 'bundle-urls.txt')).read().split() if u.endswith('-' + n + '.' + ext))
    
    
    crp.build('avatar', RES, 'avatar-web-app', ['AvatarUpsell', 'Avatar'],
              [('AvatarUpsell', url('AvatarUpsell', 'js')), ('AvatarAccoutrementRules', url('AvatarAccoutrementRules', 'js')),
               ('Avatar', 'https://js.rbxcdn.com/' + name)],  
              extra_css='#avatar-web-app .avatar-editor-header .foundation-web-button.bg-action-emphasis,#avatar-web-app .toggle-three-dee{background-color:#fff;color:#272930}')
    print('wrote', name, len(table), 'byte menu table')

if __name__ == '__main__':
    main()
