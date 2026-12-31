"""Builds moves.html with the same code (commands.js) the mod uses inside the game.
It needs the command tables dumped from your own copy of the game:  python moves_table.py folder_with_BCM_*.bin
You only need this if you change engine\\assignments.js: moves.html is already included.
"""
import frida, html, os, re, subprocess, sys, time
HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.dirname(HERE)
NAMES = dict(x.split('=') for x in '''RYU=Ryu;KEN=Ken;CNL=Chun-Li;VEG=M. Bison;NSH=Nash;CMY=Cammy;BRD=Birdie;LAR=Laura;KRN=Karin;RSD=Rashid;NCL=Necalli;RMK=R. Mika;DSM=Dhalsim;ZGF=Zangief;FAN=F.A.N.G;BLR=Vega;ALX=Alex;GUL=Guile;IBK=Ibuki;BSN=Balrog;JRI=Juri;URN=Urien;Z20=Kolin;Z21=Akuma;Z22=Ed;Z23=Menat;Z24=Abigail;Z25=Zeku;Z26=Sakura;Z27=Blanka;Z28=Falke;Z29=Cody;Z30=G;Z31=Sagat;Z32=Kage;Z33=Poison;Z34=E. Honda;Z35=Lucia;Z36=Gill;Z37=Seth;Z38=Dan;Z39=Rose;Z40=Oro;Z41=Akira;Z42=Luke'''.split(';'))
GROUPS = [('LB', 'neutral', 'LB'), ('LB', 'forward', '→ + LB'), ('LB', 'down', '↓ + LB'), ('LB', 'back', '← + LB'), ('LBair', None, 'LB in the air')]
LT = ['LT · Critical Art?', '→ + LT · V-Skill?', '↓ + LT · V-Trigger?', '← + LT while blocking · V-Reversal?']
STATES = {'BLR': {'Aurora Spin Edge': 'with claw', 'Grand Izuna Drop': 'without claw'}, 'Z23': {'Soul Sphere Ankh': 'with the orb out'}, 'Z22': {'Psycho Shot': 'LB again'},
          'Z25': {**dict.fromkeys(['Bushin Gram - Koku', 'Bushin Gram - Ban', 'Bushin Jakura'], 'old'), **dict.fromkeys(['Bushin Sho', 'Hayagake', 'Hozanto', 'Bushin Sangoku Otoshi'], 'young')}}

NOTE = {('Z21', 'Hyakkishu'): ' · no press Hyakki Gozan', ('CMY', 'Hooligan Combination'): ' · no press Razor Edge Slicer',
        ('Z28', 'Psycho Kanonen'): '', ('Z30', 'Any special'): ' · LB with no direction repeats the special, as always',
        ('NSH', 'Sonic Boom'): ' (after the normal one it uses meter: LB + X or A)'}
EXTRA = {'JRI': ['Fuharenkyaku ▸ LB stores · LB again releases it'], 'Z22': ['Psycho Spark ▸ LB Psycho Shot']}


def read_texts():
    """English texts from languages\\en.txt. The launcher changes whatever is marked with data-t to the chosen language."""
    t = {}
    for l in open(os.path.join(ROOT, 'languages', 'en.txt'), encoding='utf-8-sig'):
        if '=' in l and not l.startswith('#'): k, v = l.split('=', 1); t[k.strip()] = v.strip()
    return t


EN = read_texts()
PHRASES = {v: k for k, v in EN.items() if k.startswith('c.')}
FIND = re.compile('|'.join(re.escape(html.escape(v)) for v in sorted(PHRASES, key=len, reverse=True)))


def key_of(text, before):
    """English says "(charged)" for everything; other languages need the gender of the move: Metallic Sphere is feminine."""
    if text == EN['c.charged_m']: return 'c.charged_f' if before.endswith('Metallic Sphere ') else 'c.charged_m'
    return PHRASES[text]


def cell(x):
    """One line for each "; ", with the translatable words marked (move names are not translated)."""
    return '<br>'.join(FIND.sub(lambda m: f'<span data-t="{key_of(html.unescape(m[0]), m.string[:m.start()])}">{m[0]}</span>', html.escape(y)) for y in x.split('; '))


def header(t):
    k = {'LB in the air': 'm.air', 'FOLLOW-UPS': 'm.followups', '← + LT while blocking · V-Reversal?': 'm.reversal'}.get(t)
    return f'<th data-t="{k}">{t}</th>' if k else f'<th>{t}</th>'


