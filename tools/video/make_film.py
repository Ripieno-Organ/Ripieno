"""A guided film: Ripieno's real window, filmed by Ripieno while the mouse of the film does the steps of the script (video 07, 23 Dec 2026).

The voices are said first, so each step lasts at least as long as its voice; then Ripieno plays and films (`--filma`, see
MainWindow.Film.Guided.cs) and says when each step began: there go the voice and its subtitle. Voices, levels, closing card and
finished files are those of make_video.py. The program really plays: what is heard is the organ of the film.
"""
import argparse
import json
import os
import subprocess
import sys
import tempfile
from pathlib import Path

import arrange
import make_video as mv

ORGAN_LUFS = -17   # here the organ is what the video is about: as loud as the finished videos, lowered under the voice
VOICE_AT = 0.3     # the voice begins with the step
CARD = 8
CLOSING_AT = 1    # the voice of the closing card (`closing` in the script), after the card has come in


def shoot(app, film, package, piece, guide, lang, folder, *options):
    """Ripieno plays the steps of `guide` in its real window and films itself (`folder`: its work folder); see `moments` for when each began."""
    made = subprocess.run([str(app), "--filma", str(film), str(package), str(piece), str(guide), "--lingua", lang, *options],
                          env=os.environ | {"RIPIENO_CARTELLA_LAVORO": str(folder)}, capture_output=True, text=True, encoding="utf-8", errors="replace")
    print(made.stdout)
    if made.returncode != 0:
        raise RuntimeError("film non riuscito: " + lang)


def look(film):
    """The options of a film that begins on the console: its look and the stops kept in memory 1 (`film.memory`).
    `film.screen`: filmed from the screen, as smooth as it is played, but nobody may touch the PC meanwhile.
    `film.initial`: the first letter of the stops in red."""
    names = {"--memoria": "memory", "--speciale": "special", "--prospettiva": "kit", "--tre-d": "solid", "--sfondo": "ground", "--tastiere": "keys",
             "--pedaliera": "pedals", "--pomelli": "knobs", "--carattere": "lettering"}
    return [x for name, key in names.items() if key in film for x in (name, ",".join(film[key]) if key == "memory" else film[key])] + (["--iniziale"] if film.get("initial") else []) + (["--schermo"] if film.get("screen") else [])


def moments(film):
    return {what: float(at) for at, what in (line.split("\t") for line in film.with_suffix(".txt").read_text(encoding="utf-8").splitlines())}


def clips(o, spec):
    """The film of a video made of pages (`clip` in its script): put in it by make_video.py, no voice and no finished file here."""
    clip = spec["clip"]
    for lang in o.lang or list(mv.LANGS):
        film, guide = o.work / f"{lang}.mp4", o.work / f"{lang}.json"
        guide.write_text(json.dumps(clip["steps"], ensure_ascii=False), encoding="utf-8")
        package = next(p for p in o.organs.glob("*.ripienoCache") if p.name.startswith(clip["organ"]))
        shoot(o.app, film, package, o.library / clip["piece"][lang], guide, lang, o.organs.parent / "Ripieno" / lang)


