"""產生自行撰寫的虛構課程；不下載或複製原站內容。需要 reportlab。"""
from pathlib import Path
from html import escape
import re
from reportlab.pdfgen import canvas

ROOT = Path(__file__).resolve().parents[1]
FIX = ROOT / 'tests/fixtures/source-site'
SUP = ROOT / 'tests/EnglishNews.Api.Tests/Samples/sync-origin'
LESSONS = [
    ('261210', 'cloudberry-garden', 'Cloudberry opens a rooftop garden', True),
    ('261207', 'clockwork-fox', 'A clockwork fox explores a secret bakery', False),
    ('261203', 'moonlit-kites', 'Moonlit kites deliver warm letters', True),
    ('261130', 'velvet-bridge', 'Velvet Bridge hosts a lantern picnic', False),
    ('261126', 'pocket-orchard', 'A pocket orchard grows brass pears', True),
    ('261123', 'copper-bells', 'Copper bells guide wandering clouds', False),
    ('261119', 'paper-boat-6', 'Paper Boat 6 visits a sleeping lake', True),
    ('261116', 'marble-library', 'Marble Library lends invisible maps', False),
    ('261112', 'sunflower-tram', 'A sunflower tram carries sleepy bees', True),
    ('261109', 'starlight-soup', 'Starlight soup warms a winter market', False),
]

