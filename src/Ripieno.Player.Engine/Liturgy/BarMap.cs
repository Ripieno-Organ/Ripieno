using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// The written bars of a song, numbered from 1 as the organist reads them: from the score's own measures when the
/// song knows them (MusicXML, where a pickup bar is short), else from the MIDI time signatures (4/4 when there is none).
/// </summary>
public sealed class BarMap
{
    private readonly MidiSong _song;
    private readonly List<long> _starts;   // start tick of every bar, plus one past the end of the last

    public BarMap(MidiSong song)
    {
        _song = song;
        long end = song.Events.Count == 0 ? 0 : song.Events.Max(e => e.Tick);
        if (song.BarStarts.Count > 0)
        {
            _starts = song.BarStarts.OrderBy(t => t).ToList();
            long last = _starts[^1];
            long length = _starts.Count > 1 ? last - _starts[^2] : BarLength(last);
            // 10 Nov 2026, user (Magnificat: «tra la prima strofa e l'altra hai messo la pausa, nell'originale non c'è»):
            // a song that starts on an upbeat ends on a short bar, the two making one whole bar; the last bar lasts what the
            // upbeat leaves, so the next stanza's upbeat follows in time instead of after a beat of silence
            if (_starts.Count > 2)
            {
                long upbeat = _starts[1] - _starts[0], whole = BarLength(_starts[0]);
                long shortLast = BarLength(last) - upbeat;
                if (upbeat > 0 && upbeat < whole && shortLast > 0 && end <= last + shortLast) length = shortLast;
            }
            _starts.Add(Math.Max(end, last + length));
            return;
        }
        _starts = new List<long>();
        long at = 0;
        do
        {
            _starts.Add(at);
            at += Math.Max(1, BarLength(at));
        } while (at <= end);
        _starts.Add(at);
    }

    /// <summary>How many bars the song has.</summary>
    public int Count => _starts.Count - 1;

    /// <summary>The time signature in force at <paramref name="tick"/>.</summary>
    public MidiTimeSignature MeterAt(long tick)
    {
        var meter = new MidiTimeSignature(0, 4, 4);
        foreach (var m in _song.TimeSignatures)
        {
            if (m.Tick > tick) break;
            meter = m;
        }
        return meter;
    }

    /// <summary>Ticks of one beat (the time signature's unit) at <paramref name="tick"/>.</summary>
    public long BeatLength(long tick)
    {
        var m = MeterAt(tick);
        return Math.Max(1, (long)_song.Division * 4 / Math.Max(1, m.BeatUnit));
    }

    private long BarLength(long tick) => BeatLength(tick) * Math.Max(1, MeterAt(tick).Beats);

    /// <summary>
    /// The tick of beat <paramref name="beat"/> (1-based) of bar <paramref name="bar"/> (1-based). Bars past the end
    /// give the end of the song, so "up to the last bar" is always reachable.
    /// </summary>
    public long TickAt(int bar, int beat = 1)
    {
        if (bar < 1) return 0;
        if (bar > Count) return _starts[^1];
        long start = _starts[bar - 1];
        long tick = start + (Math.Max(1, beat) - 1) * BeatLength(start);
        return Math.Min(tick, _starts[bar]);
    }

    /// <summary>Bar and beat (both 1-based) of a tick.</summary>
    public (int Bar, int Beat) At(long tick)
    {
        int i = _starts.BinarySearch(tick);
        if (i < 0) i = ~i - 1;
        i = Math.Clamp(i, 0, Count - 1);
        long start = _starts[i];
        return (i + 1, (int)((tick - start) / BeatLength(start)) + 1);
    }
}