def verify(who, m):
    """The official name goes with its official command: it must be the one the game stores for that move.
    The game stores simplified commands (623 as 626, 63214 as 624...)."""
    motion, buttons = re.match(r'(mash|360|\[|[\d]*)\]?(.*)', m['command'].replace(']', '')).groups()
    if m['command'].startswith('6MP'): motion, buttons = 'mash', 'MP'               # Ed: 6 + MP repeatedly
    valid = {'623': ['626'], '28': ['[2]8'], '46': ['[4]6'], '63214': ['624', '3214'], '41236': ['426', '1236', '4136'], '421': ['424'], '22': ['22'],
             '360': ['360'], 'mash': ['mash'], '[': ['[]'], '': ['']}.get(motion, [motion])
    assert m['motion'] in valid, (who, m)
    punch, kick = m['btn'] & 0x70, m['btn'] & 0x380
    assert bool(punch) == ('P' in buttons) and bool(kick) == ('K' in buttons), (who, m)
    together = {0x20: 3, 0x30: 2}.get(m['flags'] & 0xf0, 1) if bin(m['btn'] & 0x3f0).count('1') > 1 else 1
    if motion not in ('[', 'mash'): assert together == len(buttons), (who, m, together)


def main(folder):
    p = subprocess.Popen([sys.executable, '-c', 'import time;time.sleep(60)']); time.sleep(.4)      # an empty process to run the JavaScript in
    try:
        s = frida.attach(p.pid)
        sc = s.create_script(''.join(open(os.path.join(ROOT, 'engine', f), encoding='utf-8').read() + '\n' for f in ('assignments.js', 'commands.js')) + '\nrpc.exports={r(b){return summary(new Uint8Array(b).buffer);}};'); sc.load()
        P = {c: sc.exports_sync.r(list(open(os.path.join(folder, f'BCM_{c}.bin'), 'rb').read())) for c in NAMES}
    finally:
        p.kill()
    rows, rows_lt, doubts = [], [], []
    for c, n in NAMES.items():
        assert P[c]['code'] == c, (c, P[c]['code'])                                 # the mod recognizes the character by its table
        def named(g):
            v = {}
            for m in g['moves']:
                verify(c, m)
                if m['doubtful']: doubts.append((c, m['official']))
                e = STATES.get(c, {}).get(m['official']); v[m['official'] + (f' ({e})' if e else '') + ('?' if m['doubtful'] else '')] = 1
            return ' / '.join(v) + ('' if g['ex'] else '°')
        cells = []
        for group, d, _ in GROUPS:
            if d: cells.append(named(P[c][group][d]) if d in P[c][group] else '= LB')
            else:
                v = {k: named(g) for k, g in P[c][group].items()}; f = {'neutral': '', 'forward': '→ ', 'down': '↓ ', 'back': '← '}
                cells.append(' · '.join(f[k] + v[k] for k in f if k in v) or '—')
        # follow-ups: LB again during the move; and the versions that come out by holding LB
        arrow = {'neutral': 'LB', 'forward': '→', 'down': '↓', 'back': '←'}
        def follow_up(q):
            t = []
            for d in arrow:
                n = [x['n'] for x in q['dirs'].get(d, []) if not x['ex']]
                e = [x['n'] for x in q['dirs'].get(d, []) if x['ex']]
                t += [f"{arrow[d]} {' / '.join(n)}"] * bool(n) + [f"{'' if d == 'neutral' else arrow[d] + ' + '}LB+X/A {' / '.join(e)}"] * bool(e)
            return q['origin'] + ' ▸ ' + ' · '.join(t) + NOTE.get((c, q['origin']), '')
        parts = [follow_up(q) for q in P[c]['cont']]
        parts += EXTRA.get(c, []) + ['Hold LB ▸ ' + x for x in P[c]['holdable']]
        cells.append('; '.join(parts) or '—')
        ca, s1, s2, t1, t2, vr = P[c]['LT'].split(';'); lt = [ca, f'I: {s1} · II: {s2}', f'I: {t1} · II: {t2}', vr]
        for rowlist, values in ((rows, cells), (rows_lt, lt)):
            rowlist.append(f'<tr><th>{html.escape(n)}</th>' + ''.join(f'<td>{cell(x)}</td>' for x in values) + '</tr>')
    if doubts: print('UNCONFIRMED', doubts, file=sys.stderr)
    page = open(os.path.join(HERE, 'template.html'), encoding='utf-8').read().replace('{{ROWS}}', '\n'.join(rows)).replace('{{COLUMNS}}', ''.join(header(t) for *_, t in GROUPS) + header('FOLLOW-UPS'))
    page = page.replace('{{ROWS_LT}}', '\n'.join(rows_lt)).replace('{{COLUMNS_LT}}', ''.join(header(t) for t in LT))
    open(os.path.join(ROOT, 'moves.html'), 'w', encoding='utf-8').write(page)
    print('moves.html: %d characters' % len(rows))


if __name__ == '__main__':
    main(sys.argv[1])
