"""Builds a demonstration video of Ripieno from its page shots, in Italian and English.

  python make_video.py <video.json> --shots <folder> --music <brano.wav> --out <folder>

<folder>/it and <folder>/en hold the pages drawn by Ripieno (--scatti, with RIPIENO_SCATTI_LINGUA, _MISURA and
RIPIENO_SCATTI_SCALA=2). Both languages share the same scene lengths (the longer voice wins); each language gets an MP4
with its own pages, its subtitles (SRT) and its sound alone (M4A). See LEGGIMI.md.
"""
import argparse, hashlib, json, os, re, shutil, subprocess, sys, tempfile, wave
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

W, H, FPS, SCALE = 1920, 1080, 30, 2
LANGS = {"it": ("ita", "Italiano", "if_sara"), "en": ("eng", "English", "af_heart")}
GAP, SCENE_PAUSE, FADE = 0.45, 1.0, 0.5
GROUND, BRASS, INK = (23, 19, 14), (201, 162, 90), (240, 232, 216)
VOICES = Path(os.environ.get("LOCALAPPDATA", "")) / "RipienoVideo"   # filled by prepara.ps1
SPEED = 0.95
ORGAN_LUFS = -22   # the organ alone, whatever organ plays: heard at the start and at the end, lowered under the voice
# The names a voice reads badly, written as their sounds (the user chose Sara and Heart, 22 Dec 2026)
SOUNDS = {
    "it": {"open source": "ˈopen sˈɔrs", "GrandOrgue": "ɡrˈan ˈɔrɡ", "OdfEdit": "ˌo dˌi ˈɛffe ˈɛdit", "OpenAIR": "ˈopen ˈɛr", "Eric Turpault": "erˈik tʊrpˈo",
           "York Minster": "jˈɔrk mˈinster", "St Albans": "sˈent ˈɔlbans", "Wikimedia Commons": "wikimˈɛdja kˈɔmmons", "Hauptwerk": "ˈauptverk",
           "GNU General Public License": "ɡnˈu dʒˈɛneral pˈablik lˈaisens", "PDF": "pˌi dˌi ˈɛffe",
           "Bureå": "bˈureo", "Lars Palo": "lˈars pˈalo", "cache": "kˈɛʃ", "file": "fˈail", "Fourier": "furjˈe", "console": "konsˈɔlle"},
    "en": {"Ripieno": "ɹɪpjˈɛnoʊ", "GrandOrgue": "ɡɹˈænd ˈɔːɹɡ", "OdfEdit": "ˌoʊ dˌiː ˈɛf ˈɛdɪt", "OpenAIR": "ˈoʊpən ˈɛɹ", "Eric Turpault": "ˈɛɹɪk tʊɹpˈoʊ",
           "St Albans": "sˈeɪnt ˈɔːlbənz", "Hauptwerk": "hˈaʊptvɛɹk", "GNU": "ɡnˈuː", "Bureå": "bˈʊɹeɪoʊ"}}


def run(*args):
    subprocess.run([str(a) for a in args], check=True)


def speak(items):
    """items: (language, text, wav), said by Kokoro on this PC; what was said once with the same sounds is kept in «voci»."""
    import soundfile
    from kokoro_onnx import Kokoro
    kept = VOICES / "voci"
    kept.mkdir(exist_ok=True)
    kokoro = Kokoro(str(VOICES / "kokoro-v1.0.onnx"), str(VOICES / "voices-v1.0.bin"))
    for lang, text, wav in items:
        accent = "it" if lang == "it" else "en-us"
        said = ""
        for part in re.split("(" + "|".join(map(re.escape, SOUNDS[lang])) + ")", text):
            if part in SOUNDS[lang]:
                said += SOUNDS[lang][part]
            elif re.search(r"\w", part):   # the spaces at the ends are kept: the phonemizer eats them
                said += " " * part.startswith(" ") + kokoro.tokenizer.phonemize(part, accent).strip() + " " * part.endswith(" ")
            else:
                said += part
        print("  " + said)
        saved = kept / (hashlib.sha1(f"{LANGS[lang][2]}|{SPEED}|{said}".encode()).hexdigest() + ".wav")
        if not saved.exists():
            samples, rate = kokoro.create(said, voice=LANGS[lang][2], speed=SPEED, lang=accent, is_phonemes=True)
            part = saved.with_suffix(".part")
            soundfile.write(str(part), samples, rate, subtype="PCM_16", format="WAV")
            part.replace(saved)
        shutil.copyfile(saved, wav)


def loudness(path, length):
    """The loudness (LUFS) of the first `length` seconds."""
    said = subprocess.run(["ffmpeg", "-hide_banner", "-nostats", "-t", str(length), "-i", str(path), "-af", "ebur128=framelog=quiet", "-f", "null", "-"],
                          check=True, capture_output=True, text=True, encoding="utf-8").stderr
    return float(re.findall(r"I:\s+(-?[\d.]+) LUFS", said)[-1])


def seconds(path):
    with wave.open(str(path)) as w:
        return w.getnframes() / w.getframerate()


