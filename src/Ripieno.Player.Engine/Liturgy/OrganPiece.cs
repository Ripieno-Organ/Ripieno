using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// An organ piece played as written for the organ (7 Nov 2026, user: Bach is not a hymn on one keyboard, it needs the
/// manuals and the pedal). The MIDI files of the Mutopia Project imitate a registration with extra tracks that double a
/// staff an octave or two away (a 16' under the pedal, a 4' over the hands) and sometimes write the pedal an octave low:
/// on a real organ the stops give those octaves, so the copies go and every staff sounds where it is written.
/// </summary>
public static class OrganPiece
{
    /// <summary>Lowest key of an organ keyboard and of the pedal (C, MIDI 36).</summary>
    private const int LowestKey = 36;

    /// <summary>
    /// The piece without the octave copies: tracks with the same notes at the same times, a whole number of octaves apart,
    /// keep one (the lowest that fits the keyboards, else the highest) with the first name the copies had. A staff still
    /// below the keyboards goes up by octaves. Track numbers stay the same; the copies are left without notes.
    /// </summary>
    public static MidiSong Clean(MidiSong song)
    {
        int tracks = song.TrackNames.Count;
        var onsets = new List<(long Tick, int Pitch)>[tracks];
        for (int t = 0; t < tracks; t++) onsets[t] = new();
        foreach (var e in song.Events)
            if (e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0 && (uint)e.Track < (uint)tracks) onsets[e.Track].Add((e.Tick, e.Data1));
        foreach (var list in onsets) list.Sort();   // a chord's notes in the same order in every copy

        var dropped = new bool[tracks];
        var shift = new int[tracks];
        var names = song.TrackNames.ToArray();
        bool folded = false;
        for (int t = 0; t < tracks; t++)
        {
            if (dropped[t] || onsets[t].Count == 0) continue;
            var group = new List<int> { t };
            for (int u = t + 1; u < tracks; u++)
                if (!dropped[u] && OctaveCopy(onsets[t], onsets[u])) group.Add(u);
            int keep = group.Where(g => onsets[g].Min(n => n.Pitch) >= LowestKey).OrderBy(g => onsets[g][0].Pitch).Cast<int?>().FirstOrDefault()
                       ?? group.OrderByDescending(g => onsets[g].Min(n => n.Pitch)).First();
            foreach (int g in group)
                if (g != keep) { dropped[g] = true; if (names[keep].Trim().Length == 0) names[keep] = names[g]; }
            // the staff goes up by whole octaves until nearly all of it is on the keys: a few notes still under them go up
            // alone below, never the whole staff an octave too high for them (18 Dec 2026, Suzuki's BWV 579 writes the
            // pedal from B 23 to d 50: raised to 47-74 it ran over the pedalboard)
            int under(int s) => onsets[keep].Count(n => n.Pitch + s < LowestKey);
            while (under(shift[keep]) > onsets[keep].Count / 20) shift[keep] += 12;   // at most 1 note in 20
            if (under(shift[keep]) > 0) folded = true;
        }
        if (!dropped.Any(d => d) && shift.All(s => s == 0) && !folded) return song;

        var events = new List<MidiSongEvent>(song.Events.Count);
        foreach (var e in song.Events)
        {
            bool note = e.Kind is MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff;
            if (note && (uint)e.Track < (uint)tracks)
            {
                if (dropped[e.Track]) continue;
                int pitch = e.Data1 + shift[e.Track];
                while (pitch < LowestKey) pitch += 12;   // the few notes still under the keys, an octave up on their own
                if (pitch != e.Data1) { events.Add(e with { Data1 = Math.Min(127, pitch) }); continue; }
            }
            events.Add(e);
        }
        return new MidiSong
        {
            Events = events, TrackNames = names, Division = song.Division, Tempos = song.Tempos,
            TimeSignatures = song.TimeSignatures, KeySignatures = song.KeySignatures, BarStarts = song.BarStarts, Sections = song.Sections,
        };
    }

    /// <summary>Same attacks at the same ticks, every pitch the same whole number of octaves away (0 = a plain duplicate).</summary>
    private static bool OctaveCopy(List<(long Tick, int Pitch)> a, List<(long Tick, int Pitch)> b)
    {
        if (a.Count != b.Count || a.Count == 0) return false;
        int interval = b[0].Pitch - a[0].Pitch;
        // A 16', 4' or 2' copy is one or two octaves away; a voice three octaves off is another part (a canon, a sequence)
        if (interval % 12 != 0 || Math.Abs(interval) > 24) return false;
        for (int i = 0; i < a.Count; i++)
            if (a[i].Tick != b[i].Tick || b[i].Pitch - a[i].Pitch != interval) return false;
        return true;
    }

    /// <summary>A staff for the feet: «Pedale», «Ped.», «pedal», «feet», «Füße».</summary>
    public static bool IsFeetName(string name)
    {
        string n = name.ToLowerInvariant().Trim();
        return HymnVoicing.IsPedalName(n) || n.StartsWith("feet") || n.StartsWith("füß") || n.StartsWith("fuss");
    }
}
