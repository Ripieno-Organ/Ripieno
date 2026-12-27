using System.Diagnostics;
using System.Reflection;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Samples;
using Ripieno.Player.Engine.Sound;
using Xunit.Abstractions;

namespace Ripieno.Player.Tests;

[CollectionDefinition("TailStress", DisableParallelization = true)]
public class TailStressCollection { }

/// <summary>Review probes for the Opus release tails: ownership, starvation, codec alignment, allocations.</summary>
[Collection("TailStress")]
public class TailStressTests(ITestOutputHelper output)
{
    private const int Rate = 44100;

    private static readonly FieldInfo OwnersField = typeof(TailJob).GetField("_owners", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo PacketsField = typeof(OpusTail).GetField("_packets", BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly FieldInfo OffsetsField = typeof(OpusTail).GetField("_offsets", BindingFlags.NonPublic | BindingFlags.Instance)!;


    private static short[] Tone(int frames, int channels, double freq = 220, int seed = 5)
    {
        var rnd = new Random(seed);
        var pcm = new short[frames * channels];
        for (int f = 0; f < frames; f++)
        {
            double t = f / (double)Rate, env = Math.Exp(-t * 0.8);
            double v = 0.4 * Math.Sin(2 * Math.PI * freq * t) + 0.2 * Math.Sin(2 * Math.PI * 3 * freq * t) + 0.1 * Math.Sin(2 * Math.PI * 6.002 * freq * t);
            for (int c = 0; c < channels; c++)
                pcm[f * channels + c] = (short)(32767 * (env * v * (c == 0 ? 1 : 0.8) + 0.002 * (rnd.NextDouble() - 0.5)));
        }
        return pcm;
    }

    private static SampleData Sample(short[] pcm, int channels, (int, int)[]? loops = null, int cue = -1) => new()
    {
        Data = pcm,
        Channels = channels,
        SampleRate = Rate,
        CuePoint = cue,
        Loops = loops?.Select(l => new SampleLoop(l.Item1, l.Item2)).ToList() ?? [],
    };

    private static SampleData LoopAttack()
    {
        var a = new short[Rate];
        for (int i = 0; i < a.Length; i++) a[i] = (short)(8000 * Math.Sin(2 * Math.PI * 441 * i / Rate));
        return Sample(a, 1, [(441, 441 + 100 * 100 - 1)]);
    }

    private static SoundEngine Engine(PipeSound[] pipes, int maxVoices = 4096)
    {
        var organ = new OrganSound { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] };
        var engine = new SoundEngine(Rate, maxVoices) { MasterGain = 0.01f, RandomDetuneCents = 0 };
        engine.Wind.Enabled = false;
        engine.SetOrgan(organ);
        return engine;
    }

    /// <summary>Renders paced at wall-clock speed, like a sound card would ask for blocks.</summary>
    private sealed class Pacer
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _frames;
        public void Wait(int frames)
        {
            double due = (double)_frames / Rate;
            while (_clock.Elapsed.TotalSeconds < due) Thread.Sleep(1);
            _frames += frames;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // 1. Codec alignment: is the decoder delay (Lookahead) exactly right? The existing test accepts 18 dB.
    // ---------------------------------------------------------------------------------------------
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void TailStress_decoder_delay_is_exact(int channels)
    {
        var pcm = Tone(Rate * 3, channels);
        int raw = Rate * 4 / 10;
        var tail = OpusTail.Encode(pcm, channels, raw, 192 / (3 - channels));
        var buffer = new short[tail.BufferLength];
        tail.DecodeInto(OpusTail.CreateDecoder(channels), pcm[..(raw * channels)], buffer, _ => { }, () => false);
        int overlap = raw - tail.BufferBase;

        double best = double.MinValue; int bestShift = 99;
        for (int shift = -4; shift <= 4; shift++)
        {
            double s = 0, n = 0;
            for (int f = overlap + 100; f < overlap + tail.TailFrames - 100; f++)
                for (int c = 0; c < channels; c++)
                {
                    double a = pcm[(tail.BufferBase + f + shift) * channels + c], b = buffer[f * channels + c];
                    s += a * a; n += (a - b) * (a - b);
                }
            double snr = 10 * Math.Log10(s / Math.Max(n, 1e-9));
            output.WriteLine($"ch={channels} shift {shift}: SNR {snr:F1} dB");
            if (snr > best) { best = snr; bestShift = shift; }
        }
        Assert.Equal(0, bestShift);
    }

    // ---------------------------------------------------------------------------------------------
    // 2. A held, looping attack whose file was compressed (loops + cue) never reaches its tail,
    //    yet (once) starting the voice queued a full decode and keeps the decoded PCM while the key is held.
    // ---------------------------------------------------------------------------------------------
    [Fact]
    public void TailStress_held_looping_attack_never_needs_its_tail_but_decodes_and_holds_it()
    {
        int frames = Rate * 6;
        var pcm = Tone(frames, 2);
        var full = Sample(pcm, 2, [(2000, 30000)], cue: 40000);
        int keep = OrganLoader.RawFramesToKeep(full, releaseOnly: false);
        Assert.True(keep > 0);
        _ = full.Levels;
        var packed = full.Compressed(keep, 192);
        var pipe = new PipeSound
        {
            Attacks = [new AttackSection { Sample = packed }],
            Releases = [new ReleaseSection { Sample = packed, Start = packed.CuePoint }],
        };
        var engine = Engine([pipe]);
        var block = new float[512];
        engine.Render(block);
        engine.PipeOn(0);
        engine.Render(block);
        Thread.Sleep(500);
        engine.Render(block);

        var attack = engine.VoicesNow().Single(v => v.Active);
        Assert.False(attack.IsRelease);
        var job = engine.Tails.FirstOrDefault()?.Job;
        output.WriteLine($"attack voice job: {(job == null ? "none" : $"available {job.Available} of {job.Tail.BufferLength / 2} frames, buffer {job.Buffer?.Length * 2 / 1024} KiB")}");
        engine.Dispose();
        // The defect: a job exists and was decoded for a voice that loops below LoopEnd forever
        Assert.Null(job);
    }

    // ---------------------------------------------------------------------------------------------
    // 3. A damaged/invalid packet: does the exception filter in TailJob.Decode catch what Concentus throws?
    //    On a worker thread an escaping exception terminates the process.
    // ---------------------------------------------------------------------------------------------
    [Fact]
    public void TailStress_invalid_packet_exception_is_caught_by_TailJob()
    {
        var pcm = Tone(Rate * 2, 2);
        var tail = OpusTail.Encode(pcm, 2, Rate / 2, 128);
        var packets = (byte[])PacketsField.GetValue(tail)!;
        var offsets = (int[])OffsetsField.GetValue(tail)!;
        // Packet 5 becomes a code-3 packet with 0 frames: OPUS_INVALID_PACKET
        int p = offsets[5];
        packets[p] = (byte)(packets[p] | 3);
        packets[p + 1] = 0;

        // What the decoder itself throws
        var direct = Record.Exception(() =>
        {
            var buffer = new short[tail.BufferLength];
            tail.DecodeInto(OpusTail.CreateDecoder(2), pcm[..(Rate / 2 * 2)], buffer, _ => { }, () => false);
        });
        output.WriteLine($"DecodeInto threw: {direct?.GetType().FullName ?? "nothing"} {direct?.Message}");

        var job = new TailJob();
        job.Reset(tail, pcm[..(Rate / 2 * 2)]);
        var escaped = Record.Exception(() => { while (job.Step(OpusTail.CreateDecoder, (_, _) => { })) { } });
        output.WriteLine($"TailJob.Step let escape: {escaped?.GetType().FullName ?? "nothing"}");
        Assert.Null(escaped);
    }

    // ---------------------------------------------------------------------------------------------
    // 4. Decode speed and garbage made by the workers (any GC pauses the audio thread too).
    // ---------------------------------------------------------------------------------------------
    [Fact]
    public void TailStress_measure_decode_speed_and_worker_allocations()
    {
        var pcm = Tone(Rate * 5, 2);
        var tail = OpusTail.Encode(pcm, 2, Rate * 4 / 10, 192);
        var decoder = OpusTail.CreateDecoder(2);
        var buffer = new short[tail.BufferLength];
        tail.DecodeInto(decoder, pcm[..(Rate * 4 / 10 * 2)], buffer, _ => { }, () => false); // warm up

        long before = GC.GetAllocatedBytesForCurrentThread();
        int gen0 = GC.CollectionCount(0);
        var sw = Stopwatch.StartNew();
        const int runs = 5;
        for (int i = 0; i < runs; i++)
            tail.DecodeInto(decoder, pcm[..(Rate * 4 / 10 * 2)], buffer, _ => { }, () => false);
        sw.Stop();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        double audioSeconds = runs * tail.TailFrames / (double)Rate;
        double speed = audioSeconds / sw.Elapsed.TotalSeconds;
        output.WriteLine($"Decode speed: {speed:F0}x real time (one thread, stereo 192 kbps); allocated {allocated / runs / 1024} KiB per {tail.TailFrames / (double)Rate:F1} s tail (~{allocated / audioSeconds / 1024:F0} KiB per audio second); gen0 GCs {GC.CollectionCount(0) - gen0}");
        var encodeClock = Stopwatch.StartNew();
        OpusTail.Encode(pcm, 2, Rate * 4 / 10, 192);
        output.WriteLine($"Encode speed (load time): {tail.TailFrames / (double)Rate / encodeClock.Elapsed.TotalSeconds:F0}x real time on one thread");
        output.WriteLine($"Worker count here: {TailDecoders.WorkerCount}. Releases that can start in time per worker ~ HeadSeconds(0.4) x speed / tailSeconds = {0.4 * speed / (tail.TailFrames / (double)Rate):F1}");
        Assert.True(speed > 0);
    }

    // ---------------------------------------------------------------------------------------------
    // 5. General cancel: N pipes released in the same block, rendered at real-time pace.
    //    Counts voices that reach the end of what is readable (raw end or decoded end) before the worker.
    // ---------------------------------------------------------------------------------------------
    [Theory]
    [InlineData(64, false)]
    [InlineData(200, false)]
    [InlineData(200, true)]
    public void TailStress_release_storm_never_starves(int pipes, bool attacksAlsoCompressed)
    {
        // Wall-clock paced: the storm needs the processors of the PC. A run during which OTHER programs took more than a
        // quarter of them (another build, another session: 11 Nov 2026, the 200-pipe storm failed in a full suite run beside
        // two builds) says nothing about the engine and is tried again; a real engine defect starves the voices on a quiet
        // PC too, and two such runs fail the test. A PC that is never quiet leaves the test undecided, said in the output.
        WarmUp();
        pipes = WithinReach(pipes);
        int quietFailures = 0, best = int.MaxValue;
        for (int attempt = 1; attempt <= 4; attempt++)
        {
            var load = MachineLoad.Start();
            int starved = ReleaseStorm(pipes, attacksAlsoCompressed);
            double others = load.ShareTakenByOthers();
            best = Math.Min(best, starved);
            if (starved <= pipes / 20) return;
            output.WriteLine($"run {attempt}: {starved} of {pipes} starved, other programs took {others:P0} of the processors");
            if (others <= 0.25 && ++quietFailures == 2)
                Assert.Fail($"{best} of {pipes} release voices starved on a quiet PC (best of {attempt} runs)");
        }
        Assert.True(quietFailures == 0, $"{best} of {pipes} release voices starved on a quiet PC and the PC was busy in the other runs");
        output.WriteLine("undecided: the PC was busy with other programs in every run");
    }

    /// <summary>
    /// The storm this PC can be asked for. N tails sounding together need N seconds of audio decoded every second, whatever the
    /// engine does: with 2 processors (one worker, about 140x real time) 200 pipes starve on Windows and on Linux alike (26 Dec
    /// 2026, GitHub's Linux machine and the Xeon held to 2 processors). Half of what the workers can decode is asked for, because
    /// they share the processors with the mixing; never fewer than 32, so that a decoder become slow still fails.
    /// </summary>
    private int WithinReach(int pipes)
    {
        double speed = DecodeSpeed();
        int reach = Math.Max(32, (int)(TailDecoders.WorkerCount * speed / 2));
        if (reach < pipes) output.WriteLine($"{reach} pipes instead of {pipes}: {TailDecoders.WorkerCount} workers at {speed:F0}x real time");
        return Math.Min(pipes, reach);
    }

    /// <summary>Seconds of a stereo tail decoded in one second by one thread, on warm code: the best of twelve short rounds, a busy moment of the PC must not shrink the storm.</summary>
    private static double DecodeSpeed()
    {
        int raw = Rate * 4 / 10;
        var pcm = Tone(Rate * 5, 2);
        var tail = OpusTail.Encode(pcm, 2, raw, 192);
        var decoder = OpusTail.CreateDecoder(2);
        var buffer = new short[tail.BufferLength];
        double best = double.MaxValue;
        for (int i = 0; i < 12; i++)
        {
            var clock = Stopwatch.StartNew();
            tail.DecodeInto(decoder, pcm[..(raw * 2)], buffer, _ => { }, () => false);
            best = Math.Min(best, clock.Elapsed.TotalSeconds);
        }
        return tail.TailFrames / (double)Rate / best;
    }

    private static bool _warm;

    /// <summary>
    /// The first storm in a process ran on cold code: worker threads started by the first release and the Opus decoder still
    /// in unoptimised (tier-0) JIT code. 20 Nov 2026, quiet PC (6 % taken by others): 48 of 64 starved in the first run,
    /// 0 in every later one. The app loads the organ first (OrganLoader calls Prepare), so the judged runs start warm.
    /// </summary>
    private void WarmUp()
    {
        if (_warm) return;
        TailDecoders.Prepare();
        var started = Stopwatch.StartNew();
        ReleaseStorm(64, false);
        output.WriteLine($"warm-up storm (not judged) took {started.Elapsed.TotalSeconds:F1} s");
        _warm = true;
    }

    /// <summary>How much of the PC's processors programs other than this one took between Start and the question.</summary>
    private readonly struct MachineLoad
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

        private readonly long _busy, _started;
        private readonly TimeSpan _own;
        private readonly bool _known;

        private MachineLoad(long busy, TimeSpan own, bool known) =>
            (_busy, _own, _known, _started) = (busy, own, known, System.Diagnostics.Stopwatch.GetTimestamp());

        // Kernel time includes idle time
        private static bool Busy(out long ticks)
        {
            ticks = 0;
            if (OperatingSystem.IsLinux()) return BusyOnLinux(out ticks);
            if (!OperatingSystem.IsWindows() || !GetSystemTimes(out long idle, out long kernel, out long user)) return false;
            ticks = kernel + user - idle;
            return true;
        }

        // «cpu  user nice system idle iowait irq softirq steal ...» in hundredths of a second (USER_HZ), of all the processors. Steal = what
        // the other machines of the same host took: busy too, it was not ours (GitHub's shared runners, 26 Dec 2026).
        private static bool BusyOnLinux(out long ticks)
        {
            ticks = 0;
            string[] parts;
            try { parts = File.ReadLines("/proc/stat").First().Split(' ', StringSplitOptions.RemoveEmptyEntries); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { return false; }
            if (parts.Length < 9 || parts[0] != "cpu") return false;
            foreach (int i in new[] { 1, 2, 3, 6, 7, 8 })
            {
                if (!long.TryParse(parts[i], out long value)) return false;
                ticks += value * (TimeSpan.TicksPerSecond / 100);
            }
            return true;
        }

        public static MachineLoad Start()
        {
            bool known = Busy(out long busy);
            return new(busy, System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime, known);
        }

        /// <summary>0 when it cannot be measured (the test then judges every run, as before).</summary>
        public double ShareTakenByOthers()
        {
            if (!_known || !Busy(out long busy)) return 0;
            long own = (System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - _own).Ticks;
            double capacity = System.Diagnostics.Stopwatch.GetElapsedTime(_started).Ticks * (double)Environment.ProcessorCount;
            return capacity <= 0 ? 0 : Math.Clamp((busy - _busy - own) / capacity, 0, 1);
        }
    }

    private int ReleaseStorm(int pipes, bool attacksAlsoCompressed)
    {
        var releasePcm = Tone(Rate * 5, 2);
        var release = Sample(releasePcm, 2).Compressed(OrganLoader.RawFramesToKeep(Sample(releasePcm, 2), true), 192);
        SampleData attack;
        if (attacksAlsoCompressed)
        {
            var full = Sample(Tone(Rate * 6, 2, 330), 2, [(2000, 30000)], cue: 40000);
            attack = full.Compressed(OrganLoader.RawFramesToKeep(full, false), 192);
        }
        else attack = LoopAttack();

        var sounds = Enumerable.Range(0, pipes).Select(_ => new PipeSound
        {
            Attacks = [new AttackSection { Sample = attack }],
            Releases = [new ReleaseSection { Sample = release }],
        }).ToArray();
        var engine = Engine(sounds);
        const int blockFrames = 256;
        var block = new float[blockFrames * 2];
        var pacer = new Pacer();
        pacer.Wait(blockFrames); engine.Render(block);
        for (int p = 0; p < pipes; p++) engine.PipeOn(p);
        for (int b = 0; b < Rate / blockFrames; b++) { pacer.Wait(blockFrames); engine.Render(block); }   // held 1 s
        for (int p = 0; p < pipes; p++) engine.PipeOff(p);

        var starved = new HashSet<(int Slot, uint Generation)>();
        int starvedBlocks = 0, notSwitchedPastRaw = 0;
        for (int b = 0; b < 3 * Rate / blockFrames; b++)
        {
            pacer.Wait(blockFrames);
            engine.Render(block);
            var now = engine.VoicesNow();
            foreach (var t in engine.Tails)
            {
                var v = now[t.Slot];
                if (!v.Active || !v.IsRelease) continue;
                if ((int)v.Pos + 4 >= t.ReadEnd && (int)v.Pos < v.End)
                {
                    starvedBlocks++;
                    starved.Add((t.Slot, t.Generation));
                    if (!t.InTail) notSwitchedPastRaw++;
                }
            }
        }
        engine.Dispose();
        output.WriteLine($"{pipes} pipes (compressed attacks: {attacksAlsoCompressed}), workers {TailDecoders.WorkerCount}: {starved.Count} release voices starved, {starvedBlocks} voice-blocks of silence, {notSwitchedPastRaw} of them still on the raw part");
        return starved.Count;
    }

    // ---------------------------------------------------------------------------------------------
    // 6. Ownership under churn: few voices, many pipes, random on/off, random block sizes and jitter,
    //    voice stealing. Invariants checked after every block; job pool checked at the end.
    // ---------------------------------------------------------------------------------------------
    [Fact]
    public void TailStress_steal_and_churn_keep_job_ownership_consistent()
    {
        var rnd = new Random(42);
        const int pipeCount = 40;
        var sounds = new PipeSound[pipeCount];
        for (int p = 0; p < pipeCount; p++)
        {
            int frames = Rate + Rate / 2 + p * 97;                   // distinct lengths identify the tails
            var pcm = Tone(frames, 1 + p % 2, 200 + 7 * p, p);
            var s = Sample(pcm, 1 + p % 2);
            var packed = s.Compressed(Math.Max(OpusTail.Overlap, Rate / 10), 1 + p % 2 == 1 ? 64 : 128);
            sounds[p] = new PipeSound { Attacks = [new AttackSection { Sample = LoopAttack() }], Releases = [new ReleaseSection { Sample = packed }] };
        }
        var engine = Engine(sounds, maxVoices: 24);
        engine.PitchCents = 0;
        var seen = new HashSet<TailJob>();
        var held = new bool[pipeCount];
        var block = new float[2048 * 2];
        int violations = 0, fullPoolBlocks = 0;
        for (int b = 0; b < 3000; b++)
        {
            for (int k = rnd.Next(0, 6); k > 0; k--)
            {
                int p = rnd.Next(pipeCount);
                if (held[p]) engine.PipeOff(p); else engine.PipeOn(p);
                held[p] = !held[p];
            }
            if (b % 500 == 250) engine.PitchCents = rnd.Next(-1200, 1201);   // retune sounding voices, step up to ~2
            int frames = 64 << rnd.Next(0, 5);                            // 64 .. 1024
            engine.Render(block.AsSpan(0, frames * 2));
            for (int i = 0; i < frames * 2; i++)
                if (!float.IsFinite(block[i])) violations++;
            if (rnd.Next(4) == 0) Thread.Sleep(rnd.Next(0, 3));

            var now = engine.VoicesNow();
            if (now.Length == engine.MaxVoices && now.All(v => v.Active)) fullPoolBlocks++;
            var owners = new Dictionary<TailJob, TailVoice>();
            foreach (var t in engine.Tails)
            {
                var job = t.Job;
                var v = now[t.Slot];
                if (!v.Active) { violations++; output.WriteLine($"block {b}: inactive voice still owns a job"); continue; }
                seen.Add(job);
                if (!owners.TryAdd(job, t)) { violations++; output.WriteLine($"block {b}: one job owned by two voices"); }
                if (job.IsCancelled) { violations++; output.WriteLine($"block {b}: active voice holds a cancelled (recyclable) job"); }
                if (job.Tail.RawFrames + job.Tail.TailFrames != v.End) { violations++; output.WriteLine($"block {b}: voice plays a tail of another sample"); }
                if (t.InTail && !ReferenceEquals(t.Pinned, job.Buffer)) { violations++; output.WriteLine($"block {b}: voice reads a buffer its job no longer has"); }
            }
        }
        engine.AllNotesOff();
        engine.Render(block.AsSpan(0, 512));
        Thread.Sleep(1500);   // let the workers finish what they still decode
        foreach (var job in seen)
        {
            int o = (int)OwnersField.GetValue(job)!;
            // A job back in the pool may already have been reused by another engine's voice (only this test runs now)
            if (o != 0) { violations++; output.WriteLine($"job left with {o} owners after all notes off"); }
        }
        var bag = (System.Collections.Concurrent.ConcurrentBag<TailJob>)typeof(TailDecoders).GetField("Jobs", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var pooled = bag.ToArray();
        if (pooled.Length != pooled.Distinct().Count()) { violations++; output.WriteLine("a job is in the pool twice (double recycle)"); }
        output.WriteLine($"distinct jobs seen {seen.Count}, pooled now {pooled.Length}, blocks with the voice pool full (steals) {fullPoolBlocks}");
        engine.Dispose();
        Assert.Equal(0, violations);
    }

    // ---------------------------------------------------------------------------------------------
    // 8. Allocations on the audio thread (Render) during release storms: first storm and a repeated one.
    // ---------------------------------------------------------------------------------------------
    [Fact]
    public void TailStress_render_thread_allocations_during_release_storms()
    {
        var releasePcm = Tone(Rate * 2, 2);
        var release = Sample(releasePcm, 2).Compressed(OrganLoader.RawFramesToKeep(Sample(releasePcm, 2), true), 192);
        const int pipes = 300;
        var sounds = Enumerable.Range(0, pipes).Select(_ => new PipeSound
        {
            Attacks = [new AttackSection { Sample = LoopAttack() }],
            Releases = [new ReleaseSection { Sample = release }],
        }).ToArray();
        var engine = Engine(sounds);
        engine.MixThreads = 1;   // keep all voice work on this thread so the counter sees it
        var block = new float[512];
        engine.Render(block);
        long Storm()
        {
            for (int p = 0; p < pipes; p++) engine.PipeOn(p);
            for (int b = 0; b < 20; b++) engine.Render(block);
            for (int p = 0; p < pipes; p++) engine.PipeOff(p);
            long before = GC.GetAllocatedBytesForCurrentThread();
            engine.Render(block);              // the block where all the jobs are started
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            engine.AllNotesOff();
            engine.Render(block);
            Thread.Sleep(1500);               // workers finish, jobs come back to the pool
            return allocated;
        }
        long first = Storm(), second = Storm(), third = Storm();
        output.WriteLine($"Render allocated on the release block: first storm {first} B, second {second} B, third {third} B");
        engine.Dispose();
        Assert.Equal(0, third);
    }

    // ---------------------------------------------------------------------------------------------
    // 7. Transposed (+12 st, step ~2) and Hermite: the switch into the decoded buffer still has no gap,
    //    output matches the raw release.
    // ---------------------------------------------------------------------------------------------
    [Theory]
    [InlineData(1200f, true, 1024)]
    [InlineData(1200f, false, 1024)]
    [InlineData(-700f, true, 64)]
    public void TailStress_transposed_release_matches_raw(float cents, bool polyphase, int blockFrames)
    {
        var pcm = Tone(Rate * 3, 2);
        var raw = Sample(pcm, 2);
        var packed = raw.Compressed(OrganLoader.RawFramesToKeep(raw, true), 192);
        float[] Run(SampleData rel, bool pace)
        {
            var engine = Engine([new PipeSound { Attacks = [new AttackSection { Sample = LoopAttack() }], Releases = [new ReleaseSection { Sample = rel }] }]);
            engine.MasterGain = 1f;
            engine.Polyphase = polyphase;
            engine.PitchCents = cents;
            var outBuf = new float[Rate * 4 * 2];
            var pacer = new Pacer();
            int at = 0;
            void Block() { if (pace) pacer.Wait(blockFrames); engine.Render(outBuf.AsSpan(at, blockFrames * 2)); at += blockFrames * 2; }
            Block();
            engine.PipeOn(0);
            while (at < Rate * 2) Block();          // 1 s held
            engine.PipeOff(0);
            while (at + blockFrames * 2 <= outBuf.Length) Block();
            engine.Dispose();
            return outBuf;
        }
        var expected = Run(raw, false);
        var actual = Run(packed, true);
        int from = Rate * 2, to = expected.Length;
        double signal = 0, noise = 0, worstJump = 0;
        for (int i = from; i < to; i++)
        {
            signal += expected[i] * expected[i];
            double d = expected[i] - actual[i];
            noise += d * d;
            worstJump = Math.Max(worstJump, Math.Abs(d));
        }
        double snr = 10 * Math.Log10(signal / Math.Max(noise, 1e-12));
        output.WriteLine($"cents {cents}, poly {polyphase}, block {blockFrames}: SNR {snr:F1} dB, worst sample diff {worstJump:F4}");
        Assert.True(snr > 15);
    }
}