# 每段十格，文字與答案分開保存，HTML 保留 JCloze 的 GapSpan 與 I 陣列契約。
GARDEN = [
    ('A rooftop greenhouse has been ', 'called', ' Cloudberry by a warm town journal. '),
    ('Its roof ', 'covered', ' a tower of oak seed boxes. '),
    ('The keeper ', 'is', ' a retired balloon pilot. '),
    ('Mira ', 'lent', ' every visitor a blue watering can. '),
    ('Her assistant ', 'was', ' a cheerful brass beetle. '),
    ('The beetle ', 'whispered', ': "Please water the moonflowers before breakfast." '),
    ('A visitor ', 'helped', ' the beetle carry a heavy basket. '),
    ('Their helpers ', 'win', ' a reward token whenever the last seed wakes. '),
    ('The garden ', 'contained', ' a small pond for paper fish. '),
    ('A glass ladder ', 'was', ' the only way to reach the pond.'),
    ('The local messenger ', 'came', ' with a pot of violet soup. '),
    ('The youngest musician ', 'was', ' a frog with a brass flute. '),
    ('A patient dragon ', 'measured', ' the weight of each pumpkin. '),
    ('The eleven keepers of seeds ', 'were', ' oak birds on the fence. '),
    ('A senior gardener ', 'spoke', ' to the birds about frost. '),
    ('The birds ', 'would', ' hold a meeting under the apple tree. '),
    ('Their plans ', 'lead', ' the parade around the pond. '),
    ('Some painted rainbows ', 'make', ' the wet leaves sparkle at dawn. '),
    ('The keeper ', 'added', ' a warm blanket to each seed box. '),
    ('Her next experiment will ', 'shape', ' a new kind of rooftop harvest.'),
]
FOX = [
    ('A clockwork fox has ', 'uncovered', ' a hidden tunnel beneath the town bakery. '),
    ('Its friends are ', 'preparing', ' for a journey after lunch. '),
    ('The baker ', 'woke', ' a sleepy flour sprite. '),
    ('They ', 'found', ' a staircase made of cinnamon. '),
    ('A mouse was ', 'considering', ' a ride on the copper handrail. '),
    ('The tunnel ', 'was', ' wide enough for a rolling pin. '),
    ('The fox ', 'sorted', ' each doorway by the smell of toast. '),
    ('If the lights ', 'continue', ', the small explorers can follow the sparks. '),
    ('They might ', 'overtake', ' the slow pastry cart before sunset. '),
    ('A much ', 'sought', '-after recipe waited in a walnut chest.'),
    ('The polished lid ', 'reflects', ' the glow of a candle. '),
    ('Its strange pattern ', 'attracted', ' a cloud of sugar moths. '),
    ('The kitchen was ', 'becoming', ' a station for travelling sprites. '),
    ('The fox was ', 'becoming', ' rather hungry after the climb. '),
    ('It ', 'decided', ' to knock on a door shaped like a pear. '),
    ('The owner would ', 'learn', ' a new tune from the fox. '),
    ('The two friends ', 'want', ' to bake a musical loaf. '),
    ('There will ', 'be', ' a festival at the end of the tunnel. '),
    ('The guests can ', 'do', ' a small dance before choosing their next destinations. '),
    ('The baker ', 'viewed', ' the adventure as the beginning of a delicious friendship. A journal described the destination as a delicious discovery.'),
]
HINTS = [
    'call cover be lend be whisper help win contain be come be measure be speak will lead make add shape'.split(),
    'uncover prepare wake find consider be sort continue overtake seek reflect attract become become decide learn want be do view'.split(),
]
WORDS = [
    'journal messenger harvest reward meeting contained musician measured senior plans painted shape'.split() + ['keepers of seeds', 'covered'],
    'uncovered preparing woke found considering sorted sought reflects attracted becoming decided journal festival destination'.split(),
]
MEANINGS = [
    ['A small publication read by the villagers.', 'A visitor who helps look after town affairs.', 'The way the garden shares its supplies.', 'A token awarded for waking a seed.', 'A vote held by the oak birds.', 'Contained as one part of the garden.', 'A performer who plays for the guests.', 'Made a rough calculation of weight.', 'Responsible for directing garden work.', 'Choices made before the parade.', 'Built by the keeper rather than grown.', 'Describe the character of something new.', 'The oak birds who look after the seeds.', 'Covered the highest part of the tower.'],
    ['Made the secret tunnel visible.', 'Choosing one journey over another.', 'Asked the sprite for information.', 'Found something while exploring.', 'Thinking carefully about a possible ride.', 'Put the doorways into an order.', 'Wanted by the curious explorers.', 'Sends candlelight back from its surface.', 'Drew the moths closer to the chest.', 'Changing into a different kind of place.', 'Chose what to do at the pear door.', 'A booklet describing the adventures below the bakery.', 'A gathering with food and dancing.', 'The place a traveller hopes to reach.'],
]
DICTATION = [
    ['A rooftop greenhouse was described in the town journal.', 'The beetle carried a blue watering can.', 'Mira counted seven sleepy seeds.', 'A brass ladder reached the cloud.', 'Paper fish rested in the pond.', 'The frog played a brass flute.', 'Wooden birds watched the parade.', 'A dragon weighed the pumpkins.', 'The moonflowers opened after breakfast.', 'A warm blanket covered every seed box.'],
    ['The clockwork fox found a secret tunnel.', 'A flour sprite guarded the door.', 'The stairs smelled of cinnamon.', 'A mouse climbed the copper handrail.', 'The pastry cart rolled very slowly.', 'A recipe waited inside the chest.', 'Sugar moths followed the candle.', 'The fox knocked on the pear door.', 'Two friends baked a musical loaf.', 'The guests danced on the floury floor.'],
]
QUESTIONS = [
    'Which seed would you plant if you lived on a cloud?', 'How could a beetle carry a watering can?',
    'Where should Mira put the glass ladder?', 'What tune would suit a brass flute?',
    'Why might a dragon enjoy gardening?', 'Who would feed the paper fish?',
    'When should the moonflowers open?', 'Would you invite a frog to lunch?',
    'How many pumpkins could a balloon lift?', 'What could oak birds discuss?',
    'Which colour would you paint the greenhouse?', 'Could a blanket help a seed sleep?',
    'What would you grow beside the pond?', 'How would you reach a rooftop roof?',
    'Where could the keeper store the soup?', 'Would a rainbow make a useful bridge?',
    'What might the next experiment find?', 'Who could lead the rooftop parade?',
    'How would you keep the ladder steady?', 'Which guest would you ask to return?',
]
ARTICLE_ITEMS = [
    [('Mira watches ', 'the', ' moon. '), ('A beetle carries ', 'a', ' basket. '), ('They cross ', 'the', ' bridge. '),
     ('Mira finds ', 'an', ' umbrella. '), ('', 'The', ' roof shines. ')] +
    [('Our keeper chooses ', word, f' {noun}. ') for word,noun in [('a','blanket'),('an','apple'),('the','pond'),('a','flute'),('the','ladder'),('an','apron'),('a','seed'),('the','gate'),('an','orange'),('a','cloud'),('the','roof'),('a','bell')]],
    [('', 'A', ' fox visits the bakery. '), ('', 'The', ' baker waves. '), ('The fox carries ', 'an', ' envelope. '), ('It opens ', 'the', ' door. ')] +
    [('Our baker chooses ', word, f' {noun}. ') for word,noun in [('a','spoon'),('an','apron'),('the','oven'),('an','apple'),('a','tray'),('the','loaf'),('a','pear'),('an','orange'),('the','cart'),('a','bowl'),('an','umbrella')]],
]
PREPOSITION_OPTIONS = ['above','behind','beside','in','on','under','with']
PREPOSITION_ITEMS = [
    [('Mira rests ', 'on', ' a roof. '), ('The beetle works ', 'with', ' a helper. '), ('A frog waits ', 'under', ' the ladder. ')] +
    [('The lantern stays ', word, f' {noun}. ') for word,noun in [('above','the pond'),('beside','the gate'),('behind','the blanket'),('in','a box'),('on','the roof'),('under','a leaf'),('beside','the basket'),('behind','the flute'),('with','our keeper'),('above','the town'),('in','the garden'),('under','the bench'),('on','the shelf'),('beside','the bell')]],
    [('A fox waits ', word, f' {noun}. ') for word,noun in [('behind','the bakery'),('beside','the baker'),('under','the stairs'),('with','a mouse'),('above','the tunnel'),('on','a cart'),('in','the kitchen'),('beside','the oven'),('with','a sprite'),('under','the table'),('behind','the flour'),('above','the chest'),('in','the pantry'),('on','a stool'),('beside','the door')]],
]
JUMBLE_SENTENCES = [
    ['Mira grows warm moonflowers above the town.', 'The beetle carries warm water for Mira.',
     'Paper fish sleep beneath a blue leaf.', 'A brass frog sings beside the pond.',
     'The garden welcomes travellers with violet soup.', 'A patient dragon measures the round pumpkins.',
     'The seed keepers gather beside the ladder.', 'The birds watch the clouds above the garden.',
     'Mira wraps each seed box before sunset.', 'Tomorrow the moonflowers will welcome a new guest.'],
    ['More and more clockwork foxes are walking home.'] + DICTATION[1][1:],
]

