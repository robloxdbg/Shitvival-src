
"""
Builds the Profile page templates from the newest 2025 raw capture:
  reference/captures/arquivo-2025/profile/page.html  (Arquivo.pt raw id_ copy of /users/5720061387/profile, 2025-05-02;
  the newest 2025 capture whose core bundles match the 2025-06 shell; later ones need a newer React build)
Values Roblox's server filled for the captured user become [[RBX:...]] tokens; everything else is drawn by the page's own
bundles (ProfilePlatform header, Angular profile sections) from the APIs.
Outputs (pages/profile/):
  main.tpl.html        the capture's <main> with tokens
  game-card.tpl        one Creations grid item      (from the same capture)
  game-slide.tpl       one Creations slideshow item (from the same capture)
  fav-section.tpl      the "Favorite Games" section, its list replaced by [[RBX:FAVCARDS]] (server emits it only when
                       the user has favorites, as Roblox did) and fav-card.tpl, one of its cards
  head.tpl.html / scripts.tpl.html / legacy-page.tpl.html / templates.tpl.html   as tools/build_page_template.py
  base.tpl.html        empty (the 2024 build needed older StyleGuide builds; the 2025 page matches the 2025 shell)
Nothing is written by hand except the block marked RECONSTRUCTED.
Run: python3 -I tools/build_profile_template.py
"""
import re, pathlib, sys
from bs4 import BeautifulSoup

ROOT = pathlib.Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / 'tools'))
import build_page_template as common  

SRC = ROOT / 'reference/captures/arquivo-2025/profile/page.html'
OUT = ROOT / 'pages/profile'
CAPTURED_ID, CAPTURED_NAME = '5720061387', 'Spideyfan31214lol'


def tok(name):
    return f'[[RBX:{name}]]'


