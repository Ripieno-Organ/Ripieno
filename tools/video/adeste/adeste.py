"""«Adeste fideles» as a hymn-book page for video 08: melody and Latin text of J. F. Wade (d. 1786), four-part setting written for Ripieno. Writes MusicXML (adeste.py <out.musicxml>).
The PDF beside it was printed by the Editor partiture's own code with RenderOptions.Sp = 6.4: one page, read back by Ripieno with every note and word right.
adeste.py <out.musicxml> --musica: the same setting to be played under video 08, the three stanzas one after the other with the bass on the pedal's staff, and its .canto beside it."""
import sys
from xml.sax.saxutils import escape
B = {  # bar: soprano | alto | tenor | bass, pitch:length in quarters
0:"G4:1|D4:1|B3:1|G2:1",
1:"G4:2 D4:1 G4:1|D4:2 B3:1 D4:1|B3:2 G3:1 B3:1|G3:2 B2:1 G2:1",
2:"A4:2 D4:2|D4:2 D4:2|F#3:2 A3:2|D3:2 F#3:2",
3:"B4:1 A4:1 B4:1 C5:1|D4:1 D4:1 D4:1 E4:1|G3:1 A3:1 G3:1 G3:1|G3:1 F#3:1 G3:1 C3:1",
4:"B4:2 A4:1 G4:1|D4:2 D4:1 D4:1|G3:2 F#3:1 G3:1|D3:2 D3:1 B2:1",
5:"G4:2 F#4:1 E4:1|B3:2 D4:1 C#4:1|G3:2 A3:1 A3:1|E3:2 D3:1 A2:1",
6:"F#4:1 G4:1 A4:1 B4:1|D4:1 D4:1 D4:1 D4:1|A3:1 B3:1 A3:1 G3:1|D3:1 G3:1 F#3:1 G3:1",
7:"F#4:2 E4:1.5 D4:.5|D4:2 C#4:2|A3:2 G3:2|A2:2 A2:2",
8:"D4:3 r:1|A3:3 r:1|F#3:3 r:1|D3:3 r:1",
9:"D5:2 C5:1 B4:1|G4:2 F#4:1 G4:1|B3:2 A3:1 G3:1|G3:2 D3:1 G3:1",
10:"C5:2 B4:2|E4:2 D4:2|G3:2 G3:2|C3:2 G2:2",
11:"A4:1 B4:1 G4:1 A4:1|D4:1 D4:1 E4:1 E4:1|F#3:1 G3:1 B3:1 C#4:1|D3:1 G3:1 E3:1 A2:1",
12:"F#4:1.5 E4:.5 D4:1 G4:1|D4:2 A3:1 D4:1|A3:2 F#3:1 B3:1|D3:2 D3:1 G2:1",
13:"G4:1 F#4:1 G4:1 A4:1|D4:1 D4:1 D4:1 D4:1|B3:1 A3:1 G3:1 F#3:1|G2:1 D3:1 B2:1 D3:1",
14:"G4:2 D4:1 B4:1|D4:2 B3:1 D4:1|G3:2 G3:1 G3:1|G2:2 B2:1 G3:1",
15:"B4:1 A4:1 B4:1 C5:1|D4:1 D4:1 D4:1 E4:1|G3:1 A3:1 G3:1 G3:1|G3:1 F#3:1 G3:1 C3:1",
16:"B4:2 A4:1 B4:1|D4:2 D4:1 D4:1|G3:2 F#3:1 G3:1|D3:2 D3:1 G3:1",
17:"C5:1 B4:1 A4:1 G4:1|E4:1 D4:1 D4:1 D4:1|G3:1 G3:1 F#3:1 G3:1|C3:1 G3:1 D3:1 B2:1",
18:"F#4:2 G4:1 C5:1|D4:2 B3:1 E4:1|A3:2 G3:1 G3:1|D3:2 E3:1 C3:1",
19:"B4:2 A4:1.5 G4:.5|D4:2 C4:2|G3:2 F#3:2|D3:2 D3:2",
20:"G4:3|B3:3|G3:3|G2:3"}
V = ["A- des- te fi- de- les, lae- ti tri- um- phan- tes, ve- ni- te, ve- ni- ~ te in Beth- ~ le- hem. Na- tum vi- de- te, Re- gem an- ge- lo- ~ rum.",
     "En gre- ge re- lic- to, hu- mi- les ad cu- nas, vo- ca- ti pas- to- ~ res ad- pro- ~ pe- rant; et nos o- van- ti gra- du fe- sti- ne- ~ mus.",
     "Ae- ter- ni Pa- ren- tis splen- do- rem ae- ter- num, ve- la- tum sub car- ~ ne vi- de- ~ bi- mus, De- um in- fan- tem, pan- nis in- vo- lu- ~ tum."]