def grammar_pages(title, index):
    pages = {}
    for suffix,items,options in [('articles',ARTICLE_ITEMS[index], ['a','an','the'] if index==0 else ['A','An','The']), ('prepositions',PREPOSITION_ITEMS[index],PREPOSITION_OPTIONS)]:
        html = cloze(title,items,' '.join(options))
        for i in range(len(items)):
            select = '<select id="Gap'+str(i)+'"><option value="">&#160;</option>'+''.join(f'<option value="{x}">{x}</option>' for x in options)+'</select>'
            html=html.replace(f'<input id="Gap{i}">',select)
        pages[suffix]=html
    items=[]
    for i,sentence in enumerate(JUMBLE_SENTENCES[index]):
        words=sentence[:-1].split()[::-1]
        if index==0 and i==0: words=['above','moonflowers','grows','warm','the','town','Mira']
        if index==0 and i==2: words=['a','beneath','blue','fish','leaf','Paper','sleep']
        if index==0 and i==7: words=['clouds','above','watch','the','the','The','birds','garden']
        if index==1 and i==0: words=['more','and','more','clockwork','foxes','are','walking','home']
        items.append((f'{i+1}. '+ ' '.join(words)+' . ',sentence,'<br>'))
    pages['jumble']=cloze(title,items).replace('&lt;br&gt;','<br>')
    return pages
