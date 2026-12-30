#!/usr/bin/env python3
"""The report of prove-notte.sh out of its logs: every figure in one Italian file, so that nobody has to read the logs."""
import re
import statistics
import sys
from pathlib import Path

work = Path(sys.argv[1])
logs = work / 'ris'


def read(path):
    return path.read_text(encoding='utf-8', errors='replace') if path.exists() else ''


def log(name): return read(logs / f'{name}.log')


tests = []
for line in read(work / 'riassunto.tsv').splitlines():
    name, code, seconds, peak = line.split('\t')
    tests.append((name, int(code), float(seconds), int(peak)))
organs = [line.split('\t') for line in read(work / 'organi.tsv').splitlines()]


def number(pattern, text):
    m = re.search(pattern, text)
    return float(m.group(1).replace(',', '.')) if m else None


def whole(pattern, text):
    """A figure without decimals: its dots and commas only part the thousands («3,212 MB»)."""
    m = re.search(pattern, text)
    return float(re.sub(r'[.,]', '', m.group(1))) if m else None


def middle(values, digits=1):
    """The middle one of the rounds, and how far apart they are."""
    values = [v for v in values if v is not None]
    if not values: return '-'
    mid = f'{statistics.median(values):.{digits}f}'
    return mid if len(values) == 1 else f'{mid} ({min(values):.{digits}f}-{max(values):.{digits}f})'


def rounds(stem): return [t for t in tests if re.fullmatch(re.escape(stem) + r'-\d+', t[0])]


def verdict(name, code):
    if code == 0: return 'OK'
    if code in (124, 137): return '**INTERROTTA**: troppo lunga, o memoria finita'
    if code >= 128: return f'**CADUTA** (segnale {code - 128})'
    return f'**NON VA** (uscita {code})'


out = ['# Prove della notte', '', '```', read(work / 'pc.txt')[:2500].rstrip(), '```', '', 'AppImage: `' + read(work / 'appimage.txt').strip() + '`', '']
bad = [t for t in tests if t[1] != 0]
out += [f'Prove fatte: {len(tests)}, non riuscite: {len(bad)}.', '']
out += ['## Da guardare', '']
for name, code, seconds, _ in bad:
    out.append(f'- `{name}`: {verdict(name, code)}, {seconds:.0f} s')
    out += [f'  - {l.strip()[:300]}' for l in log(name).splitlines() if '[FAIL]' in l or 'NON VA' in l][:6] or [f'  - {l.strip()[:300]}' for l in log(name).splitlines()[-3:]]
for name, *_ in tests:
    out += [f'- `{name}`: {l.strip()[:300]}' for l in log(name).splitlines() if re.search(r'SBAGLIATO|ERRORE|Unhandled|Segmentation', l)][:8]
if out[-1] == '': out.append('Niente.')
skipped = [l for l in read(work / 'andamento.txt').splitlines() if 'non provato' in l or 'saltata' in l]
out += [''] + [f'- {l}' for l in dict.fromkeys(s[9:] for s in skipped)]

m = re.search(r'([\d.,]+ [kMG]?B/s)', log('disco'))
out += ['', '## Caricamenti', '', f'Disco da solo (lettura diretta): {m.group(1) if m else "-"}. Mediana dei giri, tra parentesi il minimo e il massimo.', '',
        '| Organo | GB su disco | modo | disco | secondi | lettura MB/s | campioni MB | prova intera s |', '|---|---|---|---|---|---|---|---|']
for short, size, _ in organs:
    for way in ('richiesta', 'intero'):
        for state in ('freddo', 'caldo'):
            runs = rounds(f'carica-{short}-{way}-{state}')
            if not runs: continue
            texts = [log(r[0]) for r in runs]
            seconds = middle([number(r'- Tempo: ([\d.,]+) s', t) for t in texts])
            speed = middle([number(r'GB, ([\d.,]+) MB/s', t) for t in texts], 0)
            samples = middle([whole(r'Campioni in memoria: ([\d.,]+) MB', t) for t in texts], 0)
            out.append(f'| {short} | {int(size) / 1e9:.2f} | {way} | {state} | {seconds} | {speed} | {samples} | {middle([r[2] for r in runs])} |')

