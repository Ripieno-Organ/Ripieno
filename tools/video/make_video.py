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
CLIP_LUFS = -18    # the organ in a scene that is a film of Ripieno playing: there it is what the video is about
ORGAN_LUFS = -22   # the organ alone, whatever organ plays: heard at the start and at the end, lowered under the voice
# The names a voice reads badly, written as their sounds (the user chose Sara and Heart, 22 Dec 2026)
SOUNDS = {
    "it": {"open source": "ˈopen sˈɔrs", "GrandOrgue": "ɡrˈan ˈɔrɡ", "OdfEdit": "ˌo dˌi ˈɛffe ˈɛdit", "OpenAIR": "ˈopen ˈɛr", "Eric Turpault": "erˈik tʊrpˈo",
           "York Minster": "jˈɔrk mˈinster", "St Albans": "sˈent ˈɔlbans", "Wikimedia Commons": "wikimˈɛdja kˈɔmmons", "Hauptwerk": "ˈauptverk",
           "GNU General Public License": "ɡnˈu dʒˈɛneral pˈablik lˈaisens", "PDF": "pˌi dˌi ˈɛffe",
           "Bureå": "bˈureo", "Kalvträsk": "kˈalvtresk", "Piteå": "pˈiteo", "Lars Palo": "lˈars pˈalo", "cache": "kˈɛʃ", "file": "fˈail", "Fourier": "furjˈe", "console": "konsˈɔlle"},
    "en": {"Ripieno": "ɹɪpjˈɛnoʊ", "GrandOrgue": "ɡɹˈænd ˈɔːɹɡ", "OdfEdit": "ˌoʊ dˌiː ˈɛf ˈɛdɪt", "OpenAIR": "ˈoʊpən ˈɛɹ", "Eric Turpault": "ˈɛɹɪk tʊɹpˈoʊ",
           "St Albans": "sˈeɪnt ˈɔːlbənz", "Hauptwerk": "hˈaʊptvɛɹk", "GNU": "ɡnˈuː", "Bureå": "bˈʊɹeɪoʊ", "Kalvträsk": "kˈælvtɹɛsk", "Piteå": "pˈiːteɪoʊ"}}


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


