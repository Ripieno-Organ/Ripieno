namespace Ripieno.ScoreWriter.Lyrics;

/// <summary>
/// When each note of the stanza was really sung in the take (19 Dec 2026, dictation review): the voice's pitch followed
/// moment by moment is matched to the melody, in order, near the moments the music played it. What comes out is on the
/// recording's own clock, so the lag of the sound card, a singer a little ahead or behind, a rubato all fall away; and at
/// each note whether a new syllable was attacked there or the voice only moved on (a syllable held over it). The octave
/// does not count: a man sings the soprano's line an octave lower.
/// </summary>
public static class SungTiming
{
    private const double Tolerance = 350;   // ms a note may be sung away from where the music plays it, at no cost

    /// <summary>
    /// The notes as the voice met them, or null when the voice does not follow the melody well enough to be trusted
    /// (then the moments of the score are used, as before).
    /// </summary>
    /// <param name="musicAtMs">Where the music's start falls on the recording's clock.</param>
    public static List<NoteCue>? Find(IReadOnlyList<VoiceFrame> frames, IReadOnlyList<SungNote> notes, double musicAtMs)
    {
        int frameCount = frames.Count, n = notes.Count;
        if (n == 0 || frameCount < 10 || frames.Count(f => f.Voiced) < 20) return null;
        // first loosely, to learn how late or early the singer is as a whole; then each note kept near its own place, so
        // two notes of one pitch do not run into each other
        var loose = Path(frames, notes, musicAtMs, strict: false);
        var late = Enumerable.Range(0, n).Where(j => loose[j] >= 0).Select(j => frames[loose[j]].Ms - notes[j].StartMs - musicAtMs).Order().ToList();
        if (late.Count == 0) return null;
        double singerAt = musicAtMs + late[late.Count / 2];
        var startFrame = Path(frames, notes, singerAt, strict: true);
        // trusted only when most of the voice heard on the notes is on their pitch
        int voiced = 0, onPitch = 0;
        for (int j = 0; j < n; j++)
        {
            if (startFrame[j] < 0) continue;
            int end = j + 1 < n && startFrame[j + 1] >= 0 ? startFrame[j + 1] : Math.Min(frameCount, startFrame[j] + (int)((notes[j].EndMs - notes[j].StartMs) / VoiceTrack.HopMs));
            for (int f = startFrame[j]; f < end; f++)
                if (frames[f].Voiced) { voiced++; if (Semitones(frames[f].Midi, notes[j].Midi) <= 1) onPitch++; }
        }
        if (voiced < 20 || onPitch < 0.5 * voiced) return null;
        var cues = new List<NoteCue>(n);
        for (int j = 0; j < n; j++)
        {
            if (startFrame[j] < 0) { cues.Add(new NoteCue(notes[j].StartMs + singerAt)); continue; }
            int f0 = startFrame[j];
            double attack = 0;
            for (int f = Math.Max(0, f0 - 5); f <= Math.Min(frameCount - 1, f0 + 5); f++) attack = Math.Max(attack, frames[f].Attack);
            cues.Add(new NoteCue(frames[f0].Ms, attack));
        }
        return cues;
    }

    /// <summary>
    /// The frame where each note starts (-1 = not reached: the singing stopped before), by the least cost path through
    /// the take. <paramref name="strict"/>: entering a note far from its place (the singer's lag already in
    /// <paramref name="musicAtMs"/>) costs.
    /// </summary>
    private static int[] Path(IReadOnlyList<VoiceFrame> frames, IReadOnlyList<SungNote> notes, double musicAtMs, bool strict)
    {
        int frameCount = frames.Count, n = notes.Count;
        // states: 0 = before the first note, 1..n = the notes, n + 1 = after (the singing over)
        int states = n + 2, after = n + 1;
        var cost = new double[states];
        var next = new double[states];
        var came = new byte[frameCount, states];   // 0 = stayed, 1 = from the state before, 2 = from a note that stopped early
        var stoppedFrom = new int[frameCount];
        Array.Fill(cost, double.PositiveInfinity);
        cost[0] = FrameCost(frames[0], 0);
        cost[1] = FrameCost(frames[0], 1);
        for (int f = 1; f < frameCount; f++)
        {
            var fr = frames[f];
            int bestStop = -1;
            double stopCost = double.PositiveInfinity;
            for (int s = 1; s <= n; s++) if (cost[s] < stopCost) { stopCost = cost[s]; bestStop = s; }
            for (int s = 0; s < states; s++)
            {
                double stay = cost[s], move = double.PositiveInfinity, stop = double.PositiveInfinity;
                if (s >= 1) move = cost[s - 1] + Enter(s, fr);
                if (s == after && bestStop >= 1 && bestStop < n) stop = stopCost + 3;
                byte how = 0;
                double best = stay;
                if (move < best) { best = move; how = 1; }
                if (stop < best) { best = stop; how = 2; stoppedFrom[f] = bestStop; }
                next[s] = best + FrameCost(fr, s);
                came[f, s] = how;
            }
            (cost, next) = (next, cost);
        }
        // the end: after the singing, or on a note still going when «Fine» was pressed
        int state = after;
        for (int s = 1; s <= n; s++) if (cost[s] < cost[state]) state = s;
        var startFrame = new int[n];
        Array.Fill(startFrame, -1);
        for (int f = frameCount - 1; f >= 0 && state > 0; f--)
        {
            byte how = f == 0 ? (byte)1 : came[f, state];
            if (how == 1) { if (state <= n) startFrame[state - 1] = f; state--; }
            else if (how == 2) state = stoppedFrom[f];
        }
        return startFrame;

        // what a moment costs in a state: off the note's pitch, or far from where the music plays the note
        double FrameCost(VoiceFrame fr, int s)
        {
            if (s == 0 || s == after)
            {
                double c = fr.Voiced ? 1.2 : 0;
                if (s == 0 && fr.Ms > Start(0) + Tolerance) c += 0.5 * (fr.Ms - Start(0) - Tolerance) / 100;
                return c;
            }
            var note = notes[s - 1];
            double cost = fr.Voiced ? 0.5 * Math.Min(3, Semitones(fr.Midi, note.Midi)) : 0.25;
            double from = note.StartMs + musicAtMs - Tolerance, to = note.EndMs + musicAtMs + Tolerance;
            if (fr.Ms < from) cost += 0.5 * (from - fr.Ms) / 100;
            else if (fr.Ms > to) cost += 0.5 * (fr.Ms - to) / 100;
            return cost;
        }

        double Start(int j) => notes[j].StartMs + musicAtMs;

        // a new note entered: easy where the pitch changes or a syllable is attacked, dear on a repeated pitch without
        // one, and (strict) dear far from where the note belongs
        double Enter(int s, VoiceFrame fr)
        {
            if (s == after) return 0.5;
            double away = strict ? 0.004 * Math.Max(0, Math.Abs(fr.Ms - Start(s - 1)) - 120) : 0;
            if (s == 1) return 0.3 * (1 - fr.Attack) + away;
            bool same = notes[s - 1].Midi == notes[s - 2].Midi;
            return (same ? 2.0 : 0.4) * (1 - fr.Attack) + away;
        }
    }

    /// <summary>How far two pitches are, in semitones, the octave not counting (0..6).</summary>
    public static double Semitones(double a, double b)
    {
        double d = Math.Abs(a - b) % 12;
        return Math.Min(d, 12 - d);
    }
}
