"""Subtitles of a video in a language without a voice of its own (Hungarian, German, Spanish, French).

    py tools/video/subtitles.py hu <folder of the videos> [script ...]

The words are the script's own («hu» beside «it» and «en» in <script>.json); the times are those of the English
subtitles made by make_video.py, because the film watched is the English one. Without scripts: every one that says
something in that language. Writes «<name> (hu).srt» beside the English file.
"""
import json
import re
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent


def lines(spec, lang):
    """What the voice says, in its order: the scenes, or the steps of a film and then its closing words."""
    parts = spec.get("scenes", []) + spec.get("steps", []) + [spec.get("closing", {})]
    return [text for part in parts for text in part.get(lang, [])]


def main():
    sys.stdout.reconfigure(encoding="utf-8")
    lang, folder, asked = sys.argv[1], Path(sys.argv[2]), sys.argv[3:]
    for file in [HERE / f"{n}.json" for n in asked] or sorted(HERE.glob("*.json")):
        spec = json.loads(file.read_text(encoding="utf-8"))
        if not asked and not (isinstance(spec, dict) and lines(spec, lang)):   # nothing said in it: a film of music, a plan
            continue
        english = (folder / f"{spec['name']} (en).srt").read_text(encoding="utf-8")
        cues = re.findall(r"^\d+\n(\S+ --> \S+)\n(.+?)\n\n", english, re.M | re.S)
        said, words = lines(spec, "en"), lines(spec, lang)
        # one line for each English one, and the English file still that of this script: else the words would slip
        if [text for _, text in cues] != said or len(words) != len(said):
            raise SystemExit(f"{file.name}: {len(cues)} cues, {len(said)} English lines, {len(words)} «{lang}» lines, or other words")
        target = folder / f"{spec['name']} ({lang}).srt"
        target.write_text("".join(f"{n}\n{when}\n{text}\n\n" for n, ((when, _), text) in enumerate(zip(cues, words), 1)), encoding="utf-8")
        print(f"{target.name}: {len(words)}")


main()
