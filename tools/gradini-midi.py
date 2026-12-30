#!/usr/bin/env python3
"""gradini.mid: more and more keys held at once (6 to 146) over three manuals and the pedal, 9 seconds a step, the chord
struck again four times a second: at how many keys does the PC begin to be late. Channel 1 = first manual, the last = pedal."""
import sys

STEPS = [6, 12, 24, 48, 87, 146]
MANUALS, LOWEST, KEYS, PEDALS = 3, 36, 54, 27
TICKS, PER_SECOND = 480, 960   # 120 to the minute


def vlq(n):
    out = [n & 127]
    while n := n >> 7: out.insert(0, n & 127 | 128)
    return bytes(out)


def spread(count, low, room):
    return [low + i * room // count for i in range(count)]


events, now = [], 0
for total in STEPS:
    feet = min(PEDALS, max(1, total // 6))
    hands, chords = total - feet, []
    for m in range(MANUALS):
        n = hands // MANUALS + (m < hands % MANUALS)
        chords += [(m, k) for k in spread(n, LOWEST, KEYS)]
    chords += [(MANUALS, k) for k in spread(feet, LOWEST, PEDALS)]
    assert len(set(chords)) == total
    for i in range(36):
        at = now + i * PER_SECOND // 4
        events += [(at, 1, 0x90 | c, k, 100) for c, k in chords] + [(at + PER_SECOND // 4 - 20, 0, 0x80 | c, k, 0) for c, k in chords]
    now += 9 * PER_SECOND
events.sort()
track, last = bytearray(b'\x00\xff\x51\x03\x07\xa1\x20'), 0
for at, _, status, key, speed in events:
    track += vlq(at - last) + bytes([status, key, speed])
    last = at
track += b'\x00\xff\x2f\x00'
with open(sys.argv[1], 'wb') as f:
    f.write(b'MThd' + (6).to_bytes(4, 'big') + (0).to_bytes(2, 'big') + (1).to_bytes(2, 'big') + TICKS.to_bytes(2, 'big') + b'MTrk' + len(track).to_bytes(4, 'big') + track)