SYNONYMS = [
    [('called','christened'),('covered','capped'),('cheerful','happy'),('heavy','weighty'),('small','compact'),('youngest','least old'),('patient','calm'),('spoke','talked'),('sparkle','shine'),('warm','cosy')],
    [('uncovered','exposed'),('preparing','planning'),('sleepy','tired'),('found','located'),('wide','broad'),('sorted','ordered'),('slow','unhurried'),('glow','light'),('strange','unusual'),('delicious','tasty')],
]
QUIZZES = [
    [('What is the greenhouse called?', ['Cloudberry','Inkbridge','Silvermoon','Bluebell']),
     ('What did the roof stand above?', ['oak seed boxes','a bakery','a fountain','a market']),
     ('What was the keeper before retiring?', ['a balloon pilot','a baker','a swimmer','a dancer']),
     ('What colour were the watering cans?', ['blue','red','gold','green']),
     ('What was the assistant made of?', ['brass','glass','paper','wool']),
     ('When should the flowers be watered?', ['before breakfast','at noon','after dinner','at midnight']),
     ('What lived in the pond?', ['paper fish','brass mice','blue clouds','glass birds']),
     ('What did the messenger carry?', ['violet soup','a red kite','a bell','a stone']),
     ('What did the dragon weigh?', ['pumpkins','letters','clouds','shoes']),
     ('What covered the seed boxes?', ['warm blankets','paper maps','silk hats','glass plates'])],
    [('Where was the tunnel?', ['beneath the bakery','inside a tree','above the lake','beside a tower']),
     ('Who answered the baker?', ['a flour sprite','a oak bird','a dragon','a gardener']),
     ('What were the stairs made of?', ['cinnamon','glass','paper','brass']),
     ('What was on the handrail?', ['a mouse','a fish','a cloud','a frog']),
     ('What did the fox smell?', ['toast','soup','roses','rain']),
     ('What travelled slowly?', ['a pastry cart','a balloon','a train','a boat']),
     ('What was in the chest?', ['a recipe','a flute','a blanket','a lamp']),
     ('What followed the candle?', ['sugar moths','paper fish','brass birds','brass frogs']),
     ('What shape was the door?', ['a pear','a star','a moon','a leaf']),
     ('What did the friends bake?', ['a musical loaf','a paper boat','a blue box','a glass ladder'])],
]

def main_exercises(index):
    items = GARDEN if index == 0 else FOX
    false = 'The greenhouse floats beneath the ocean.' if index == 0 else 'The clockwork fox lives above the moon.'
    statements = [false, ''.join(items[0]), ''.join(items[1]), 'The story takes place on Mars.', ''.join(items[2]), 'Every visitor is invisible.', ''.join(items[3]), 'The adventure ends inside a volcano.']
    section = '<section id="before-reading-listening"><div class="content-container"><h4>TRUE / FALSE</h4><ol>' + ''.join(f'<li>{escape(s.strip())}<strong> T / F</strong></li>' for s in statements) + '</ol></div>'
    for heading,left,right in [
        ('SYNONYM MATCH',[a for a,b in SYNONYMS[index]],[b for a,b in SYNONYMS[index]]),
        ('PHRASE MATCH',[a.strip() for a,b,c in items[:10]],[(b+c).strip() for a,b,c in items[:10]]),
    ]:
        section += f'<div class="content-container"><h4>{heading}</h4></div><div class="content-container col-2-1"><ol>'
        section += ''.join(f'<li><strong>{escape(x)}</strong></li>' if heading=='SYNONYM MATCH' else f'<li>{escape(x)} </li>' for x in left)
        section += '</ol></div><div class="content-container col-2-2"><ol>'+''.join(f'<li>{escape(x)}</li>' for x in right)+'</ol></div>'
    section += '</section><section id="listening-guess-the-answers"><div class="content-container"><p>'
    for i,(a,b,c) in enumerate(items[:10]):
        options=['a purple umbrella','an empty bottle','a glass button',(b+c).strip()]
        section += f'{i+1}) {escape(a.strip())} ______<br>' + ''.join(f'{chr(97+j)}. {escape(o)}<br>' for j,o in enumerate(options))
    section+='</p></div></section><section id="listening-fill-gaps">'
    pos=0
    for para in [items[:10],items[10:]]:
        section+='<p>'
        for i,(a,b,c) in enumerate(para):
            value=f'({pos+1}) ________________' if i<6 else b
            if i<6:pos+=1
            section+=escape(a+value+c)
        section+='</p>'
    section+='</section><section id="multiple-choice-quiz"><div class="content-container"><p>'
    quizkey=[1,2,3,1,0,0,3,2,3,1]
    for i,(wake,options) in enumerate(QUIZZES[index]):
        options=options.copy();options[0],options[quizkey[i]]=options[quizkey[i]],options[0]
        if i==9:section+='</p>' # 第十題位於 p 外，仍須被解析。
        section+=f'{i+1}) {wake}<br>'+''.join(f'{chr(97+j)}) {o}<br>' for j,o in enumerate(options))
    return section+'</div></section>'

