using Ripieno.Core.Models.Go;

namespace Ripieno.Conversion.Mapping;

/// <summary>What to do with the keys of a stop that its rank has no pipe for.</summary>
public enum MissingNotesMode
{
    /// <summary>Leave them silent, as Hauptwerk does (pipes beyond ±1800 cents are still rescued).</summary>
    Off,

    /// <summary>Play the nearest real pipe, retuned to the missing note.</summary>
    Transpose,

    /// <summary>Play the pipe an octave below (above for missing bass notes), like an organ builder's repeat.</summary>
    OctaveRepeat,
}

/// <summary>
/// Completes a rank so that every key a stop maps gets a sounding pipe, and rescues the pipes that
/// need more than GrandOrgue's ±1800 cents.
///
/// GrandOrgue checks the ±1800 limit on each PitchTuning key separately but plays the SUM of the
/// pipe, rank, windchest and organ values (GOPipeConfigNode::GetEffectivePitchTuning), so a pipe that
/// needs +1900 is moved to a twin rank tuned +1200 and keeps +700 of its own (up to 1800 + 1800).
/// The twin ranks are returned for the caller to map on the same keys.
/// </summary>
public static class MissingNotesFiller
{
    private const float MaxCents = 1800f;

    /// <param name="LostPipes">Pipes more than 3600 cents off: even a twin rank cannot reach them, they stay DUMMY.</param>
    public sealed record Result(GoRank Main, IReadOnlyList<GoRank> Twins, int FilledNotes, int MovedPipes, int LostPipes);

    /// <param name="rank">Pipes numbered from rank.FirstMidiNoteNumber, one per semitone.</param>
    /// <param name="needFirst">First pipe MIDI note the stop plays.</param>
    /// <param name="needLast">Last pipe MIDI note the stop plays.</param>
    /// <remarks>
    /// The rank may hold pipes whose PitchTuning is beyond ±1800 (the caller keeps the sample instead of
    /// writing DUMMY): they are moved to twin ranks here, whatever the mode (8 Nov 2026: Hauptwerk plays them).
    /// </remarks>
    public static Result Complete(GoRank rank, int needFirst, int needLast, MissingNotesMode mode)
    {
        var byMidi = new SortedDictionary<int, GoPipe>();
        for (int i = 0; i < rank.Pipes.Count; i++)
            byMidi[rank.FirstMidiNoteNumber + i] = rank.Pipes[i];

        var real = byMidi.Where(kv => !kv.Value.IsDummy).Select(kv => kv.Key).ToList();
        if (real.Count == 0) return new Result(rank, Array.Empty<GoRank>(), 0, 0, 0);

        // 1. Missing notes of the stop's range, walking away from the real pipes so that a note more
        //    than an octave out can repeat the one already made an octave closer
        int filled = 0;
        if (mode != MissingNotesMode.Off)
        {
            int lowest = real[0], highest = real[^1];
            var order = Enumerable.Range(needFirst, Math.Max(0, needLast - needFirst + 1))
                .Where(m => !byMidi.TryGetValue(m, out var p) || p.IsDummy)
                .OrderBy(m => m < lowest ? lowest - m : m > highest ? m - highest : 0)
                .ToList();
            foreach (int midi in order)
            {
                byMidi[midi] = MakeNote(byMidi, real, midi, mode, lowest, highest);
                filled++;
            }
        }

        // 2. The rank now spans everything it had plus the filled notes
        int first = byMidi.Keys.First(), last = byMidi.Keys.Last();
        var pipes = new List<GoPipe>();
        for (int midi = first; midi <= last; midi++)
            pipes.Add(byMidi.TryGetValue(midi, out var p) ? p : Dummy());

        // 3. Pipes beyond ±1800 go to a twin rank that carries up to ±1800 more (GO also limits the
        //    rank's own PitchTuning to ±1800, so one level of help is all there is)
        var twins = new SortedDictionary<int, GoRank>(); // rank shift in cents -> twin rank
        int moved = 0, lost = 0;
        {
            for (int i = 0; i < pipes.Count; i++)
            {
                var pipe = pipes[i];
                if (pipe.IsDummy || Math.Abs(pipe.PitchTuning) <= MaxCents) continue;

                int shift = (int)Math.Clamp(Math.Round(pipe.PitchTuning / 1200f) * 1200, -MaxCents, MaxCents);
                pipes[i] = Dummy();
                if (Math.Abs(pipe.PitchTuning - shift) > MaxCents) { lost++; continue; }

                if (!twins.TryGetValue(shift, out var twin))
                    twins[shift] = twin = NewTwin(rank, shift);
                pipe.PitchTuning -= shift;
                Place(twin, first + i, pipe);
                moved++;
            }
        }

        rank.FirstMidiNoteNumber = first;
        rank.Pipes.Clear();
        rank.Pipes.AddRange(pipes);
        Renumber(rank);
        foreach (var twin in twins.Values) Renumber(twin);

        return new Result(rank, twins.Values.ToList(), filled, moved, lost);
    }