out += ['', '## Processore (accordi di 9 tasti, tutti i registri, a tempo di scheda)', '',
        '| Organo | qualità | fili | buffer | % di un core | voci medie | ns a voce | blocco più lungo ms | in ritardo |', '|---|---|---|---|---|---|---|---|---|']


def perf_rows(label, quality, threads, texts):
    found = {}
    for text in texts:
        for part in re.split(r'(?=Prestazioni con buffer )', text)[1:]:
            frames = int(re.match(r'Prestazioni con buffer (\d+)', part).group(1))
            row = re.search(rf'^\| {frames} \| [\d.]+ \|(?:[^|]*\|){{5}} (\d+) \(', text, re.M)
            found.setdefault(frames, []).append((number(r'([\d.]+) % di un processore', part), number(r'processore con (\d+) voci', part),
                                                 number(r'costo di una voce: ([\d.]+) ns', part), number(r"blocco piu' lungo ([\d.]+) ms", part),
                                                 float(row.group(1)) if row else None))
    for frames, values in found.items():
        cols = list(zip(*values))
        out.append(f'| {label} | {quality} | {threads} | {frames} | {middle(cols[0], 0)} | {middle(cols[1], 0)} | {middle(cols[2])} | {middle(cols[3], 2)} | {middle(cols[4], 0)} |')


for short, *_ in organs:
    for quality in ('auto', 'massima'):
        for threads in ('0', '1'):
            perf_rows(short, quality, 'auto' if threads == '0' else threads, [log(r[0]) for r in rounds(f'perf-{short}-{quality}-fili{threads}')])

out += ['', "## Un'ora di fila", '', '| Organo | qualità | fili | buffer | % di un core | voci medie | ns a voce | blocco più lungo ms | in ritardo |', '|---|---|---|---|---|---|---|---|---|']
perf_rows('ora', 'auto', 'auto', [log('ora')])
memory = [int(l.split()[1]) // 1024 for l in read(logs / 'ora.mem').splitlines() if len(l.split()) == 2]
if len(memory) > 20:
    playing = memory[len(memory) // 10:-2]
    out += ['', f'Memoria del programma: {playing[0]} MB all\'inizio (dopo il caricamento), {playing[-1]} MB alla fine, {max(playing)} MB al massimo.']

out += ['', '## Suono', '', '«Gradini» = da 6 a 146 tasti insieme; i secondi dicono quanto ci mette a calcolare 54 s di musica (meno di 54 = il PC sta avanti), non i ritardi sulla scheda.', '']
for name, code, seconds, _ in tests:
    if name.startswith(('gradini-', 'brano-', 'canne-')):
        wanted = [l.strip().lstrip('- ') for l in log(name).splitlines() if re.search(r'^- (Picco|Click|Blocchi muti)|\[(FAIL|WARN)\]', l.strip())]
        out.append(f'- `{name}` {verdict(name, code)}, {seconds:.0f} s: ' + '; '.join(w[:220] for w in wanted[:8]))

out += ['', '## Memoria dopo la chiusura', '', '```', *[l for l in log('memoria').splitlines() if 'chiuso' in l or 'ok' in l or 'NON VA' in l][-14:], '```', '']
out += ['## Tutte le prove', '', '| Prova | esito | secondi | memoria massima MB |', '|---|---|---|---|']
out += [f'| {n} | {verdict(n, c)} | {s:.0f} | {p or "-"} |' for n, c, s, p in tests]
(work / 'rapporto.md').write_text('\n'.join(out) + '\n', encoding='utf-8', newline='\n')
print(work / 'rapporto.md')
