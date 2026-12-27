"""The trailer (user, 25 Dec 2026): from the home page a composition is made, it plays, and its console changes look while the
music goes on, up to the 3D one turned with the mouse. One film of Ripieno's real window, no voice, a few words under it.

  python make_trailer.py trailer.json --app Ripieno.exe --library O:\\ --work <folder> --out <folder> --opening <brano.wav> [--montage-only]

The library holds «Ripieno organs» (the packages of the three organs) and «Songs»; its folder «Ripieno» is emptied of the
composition of the film before.
"""
import argparse
import json
import re
import shutil
import subprocess
import sys
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

import arrange
import make_film
import make_video as mv

LANG = "en"


def film(o, spec):
    folder = o.library / "Ripieno" / LANG
    if folder.exists():
        shutil.rmtree(folder)   # only ever made by a trailer
    folder.mkdir(parents=True)
    piece = o.library / "Songs" / (spec["piece"] + ".cantoRipieno")
    arrange.make(Path(__file__).resolve().parents[2], spec["arrange"], piece)
    guide = o.work / "guida.json"
    guide.write_text(json.dumps([{k: v for k, v in s.items() if k != "says"} for s in spec["steps"]], ensure_ascii=False), encoding="utf-8")
    package = next((o.library / "Ripieno organs").glob("*.ripienoCache"))   # its folder is the library shown
    make_film.shoot(o.app, o.work / "film.mp4", package, piece, guide, LANG, folder, *(["--schermo"] if o.screen else []))


FASTER = 1.5         # the organ being made, until it plays: from there on the film goes at its own time
SHOWN = (1776, 999)  # the window, a little smaller, so that the words stand under it and cover nothing
WORDS = mv.H - SHOWN[1]


def words(text, target):
    image = Image.new("RGB", (mv.W, WORDS), mv.GROUND)
    ImageDraw.Draw(image).text((mv.W / 2, WORDS / 2 - 1), text, font=ImageFont.truetype("georgia.ttf", 42), fill=mv.BRASS, anchor="mm")
    image.save(target)


def last_sound(wav):
    """The second in which the last chord has died away."""
    told = subprocess.run(["ffmpeg", "-nostdin", "-hide_banner", "-nostats", "-i", str(wav), "-af", "silencedetect=n=-50dB:d=1", "-f", "null", "-"],
                          capture_output=True, text=True, check=True).stderr
    quiet = re.findall(r"silence_(start|end): ([\d.]+)", told)
    starts = [float(t) for kind, t in quiet if kind == "start"]
    ends = [float(t) for kind, t in quiet if kind == "end"]
    return starts[-1] if starts and (len(ends) < len(starts) or ends[-1] >= mv.length(wav) - 0.2) else mv.length(wav)


