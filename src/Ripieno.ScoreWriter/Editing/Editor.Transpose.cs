using Ripieno.ScoreWriter.Model;

namespace Ripieno.ScoreWriter.Editing;

/// <summary>
/// The whole score in another key (5 Dec 2026, from MuseScore's «Trasporta»): a hymn too high or too low for the people
/// is written a tone lower or higher, key signatures included. Every note moves by the same interval, spelled as the new
/// key wants it (from F major to G major F♯ stays a sharp: G♯ in a sharp key, not A♭).
/// </summary>
public sealed partial class Editor
{
    static readonly int[] TonicStep = { 0, 4, 1, 5, 2, 6, 3 };   // step of the major tonic for fifths 0..6 (C G D A E B F#)

    /// <summary>The step (0 = C) of the major tonic of a key.</summary>
    static int StepOfKey(int fifths) => TonicStep[((fifths % 7) + 7) % 7];

    /// <summary>
    /// The key a score in <paramref name="fifths"/> goes to when moved by <paramref name="semitones"/>: the one with fewer
    /// sharps or flats (G♭ rather than F♯ when both have six).
    /// </summary>
    public static int KeyAfter(int fifths, int semitones)
    {
        int best = fifths, bestAbs = int.MaxValue;
        for (int f = -7; f <= 7; f++)
        {
            if (((f - fifths) * 7 - semitones) % 12 != 0) continue;
            int a = Math.Abs(f) * 2 + (f > 0 ? 1 : 0);
            if (a < bestAbs) { best = f; bestAbs = a; }
        }
        return best;
    }

    /// <summary>The whole score moved by <paramref name="semitones"/> (-11..11; 12 = an octave), keys included.</summary>
    public void TransposeScore(int semitones)
    {
        if (semitones == 0 || Score.Measures.Count == 0) return;
        Checkpoint();
        int oldKey = Score.KeyAt(0), newKey = KeyAfter(oldKey, semitones);
        // the interval in lines and spaces: from tonic to tonic, in the direction of the semitones
        int steps = StepOfKey(newKey) - StepOfKey(oldKey);
        int octaves = semitones / 12, rest = semitones % 12;
        steps = ((steps % 7) + 7) % 7;
        if (rest < 0 && steps > 0) steps -= 7;
        if (rest > 0 && steps == 0 && semitones % 12 != 0) steps = 7;
        steps += octaves * 7;
        foreach (var m in Score.Measures)
        {
            if (m.KeyFifths is int k) m.KeyFifths = KeyAfter(k, semitones);
            foreach (var sm in m.Staves)
                for (int v = 0; v < StaffMeasure.VoiceCount; v++)
                    foreach (var e in sm.Voice(v))
                    {
                        MoveNotes(e, steps, semitones, newKey);
                        foreach (var g in e.Graces) MoveNotes(g, steps, semitones, newKey);
                    }
        }
        Commit();
    }

    static void MoveNotes(MusicEvent e, int steps, int semitones, int key)
    {
        foreach (var n in e.Notes)
        {
            int midi = n.Pitch.Midi + semitones;
            var moved = Pitch.FromDiatonic(n.Pitch.Diatonic + steps, 0);
            int alter = midi - moved.Midi;
            n.Pitch = Math.Abs(alter) <= 2 ? moved with { Alter = alter } : Pitch.InKey(midi, key);
        }
    }
}