R = "Ve- ni- te a- do- re- mus, ve- ni- te a- do- re- mus, ve- ni- te a- do- re- mus ~ Do- ~ mi- num."
VOICES = ["S", "A", "T", "B"]
def parse(b): return [[(p, float(l)) for p, l in (x.split(":") for x in v.split())] for v in b.split("|")]
bars = {n: parse(b) for n, b in B.items()}
for n, b in bars.items():
    want = {0: 1, 20: 3}.get(n, 4)
    for v, notes in zip(VOICES, b): assert sum(l for _, l in notes) == want, (n, v)
def midi(p):
    if p == "r": return None
    return "C D EF G A B".index(p[0]) + (1 if "#" in p else 0) + 12 * (int(p[-1]) + 1)
def at(notes, t):
    s = 0
    for p, l in notes:
        if s <= t < s + l: return midi(p)
        s += l
chords = []
for n, b in bars.items():
    for h in range(int(2 * sum(l for _, l in b[0]))): chords.append((n, h / 2 + 1, [at(v, h / 2) for v in b]))
faults = 0
for (n0, _, a), (n, t, c) in zip(chords, chords[1:]):
    if None in a or None in c: continue
    if not c[0] >= c[1] >= c[2] >= c[3]: print("crossing", n, t, c); faults += 1
    for i in range(4):
        for j in range(i + 1, 4):
            if a[i] != c[i] and a[j] != c[j] and (a[i] - a[j]) % 12 == (c[i] - c[j]) % 12 and (c[i] - c[j]) % 12 in (0, 7) and (a[i] < c[i]) == (a[j] < c[j]):
                print("parallel", VOICES[i] + VOICES[j], "bar", n, "beat", t); faults += 1
print("faults:", faults)
sop = [(n, k) for n, b in bars.items() for k, (p, _) in enumerate(b[0]) if p != "r"]
first = [s for s in sop if s < (12, 3)]; rest = [s for s in sop if s >= (12, 3)]
words = {}
for line, text in enumerate(V, 1):
    s = text.split(); assert len(s) == len(first), (line, len(s), len(first))
    for k, w in zip(first, s): words.setdefault(k, []).append((line, w))
s = R.split(); assert len(s) == len(rest), (len(s), len(rest))
for k, w in zip(rest, s): words.setdefault(k, []).append((1, w))
TYPES = {.5: ("eighth", 0), 1: ("quarter", 0), 1.5: ("quarter", 1), 2: ("half", 0), 3: ("half", 1)}
last = {}
def lyric(line, w, more):
    if w == "~": return ""
    begins = w.endswith("-"); inside = last.get(line, False); last[line] = begins
    kind = ("middle" if inside else "begin") if begins else ("end" if inside else "single")
    return f'<lyric number="{line}"><syllabic>{kind}</syllabic><text>{escape(w.rstrip("-"))}</text>{"<extend/>" if more and not begins else ""}</lyric>'
