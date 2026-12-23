using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>One phrase of the hymn with its own notes: the tune and what the file plays under it, times from the phrase start.</summary>
public sealed record PhraseMaterial(double Start, double End, List<WrittenNote> Melody, List<WrittenNote> Accompaniment)
{
    public double Length => End - Start;

    /// <summary>Every note of the phrase as written.</summary>
    public IEnumerable<WrittenNote> AsWritten => Melody.Concat(Accompaniment);
}

/// <summary>
/// The hymn's own material for one verse, the stuff an organist improvises on: the tune cut into phrases, the
/// accompaniment the file has under each phrase, the chord the hymn begins with, and the tail that closes it.
/// Everything the organist adds around the hymn (intonation, closing, continuation) is built from here, so it
/// always sounds like the hymn being sung and never like a generic formula.
/// </summary>
public sealed class HymnMaterial
{
    private const double OnsetWindow = 0.04;

    public MusicalKey Key { get; }
    public double Beat { get; }
    public double Start { get; }
    public double End { get; }
    public IReadOnlyList<PhraseMaterial> Phrases { get; }

    public HymnMaterial(MidiSong hymn, double verseStart, double verseEnd)
    {
        Key = KeyFinder.Find(hymn);
        Beat = Harmony.Beat(hymn);
        Start = verseStart;
        End = verseEnd;
        var ends = Harmony.PhraseEnds(hymn, verseStart, verseEnd);
        var melody = VerseFinder.Melody(hymn).Where(m => m.Seconds >= verseStart - 0.02 && m.Seconds < verseEnd).ToList();
        var notes = new SongNotes(hymn).Notes;
        int bassTrack = Harmony.BassTrack(hymn);
        var phrases = new List<PhraseMaterial>();
        double start = melody.Count > 0 ? melody[0].Seconds : verseStart;   // the tune, not the silence or drums before it
        foreach (double end in ends)
        {
            var phrase = Cut(start, end, melody, notes, bassTrack);
            if (phrase.Melody.Count >= 2) phrases.Add(phrase);
            start = end;
        }
        Phrases = phrases;
    }

    /// <summary>
    /// The incipit the choir recognises: the first phrases as written until at least <paramref name="minNotes"/> notes of
    /// the tune and <paramref name="minBeats"/> beats have sounded (one phrase when it is long enough). Times from 0.
    /// </summary>
    public List<WrittenNote> Incipit(int minNotes = 5, double minBeats = 6)
    {
        var result = new List<WrittenNote>();
        double at = 0;
        int notes = 0;
        foreach (var phrase in Phrases)
        {
            result.AddRange(phrase.AsWritten.Select(n => n with { Start = n.Start + at }));
            at += phrase.Length;
            notes += phrase.Melody.Count;
            if (notes >= minNotes && at >= minBeats * Beat) break;
        }
        return result;
    }

    /// <summary>The first few notes of the tune (the head motif): up to <paramref name="notes"/> notes of the first phrase, the last one a beat long at most.</summary>
    public List<WrittenNote> HeadMotif(int notes = 4)
    {
        if (Phrases.Count == 0) return [];
        var head = Phrases[0].Melody.Take(notes).ToList();
        var last = head[^1];
        head[^1] = last with { Length = Math.Min(last.Length, Beat - 0.03) };
        return head;
    }

    /// <summary>
    /// The close of the hymn as written: the last phrase, cut to at most <paramref name="beats"/> beats (from a note of
    /// the tune), notes already sounding at the cut held from it. Times from 0.
    /// </summary>
    public List<WrittenNote> Tail(double beats)
    {
        if (Phrases.Count == 0) return [];
        var last = Phrases[^1];
        double cut = 0;
        double wanted = last.Length - beats * Beat;
        if (wanted > 0.05)
        {
            var onset = last.Melody.FirstOrDefault(n => n.Start >= wanted - 0.02);
            cut = onset.Length > 0 ? onset.Start : wanted;
        }
        return Shift(last.AsWritten, cut).ToList();
    }

    /// <summary>The notes from <paramref name="cut"/> on, clipped and moved so the cut is time 0.</summary>
    internal static IEnumerable<WrittenNote> Shift(IEnumerable<WrittenNote> notes, double cut)
    {
        foreach (var n in notes)
        {
            double end = n.Start + n.Length;
            if (end <= cut + 0.05) continue;
            double start = Math.Max(n.Start, cut);
            yield return n with { Start = start - cut, Length = end - start };
        }
    }

    private static PhraseMaterial Cut(double from, double to, List<(double Seconds, int Pitch, double Gap)> melody, IReadOnlyList<SongNote> notes, int bassTrack)
    {
        var tune = new List<WrittenNote>();
        var tuneOnsets = new List<(double Seconds, int Pitch)>();
        foreach (var m in melody)
        {
            if (m.Seconds < from - 0.02 || m.Seconds >= to - 0.02) continue;
            double length = (m.Gap > 0 ? Math.Min(m.Gap, to - m.Seconds) : to - m.Seconds) - 0.03;
            tune.Add(new WrittenNote(m.Pitch, m.Seconds - from, Math.Max(0.1, length)));
            tuneOnsets.Add((m.Seconds, m.Pitch));
        }
        var accompaniment = new List<WrittenNote>();
        var onsetLow = new Dictionary<double, int>();      // lowest pitch per onset, for the bass when tracks tell nothing
        foreach (var n in notes)
        {
            if (n.Start >= to - 0.02 || n.End <= from + 0.05) continue;
            double onset = Math.Round(Math.Max(n.Start, from) / OnsetWindow) * OnsetWindow;
            onsetLow[onset] = Math.Min(onsetLow.TryGetValue(onset, out int low) ? low : 127, n.Pitch);
        }
        var taken = new HashSet<int>();
        foreach (var n in notes)
        {
            if (n.Start >= to - 0.02 || n.End <= from + 0.05) continue;
            double start = Math.Max(n.Start, from);
            double end = Math.Min(n.End, to);
            if (end - start < 0.05) continue;
            int onsetIndex = tuneOnsets.FindIndex(o => Math.Abs(o.Seconds - n.Start) < OnsetWindow && o.Pitch == n.Pitch);
            if (onsetIndex >= 0 && taken.Add(onsetIndex)) continue;     // this is the tune
            double onset = Math.Round(start / OnsetWindow) * OnsetWindow;
            bool bass = bassTrack >= 0 ? n.Track == bassTrack : onsetLow.TryGetValue(onset, out int low) && low == n.Pitch && n.Pitch < 60;
            accompaniment.Add(new WrittenNote(n.Pitch, start - from, end - start - 0.03, bass));
        }
        return new PhraseMaterial(from, to, tune, accompaniment);
    }
}