    /// <summary>
    /// A pipe for a key the rank lacks. Transpose: the nearest real pipe retuned, at most an octave;
    /// further out it repeats the note made an octave closer. OctaveRepeat: the pipe an octave closer
    /// to the real ones (below for the treble, above for the bass), transposing only when there is none.
    /// </summary>
    private static GoPipe MakeNote(SortedDictionary<int, GoPipe> byMidi, List<int> real, int midi,
        MissingNotesMode mode, int lowest, int highest)
    {
        int nearest = real.OrderBy(m => Math.Abs(m - midi)).ThenBy(m => m).First();
        int octaveCloser = midi > highest ? midi - 12 : midi < lowest ? midi + 12 : int.MinValue;
        bool hasOctave = octaveCloser != int.MinValue
            && byMidi.TryGetValue(octaveCloser, out var o) && !o.IsDummy;

        bool repeat = mode == MissingNotesMode.OctaveRepeat
            ? hasOctave
            : hasOctave && Math.Abs(midi - nearest) > 12;
        if (repeat) return byMidi[octaveCloser].Clone();

        var pipe = byMidi[nearest].Clone();
        pipe.PitchTuning += 100f * (midi - nearest);
        return pipe;
    }

    private static GoRank NewTwin(GoRank rank, int shiftCents) => new()
    {
        Name = $"{rank.Name} ({(shiftCents > 0 ? "+" : "")}{shiftCents / 100})",
        FirstMidiNoteNumber = -1,
        WindchestGroupIndex = rank.WindchestGroupIndex,
        AmplitudeLevel = rank.AmplitudeLevel,
        Gain = rank.Gain,
        PitchTuning = rank.PitchTuning + shiftCents,
        PitchCorrection = rank.PitchCorrection,
        TrackerDelay = rank.TrackerDelay,
        HarmonicNumber = rank.HarmonicNumber,
        IsPercussive = rank.IsPercussive,
        HasIndependentRelease = rank.HasIndependentRelease,
        AcceptsRetuning = rank.AcceptsRetuning,
        MinVelocityVolume = rank.MinVelocityVolume,
        MaxVelocityVolume = rank.MaxVelocityVolume,
    };

    /// <summary>Puts a pipe at its MIDI note in a twin, padding the gaps with DUMMY pipes.</summary>
    private static void Place(GoRank twin, int midi, GoPipe pipe)
    {
        if (twin.Pipes.Count == 0)
        {
            twin.FirstMidiNoteNumber = midi;
            twin.Pipes.Add(pipe);
            return;
        }
        while (twin.FirstMidiNoteNumber + twin.Pipes.Count < midi) twin.Pipes.Add(Dummy());
        twin.Pipes.Add(pipe);
    }

    private static void Renumber(GoRank rank)
    {
        for (int i = 0; i < rank.Pipes.Count; i++) rank.Pipes[i].PipeNumber = i + 1;
        rank.NumberOfLogicalPipes = rank.Pipes.Count;
    }

    private static GoPipe Dummy() => new() { SamplePath = "DUMMY" };
}
