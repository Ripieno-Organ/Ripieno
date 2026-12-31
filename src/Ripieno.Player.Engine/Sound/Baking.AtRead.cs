using System.Collections.Concurrent;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

public static unsafe partial class Baking
{
    /// <summary>
    /// The baking done while the organ is read (31 Dec 2026). Baked after the read, the organ was twice in memory: the
    /// originals did let go of their frames, but the room they left, scattered among what stays, never went back to
    /// the system (Pibrac: 1515 MB against 978 unbaked; Azzio at home 6.2 GB against 3.4; Cracow did not fit). User:
    /// «la ram deve restare la stessa, il cotto deve sostituire il non cotto subito appena generato».
    /// So the pipes are built first, on samples that have their shape and no frames (the organ's package knows it:
    /// <see cref="Loading.WholeOrganPack.Outline"/>), the plan is made from those, and each sample is baked by the
    /// thread that has just decoded it: the original is that thread's passing buffer, never a part of the organ.
    /// Nothing is kept on the disk: every load bakes again (user, 31 Dec: «mai salvare in più la cache su disco»).
    /// The loader: <see cref="Plan"/>, then for each sample <see cref="Bake(SampleData, SampleData)"/> or
    /// <see cref="Whole"/> with what it read, then <see cref="Finish"/>.
    /// </summary>
    public sealed class AtRead
    {
        private readonly int _rate, _asked;
        private readonly Dictionary<SampleData, Job> _jobs = new(ReferenceEqualityComparer.Instance);
        private readonly IReadOnlyDictionary<SampleData, Outline> _outlines;
        private readonly ConcurrentDictionary<SampleData, (SampleData Baked, NativeBakePlan? Plan)> _made = new(ReferenceEqualityComparer.Instance);
        private long _before, _after, _ticks;
        private int _baked;

        private AtRead(OrganSound sound, Temperament temperament, IReadOnlyDictionary<SampleData, Outline> outlines)
        {
            _outlines = outlines;
            var (rate, asked, jobs, _) = PlanOf(sound, temperament, outlines);
            (_rate, _asked) = (rate, asked);
            foreach (var job in jobs) _jobs[job.Sample] = job;
            // What already has its frames (Ripieno's own blower and stop noises, made with the pipes) is baked here
            foreach (var job in jobs)
            {
                if (outlines.ContainsKey(job.Sample)) continue;
                long bytes = job.Sample.PermanentBytes;
                if (!Baking.Bake(job.Sample, job.Plan, job.Entry)) continue;
                _baked++;
                var baked = Made(job.Sample, job.Plan, job.ToRate, job.Levels, job.Entry, _rate);
                _made[job.Sample] = (baked, job.Plan);
                (_before, _after) = (_before + bytes, _after + baked.PermanentBytes);
            }
        }

        /// <summary>
        /// The plan for <paramref name="sound"/>, whose pipes play the samples of <paramref name="outlines"/> (no frames
        /// yet). Null when the engine cannot bake (<see cref="Available"/>).
        /// </summary>
        public static AtRead? Plan(OrganSound sound, Temperament temperament, IReadOnlyDictionary<SampleData, Outline> outlines) =>
            Available ? new AtRead(sound, temperament, outlines) : null;

        /// <summary>
        /// Bakes <paramref name="original"/>, just read for <paramref name="outline"/>, and gives the baked sample: the
        /// caller drops the original. Null when the sample is not to be baked or is not what the plan was made for
        /// (read from another file than the package's): then it stays as it is, <see cref="Whole"/>.
        /// </summary>
        public SampleData? Bake(SampleData outline, SampleData original)
        {
            if (!_jobs.TryGetValue(outline, out var job)) return null;
            int frames = original.Data.Length / Math.Max(1, original.Channels);
            if (original.Tail != null || original.Channels != outline.Channels || frames != job.Plan.SourceFrames
                || (original.Low != null) != job.Entry.HasLow || original.SampleRate != outline.SampleRate)return null;
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            bool ok = Baking.Bake(original, job.Plan, job.Entry);
            Interlocked.Add(ref _ticks, System.Diagnostics.Stopwatch.GetTimestamp() - t);
            if (!ok) return null;
            Interlocked.Increment(ref _baked);
            return Done(outline, job);
        }

        private SampleData Done(SampleData outline, Job job)
        {
            var baked = Made(outline, job.Plan, job.ToRate, job.Levels, job.Entry, _rate);
            _made[outline] = (baked, job.Plan);
            var shape = _outlines[outline];
            Interlocked.Add(ref _before, (long)shape.Frames * outline.Channels * (sizeof(short) + (shape.HasLow ? 1 : 0)));
            Interlocked.Add(ref _after, baked.PermanentBytes);
            return baked;
        }

        /// <summary>The sample of <paramref name="outline"/> is to be baked: its frames can be read only to pass through (<see cref="Bake(SampleData, short[], byte[], int, int)"/>).</summary>
        public bool Wants(SampleData outline) => _jobs.ContainsKey(outline);

        /// <summary>
        /// The same from the frames alone, in arrays that may be longer than the sample (a thread's passing buffers):
        /// nothing of the original is allocated at all.
        /// </summary>
        public SampleData? Bake(SampleData outline, short[] data, byte[]? low, int frames, int channels)
        {
            if (!_jobs.TryGetValue(outline, out var job) || channels != outline.Channels || frames != job.Plan.SourceFrames
                || (low != null) != job.Entry.HasLow || data.Length < frames * channels) return null;
            long t = System.Diagnostics.Stopwatch.GetTimestamp();
            bool ok = Baking.Bake(data, low, channels, job.Plan, job.Entry);
            Interlocked.Add(ref _ticks, System.Diagnostics.Stopwatch.GetTimestamp() - t);
            if (!ok) return null;
            Interlocked.Increment(ref _baked);
            return Done(outline, job);
        }

        /// <summary>The sample read for <paramref name="outline"/> stays as it is (not to bake, or kept another way).</summary>
        public void Whole(SampleData outline, SampleData whole) => _made[outline] = (whole, null);

        /// <summary>
        /// Every sample was read: the pipes are given theirs. A sample that could not be read at all (the disk failed after the
        /// pipes were built) is a moment of silence: its pipe does not sound, the rest of the organ does.
        /// </summary>
        public Result Finish(OrganSound sound)
        {
            for (int i = 0; i < sound.Pipes.Length; i++)
            {
                if (sound.Pipes[i] is not { Live: null } pipe) continue;
                foreach (var lost in pipe.Attacks.Select(a => a.Sample).Concat(pipe.Releases.Select(r => r.Sample)).Where(Lost).ToList())
                    _made[lost] = (new SampleData
                    {
                        Data = new short[16 * lost.Channels], Channels = lost.Channels, SampleRate = lost.SampleRate, PresetLevels = (0, 0, 0),
                    }, null);
                Give(pipe, _made, always: true);
            }
            double seconds = (double)_ticks / System.Diagnostics.Stopwatch.Frequency;
            return new Result(_baked, _asked, _before, _after, seconds, new HashSet<SampleData>(ReferenceEqualityComparer.Instance))
            {
                AtRead = true,
            };

            bool Lost(SampleData sample) => _outlines.ContainsKey(sample) && !_made.ContainsKey(sample);
        }
    }
}