def length(video):
    return float(subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", str(video)],
                                check=True, capture_output=True, text=True).stdout)


def stamp(t):
    ms = round(t * 1000)
    return f"{ms // 3600000:02}:{ms // 60000 % 60:02}:{ms // 1000 % 60:02},{ms % 1000:03}"


def card(lines):
    image = Image.new("RGB", (W, H), GROUND)
    draw = ImageDraw.Draw(image)
    y = 300
    for i, line in enumerate(lines):
        font = ImageFont.truetype("georgia.ttf" if i == 0 else "segoeui.ttf", 96 if i == 0 else 38 if i == 1 else 30)
        draw.text((W / 2, y), line, font=font, fill=BRASS if i == 0 else INK, anchor="mt")
        y += 150 if i == 0 else 70 if i == 1 else 52
    return image


def shown(scene, lang, shots):
    """The page files of a scene: none for a card, one, or many («pages»: one after the other for the same time)."""
    names = [] if "card" in scene else scene.get("pages") or [scene["page"]]
    return [shots / lang / (name + ".png") for name in names]


def picture(scene, lang, shots, page=0):
    if "card" in scene:
        return card(scene["card"][lang]), None
    image = Image.open(shown(scene, lang, shots)[page]).convert("RGB")
    if "focus" in scene:   # [from x, to x] of the column spoken about: what is beside it goes nearly dark
        left, right = (v * SCALE for v in scene["focus"])
        dark = Image.blend(Image.new("RGB", image.size, GROUND), image, 0.12)
        dark.paste(image.crop((left, 0, right, image.height)), (left, 0))
        image = dark
    return image, (scene["from"], scene["to"])


def segment(scene, n, last, lang, shots, target):
    """One scene. Every frame is drawn here: the crop moves by fractions of a pixel, with no jitter. A scene drawn once
    with the same page, movement and length is kept in «scene»: a change to a video draws only what changed."""
    pages = shown(scene, lang, shots)
    page = b"".join(p.read_bytes() for p in pages)
    what = {k: scene.get(k) for k in ("from", "to", "focus")} | {"card": scene.get("card", {}).get(lang), "n": n, "last": last,
            "tool": hashlib.sha1(Path(__file__).read_bytes()).hexdigest()}
    kept = VOICES / "scene" / (hashlib.sha1(json.dumps(what, sort_keys=True).encode() + page).hexdigest() + ".mp4")
    if kept.exists():
        shutil.copyfile(kept, target)
        return
    ff = subprocess.Popen(["ffmpeg", "-y", "-v", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}", "-r", str(FPS), "-i", "-",
                           "-c:v", "libx264", "-preset", "veryfast", "-crf", "18", "-threads", "2", "-pix_fmt", "yuv420p", str(target)], stdin=subprocess.PIPE)
    black = Image.new("RGB", (W, H), GROUND)
    image, move = picture(scene, lang, shots)
    still, turn, turned = None, 0, None   # turned: the page before, fading into the one after it
    for k in range(n):
        if len(pages) > 1 and k * len(pages) // n != turn:
            turn, turned, still = k * len(pages) // n, (k, frame), None
            image, move = picture(scene, lang, shots, turn)
        if move is None:
            frame = image
        else:
            p = min(1, max(0, (k / FPS - 1.0) / max(0.1, n / FPS - 2.5)))   # still at both ends, to be read
            p = p * p * (3 - 2 * p)
            x, y, w = (a + (b - a) * p for a, b in zip(*move))
            if still is None or still[0] != (x, y, w):
                box = tuple(v * SCALE for v in (x, y, x + w, y + w * H / W))
                still = ((x, y, w), image.resize((W, H), Image.Resampling.BICUBIC, box=box))
            frame = still[1]
            if turned and k - turned[0] < 0.25 * FPS:
                frame = Image.blend(turned[1], frame, (k - turned[0] + 1) / (0.25 * FPS + 1))
        light = min(1, (k + 1) / (FADE * FPS), (n - k) / ((2.0 if last else FADE) * FPS))
        ff.stdin.write((frame if light >= 1 else Image.blend(black, frame, light)).tobytes())
    ff.stdin.close()
    if ff.wait() != 0:
        raise RuntimeError("ffmpeg: fotogrammi non scritti")
    kept.parent.mkdir(exist_ok=True)
    part = kept.with_name(f"{kept.stem}-{os.getpid()}.part")
    shutil.copyfile(target, part)
    part.replace(kept)


