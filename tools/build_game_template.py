
"""
Builds the Game details page templates from the newest 2025 raw capture:
  reference/captures/arquivo-2025/game/page.html  (Arquivo.pt raw id_ copy of
  /games/15101393044/PETAL-UPDATE-Dress-To-Impress, 2025-05-02; the newest 2025 capture whose core bundles match the
  2025-06 shell; later ones need a newer React build)
The capture is a signed-out crawler view; the values Roblox's server filled in (ids, name, creator link, favorite guest flag,
private-server settings) become [[RBX:...]] tokens or neutral values; everything else (play button, about tab, stats,
votes, media, badges, servers, recommendations) is drawn by the page's own bundles from the APIs.
Outputs (pages/game/):
  main.tpl.html / head.tpl.html / scripts.tpl.html / legacy-page.tpl.html / templates.tpl.html  (as tools/build_page_template.py)
  votingservice.tpl.html  the www partial /games/votingservice/{placeId} that VotingPanel.js (legacy 'page' bundle) loads,
                      from research/hamblo/votingservice/8967359816.html (archived; identical in all 7 archived copies).
                      The empty class slots after "users-vote " and "icon-like "/"icon-dislike " are where VotingPanel.js
                      puts has-voted / selected; the server fills them for an existing vote.
Run: python3 -I tools/build_game_template.py
"""
import re, pathlib, sys
from bs4 import BeautifulSoup

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / 'tools'))
import build_page_template as common  

SRC = ROOT / 'reference/captures/arquivo-2025/game/page.html'
VOTING = ROOT / 'research/hamblo/votingservice/8967359816.html'
OUT = ROOT / 'pages/game'
PLACE, UNIVERSE = '15101393044', '5203828273'
NAME, SLUG = '[ PETAL UPDATE \U0001F33A] Dress To Impress', 'PETAL-UPDATE-Dress-To-Impress'
CREATOR_ID, CREATOR_NAME = '17264167', 'Dress To Impress Group'


def tok(name):
    return f'[[RBX:{name}]]'


def main():
    common.build('game', str(SRC))
    for f in OUT.glob('ad-*.tpl.html'):
        f.unlink()
    d = SRC.read_text(encoding='utf8')

    
    v = VOTING.read_text(encoding='utf8')
    v = v.replace('data-target-id="8967359816"', 'data-target-id="[[RBX:PLACEID]]"')
    v = re.sub(r'data-total-up-votes="\d+"', 'data-total-up-votes="[[RBX:UP]]"', v)
    v = re.sub(r'data-total-down-votes="\d+"', 'data-total-down-votes="[[RBX:DOWN]]"', v)
    v = re.sub(r'data-register-url="[^"]*"', 'data-register-url="/login?returnUrl=%2Fgames%2Fvotingservice%2F[[RBX:PLACEID]]"', v)
    v = v.replace('data-account-page-url="https://web.roblox.com/my/account?confirmemail=1"', 'data-account-page-url="/my/account?confirmemail=1"')
    v = v.replace('class="users-vote "', 'class="users-vote [[RBX:HASVOTED]]"')
    v = v.replace('class="icon-like "', 'class="icon-like [[RBX:UPSELECTED]]"').replace('class="icon-dislike "', 'class="icon-dislike [[RBX:DOWNSELECTED]]"')
    v = re.sub(r'<span id="vote-up-text" title="\d+" class="vote-text">[^<]*', '<span id="vote-up-text" title="[[RBX:UP]]" class="vote-text">[[RBX:UPTEXT]]', v)
    v = re.sub(r'<span id="vote-down-text" title="\d+" class="vote-text">[^<]*', '<span id="vote-down-text" title="[[RBX:DOWN]]" class="vote-text">[[RBX:DOWNTEXT]]', v)
    assert '8967359816' not in v and 'web.roblox.com' not in v, 'captured values left in voting partial'
    (OUT / 'votingservice.tpl.html').write_text(v, encoding='utf8')

    
    s = BeautifulSoup(d[d.find('<main'):d.find('</main>') + len('</main>')], 'html.parser')
    for c in s.find_all('div', class_='alert-cookie-notice'):
        c.decompose()
    meta = s.find(id='game-detail-meta-data')
    meta['data-page-id'] = tok('PAGEID'); meta['data-place-name'] = tok('NAME')
    
    for k, val in (('data-private-server-price', '0'), ('data-can-create-server', 'False'), ('data-private-server-limit', '0'),
                   ('data-seller-name', ''), ('data-seller-id', '0'), ('data-private-server-product-id', '0')):
        if meta.has_attr(k):
            meta[k] = val
    h1 = s.find('h1', class_='game-name'); h1['title'] = tok('NAME'); h1.string = tok('NAME')
    cr = s.find('div', class_='game-creator')
    a_ = cr.find('a'); a_['href'] = tok('CREATORURL'); a_.string = tok('CREATORLABEL')
    vb = cr.find('span', class_='verified-badge-icon')
    if vb is not None:
        vb['class'] = ['verified-badge-icon', tok('VERIFIEDHIDDEN')]
        if vb.has_attr('data-creatorid'):
            vb['data-creatorid'] = tok('CREATORID')
    fav = s.find(id='toggle-game-favorite'); fav['data-isguest'] = 'False'
    s.find(id='game-favorite-icon')['class'] = ['icon-favorite', tok('FAVORITED')]
    fol = s.find(id='toggle-game-follow')
    if fol is not None:
        fol['data-is-guest'] = 'false'; fol['data-user-id'] = tok('VIEWERID')
    ip = s.find(id='ItemPurchaseAjaxData')
    if ip is not None:
        ip['data-authenticateduser-isnull'] = 'False'; ip['data-user-balance-robux'] = tok('ROBUX'); ip['data-imageurl'] = ''
    out = str(s)
    out = out.replace(f'/games/{PLACE}/{SLUG}', f'/games/{tok("PLACEID")}/{tok("SLUG")}')
    out = out.replace(f'%2Fgames%2F{PLACE}%2F{SLUG}', tok('RETURNURL'))
    out = re.sub(rf'/games/{tok("PLACEID").replace("[", "\\[").replace("]", "\\]")}/{tok("SLUG").replace("[", "\\[").replace("]", "\\]")}\?[^"\']*', f'/games/{tok("PLACEID")}/{tok("SLUG")}', out)
    out = re.sub(rf'(?<![0-9]){UNIVERSE}(?![0-9])', tok('UNIVERSEID'), out)
    out = re.sub(rf'(?<![0-9]){PLACE}(?![0-9])', tok('PLACEID'), out)
    (OUT / 'main.tpl.html').write_text(out, encoding='utf8')
    left = [w for w in (PLACE, UNIVERSE, NAME, SLUG, CREATOR_ID, CREATOR_NAME) if w in out]
    print('game built | leftover captured values:', left)
    print('tokens:', sorted(set(re.findall(r'\[\[RBX:([A-Z]+)\]\]', out))))


if __name__ == '__main__':
    main()