music = "--musica" in sys.argv
bpm = 100 if music else 96   # the reader leaves the canto at 100: the music goes with the pages of the video
out = []
order = {k: i for i, k in enumerate(sop)}
def melisma(key):
    i = order.get(key)
    return i is not None and i + 1 < len(sop) and any(w == "~" for _, w in words.get(sop[i + 1], []))
for n, b in bars.items():
    x = f'<measure number="{n}"{" implicit=" + chr(34) + "yes" + chr(34) if n == 0 else ""}>'
    if n in (7, 13, 17): x += '<print new-system="yes"/>'   # a line ends where a phrase ends, the stanzas before the refrain's line
    if n == 0:
        x += '<attributes><divisions>2</divisions><key><fifths>1</fifths><mode>major</mode></key><time><beats>4</beats><beat-type>4</beat-type></time><staves>' + ("3" if music else "2") + '</staves><clef number="1"><sign>G</sign><line>2</line></clef><clef number="2"><sign>F</sign><line>4</line></clef>' + ('<clef number="3"><sign>F</sign><line>4</line></clef>' if music else "") + '</attributes>'
        x += '<direction placement="above"><direction-type><metronome><beat-unit>quarter</beat-unit><per-minute>' + str(bpm) + '</per-minute></metronome></direction-type><staff>1</staff><sound tempo="' + str(bpm) + '"/></direction>'
    total = int(2 * sum(l for _, l in b[0]))
    for v, notes in enumerate(b):
        if v: x += f"<backup><duration>{total}</duration></backup>"
        for k, (p, l) in enumerate(notes):
            kind, dots = TYPES[l]
            x += "<note>" + ("<rest/>" if p == "r" else f'<pitch><step>{p[0]}</step>{"<alter>1</alter>" if "#" in p else ""}<octave>{p[-1]}</octave></pitch>')
            x += f'<duration>{int(l * 2)}</duration><voice>{(1, 2, 5, 9 if music else 6)[v]}</voice><type>{kind}</type>{"<dot/>" * dots}'
            if p != "r": x += f'<stem>{("up", "down")[v % 2]}</stem>'
            x += f"<staff>{3 if music and v == 3 else 1 + v // 2}</staff>"
            if v == 0 and p != "r":
                slur = '<slur number="1" type="start"/>' if melisma((n, k)) else ""
                if any(w == "~" for _, w in words.get((n, k), [])): slur += '<slur number="1" type="stop"/>'
                if slur: x += f"<notations>{slur}</notations>"
                for line, w in words.get((n, k), []): x += lyric(line, w, melisma((n, k)))
            x += "</note>"
    if n == 20: x += '<barline location="right"><bar-style>light-heavy</bar-style></barline>'
    out.append(x + "</measure>")
if music:   # three times round: the last bar and the upbeat make one bar, only the first bar says key and tempo
    import re
    again = [re.sub("<attributes>.*?</direction>", "", m) for m in out]
    out = [re.sub('number="\\d+"', f'number="{i}"', m, count=1) for i, m in enumerate(out + again + again)]
    open(sys.argv[1].rsplit(".", 1)[0] + ".canto", "w", encoding="utf-8").write('{"MusicOnly": true}')
xml = ('<?xml version="1.0" encoding="UTF-8"?>\n<!DOCTYPE score-partwise PUBLIC "-//Recordare//DTD MusicXML 4.0 Partwise//EN" "http://www.musicxml.org/dtds/partwise.dtd">\n<score-partwise version="4.0"><work><work-title>Adeste fideles</work-title></work>'
       '<identification><creator type="composer">J. F. Wade (1711-1786)</creator><creator type="arranger">Armonizzazione: Ripieno</creator></identification>'
       '<part-list><score-part id="P1"><part-name>Organo</part-name></score-part></part-list><part id="P1">\n' + "\n".join(out) + "\n</part></score-partwise>\n")
open(sys.argv[1], "w", encoding="utf-8", newline="\n").write(xml)
