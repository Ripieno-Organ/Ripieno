using System.Buffers;
using System.Collections.Concurrent;
using Concentus;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// The decoding of one voice's Opus release tail, done ahead of the voice on worker threads
/// (<see cref="TailDecoders"/>): the voice plays the raw start of the sample, and by the time it
/// reaches the compressed part the decoded frames are already there. The voice and the worker
/// each own the job until they are done with it; the second one to let go recycles it.
/// </summary>
internal sealed class TailJob
{
    private int _owners;
    private int _cancelled;
    private int _available;
    private short[]? _buffer;

    public OpusTail Tail { get; private set; } = null!;
    public short[] Raw { get; private set; } = [];

    /// <summary>Decoded frames of <see cref="Buffer"/> that are final, counted from the sample's frame <see cref="OpusTail.BufferBase"/>.</summary>
    public int Available => Volatile.Read(ref _available);

    /// <summary>The decoded frames; valid once <see cref="Available"/> is above zero.</summary>
    public short[]? Buffer => Volatile.Read(ref _buffer);

    public bool IsCancelled => Volatile.Read(ref _cancelled) != 0;

    public void Reset(OpusTail tail, short[] raw)
    {
        Tail = tail;
        Raw = raw;
        _available = 0;
        _buffer = null;
        _cancelled = 0;
        _owners = 2;
        _progress = default;
        _decoder = null;
    }

    /// <summary>The voice no longer needs the tail (it ended or was reused): the worker stops decoding.</summary>
    public void VoiceDone()
    {
        Volatile.Write(ref _cancelled, 1);
        Release();
    }

    /// <summary>Packets decoded per turn on a worker (0.5 s of audio): then the job queues up behind the others.</summary>
    public const int SlicePackets = 25;

    private OpusTail.Progress _progress;
    private IOpusDecoder? _decoder;

    /// <summary>Runs on a worker thread: decodes one slice. Returns true when the job wants another turn.</summary>
    public bool Step(Func<int, IOpusDecoder> takeDecoder, Action<int, IOpusDecoder> giveBack)
    {
        bool again = false;
        try
        {
            if (!IsCancelled)
            {
                if (_buffer == null) Volatile.Write(ref _buffer, ArrayPool<short>.Shared.Rent(Tail.BufferLength));
                _decoder ??= takeDecoder(Tail.Channels);
                Tail.DecodeStep(_decoder, Raw, _buffer!, ref _progress, SlicePackets, n => Volatile.Write(ref _available, n));
                again = !_progress.Done;
            }
        }
        catch (Exception ex)
        {
            // A damaged packet or no memory for the buffer: the tail stays as far as it got (the voice plays silence for the rest)
            again = false;
            EngineLog.Report("coda Opus non decodificata", ex);
        }
        if (!again)
        {
            if (_decoder != null) giveBack(Tail.Channels, _decoder);
            _decoder = null;
            Release();
        }
        return again;
    }

    private void Release()
    {
        if (Interlocked.Decrement(ref _owners) != 0) return;
        if (_buffer is { } buffer) ArrayPool<short>.Shared.Return(buffer);
        _buffer = null;
        Raw = [];
        TailDecoders.Recycle(this);
    }
}

/// <summary>The worker threads that decode release tails ahead of the voices, and the pool of their jobs.</summary>
internal static class TailDecoders
{
    private static readonly ConcurrentBag<TailJob> Jobs = new();
    private static readonly ConcurrentQueue<TailJob> Queue = new();
    private static readonly SemaphoreSlim Signal = new(0);
    private static readonly ConcurrentBag<IOpusDecoder>[] Decoders = [new(), new()];
    private static readonly object StartLock = new();
    private static int _started;

    /// <summary>Workers: about half the cores, so the mixing threads keep theirs.</summary>
    public static int WorkerCount { get; set; } = Math.Clamp(Environment.ProcessorCount / 2, 1, 8);

    /// <summary>Queues the decoding of a tail and returns its job; the voice lets go of it with <see cref="TailJob.VoiceDone"/>.</summary>
    public static TailJob Start(OpusTail tail, short[] raw)
    {
        EnsureWorkers();
        if (!Jobs.TryTake(out var job)) job = new TailJob();
        job.Reset(tail, raw);
        Queue.Enqueue(job);
        Signal.Release();
        return job;
    }

    internal static void Recycle(TailJob job) => Jobs.Add(job);

    /// <summary>
    /// Starts the workers and fills the pool of jobs before the organ plays (10 Nov 2026): the first releases on the audio
    /// thread then neither take the start lock nor allocate a job.
    /// </summary>
    public static void Prepare(int jobs = 256)
    {
        EnsureWorkers();
        for (int i = Jobs.Count; i < jobs; i++) Jobs.Add(new TailJob());
    }

    private static void EnsureWorkers()
    {
        if (Volatile.Read(ref _started) != 0) return;
        lock (StartLock)
        {
            if (_started != 0) return;
            for (int i = 0; i < WorkerCount; i++)
                new Thread(Work) { IsBackground = true, Name = "Ripieno tail decoder " + (i + 1) }.Start();
            Volatile.Write(ref _started, 1);
        }
    }

    private static void Work()
    {
        while (true)
        {
            Signal.Wait();
            if (!Queue.TryDequeue(out var job)) continue;
            // One slice, then to the back of the queue: a storm of releases gets its first half second decoded for all of them before any gets the second
            if (job.Step(TakeDecoder, GiveBack))
            {
                Queue.Enqueue(job);
                Signal.Release();
            }
        }
    }

    private static IOpusDecoder TakeDecoder(int channels) =>
        Decoders[channels - 1].TryTake(out var decoder) ? decoder : OpusTail.CreateDecoder(channels);

    private static void GiveBack(int channels, IOpusDecoder decoder) => Decoders[channels - 1].Add(decoder);
}