def main():
    a = argparse.ArgumentParser()
    a.add_argument("spec", type=Path)
    a.add_argument("--app", type=Path, required=True, help="Ripieno.exe")
    a.add_argument("--library", type=Path, required=True, help="the root that the film shows (a letter of its own)")
    a.add_argument("--work", type=Path, required=True)
    a.add_argument("--out", type=Path, required=True)
    a.add_argument("--organs", type=Path, help="the folder of the organs, for the clip of a video made of pages")
    a.add_argument("--lang", choices=list(mv.LANGS), action="append", help="only this language")
    a.add_argument("--montage-only", action="store_true", help="keep the films already in --work")
    o = a.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    spec = json.loads(o.spec.read_text(encoding="utf-8"))
    if "clip" in spec:
        o.work.mkdir(parents=True, exist_ok=True)
        return clips(o, spec)
    steps, langs = spec["steps"], o.lang or list(mv.LANGS)
    o.work.mkdir(parents=True, exist_ok=True)
    o.out.mkdir(parents=True, exist_ok=True)
    said = {(lang, i, j): (text, o.work / f"{lang}-{i}-{j}.wav") for lang in langs for i, s in enumerate([*steps, spec["closing"]]) for j, text in enumerate(s[lang])}
    if said:
        mv.speak([(lang, text, wav) for (lang, _, _), (text, wav) in said.items()])

    for lang in langs:
        film, guide = o.work / f"{lang}.mp4", o.work / f"{lang}.json"
        def voices(i):
            return [spoken for (l, step, _), spoken in said.items() if (l, step) == (lang, i)]
        if not o.montage_only:
            def lasts(i):
                spoken = sum(mv.seconds(wav) + mv.GAP for _, wav in voices(i))
                return max(steps[i].get("lasts", 0), VOICE_AT + spoken if spoken else 0)
            guide.write_text(json.dumps([{k: v[lang] if k == "what" and isinstance(v, dict) else v for k, v in s.items() if k not in mv.LANGS} | {"lasts": lasts(i)} for i, s in enumerate(steps)], ensure_ascii=False), encoding="utf-8")
            organs, songs = (o.library / spec["library"][k][lang] for k in ("organs", "songs"))
            package = next(p for ext in ("ripienoCache", "ripienoComposizione") for p in organs.glob("*." + ext) if p.name.startswith(spec["film"]["composition"]["name"][lang] if "composition" in spec["film"] else spec["film"]["organ"]))
            piece = songs / (spec["film"]["piece"][lang] + ".cantoRipieno")
            if "arrange" in spec["film"]:
                arrange.make(Path(__file__).resolve().parents[2], spec["film"]["arrange"], piece)
            options = look(spec["film"])
            shoot(o.app, film, package, piece, guide, lang, o.library / "Ripieno" / lang, *options)
        began = moments(film)
        filmed = mv.length(film.with_suffix(".muto.mp4"))
        total = filmed + CARD
        cues = []
        for i in range(len(steps) + 1):
            at = began[f"passo {i}"] + VOICE_AT if i < len(steps) else filmed + CLOSING_AT
            for text, wav in voices(i):
                cues.append((at, at + mv.seconds(wav), text, wav))
                at += mv.seconds(wav) + mv.GAP
        if cues:   # a film with no voice has no subtitles
            mv.subtitles([c[:3] for c in cues], o.out / f"{spec['name']} ({lang}).srt")
        organ = film.with_suffix(".wav")
        mv.sound(organ, ORGAN_LUFS - mv.loudness(organ, total), [(c[0], c[3]) for c in cues], total, o.work / f"{lang}-suono.wav", starts=began["console"], quiet=3)
        mv.card(spec["card"][lang]).save(o.work / f"{lang}-cartello.png")
        mv.run("ffmpeg", "-y", "-v", "error", "-i", film.with_suffix(".muto.mp4"), "-loop", "1", "-t", CARD, "-i", o.work / f"{lang}-cartello.png", "-filter_complex",
               f"[0:v]fps={mv.FPS},fade=t=in:d=0.5,fade=t=out:st={filmed - 0.6}:d=0.6,format=yuv420p,setsar=1[f];"
               f"[1:v]fps={mv.FPS},fade=t=in:d=0.6,fade=t=out:st={CARD - 1.5}:d=1.5,format=yuv420p,setsar=1[c];[f][c]concat=n=2:v=1:a=0[v]",
               "-map", "[v]", "-c:v", "libx264", "-preset", "veryfast", "-crf", "18", o.work / f"{lang}-immagini.mp4")
        mv.finish(o.work / f"{lang}-immagini.mp4", o.work / f"{lang}-suono.wav", spec, lang, o.out)
        print(f"{lang}: {total:.1f} s")


if __name__ == "__main__":
    main()
