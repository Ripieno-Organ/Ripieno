using System.Collections.Concurrent;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// Baking (30 Dec 2026): the tuning of a pipe put into its samples once, when the organ is loaded, instead of into
/// every note while it plays. A Hauptwerk import tunes every pipe by its own cents, a temperament moves every note, a
/// pipe borrowed from a neighbour's sample is moved by semitones: none of those can play its frames as they are, so
/// every voice is filtered (two thirds of the processor at full organ). Baked, the sample is already at the pitch its
/// pipe plays: the voice copies it, the wind's pitch goes on a lane for the whole windchest (native windlane.rs), and
/// the retuning was made with the finest filter there is, once.
/// The filter and where a sample's points fall once baked are the engine's (native bake.rs: the one owner); here is
/// which sample is baked by how much, and the pipes given the baked one. A baked sample says what it was baked by
/// (<see cref="SampleData.BakedCents"/>), so whatever else plays it is tuned by what is left: nothing can go out of tune.
/// A sample read on demand is baked by the decoders whenever they decode it, and here only what of it stays in memory
/// for good (31 Dec 2026, <see cref="Loading.DemandSamples.Baked"/>).
/// Not baked (they play as before): samples with a compressed tail, samples with several loops, pipes made live.
/// </summary>
public static unsafe partial class Baking
{
    private static readonly Lazy<bool> Can = new(() =>
    {
        try { return NativeAudio.Bakes(); }
        catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException or InvalidOperationException) { return false; }
    });

    /// <summary>The engine reckons a note's pitch from what its sample was baked by, and has the filter: a library older than 30 Dec 2026 does not.</summary>
    public static bool Available => Can.Value;

    /// <summary>
    /// The cents each pipe sounds at with <paramref name="temperament"/>, before the organist's own voicing and the
    /// diapason: the sum the keys make for a note (native keys.rs, <c>note_cents</c>), in the same order.
    /// </summary>
    public static float[] Cents(IReadOnlyList<PipeSound?> pipes, Temperament temperament)
    {
        var cents = new float[pipes.Count];
        var recorded = temperament.AsRecorded ? RecordedPitch.Offsets(pipes) : null;
        for (int i = 0; i < cents.Length; i++)
        {
            if (pipes[i] is not { } pipe) continue;
            float c = pipe.PitchCents + (recorded?[i] ?? 0f);
            if (temperament.Cents.Length == 12 && pipe.AcceptsRetuning) c = (float)(c + (double)temperament.Cents[((pipe.MidiKey % 12) + 12) % 12]);
            cents[i] = c;
        }
        return cents;
    }

    /// <summary>A note this near to the pitch its sample was baked for plays the frames as they are (BAKED_NEAR in native keys.rs).</summary>
    public const float NearCents = 0.05f;

    /// <summary>The cents a note of a pipe tuned to <paramref name="cents"/> is still moved by on <paramref name="sample"/>: 0 = it copies its frames.</summary>
    public static float Left(float cents, SampleData sample) =>
        sample.BakedCents == 0f ? cents : Math.Abs(cents - sample.BakedCents) < NearCents ? 0f : cents - sample.BakedCents;

    /// <summary>The rate most samples of the organ have: the one the engine plays at (a sample at another is brought to it).</summary>
    public static int Rate(OrganSound sound) =>
        sound.Pipes.Where(p => p is { Live: null, Attacks.Length: > 0 }).GroupBy(p => p!.Attacks[0].Sample.SampleRate)
            .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();

    /// <summary>
    /// A sample the baking can retune: mono or stereo, and with one loop at most (one step cannot make several loops a
    /// whole number of frames each). Read on demand, the release it may hold must begin after its loop: the moments
    /// kept from there are baked apart from the rest.
    /// </summary>
    private static bool CanBake(SampleData sample, int frames) =>
        sample.Tail == null && sample.Channels is 1 or 2 && sample.Loops.Count <= 1 && frames >= 2
        && (sample.Demand == null || sample.CueWindow == null || sample.Loops.Count == 0 || sample.CueWindowStart > sample.Loops[0].End);

    /// <summary>What a baking did.</summary>
    /// <param name="Samples">Samples baked, of <paramref name="Asked"/> that were not at their pipe's pitch.</param>
    /// <param name="Replaced">The samples the baked ones took the place of: nothing of the organ plays them any more.</param>
    public sealed record Result(int Samples, int Asked, long BytesBefore, long BytesAfter, double Seconds, IReadOnlySet<SampleData> Replaced)
    {
        /// <summary>
        /// Baked while the organ was read (<see cref="Baking.AtRead"/>): <see cref="Seconds"/> is then the work of all
        /// the reading threads added up, inside the read, not time after it.
        /// </summary>
        public bool AtRead { get; init; }
    }

    /// <summary>
    /// Bakes the samples of <paramref name="sound"/> for <paramref name="temperament"/> and gives the baked ones to its
    /// pipes. To be called once, after the pipes are built and before anything measures or plays them. Null when the
    /// engine cannot (<see cref="Available"/>): the organ is then as it was.
    /// </summary>
    public static Result? Apply(OrganSound sound, Temperament temperament, CancellationToken cancel = default)
    {
        if (!Available) return null;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (rate, asked, jobs, onDemand) = PlanOf(sound, temperament, null);
        var made = new ConcurrentDictionary<SampleData, (SampleData Baked, NativeBakePlan? Plan)>(ReferenceEqualityComparer.Instance);
        long before = 0, after = 0;
        // The samples a pipe left as it is still plays (a live pipe): their frames must stay
        var stay = new HashSet<SampleData>(ReferenceEqualityComparer.Instance);
        foreach (var pipe in sound.Pipes)
            if (pipe is { Live: not null })
                foreach (var s in pipe.Attacks.Select(a => a.Sample).Concat(pipe.Releases.Select(r => r.Sample))) stay.Add(s);
        Parallel.ForEach(jobs, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Environment.ProcessorCount }, job =>
        {
            var (sample, plan, toRate, levels, entry) = job;
            if (entry.Data == null)
            {
                if (!Bake(sample, plan, entry)) return;
                Interlocked.Add(ref before, sample.PermanentBytes);
                if (!stay.Contains(sample)) sample.GiveUp();
            }
            made[sample] = (Made(sample, plan, toRate, levels, entry, rate), plan);
            Interlocked.Add(ref after, (long)entry.Data!.Length * sizeof(short) + (entry.Low?.Length ?? 0));
        });
        Parallel.ForEach(onDemand, new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Environment.ProcessorCount }, job =>
        {
            var (sample, plan, toRate) = job;
            if (sample.Demand!.Owner.Baked(sample, plan, rate, (float)(plan.Cents - toRate)) is not { } baked) return;
            made[sample] = (baked, plan);
            Interlocked.Add(ref before, sample.PermanentBytes);
            Interlocked.Add(ref after, baked.PermanentBytes);
        });
        // What the originals let go goes back to the system now, not at some later collection
        if (before > 256L << 20) GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: false);
        // The pipes play the baked samples from here on
        foreach (var pipe in sound.Pipes)
            if (pipe is { Live: null }) Give(pipe, made, always: false);
        return new Result(made.Count, asked, before, after, clock.Elapsed.TotalSeconds, new HashSet<SampleData>(made.Keys, ReferenceEqualityComparer.Instance));
    }

    /// <summary>What a sample is before its frames are read: its length, and whether it has the low byte.</summary>
    public sealed record Outline(int Frames, bool HasLow);

    private readonly record struct Job(SampleData Sample, NativeBakePlan Plan, double ToRate, (int, int, int) Levels, BakedCache.Entry Entry);

    /// <summary>
    /// What of <paramref name="sound"/> is to bake for <paramref name="temperament"/>, and how: cheap, and the same at
    /// every load of the organ loaded the same way. With <paramref name="outlines"/> the pipes' samples have no frames
    /// yet (the baking while the organ is read, <see cref="AtRead"/>): the length comes from there.
    /// </summary>
    private static (int Rate, int Asked, List<Job> Jobs, List<(SampleData Sample, NativeBakePlan Plan, double ToRate)> OnDemand) PlanOf(
        OrganSound sound, Temperament temperament, IReadOnlyDictionary<SampleData, Outline>? outlines)
    {
        // (a sample the outlines do not name has its frames: Ripieno's own blower and stop noises, made here)
        int FramesOf(SampleData sample) =>
            outlines?.GetValueOrDefault(sample)?.Frames ?? sample.Demand?.Frames ?? sample.Data.Length / Math.Max(1, sample.Channels);
        bool Can(SampleData sample) => CanBake(sample, outlines?.GetValueOrDefault(sample)?.Frames ?? sample.Data.Length / Math.Max(1, sample.Channels));
        int rate = Rate(sound);
        var cents = Cents(sound.Pipes, temperament);
        // Who plays each sample, and at how many cents
        var users = new Dictionary<SampleData, List<float>>(ReferenceEqualityComparer.Instance);
        void Note(SampleData sample, float c)
        {
            if (!users.TryGetValue(sample, out var list)) users[sample] = list = [];
            list.Add(c);
        }
        // A release follows its attack: baked while the attack cannot be (several loops: NEOCLASSIC at home, 30 Dec, 48 s
        // for nothing), it would still be filtered. So the releases only of the pipes that have an attack to bake
        var releases = new HashSet<SampleData>(ReferenceEqualityComparer.Instance);
        var worth = new HashSet<SampleData>(ReferenceEqualityComparer.Instance);
        // Which samples an attack plays (only those turn in their loop), and the first frame a release starts each from
        var attacks = new HashSet<SampleData>(ReferenceEqualityComparer.Instance);
        var releaseStart = new Dictionary<SampleData, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < sound.Pipes.Length; i++)
        {
            if (sound.Pipes[i] is not { Live: null } pipe) continue;
            foreach (var a in pipe.Attacks)
            {
                Note(a.Sample, cents[i]);
                attacks.Add(a.Sample);
            }
            foreach (var r in pipe.Releases)
            {
                Note(r.Sample, cents[i]);
                releaseStart[r.Sample] = Math.Min(releaseStart.GetValueOrDefault(r.Sample, int.MaxValue), r.Start);
            }
            bool attack = pipe.Attacks.Any(a => Can(a.Sample));
            foreach (var r in pipe.Releases) (attack ? worth : releases).Add(r.Sample);
        }
        releases.ExceptWith(worth);
        foreach (var pipe in sound.Pipes)
            if (pipe is { Live: null })
                foreach (var a in pipe.Attacks) releases.Remove(a.Sample);   // an attack too somewhere: judged as one
        var jobs = new List<Job>();
        // Those read on demand: baked by the decoders, nothing of them is kept in the file
        var onDemand = new List<(SampleData Sample, NativeBakePlan Plan, double ToRate)>();
        int asked = 0, at = -1;
        foreach (var pair in users)
        {
            at++;
            var sample = pair.Key;
            if (rate <= 0 || sample.SampleRate <= 0) continue;
            // Baked for the pitch most of its pipes play it at (its own pipe; one that borrows it is filtered as before)
            float own = pair.Value.GroupBy(c => c).OrderByDescending(g => g.Count()).ThenBy(g => Math.Abs(g.Key)).First().Key;
            double toRate = 1200.0 * Math.Log2((double)sample.SampleRate / rate);
            double total = own + toRate;
            if (Math.Abs(total) < 1e-6) continue;
            asked++;
            if (!Can(sample) || releases.Contains(sample)) continue;
            int frames = FramesOf(sample);
            var outline = outlines?.GetValueOrDefault(sample);
            NativeBakePlan plan;
            // A release plays straight through: the loop of a sample no attack plays is not kept (written several times
            // over, as a short loop is, it would be that much pipe sounding on after the key is up)
            var loop = sample.Loops.Count == 1 && attacks.Contains(sample) ? sample.Loops[0] : (SampleLoop?)null;
            if (NativeAudio.ripieno_bake_plan(frames, loop?.Start ?? -1, loop?.End ?? -1, total, &plan) == 0) continue;
            // For the same reason: an attack whose loop is written several times is left as it is when a release starts
            // inside or before that loop in the same file
            if (loop != null && plan.Turns > 1 && releaseStart.TryGetValue(sample, out int first) && first <= loop.Value.End) continue;
            // A loop that would not fit once baked: the sample stays as it is
            if (loop != null && plan.LoopStart < 0) continue;
            if (sample.Demand != null)
            {
                onDemand.Add((sample, plan, toRate));
                continue;
            }
            // (measured now: the original lets go of its frames as soon as its baked ones are there)
            jobs.Add(new Job(sample, plan, toRate, sample.Levels, new BakedCache.Entry
            {
                Samples = plan.Frames * sample.Channels, HasLow = outline?.HasLow ?? sample.Low != null,
            }));
        }
        return (rate, asked, jobs, onDemand);
    }

    /// <summary>Bakes <paramref name="sample"/>'s frames into the entry. False when the engine could not.</summary>
    private static bool Bake(SampleData sample, NativeBakePlan plan, BakedCache.Entry entry) => Bake(sample.Data, sample.Low, sample.Channels, plan, entry);

    /// <summary>The same from frames in arrays that may be longer than the sample (the plan knows how many are its).</summary>
    private static bool Bake(short[] frames, byte[]? framesLow, int channels, NativeBakePlan plan, BakedCache.Entry entry)
    {
        var data = SampleMemory.ShortsToFill(entry.Samples);
        var low = entry.HasLow ? SampleMemory.BytesToFill(data.Length) : null;
        int done;
        fixed (short* from = frames, to = data)
        fixed (byte* fromLow = framesLow, toLow = low)
            done = NativeAudio.ripieno_bake(&plan, from, fromLow, channels, to, toLow);
        if (done == 0) return false;
        (entry.Data, entry.Low) = (data, low);
        return true;
    }

    /// <summary>The baked sample of an entry that has its frames, with what it takes from the sample it was made from.</summary>
    private static SampleData Made(SampleData sample, NativeBakePlan plan, double toRate, (int, int, int) levels, BakedCache.Entry entry, int rate) => new()
    {
        Data = entry.Data!,
        Low = entry.Low,
        Channels = sample.Channels,
        SampleRate = rate,
        Loops = plan.LoopStart >= 0 ? [new SampleLoop(plan.LoopStart, plan.LoopEnd)] : [],
        CuePoint = sample.CuePoint >= 0 ? NativeAudio.ripieno_bake_place(&plan, sample.CuePoint) : -1,
        MidiUnityNote = sample.MidiUnityNote,
        MidiPitchFraction = sample.MidiPitchFraction,
        // What of the baking is tuning: bringing the sample to the organ's rate is not (the note no longer asks for it either)
        BakedCents = (float)(plan.Cents - toRate),
        // The original's: what a sample read on demand has (its baked frames are never all in memory at the
        // load), so that the releases are aligned the same way however the organ is loaded
        PresetLevels = levels,
    };

    /// <summary>
    /// Gives <paramref name="pipe"/> the samples of <paramref name="made"/> in place of those it has: a release of a
    /// baked sample starts where its first frame went, and the tables that start a release (or another attack) in phase
    /// are of the new frames, so they are worked out again (<paramref name="always"/>: also when the pipe had none,
    /// its samples having had no frames until now).
    /// </summary>
    private static void Give(PipeSound pipe, IReadOnlyDictionary<SampleData, (SampleData Baked, NativeBakePlan? Plan)> made, bool always)
    {
        bool changed = false, attacksAligned = always || pipe.Attacks.Any(a => a.Aligner != null), releasesAligned = always || pipe.Releases.Any(r => r.Aligner != null);
        for (int k = 0; k < pipe.Attacks.Length; k++)
        {
            var a = pipe.Attacks[k];
            if (!made.TryGetValue(a.Sample, out var b)) continue;
            pipe.Attacks[k] = new AttackSection { Sample = b.Baked, TremulantState = a.TremulantState, ReleaseCrossfadeMs = a.ReleaseCrossfadeMs };
            changed = true;
        }
        for (int k = 0; k < pipe.Releases.Length; k++)
        {
            var r = pipe.Releases[k];
            if (!made.TryGetValue(r.Sample, out var b)) continue;
            int start = r.Start;
            if (b.Plan is { } plan) start = NativeAudio.ripieno_bake_place(&plan, r.Start);
            pipe.Releases[k] = new ReleaseSection
            {
                Sample = b.Baked, Start = start, TremulantState = r.TremulantState,
                MaxKeyPressTime = r.MaxKeyPressTime, CrossfadeMs = r.CrossfadeMs, ExtensionDecay = r.ExtensionDecay,
            };
            changed = true;
        }
        if (!changed) return;
        foreach (var a in pipe.Attacks) a.Aligner = null;
        foreach (var r in pipe.Releases) r.Aligner = null;
        if (attacksAligned) Loading.OrganLoader.AlignAttacks(pipe.Attacks);
        if (releasesAligned) Loading.OrganLoader.AlignReleases(pipe.Attacks, pipe.Releases);
    }
}