def main():
    common.build('profile', str(SRC))  
    for f in ('game-card.tpl', 'game-slide.tpl', 'fav-card.tpl', 'fav-section.tpl'):
        (OUT / f).unlink(missing_ok=True)
    (OUT / 'base.tpl.html').write_text('\n', encoding='utf8')
    d = SRC.read_text(encoding='utf8')
    s = BeautifulSoup(d[d.find('<main'):d.find('</main>') + len('</main>')], 'html.parser')
    for c in s.find_all('div', class_='alert-cookie-notice'):
        c.decompose()

    def game_links(el):
        for a in el.find_all('a', href=True):
            if '/games/' in a['href']:
                a['href'] = '/games/' + tok('PLACEID')

    
    grid = s.find('ul', class_='game-cards', attrs={'horizontal-scroll-bar': True})
    card = grid.find('div', class_='game-container')
    card['data-index'] = tok('INDEX'); card['ng-class'] = "{'shown': " + tok('INDEX') + " < visibleItems}"
    game_links(card)
    img = card.find('img', class_='game-card-thumb'); img['alt'] = tok('NAME'); img['src'] = ''; img['thumbnail'] = tok('THUMBJSON')
    nm = card.find(class_='game-card-name'); nm.string = tok('NAME'); nm['title'] = tok('NAME')
    vp = card.find(class_='vote-percentage-label'); vp.string = tok('VOTEPCT'); vp['class'] = ['info-label', 'vote-percentage-label', tok('VOTEHIDDEN')]
    card.find(class_='no-vote')['class'] = ['info-label', 'no-vote', tok('NOVOTEHIDDEN')]
    pc = card.find(class_='playing-counts-label'); pc.string = tok('PLAYING'); pc['title'] = tok('PLAYING')
    (OUT / 'game-card.tpl').write_text(str(card), encoding='utf8')
    grid.clear(); grid.append(tok('GAMECARDS'))

    slides = s.find('ul', class_='slide-items-container')
    first = slides.find('li', class_='switcher-item')
    first['class'] = ['switcher-item', 'slide-item-container', tok('ACTIVE')]
    first['ng-class'] = "{'active': switcher.games.currPage == " + tok('INDEX') + "}"; first['data-index'] = tok('INDEX')
    game_links(first)
    si = first.find('img', class_='slide-item-image')
    si['src'] = ''; si['data-src'] = ''; si['data-emblem-id'] = tok('PLACEID'); si['thumbnail'] = tok('THUMBJSON')
    first.find(class_='slide-item-name').string = tok('NAME')
    first.find(class_='slide-item-description').string = tok('DESCRIPTION')
    first.find(class_='slide-item-members-count').string = tok('PLAYING')
    first.find(class_='slide-item-my-rank').string = tok('VISITS')
    (OUT / 'game-slide.tpl').write_text(str(first), encoding='utf8')
    slides.clear(); slides.append(tok('GAMESLIDES'))
    lm = s.find('a', class_='load-more-button')
    if lm is not None and lm.has_attr('ng-show'):
        lm['ng-show'] = tok('GAMECOUNT') + ' > 6 * NumberOfVisibleRows'

    
    fav = s.find('div', class_='favorite-games-container')
    fcard = fav.find('li', class_='game-card')
    game_links(fcard)
    fi = fcard.find('img', class_='game-card-thumb'); fi['alt'] = tok('NAME'); fi['src'] = ''; fi['thumbnail'] = tok('THUMBJSON')
    fn = fcard.find(class_='game-card-name'); fn.string = tok('NAME'); fn['title'] = tok('NAME')
    fvp = fcard.find(class_='vote-percentage-label'); fvp.string = tok('VOTEPCT'); fvp['class'] = ['info-label', 'vote-percentage-label', tok('VOTEHIDDEN')]
    fcard.find(class_='no-vote')['class'] = ['info-label', 'no-vote', tok('NOVOTEHIDDEN')]
    fpc = fcard.find(class_='playing-counts-label'); fpc.string = tok('PLAYING'); fpc['title'] = tok('PLAYING')
    (OUT / 'fav-card.tpl').write_text(str(fcard), encoding='utf8')
    fav.find('ul', class_='game-cards').clear()
    fav.find('ul', class_='game-cards').append(tok('FAVCARDS'))
    (OUT / 'fav-section.tpl').write_text(re.sub(rf'(?<![0-9]){CAPTURED_ID}(?![0-9])', tok('USERID'), str(fav)), encoding='utf8')
    fav.replace_with(tok('FAVSECTION'))

    
    hd = s.find(attrs={'data-profileuserid': True})
    hd['data-mayimpersonate'] = 'false'
    for sc in s.find_all('script'):
        if sc.string and 'Roblox.ProfileHeaderData' in sc.string:
            sc.string = re.sub(r'Roblox\.ProfileHeaderData = \{.*?\};', 'Roblox.ProfileHeaderData = ' + tok('HEADERDATAJSON') + ';', sc.string, flags=re.S)

    
    
    about = s.find('div', class_='profile-about')
    about.find('div', class_='section-content', recursive=False).append(tok('DESCRIPTION'))

    
    
    
    s.find(id='profile-current-wearing-avatar').insert_after(tok('FRIENDSCAROUSEL'))

    out = str(s)
    out = re.sub(r'https://www\.roblox\.com/report-abuse/\?targetId=' + CAPTURED_ID + r'&amp;submitterId=0', '/report-abuse/?targetId=' + tok('USERID') + '&amp;submitterId=' + tok('VIEWERID'), out)
    out = out.replace(f'>{CAPTURED_NAME} has no creations.<', '>' + tok('USERNAME') + ' has no creations.<')
    out = re.sub(rf'(?<![0-9]){CAPTURED_ID}(?![0-9])', tok('USERID'), out)
    (OUT / 'main.tpl.html').write_text(out, encoding='utf8')
    left = [w for w in (CAPTURED_ID, CAPTURED_NAME) if w in out]
    print('profile built | leftover captured values:', left)
    print('tokens:', sorted(set(re.findall(r'\[\[RBX:([A-Z]+)\]\]', out))))


if __name__ == '__main__':
    main()
