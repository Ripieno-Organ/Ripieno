"""A MIDI piece laid out for the hands and the feet of an organist, for a film where every key is seen (24 Dec 2026).

Mutopia's organ MIDIs imitate the stops with tracks doubled at the octave, and the chorale of BWV 650 is written where it
sounds, not where the feet play it. `film.arrange` in the script of a video says what stays:

    {"source": "Canti/<piece>.cantoRipieno",
     "tracks": {"<number>": {"name": "pedal", "shift": -12}},   the tracks kept (others silent), their name, semitones
     "second": <number>,                                         the track of the second keyboard
     "ticks": [from, to], "bars": <number>}                      only this part of the piece (MIDI ticks), so many bars long

The notes themselves are never changed. The canto written is of the film alone: those of the repository stay as they are.
"""
import json
import struct
import zipfile


def _length(data, at):
    value = 0
    while True:
        byte = data[at]
        at += 1
        value = value << 7 | byte & 127
        if byte < 128:
            return value, at


def _written(value):
    out = [value & 127]
    while value := value >> 7:
        out.append(value & 127 | 128)
    return bytes(reversed(out))


def _track(data, choice, part=(0, float("inf"))):
    """One track again: its notes only when it is kept, moved by `shift`; tempos, bars and the rest as they were.
    Of a `part` stay the notes that begin in it; what was set before it (tempo, bars) is set at its start."""
    open_notes = set()
    at = tick = last = status = 0
    out = bytearray()

    def put(event):
        nonlocal last
        now = max(0, min(tick, part[1]) - part[0])
        out.extend(_written(now - last) + event)
        last = now
    if choice and "name" in choice:
        name = choice["name"].encode("ascii")
        put(b"\xff\x03" + _written(len(name)) + name)
    while at < len(data):
        wait, at = _length(data, at)
        tick += wait
        if data[at] >= 128:
            status = data[at]
            at += 1
        if status in (0xff, 0xf0, 0xf7):
            head = bytes([status])
            kind = data[at] if status == 0xff else None
            if kind is not None:
                head += data[at:at + 1]
                at += 1
            size, at = _length(data, at)
            if not (kind == 3 and choice and "name" in choice) and not (kind == 0x51 and tick >= part[1]):
                put(head + _written(size) + data[at:at + size])
            at += size
            continue
        size = 1 if status >> 4 in (12, 13) else 2
        body = bytearray(data[at:at + size])
        at += size
        if status >> 4 in (8, 9):
            if choice is None:
                continue
            key = (status & 15, body[0])
            if status >> 4 == 9 and body[1]:
                if not part[0] <= tick < part[1]:
                    continue
                open_notes.add(key)
            elif key in open_notes:
                open_notes.remove(key)
            else:
                continue   # the end of a note that is not in the part
            body[0] += choice.get("shift", 0)
        put(bytes([status]) + body)
    return bytes(out)


def make(repo, plan, target):
    with zipfile.ZipFile(repo / plan["source"]) as source:
        canto = json.loads(source.read("canto.json").decode("utf-8-sig"))
        data = source.read("musica.mid")
    out, at, number = bytearray(data[:14]), 14, 0
    while at < len(data):
        size = struct.unpack(">I", data[at + 4:at + 8])[0]
        body = data[at + 8:at + 8 + size]
        choice = plan["tracks"].get(str(number))
        body = _track(body, choice, plan.get("ticks", (0, float("inf"))))
        out += b"MTrk" + struct.pack(">I", len(body)) + body
        at += 8 + size
        number += 1
    canto["File"] = target.name
    if "bars" in plan:
        canto["Sections"][-1]["ToBar"] = plan["bars"]
    canto["SecondManualTrack"] = plan.get("second", -1)
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as made:
        made.writestr("canto.json", json.dumps(canto, ensure_ascii=False, indent=2))
        made.writestr("musica.mid", bytes(out))