def write(path, text):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text + '\n', encoding='utf-8', newline='\n')

def page(title, body, image=None):
    meta = f'<meta property="og:image" content="https://breakingnewsenglish.com/{image}">' if image else ''
    return f'<!DOCTYPE html>\n<html lang="en"><head><meta charset="utf-8"><title>{escape(title)}</title>{meta}</head><body>{body}</body></html>'

def gap(i):
    return f'<span class="GapSpan" id="GapSpan{i}"><input id="Gap{i}"></span>'

def js(value):
    # Unicode 跳脫與單引號跳脫都是解析器的輸入契約。
    return ''.join(f'\\u{ord(c):04x}' for c in value)

def cloze(title, items, hints='', audio=''):
    body = ''.join(escape(before) + gap(i) + escape(after) for i, (before, answer, after) in enumerate(items))
    answers = '\n'.join(f"I[{i}][1][0][0] = '{js(answer)}';" for i, (_, answer, _) in enumerate(items))
    return page(title, f'<div id="Instructions">{hints}</div><div class="ClozeBody">{body}</div>{audio}<script>var I = [];\n{answers}</script>')

def reading(items):
    return [''.join(a+b+c for a,b,c in items[:10]).strip(), ''.join(a+b+c for a,b,c in items[10:]).strip()]

def paragraphs(level, n):
    if n == 0:
        return ['Cloudberry is a garden above the town. Mira grows beans in small blue boxes. A beetle brings water every morning. The town messenger reads a journal. The roof is made of glass. A friendly frog sings beside the pond. The children bring their lunch in baskets.', 'The wind moves the garden very slowly. Paper fish sleep under the leaves. Wooden birds sit on the fence and watch. At night the keeper puts blankets on the boxes. Everyone hopes the warm seeds will wake up soon.']
    if n in (1,2):
        return [f'Cloudberry floats above the town on a quiet morning. Mira keeps a garden on its roof. The beetle brings a watering can to every seed box. A frog sings beside the pond. ' + ('Its gentle tune helps everyone work.' if n == 2 else 'The children listen carefully.'), 'A rainbow shines across the glass roof. The visitors carry soup up a ladder. They share lunch with the keeper and the beetle. Before sunset, Mira covers the seed boxes with blankets. Tomorrow they will look for new leaves. The keepers of seeds cover each box with a paper flag.']
    if level == 1 and n in (4,5):
        return [f'A clockwork fox is exploring a tunnel below the bakery. A flour sprite shows it a cinnamon staircase. The fox follows a cart towards a glowing door. ' + ('The door has a handle shaped like a warm pear. The sprite is sorting the doors by their scent.' if n == 5 else 'It found a basket of fresh bread.'), 'The baker invites the fox to a festival. Together they make a loaf that sings when it is warm. The guests dance on the floury floor and share the bread. They promise to meet again next winter.']
    return reading(GARDEN if level == 0 else FOX)

