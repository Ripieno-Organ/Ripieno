"""Counts the pictures that really change each second in a film: count_pictures.py film.mp4 [from] [to] [step]. Middle of a 1920x1080 window, ffmpeg in PATH."""
import subprocess
import sys

import numpy as np

W, H, SECONDS = 320, 250, 4


def count(film, at, crop="640:500:640:150"):
    raw = subprocess.run(["ffmpeg", "-nostdin", "-v", "error", "-ss", str(at), "-i", film, "-t", str(SECONDS), "-vf", f"crop={crop},scale={W}:{H},format=gray",
                          "-f", "rawvideo", "-"], capture_output=True, check=True).stdout
    pictures = np.frombuffer(raw, np.uint8).reshape(-1, H, W).astype(int)
    changed = [(abs(b - a) > 12).sum() > 3 for a, b in zip(pictures, pictures[1:])]
    longest = still = 1
    for c in changed:
        still = 1 if c else still + 1
        longest = max(longest, still)
    return len(pictures) / SECONDS, sum(changed) / SECONDS, longest


if __name__ == "__main__":
    first, last, step = (int(a) for a in (sys.argv[2:5] + ["80", "330", "6"][len(sys.argv[2:5]):]))
    for t in range(first, last, step):
        print(t, "pictures/s %.0f, changes/s %.1f, longest still %d pictures" % count(sys.argv[1], t))