def montage(o, spec):
    o.out.mkdir(parents=True, exist_ok=True)
    said, silent, organ = make_film.moments(o.work / "film.mp4"), o.work / "film.muto.mp4", o.work / "film.wav"
    play = next(n for n, s in enumerate(spec["steps"]) if s["do"] == "play")
    cut = said[f"passo {play}"]
    def at(t):
        return t / FASTER if t < cut else cut / FASTER + t - cut
    # the pictures fade with the last chord, whatever the mouse was still doing
    filmed = min(at(mv.length(silent)) - 0.1, at(said["console"] + last_sound(organ)) + 1.5)
    total = filmed + make_film.CARD
    captions = [(at(said[f"passo {n}"]), s["says"]) for n, s in enumerate(spec["steps"]) if s.get("says")]
    inputs, graph, last = [], "", "s"
    for n, (begins, text) in enumerate(captions):
        words(text, o.work / f"parole-{n:02}.png")
        ends = captions[n + 1][0] if n + 1 < len(captions) else filmed
        inputs += ["-loop", "1", "-framerate", mv.FPS, "-t", f"{ends - begins:.3f}", "-i", o.work / f"parole-{n:02}.png"]
        fade = "" if n and captions[n - 1][1] == text else ",fade=t=in:d=0.3"
        graph += f"[{n + 1}:v]format=yuv420p{fade},setpts=PTS+{begins:.3f}/TB[c{n}];[{last}][c{n}]overlay=0:{SHOWN[1]}:eof_action=pass[o{n}];"
        last = f"o{n}"
    title = Image.new("RGBA", (mv.W, mv.H), mv.GROUND + (225,))
    draw = ImageDraw.Draw(title)
    draw.text((mv.W / 2, 450), spec["opening"][0], font=ImageFont.truetype("georgia.ttf", 180), fill=mv.BRASS, anchor="mm")
    draw.text((mv.W / 2, 620), spec["opening"][1], font=ImageFont.truetype("georgia.ttf", 54), fill=mv.INK, anchor="mm")
    title.save(o.work / "titolo.png")
    # The first picture stands still under the title, then the film begins
    still = 2.5
    card = o.work / "cartello.png"
    mv.card(spec["card"]).save(card)
    n = len(captions) + 1
    ground = "0x%02X%02X%02X" % mv.GROUND
    head = (f"[0:v]setpts='if(lt(T,{cut}),PTS/{FASTER},PTS-({cut}-{cut}/{FASTER})/TB)',fps={mv.FPS},scale={SHOWN[0]}:{SHOWN[1]}:flags=lanczos,"
            f"pad={mv.W}:{mv.H}:{(mv.W - SHOWN[0]) // 2}:0:{ground},trim=0:{filmed:.3f},setsar=1[s];")
    tail = (f"[{last}]tpad=start_mode=clone:start_duration={still},fade=t=out:st={filmed + still - 0.8:.3f}:d=0.8[f];[{n}:v]format=rgba,fade=t=out:st={still - 0.5}:d=0.6:alpha=1[t];"
            f"[f][t]overlay=0:0:eof_action=pass,fade=t=in:d=0.5,format=yuv420p,setsar=1[a];[{n + 1}:v]fps={mv.FPS},fade=t=in:d=0.6,fade=t=out:st={make_film.CARD - 1.2}:d=1.2,format=yuv420p,setsar=1[b];[a][b]concat=n=2:v=1:a=0[v]")
    mv.run("ffmpeg", "-nostdin", "-y", "-v", "error", "-i", silent, *inputs, "-loop", "1", "-framerate", mv.FPS, "-t", still + 0.2, "-i", o.work / "titolo.png", "-loop", "1", "-framerate", mv.FPS, "-t", make_film.CARD, "-i", card,
           "-filter_complex", head + graph + tail, "-map", "[v]", "-c:v", "libx264", "-preset", "veryfast", "-crf", "17", o.work / "immagini.mp4")
    # The chorale while the organ is made, then the organ itself
    begins, heard = still + cut / FASTER, cut - said["console"]
    low = mv.ORGAN_LUFS - mv.loudness(o.opening, begins)
    high = make_film.ORGAN_LUFS + 1 - mv.loudness(organ, mv.length(organ) - heard, heard)
    whole = total + still
    mv.run("ffmpeg", "-nostdin", "-y", "-v", "error", "-i", o.opening, "-ss", f"{heard:.3f}", "-i", organ, "-filter_complex",
           f"[0:a]aresample=48000,atrim=0:{begins - 0.2:.3f},volume={low:.1f}dB,afade=t=in:d=0.3,afade=t=out:st={begins - 3.2:.3f}:d=3[l];"
           f"[1:a]aresample=48000,volume={high:.1f}dB,adelay={round(begins * 1000)}:all=1[h];[l][h]amix=inputs=2:normalize=0:duration=longest,"
           f"apad=whole_dur={whole:.3f},atrim=0:{whole:.3f},alimiter=limit=0.89:level=0,aformat=channel_layouts=stereo[out]", "-map", "[out]", o.work / "suono.wav")
    mv.finish(o.work / "immagini.mp4", o.work / "suono.wav", spec, LANG, o.out)
    print(f"{whole:.1f} s; immagini {mv.length(o.work / 'immagini.mp4'):.1f} s; l'organo attacca a {begins:.1f} s")


def main():
    a = argparse.ArgumentParser()
    a.add_argument("spec", type=Path)
    for name in ("app", "library", "work", "out"):
        a.add_argument("--" + name, type=Path, required=True)
    a.add_argument("--opening", type=Path, required=True, help="the music under the making of the organ")
    a.add_argument("--screen", action="store_true", help="filmed from the screen: smooth, but nobody may touch the PC meanwhile")
    a.add_argument("--montage-only", action="store_true")
    o = a.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    spec = json.loads(o.spec.read_text(encoding="utf-8"))
    o.work.mkdir(parents=True, exist_ok=True)
    if not o.montage_only:
        film(o, spec)
    montage(o, spec)


if __name__ == "__main__":
    main()