def listening_page(title, stem, level, main, levels):
    """聽力頁：結構與原站相同（標題、副標題、每個語速一個 <audio controls>、ogg 備援、其他難度連結）。

    主課程頁（Level 3／6，-l.html）有 6 個音檔：中速分英國與北美口音；其他難度（-0l.html 等）只有 5 個，中速只有一種。
    """
    if level == main:
        tracks = [('Slowest', '-ss'), ('Slower', '-s'), ('Medium (British English)', ''), ('Medium (N. American English)', '-a'), ('Faster', '-f'), ('Fastest', '-ff')]
    else:
        tracks = [('Slowest', f'-{level}ss'), ('Slower', f'-{level}s'), ('Medium', f'-{level}'), ('Faster', f'-{level}f'), ('Fastest', f'-{level}ff')]
    players = '\n'.join(
        f'<p class="ExerciseSubtitle"><strong>{label}</strong></p>\n<div class="audio">\n<audio controls>\n'
        f'<source src="{stem}{suffix}.mp3" type="audio/mp3">\n<source src="../pages/ogg.ogg" type="audio/ogg">\n\n</audio>\n</div>\n'
        for label, suffix in tracks)
    links = '&nbsp;&nbsp;|&nbsp;&nbsp;'.join(
        f'<a href="{stem}-l.html">{escape(title)} - Level {n}</a>' if n == main else f'<a href="{stem}-{n}l.html">{escape(title)} - Level {n}</a>'
        for n in levels if n != level)
    body = (
        '<div id="listening-speeds" class="section"><div class="container"><div class="section-header content-container">'
        f'<header><h3>5-speed listening ({escape(title)} - Level {level})</h3></header></div>\n'
        '<div class="content-container col-2-1 match-height bg-peach">\n'
        f'<p class="ExerciseSubtitle"><strong>{escape(title)}</strong><br><hr>\n</p>\n{players}<br>\n<p>Try &nbsp;{links}</p>\n</div></div></div>')
    return page(title, body)