def main():
    a = argparse.ArgumentParser()
    a.add_argument("spec", type=Path)
    a.add_argument("--shots", type=Path, required=True)
    a.add_argument("--music", type=Path, required=True)
    a.add_argument("--out", type=Path, required=True)
    a.add_argument("--sound-only", action="store_true", help="keep the pictures of the videos already in --out, make only the sound again")
    o = a.parse_args()
    sys.stdout.reconfigure(encoding="utf-8")
    spec = json.loads(o.spec.read_text(encoding="utf-8"))
    o.out.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="ripieno-video-"))

    items = []
    for lang in LANGS:
        for i, scene in enumerate(spec["scenes"]):
            for j, text in enumerate(scene[lang]):
                items.append((lang, text, work / f"{lang}-{i}-{j}.wav"))
    speak(items)

    # The plan: when each scene starts and how long it lasts, the same for both languages
    plan, t = [], 0.0
    for i, scene in enumerate(spec["scenes"]):
        spoken = max(sum(seconds(work / f"{l}-{i}-{j}.wav") + GAP for j in range(len(scene[l]))) for l in LANGS)
        lead = spec["music"]["intro"] if i == 0 else SCENE_PAUSE
        plan.append((t, max(lead + spoken + SCENE_PAUSE, scene.get("lasts", 0))))
        t += plan[-1][1]
    total = t + spec["music"]["outro"]

    # Every scene of both languages is drawn by a process of its own, half of the processors left to the PC
    cuts = [round(start * FPS) for start, _ in plan] + [round(total * FPS)]
    with ProcessPoolExecutor(max(1, (os.cpu_count() or 2) // 2)) as pool:
        jobs = [pool.submit(segment, scene, cuts[i + 1] - cuts[i], i == len(plan) - 1, lang, o.shots, work / f"{lang}-{i}.mp4")
                for lang in LANGS for i, scene in enumerate(spec["scenes"]) if not o.sound_only]
        for job in jobs:
            job.result()

    gain = ORGAN_LUFS - loudness(o.music, total)
    print(f"organo {gain:+.1f} dB")

    def one(lang):
        cues, inputs, delays = [], [], []
        for i, scene in enumerate(spec["scenes"]):
            at = plan[i][0] + (spec["music"]["intro"] if i == 0 else SCENE_PAUSE)
            for j, text in enumerate(scene[lang]):
                wav = work / f"{lang}-{i}-{j}.wav"
                n = len(cues)
                inputs += ["-i", wav]
                delays.append(f"[{n + 1}:a]aresample=48000,adelay={round(at * 1000)}:all=1[v{n}]")
                cues.append((at, at + seconds(wav), text))
                at += seconds(wav) + GAP
        srt = "".join(f"{n}\n{stamp(b)} --> {stamp(e)}\n{text}\n\n" for n, (b, e, text) in enumerate(cues, 1))
        (o.out / f"{spec['name']} ({lang}).srt").write_text(srt, encoding="utf-8")
        # The voice at speech level, the organ ducked under it, the whole at the loudness YouTube plays (-14 LUFS)
        graph = ";".join(delays) + ";" + "".join(f"[v{n}]" for n in range(len(cues))) + (
            f"amix=inputs={len(cues)}:normalize=0,highpass=f=70,loudnorm=I=-16:TP=-2:LRA=7,aresample=48000,apad=whole_dur={total},"
            f"aformat=channel_layouts=stereo,asplit[voice][key];"
            f"[0:a]atrim=0:{total},volume={gain:.1f}dB,afade=t=in:d=0.3,afade=t=out:st={total - 5}:d=5[organ];"
            f"[organ][key]sidechaincompress=threshold=0.01:ratio=8:attack=150:release=1200[low];"
            f"[voice][low]amix=inputs=2:normalize=0:duration=first,alimiter=limit=0.89:level=0[out]")
        run("ffmpeg", "-y", "-v", "error", "-i", o.music, *inputs, "-filter_complex", graph, "-map", "[out]", "-t", total, work / f"{lang}.wav")
        (work / f"{lang}.txt").write_text("".join(f"file '{lang}-{i}.mp4'\n" for i in range(len(plan))))
        pictures = ["-i", o.out / f"{spec['name']} ({lang}).mp4", "-map", "0:v"] if o.sound_only else ["-f", "concat", "-i", work / f"{lang}.txt"]
        run("ffmpeg", "-y", "-v", "error", *pictures, "-c", "copy", work / f"{lang}.mp4")
        if abs(length(work / f"{lang}.mp4") - total) > 0.1:
            raise RuntimeError("le immagini non durano quanto l'audio: rifare il video intero")
        run("ffmpeg", "-y", "-v", "error", "-i", work / f"{lang}.mp4", "-i", work / f"{lang}.wav", "-c:v", "copy", "-c:a", "aac", "-b:a", "256k",
            "-metadata", "title=" + spec["title"][lang], "-metadata:s:a:0", "language=" + LANGS[lang][0], "-movflags", "+faststart",
            o.out / f"{spec['name']} ({lang}).mp4")
        # The sound alone, to add as another language to one video on YouTube
        run("ffmpeg", "-y", "-v", "error", "-i", o.out / f"{spec['name']} ({lang}).mp4", "-vn", "-c:a", "copy", o.out / f"{spec['name']} ({lang}).m4a")

    with ThreadPoolExecutor() as pool:   # the two languages at the same time
        list(pool.map(one, LANGS))

    print(f"{total:.1f} s; scene: " + ", ".join(f"{b:.1f}" for b, _ in plan))


if __name__ == "__main__":
    main()
