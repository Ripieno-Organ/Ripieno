using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using NAudio.Wave;

namespace Ripieno.Player.Services;

/// <summary>
/// Records exactly what the engine sends to the sound card into a 32-bit float stereo WAV.
/// The audio thread only copies each block into a pooled buffer; a background thread writes
/// the file, so recording never makes the organ stutter. It also counts the samples that hit
/// full scale, the first thing to look at when the sound is distorted.
/// </summary>
public sealed class AudioRecorder : IDisposable
{
    private readonly ConcurrentQueue<(float[] Buffer, int Length)> _queue = new();
    private readonly AutoResetEvent _signal = new(false);
    private Thread? _thread;
    private WaveFileWriter? _writer;
    private volatile bool _running;
    private long _frames, _clipped;
    private float _peak;

    public static string Folder => Path.Combine(PlayerSettings.DataFolder, "Registrazioni");

    public bool IsRecording => _running;

    public string? FilePath { get; private set; }
    public int SampleRate { get; private set; }
    public TimeSpan Elapsed => SampleRate == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds((double)Interlocked.Read(ref _frames) / SampleRate);

    /// <summary>Samples that were clipped at full scale (the engine limits them to ±1).</summary>
    public long ClippedSamples => Interlocked.Read(ref _clipped);

    /// <summary>Loudest level reached by the mix before clipping, in dB full scale.</summary>
    public double PeakDb => _peak <= 0 ? double.NegativeInfinity : 20 * Math.Log10(_peak);

    /// <param name="path">Where to write; null = a timestamped file in <see cref="Folder"/>.</param>
    public string Start(int sampleRate, string? path = null)
    {
        Stop();
        Directory.CreateDirectory(Folder);
        FilePath = path ?? Path.Combine(Folder, $"{AppInfo.Name} {DateTime.Now:yyyy-MM-dd HHmmss}.wav");
        SampleRate = sampleRate;
        _writer = new WaveFileWriter(FilePath, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 2));
        Failure = null;
        Interlocked.Exchange(ref _frames, 0);
        Interlocked.Exchange(ref _clipped, 0);
        _peak = 0;
        _running = true;
        _thread = new Thread(WriteLoop) { IsBackground = true, Name = "Registrazione", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
        return FilePath;
    }

    /// <summary>Called on the audio thread with the block just rendered (after clipping).</summary>
    /// <param name="mixPeak">Peak of the block before clipping.</param>
    public void Write(ReadOnlySpan<float> stereo, float mixPeak)
    {
        if (!_running || stereo.Length == 0) return;
        var copy = ArrayPool<float>.Shared.Rent(stereo.Length);
        stereo.CopyTo(copy);
        int clipped = 0;
        foreach (float s in stereo) if (s >= 1f || s <= -1f) clipped++;
        if (clipped > 0) Interlocked.Add(ref _clipped, clipped);
        if (mixPeak > _peak) _peak = mixPeak;
        Interlocked.Add(ref _frames, stereo.Length / 2);
        _queue.Enqueue((copy, stereo.Length));
        _signal.Set();
    }

    /// <summary>Why the file could not be written (disk full, folder gone); null while all is well.</summary>
    public Exception? Failure { get; private set; }

    private void WriteLoop()
    {
        var kept = System.Diagnostics.Stopwatch.StartNew();
        while (_running || !_queue.IsEmpty)
        {
            _signal.WaitOne(200);
            while (_queue.TryDequeue(out var block))
            {
                try
                {
                    if (Failure == null) _writer?.WriteSamples(block.Buffer, 0, block.Length);
                }
                catch (Exception ex)
                {
                    // Disk full or the folder gone: the recording stops, the organ keeps playing
                    Failure = ex;
                    AudioLoadLog.AppendError("registrazione", ex);
                    _running = false;
                }
                ArrayPool<float>.Shared.Return(block.Buffer);
            }
            // The length is written in the file's head only here and at the end: Ripieno killed in the middle leaves a take that opens
            if (kept.ElapsedMilliseconds < 5000 || Failure != null) continue;
            kept.Restart();
            try { _writer?.Flush(); }
            catch (Exception ex) { Failure = ex; AudioLoadLog.AppendError("registrazione", ex); _running = false; }
        }
    }

    /// <summary>Closes the file; returns its path, or null when nothing was being recorded.</summary>
    public string? Stop()
    {
        if (!_running && _writer == null) return null;
        _running = false;
        _signal.Set();
        _thread?.Join();
        _thread = null;
        try
        {
            _writer?.Dispose();
        }
        catch (Exception ex)
        {
            // Closing writes the header: the same disk error can strike here
            Failure ??= ex;
            AudioLoadLog.AppendError("registrazione", ex);
        }
        _writer = null;
        return FilePath;
    }

    public void Dispose()
    {
        Stop();
        _signal.Dispose();
    }
}