def loudness(path, length, skip=0.0):
    """The loudness (LUFS) of `length` seconds from `skip` on."""
    said = subprocess.run(["ffmpeg", "-hide_banner", "-nostats", "-ss", str(skip), "-t", str(length), "-i", str(path), "-af", "ebur128=framelog=quiet", "-f", "null", "-"],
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


def subtitles(cues, target):
    """cues: (start, end, text)."""
    target.write_text("".join(f"{n}\n{stamp(b)} --> {stamp(e)}\n{text}\n\n" for n, (b, e, text) in enumerate(cues, 1)), encoding="utf-8")


def sound(music, gain, voices, total, target, starts=0.0, quiet=5):
    """The voice (voices: start, wav) at speech level over the organ, which is lowered under it; `starts`: when the organ's file
    begins, `quiet`: how long it takes to fade at the end."""
    inputs = [x for _, wav in voices for x in ("-i", wav)]
    if not voices:   # the organ alone, from the first note to the last
        run("ffmpeg", "-y", "-v", "error", "-i", music, "-af", f"aresample=48000,adelay={round(starts * 1000)}:all=1,apad=whole_dur={total},atrim=0:{total},volume={gain:.1f}dB,"
            f"afade=t=out:st={total - quiet}:d={quiet},alimiter=limit=0.89:level=0,aformat=channel_layouts=stereo", "-t", total, target)
        return
    late = f"adelay={round(starts * 1000)}:all=1," if starts else ""
    graph = "".join(f"[{n + 1}:a]aresample=48000,adelay={round(at * 1000)}:all=1[v{n}];" for n, (at, _) in enumerate(voices)) + "".join(f"[v{n}]" for n in range(len(voices))) + (
        f"amix=inputs={len(voices)}:normalize=0,highpass=f=70,loudnorm=I=-16:TP=-2:LRA=7,aresample=48000,apad=whole_dur={total},"
        f"aformat=channel_layouts=stereo,asplit[voice][key];"
        f"[0:a]{late}atrim=0:{total},volume={gain:.1f}dB,afade=t=in:d=0.3,afade=t=out:st={total - quiet}:d={quiet}[organ];"
        f"[organ][key]sidechaincompress=threshold=0.01:ratio=8:attack=150:release=1200[low];"
        f"[voice][low]amix=inputs=2:normalize=0:duration=first,alimiter=limit=0.89:level=0[out]")
    run("ffmpeg", "-y", "-v", "error", "-i", music, *inputs, "-filter_complex", graph, "-map", "[out]", "-t", total, target)


def finish(pictures, audio, spec, lang, out):
    """The finished files of one language: the MP4, and the sound alone, to add as another language to one video on YouTube."""
    run("ffmpeg", "-y", "-v", "error", "-i", pictures, "-i", audio, "-c:v", "copy", "-c:a", "aac", "-b:a", "256k",
        "-metadata", "title=" + spec["title"][lang], "-metadata:s:a:0", "language=" + LANGS[lang][0], "-movflags", "+faststart",
        out / f"{spec['name']} ({lang}).mp4")
    run("ffmpeg", "-y", "-v", "error", "-i", out / f"{spec['name']} ({lang}).mp4", "-vn", "-c:a", "copy", out / f"{spec['name']} ({lang}).m4a")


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


class Clip:
    """The film of Ripieno playing that a video made of pages shows in its scene «clip»: made by make_film.py from `clip` of the
    script, whose `from` and `to` say the steps it is cut at. Both languages last the same: the longer one begins a little later."""
    def __init__(self, folder, spec):
        said = {l: {what: float(at) for at, what in (line.split("\t") for line in (folder / f"{l}.txt").read_text(encoding="utf-8").splitlines())} for l in LANGS}
        ends = {l: said[l][f"passo {spec['to']}"] for l in LANGS}
        self.folder, self.lasts = folder, min(ends[l] - said[l][f"passo {spec['from']}"] for l in LANGS)
        self.at = {l: ends[l] - self.lasts for l in LANGS}
        self.changes = ":".join(map(str, spec["changes"]))   # [w, h, x, y] of the part of the page that is put in place of another
        self.heard = {l: self.at[l] - said[l]["console"] for l in LANGS}   # the sound is recorded from the console on

    def segment(self, n, lang, target):
        # That part is filmed black for some tenths of a second, until the window has drawn it: the picture before stays
        film = ["-ss", str(self.at[lang]), "-t", str(n / FPS), "-i", str(self.folder / f"{lang}.muto.mp4")]
        said = subprocess.run(["ffmpeg", "-hide_banner", "-nostats", *film, "-vf", f"crop={self.changes},blackdetect=d=0.01:pix_th=0.12:pic_th=0.95", "-an", "-f", "null", "-"],
                              check=True, capture_output=True, text=True, encoding="utf-8").stderr
        kept = "".join(f"*not(between(t,{float(a) - 0.01:.2f},{float(b) - 0.01:.2f}))" for a, b in re.findall(r"black_start:([\d.]+) black_end:([\d.]+)", said))
        run("ffmpeg", "-y", "-v", "error", *film, "-frames:v", n,
            "-vf", f"select='1{kept}',tpad=stop_mode=clone:stop_duration=1,fps={FPS},scale={W}:{H},setsar=1,fade=t=in:d={FADE},fade=t=out:st={n / FPS - FADE}:d={FADE},format=yuv420p",
            "-c:v", "libx264", "-preset", "veryfast", "-crf", "18", target)

    def organ(self, music, starts, total, lang, target):
        """The organ of the whole video: the piece under the voice until `starts`, then what the film plays, to its last echo."""
        wav, low = self.folder / f"{lang}.wav", ORGAN_LUFS - loudness(music, starts)
        high = CLIP_LUFS - loudness(wav, self.lasts, self.heard[lang])
        run("ffmpeg", "-y", "-v", "error", "-i", music, "-ss", self.heard[lang], "-i", wav, "-filter_complex",
            f"[0:a]aresample=48000,atrim=0:{starts},volume={low:.1f}dB,afade=t=out:st={starts - 2}:d=2[a];"
            f"[1:a]aresample=48000,volume={high:.1f}dB,afade=t=in:d=0.3,adelay={round(starts * 1000)}:all=1[b];"
            f"[a][b]amix=inputs=2:normalize=0:duration=longest,apad=whole_dur={total},atrim=0:{total}[out]", "-map", "[out]", target)


def main():
    a = argparse.ArgumentParser()
    a.add_argument("spec", type=Path)
    a.add_argument("--shots", type=Path, required=True)
    a.add_argument("--music", type=Path, required=True)
    a.add_argument("--out", type=Path, required=True)
    a.add_argument("--sound-only", action="store_true", help="keep the pictures of the videos already in --out, make only the sound again")
    a.add_argument("--clip", type=Path, help="the folder of the films made by make_film.py, for a script with «clip»")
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

    clip = Clip(o.clip, spec["clip"]) if "clip" in spec else None
    # The plan: when each scene starts and how long it lasts, the same for both languages
    plan, t = [], 0.0
    for i, scene in enumerate(spec["scenes"]):
        spoken = max(sum(seconds(work / f"{l}-{i}-{j}.wav") + GAP for j in range(len(scene[l]))) for l in LANGS)
        lead = spec["music"]["intro"] if i == 0 else SCENE_PAUSE
        plan.append((t, clip.lasts if "clip" in scene else max(lead + spoken + SCENE_PAUSE, scene.get("lasts", 0))))
        t += plan[-1][1]
    total = t + spec["music"]["outro"]

    # Every scene of both languages is drawn by a process of its own, half of the processors left to the PC
    cuts = [round(start * FPS) for start, _ in plan] + [round(total * FPS)]
    with ProcessPoolExecutor(max(1, (os.cpu_count() or 2) // 2)) as pool:
        jobs = [pool.submit(clip.segment, cuts[i + 1] - cuts[i], lang, work / f"{lang}-{i}.mp4") if "clip" in scene else
                pool.submit(segment, scene, cuts[i + 1] - cuts[i], i == len(plan) - 1, lang, o.shots, work / f"{lang}-{i}.mp4")
                for lang in LANGS for i, scene in enumerate(spec["scenes"]) if not o.sound_only]
        for job in jobs:
            job.result()

    filmed = next((at for (at, _), scene in zip(plan, spec["scenes"]) if "clip" in scene), None)
    gain = 0 if clip else ORGAN_LUFS - loudness(o.music, total)
    print(f"organo {gain:+.1f} dB")

    def one(lang):
        cues, voices = [], []
        for i, scene in enumerate(spec["scenes"]):
            at = plan[i][0] + (spec["music"]["intro"] if i == 0 else SCENE_PAUSE)
            for j, text in enumerate(scene[lang]):
                wav = work / f"{lang}-{i}-{j}.wav"
                voices.append((at, wav))
                cues.append((at, at + seconds(wav), text))
                at += seconds(wav) + GAP
        subtitles(cues, o.out / f"{spec['name']} ({lang}).srt")
        organ = o.music
        if clip:
            organ = work / f"{lang}-organo.wav"
            clip.organ(o.music, filmed, total, lang, organ)
        sound(organ, gain, voices, total, work / f"{lang}.wav")
        (work / f"{lang}.txt").write_text("".join(f"file '{lang}-{i}.mp4'\n" for i in range(len(plan))))
        pictures = ["-i", o.out / f"{spec['name']} ({lang}).mp4", "-map", "0:v"] if o.sound_only else ["-f", "concat", "-i", work / f"{lang}.txt"]
        run("ffmpeg", "-y", "-v", "error", *pictures, "-c", "copy", work / f"{lang}.mp4")
        if abs(length(work / f"{lang}.mp4") - total) > 0.1:
            raise RuntimeError("le immagini non durano quanto l'audio: rifare il video intero")
        finish(work / f"{lang}.mp4", work / f"{lang}.wav", spec, lang, o.out)

    with ThreadPoolExecutor() as pool:   # the two languages at the same time
        list(pool.map(one, LANGS))

    shutil.rmtree(work, ignore_errors=True)   # only after everything is made: a failed run leaves its pieces to look at
    print(f"{total:.1f} s; scene: " + ", ".join(f"{b:.1f}" for b, _ in plan))


if __name__ == "__main__":
    main()
