import sys, re, json, datetime, xml.etree.ElementTree as ET
src, place, out, data = sys.argv[1:5]
code = open(src, encoding='utf-8').read().replace('\r\n', '\n')
def sub(old, new):
    global code
    assert code.count(old) == 1, (old, code.count(old))
    code = code.replace(old, new)
sub('COREGUI = Services.CoreGui or PlayerGui', 'COREGUI = PlayerGui -- a game script may not use CoreGui')
head = '''-- Infinite Yield (github.com/EdgeIY/infiniteyield), for the owner of this game only.
-- Change OWNER to give it to another account. As a game script it has no exploit functions, and
-- what it changes stays on this player's own client.
local OWNER = 51
local localPlayer = game:GetService("Players").LocalPlayer
if localPlayer.UserId ~= OWNER then
	return
end
localPlayer:WaitForChild("PlayerGui")

'''
code = head + code
assert ']]>' not in code
s = open(place, encoding='utf-8', newline='').read()
assert 'IY_LOADED' not in s
m = re.search(r'<Item class="StarterPlayerScripts"[^>]*>\s*<Properties>.*?</Properties>', s, re.S)
assert m and len(re.findall('<Item class="StarterPlayerScripts"', s)) == 1
item = ('<Item class="LocalScript" referent="RBXRYZONINFINITEYIELD"><Properties><string name="Name">InfiniteYield</string>'
        '<bool name="Disabled">false</bool><ProtectedString name="Source"><![CDATA[' + code + ']]></ProtectedString></Properties></Item>')
s = s[:m.end()] + item + s[m.end():]
open(out, 'w', encoding='utf-8', newline='').write(s)
r = ET.parse(out).getroot()
found = [i for i in r.iter('Item') if i.get('referent') == 'RBXRYZONINFINITEYIELD']
assert len(found) == 1
open('iy-final.lua', 'w', encoding='utf-8').write(found[0].find("Properties/ProtectedString").text)
d = json.load(open(data))
assert d['Published'] == 1 and len(d['Versions']) == 1
now = datetime.datetime.utcnow().isoformat() + 'Z'
size = len(s.encode('utf-8'))
d['Published'] = 2
d['Versions'].append({'Number': 2, 'Created': now, 'UserId': 51, 'Bytes': size})
json.dump(d, open('8.new.json', 'w'), indent=2)
print('ok', size)