def build():
    for index, (date, slug, title, easier) in enumerate(LESSONS):
        root = FIX if index < 2 else SUP
        folder, stem = date[:4], f'{date}-{slug}'
        levels = [0,1,2,3] if easier else [4,5,6]
        default = levels[-1]
        links = ''.join(f'<a href="{stem}-{n}.html">Level {n}</a>' for n in levels[:-1])
        links += ''.join(f'<a href="{stem}{s}.html">{s}</a>' for s in ['-r','-l','-a','-q','-grammar','-spelling','-dictation-01','-dictations','-rb','-word-pairs','-jc-a','-jc-b'])
        links += f'<a href="{stem}.pdf">Lesson PDF</a>'
        for n in levels:
            paras = paragraphs(index,n) if index < 2 else [f'The villagers tell a story called {title}. Their imaginary journey begins beside a blue gate at level {n}.', 'A friendly traveller brings a basket of warm bread. Everyone shares it before walking home.']
            article = '<div id="primary"><article><p>' + '<br><br>'.join(escape(p) for p in paras) + '<ins class="adsbygoogle">Advertisement</ins><script>var sampleAdvert = true;</script></p></article></div>'
            vocab = ''
            if index < 2 and n == default:
                rows = ''.join(f'<tr><td>{i+1}.</td><td>{w}</td><td>{chr(97+(i+3)%14)}.</td><td>{MEANINGS[index][(i+3)%14]}</td></tr>' for i,w in enumerate(WORDS[index]))
                vocab = f'<section class="section"><h3>Vocabulary</h3><table>{rows}</table></section>'
            name = stem if n == default else f'{stem}-{n}'
            exercises = main_exercises(index) if index < 2 and n == default else ''
            write(root/folder/f'{name}.html', page(title, links+article+vocab+exercises, f'{folder}/{stem}1.jpg'))
        graded = ''.join(f'<p class="extra">{title} - Level {n}</p><p align="left">' + '<br><br>'.join(escape(p) for p in paragraphs(index,n)) + '</p>' for n in levels) if index < 2 else ''.join(f'<p class="extra">Level {n}</p><p align="left">A traveller follows the blue gate at level {n}.<br><br>The town shares a basket of bread.</p>' for n in levels)
        write(root/folder/f'{stem}-r.html',page(title,graded))
        audio = ''.join(f'<audio><source src="{stem}{s}.mp3"></audio>' for s in ['-ss','-s','-a','','-f','-ff'])
        for n in levels:
            write(root/folder/(f'{stem}-l.html' if n == default else f'{stem}-{n}l.html'), listening_page(title, stem, n, default, levels))
        if index >= 2: continue
        items = GARDEN if index == 0 else FOX
        # 兩個段落的分界保留雙 br。
        body = cloze(title,items,' '.join(HINTS[index])).replace(escape(items[10][0]), '<br><br>'+escape(items[10][0]),1)
        write(root/folder/f'{stem}-grammar.html',body)
        for suffix,html in grammar_pages(title,index).items():
            write(root/folder/f'{stem}-{suffix}.html',html)
        for suffix,count in [('-word-pairs',20),('-jc-a',10),('-jc-b',10)]:
            chosen = items if count == 20 else items[:10] if suffix == '-jc-a' else items[10:]
            pairs = [(a+f'[{b} / lantern] ', b, c) for a,b,c in chosen] if count == 20 else chosen
            write(root/folder/f'{stem}{suffix}.html',cloze(title,pairs))
        spelling = [('Write the word ', w, ' from the story.<br>') for w in WORDS[index][:12]]
        spelling = [(f'{i+1}. '+a,b,c if i<11 else c.removesuffix('<br>')) for i,(a,b,c) in enumerate(spelling)]
        # br 必須是結構，不是被 escape 的文字。
        write(root/folder/f'{stem}-spelling.html',cloze(title,spelling,audio=f'<audio><source src="{stem}-sp.mp3"></audio>').replace('&lt;br&gt;','<br>'))
        qs = [(f'{i+1}. '+ ' '.join(q.replace('?',' ?').split()[::-1])+' ',q,'<br>') for i,q in enumerate(QUESTIONS)]
        write(root/folder/f'{stem}-q.html',cloze(title,qs).replace('&lt;br&gt;','<br>'))
        answers = ''.join(f'<a id="dict-{i+1:02}"></a><p>Answer to Dictation {i+1}</p><p>{s}</p>' for i,s in enumerate(DICTATION[index]))
        write(root/folder/f'{stem}-dictations.html',page(title,answers))
        write(root/folder/f'{stem}-dictation-01.html',page(title,f'<audio><source src="{stem}-01.mp3"></audio><a href="{stem}-dictations.html#dict-01">Answer</a>'))
        tokens=[]
        for p in reading(items):
            tokens += re.findall(r"[A-Za-z0-9]+(?:['-][A-Za-z0-9]+)*|[^\w\s]",p) + ['xxxNewParaxxx']
        in_quote = False
        formatted = []
        for t in tokens:
            if t == '"':
                formatted.append('"' if in_quote else ' "')
                in_quote = not in_quote
            elif t == '.' and in_quote:
                formatted.append('.')
            else:
                formatted.append(t if re.search('[A-Za-z0-9]', t) else t+' ')
        script = '\n'.join(f"Words[{i}] = '{js(t)}';" for i,t in enumerate(formatted))
        write(root/folder/f'{stem}-rb.html',page(title,'<script>var Words = [];\n'+script+'</script>'))
        write(root/folder/f'{stem}-a.html',page(title,audio))
        if index==0: write(root/folder/f'{stem}-reading-100.html',page(title,'<article><p>'+' '.join(reading(items))+'</p></article>'))
        write(root/folder/f'{stem}-sq-a.html',page(title,"<script>var Segments = [];\nSegments[0] = 'A cloud garden';\nSegments[1] = 'above the town';</script>"))
        pdf = canvas.Canvas(str(root/folder/f'{stem}.pdf'), invariant=1)
        pdf.setTitle(title); pdf.setAuthor('EnglishNews fictional fixture')
        for n in range(1,28):
            pdf.setFont('Helvetica',12)
            pdf.drawString(48,790,title); pdf.drawString(48,770,f'Fictional lesson - page {n} of 27')
            if n == 27:
                pdf.drawString(48,730,'ANSWERS VOCABULARY (p.4)')
                pdf.drawString(48,705,' '.join(f'{i+1}. {chr(97+i)}' for i in range(14)))
                pdf.drawString(48,670,'TRUE / FALSE (p.5)')
                pdf.drawString(48,645,'1F 2T 3T 4F 5T 6F 7T 8F')
                pdf.drawString(48,610,'SYNONYM MATCH (p.5)')
                pdf.drawString(48,585,' '.join(f'{i+1}. {chr(97+i)}' for i in range(10)))
                pdf.drawString(48,550,'MULTIPLE CHOICE - QUIZ (p.9)')
                pdf.drawString(48,525,'1. b 2. c 3. d 4. b 5. a 6. a 7. d 8. c 9. d 10. b')
            else:
                pdf.drawString(48,730,'An imaginary town welcomes curious learners.')
            pdf.showPage()
        pdf.save()
    items=''
    for date,slug,title,_ in LESSONS:
        summary = ('A rooftop greenhouse welcomes visitors with blue watering cans.' if slug=='cloudberry-garden' else f'An imaginary town tells the tale of {slug.replace("-"," ")}.')
        items+=f'<item><title>{escape(title)}</title><link>https://breakingnewsenglish.com/{date[:4]}/{date}-{slug}.html</link><description>{summary}</description><pubDate>{date[4:]} Dec 2026 00:00:00 GMT</pubDate></item>'
    items+=''.join(f'<item><title>ESL fictional promotion {i}</title><link>https://example.com/promotion-{i}</link><description>Illustrative non-lesson item.</description></item>' for i in range(3))
    write(FIX/'rss/breakingnewsenglish.xml','<?xml version="1.0" encoding="utf-8"?><rss version="2.0"><channel><title>Fictional town lessons</title><link>https://example.com</link><description>Self-written parser fixtures.</description>'+items+'</channel></rss>')

def build_month_pages():
    """補抓用的封存區間頁 2611-2702.html（原站是四個月一頁的 yyMM-yyMM.html，區間為 11–02、03–06、07–10）。

    一頁涵蓋 2611、2612 與 2701、2702：每課列出主課程頁與各難度頁連結，另有其他區間頁的連結、
    同區間但不同月份的課程（2701）與非課程連結，用來驗證補抓只留目標月份的課程。
    """
    rows = ''
    for date, slug, title, easier in LESSONS:
        month = date[:4]
        stem = f'{date}-{slug}'
        levels = ''.join(f' <a href="{month}/{stem}-{n}.html">Level {n}</a>' for n in ([0, 1, 2] if easier else [4, 5]))
        rows += f'<li><a href="{month}/{stem}.html">{escape(title)}</a>{levels}</li>'
    ranges = ''.join(f'<a href="{r}.html">{r}</a> ' for r in ('2607-2610', '2611-2702', '2703-2706'))
    extra = (
        '<li><a href="2701/270105-elsewhere-lantern.html">A lesson from another month</a> <a href="2701/270105-elsewhere-lantern-1.html">Level 1</a></li>'
        '<li><a href="https://example.com/promotion-1">Fictional promotion</a></li>'
    )
    write(SUP/'2611-2702.html', page('Fictional archive 2611-2702', f'<p>{ranges}</p><ul>{rows}{extra}</ul>'))

if __name__ == '__main__':
    build()
    build_month_pages()
