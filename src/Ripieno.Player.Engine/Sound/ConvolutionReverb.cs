using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>Per-organ reverb settings: a synthetic room or an impulse-response file, as GrandOrgue's.</summary>
public sealed class ReverbSettings
{
    public bool Enabled { get; set; }

    /// <summary>One of <see cref="ImpulseResponses.Kinds"/> ("Cappella", "Chiesa", "Abbazia", "Cattedrale") or "File".</summary>
    public string Kind { get; set; } = "Chiesa";

    /// <summary>WAV impulse response when <see cref="Kind"/> is "File" (any rate, 16/24/32/float, mono or stereo).</summary>
    public string? IrPath { get; set; }

    /// <summary>Channel of the file to use: 0 = as recorded (mono to both sides, stereo left/right), 1 = left, 2 = right.</summary>
    public int IrChannel { get; set; }

    /// <summary>Wet level in dB, -40..+6; 0 dB = the reverb of a sustained note is as loud as the note.</summary>
    public double WetDb { get; set; } = -6;

    /// <summary>Dry level in dB, -40..0.</summary>
    public double DryDb { get; set; }

    /// <summary>Extra silence before the response (GrandOrgue's delay), ms.</summary>
    public int DelayMs { get; set; }

    /// <summary>Beginning of the response to skip (GrandOrgue's start offset), ms.</summary>
    public int StartOffsetMs { get; set; }

    /// <summary>Length of response to keep, seconds; 0 = all.</summary>
    public double LengthSeconds { get; set; }

    public const string FileKind = "File";
}

/// <summary>
/// A zero-latency convolution reverb, convolved by the native engine (native\ripieno-audio, reverb.rs: the first
/// <see cref="TailStart"/> frames in partitions of <see cref="HeadPartition"/> on the calling thread, the rest in
/// partitions of <see cref="TailPartition"/> on a worker, as zita-convolver does for GrandOrgue). Here the response is
/// made ready (file, synthetic room, delay, trim) and handed over; the C# convolution was removed on 21 Nov 2026 with
/// the rest of the C# mixing. Only the wet signal runs one head partition late (5 ms at 48 kHz), and a response that
/// starts with that much silence is trimmed by that, so its timing is exact.
/// </summary>
public sealed class ConvolutionReverb : IDisposable
{
    public const int HeadPartition = 256;
    public const int TailPartition = 4096;
    /// <summary>Where the tail begins: two tail partitions, so the worker has one of slack.</summary>
    public const int TailStart = 2 * TailPartition;

    private readonly float[] _preparedLeft, _preparedRight;
    private readonly bool _backgroundTail;
    private nint _nativeHandle;

    /// <summary>This response in the native engine, made at the first call (slow: the FFTs of the whole response).</summary>
    internal nint NativeHandle()
    {
        if (_nativeHandle == 0) _nativeHandle = NativeAudio.NewReverb(_preparedLeft, _preparedRight, _backgroundTail);
        return _nativeHandle;
    }

    /// <summary>Handed to the native engine: it is freed when the engine says it no longer uses it, not by <see cref="Dispose"/>.</summary>
    internal bool HandedToNative { get; set; }

    internal bool IsNative(nint handle) => handle != 0 && handle == _nativeHandle;

    internal void FreeNative()
    {
        if (_nativeHandle != 0) NativeAudio.FreeReverb(_nativeHandle);
        _nativeHandle = 0;
    }

    /// <summary>Linear gains the mixer applies (from <see cref="ReverbSettings"/>).</summary>
    public float WetGain { get; set; } = 1f;
    public float DryGain { get; set; } = 1f;

    /// <summary>
    /// Gains of the half sum and half difference of the channels the native stage feeds to the response (1, 1 = the input
    /// as it is): a smaller side narrows what goes through the response, the dry signal stays as it is (simulated
    /// microphones). The narrowing itself is done there (Stage::convolve in engine.rs).
    /// </summary>
    public float InputMid { get; init; } = 1f;
    public float InputSide { get; init; } = 1f;

    /// <summary>Frames of the (trimmed) response this instance convolves.</summary>
    public int Frames { get; }

    /// <summary>Tail blocks the worker had not finished when they were needed (skipped).</summary>
    public int LateTailBlocks => _nativeHandle == 0 ? 0 : NativeAudio.LateTailBlocks(_nativeHandle);

    public bool HasTail => Frames > TailStart;

    /// <param name="delayFrames">Silence to put before the response.</param>
    /// <param name="backgroundTail">False runs the tail on the calling thread: deterministic, for tests and measurements.</param>
    public ConvolutionReverb(ImpulseResponse ir, int delayFrames = 0, bool backgroundTail = true)
    {
        if (ir.Left.Length != ir.Right.Length) throw new ArgumentException("Canali della risposta di lunghezza diversa", nameof(ir));
        var (left, right) = Prepare(ir, Math.Max(0, delayFrames));
        Frames = left.Length;
        _preparedLeft = left;
        _preparedRight = right;
        _backgroundTail = backgroundTail;
        NativeHandle();
    }

    /// <summary>
    /// Pads the delay in front and drops the first head partition when it is silence anyway, so
    /// the wet signal (always one head partition late) lands exactly on time.
    /// </summary>
    internal static (float[] Left, float[] Right) Prepare(ImpulseResponse ir, int delayFrames)
    {
        int trim = 0;
        if (delayFrames >= HeadPartition) trim = HeadPartition;
        else
        {
            bool silent = true;
            for (int i = 0; i < HeadPartition - delayFrames && silent; i++)
                silent = i >= ir.Frames || (Math.Abs(ir.Left[i]) < 1e-9f && Math.Abs(ir.Right[i]) < 1e-9f);
            if (silent) trim = HeadPartition;
        }
        int total = Math.Max(1, delayFrames + ir.Frames - trim);
        var left = new float[total];
        var right = new float[total];
        for (int i = 0; i < ir.Frames; i++)
        {
            int at = delayFrames + i - trim;
            if (at < 0) continue;
            left[at] = ir.Left[i];
            right[at] = ir.Right[i];
        }
        return (left, right);
    }

    /// <summary>
    /// Builds the convolver for <paramref name="settings"/> (null when disabled): a synthetic room
    /// or a file, trimmed by start offset and length, delayed, normalised to unit energy. Slow
    /// (FFTs of the whole response): call it off the audio thread.
    /// </summary>
    public static ConvolutionReverb? Build(ReverbSettings? settings, int sampleRate, bool backgroundTail = true)
    {
        if (settings == null || !settings.Enabled) return null;
        ImpulseResponse ir = string.Equals(settings.Kind, ReverbSettings.FileKind, StringComparison.OrdinalIgnoreCase)
            ? Load(settings.IrPath ?? throw new InvalidOperationException("Riverbero da file senza percorso"), sampleRate, settings.IrChannel)
            : ImpulseResponses.Create(settings.Kind, sampleRate);

        int start = Math.Clamp((int)((long)settings.StartOffsetMs * sampleRate / 1000), 0, Math.Max(0, ir.Frames - 1));
        int length = ir.Frames - start;
        if (settings.LengthSeconds > 0) length = Math.Min(length, Math.Max(1, (int)(settings.LengthSeconds * sampleRate)));
        if (start > 0 || length < ir.Frames)
        {
            var left = ir.Left.AsSpan(start, length).ToArray();
            var right = ir.Right.AsSpan(start, length).ToArray();
            ImpulseResponses.Normalise(left, right);
            ir = new ImpulseResponse(left, right, sampleRate);
        }

        int delay = (int)((long)Math.Max(0, settings.DelayMs) * sampleRate / 1000);
        return new ConvolutionReverb(ir, delay, backgroundTail)
        {
            WetGain = Db(Math.Clamp(settings.WetDb, -40, 6)),
            DryGain = Db(Math.Clamp(settings.DryDb, -40, 0)),
        };
    }

    private static float Db(double db) => (float)Math.Pow(10, db / 20);

    /// <summary>
    /// Loads a WAV impulse response with <see cref="WavLoader"/>, resampled to <paramref name="sampleRate"/>
    /// (GrandOrgue's 8-tap polyphase), normalised to unit energy. A mono file goes to both sides with a
    /// slight decorrelation of its tail, so the room is not a point.
    /// </summary>
    public static ImpulseResponse Load(string path, int sampleRate, int channel = 0)
    {
        var wav = WavLoader.Load(path);
        float[] left, right;
        if (wav.Channels == 1 || channel is 1 or 2)
        {
            int c = wav.Channels == 1 ? 0 : channel - 1;
            left = Extract(wav, c);
            right = Decorrelate(left, wav.SampleRate);
        }
        else
        {
            left = Extract(wav, 0);
            right = Extract(wav, 1);
        }
        if (wav.SampleRate != sampleRate)
        {
            left = Resample(left, wav.SampleRate, sampleRate);
            right = Resample(right, wav.SampleRate, sampleRate);
        }
        ImpulseResponses.Normalise(left, right);
        return new ImpulseResponse(left, right, sampleRate);
    }

    private static float[] Extract(SampleData wav, int channel)
    {
        var result = new float[wav.Frames];
        for (int i = 0; i < result.Length; i++) result[i] = wav[i * wav.Channels + channel] / 32768f;
        return result;
    }

    /// <summary>
    /// A second channel from a mono response: the first 80 ms unchanged (the early reflections
    /// carry the room's geometry), the tail convolved with a short unit-energy noise burst, which
    /// keeps the spectrum and the decay but scrambles the phases.
    /// </summary>
    internal static float[] Decorrelate(float[] mono, int rate)
    {
        var result = (float[])mono.Clone();
        int early = Math.Min(mono.Length, rate * 80 / 1000);
        int burst = Math.Max(8, rate / 1000);   // 1 ms
        var random = new Random(12345);
        var kernel = new float[burst];
        double energy = 0;
        for (int i = 0; i < burst; i++) { kernel[i] = (float)(random.NextDouble() * 2 - 1); energy += kernel[i] * kernel[i]; }
        float norm = (float)(1 / Math.Sqrt(energy));
        for (int i = 0; i < burst; i++) kernel[i] *= norm;
        for (int n = early; n < mono.Length; n++)
        {
            double acc = 0;
            for (int k = 0; k < burst && n - k >= early; k++) acc += mono[n - k] * kernel[k];
            result[n] = (float)acc;
        }
        return result;
    }

    /// <summary>Polyphase (windowed sinc) resampling, with the table the voices use.</summary>
    internal static float[] Resample(float[] input, int fromRate, int toRate)
    {
        if (fromRate == toRate) return input;
        double step = fromRate / (double)toRate;
        int frames = (int)(input.Length / step);
        var output = new float[frames];
        var coefs = PolyphaseTable.Coefs;
        for (int i = 0; i < frames; i++)
        {
            double pos = i * step;
            int index = (int)pos;
            int phase = (int)((pos - index) * PolyphaseTable.Phases);
            float acc = 0;
            for (int k = 0; k < PolyphaseTable.Taps; k++)
            {
                int at = index + k - PolyphaseTable.Before;
                if ((uint)at < (uint)input.Length) acc += coefs[phase * PolyphaseTable.Taps + k] * input[at];
            }
            output[i] = acc;
        }
        return output;
    }

    /// <summary>
    /// Convolves <paramref name="input"/> (interleaved stereo) into <paramref name="wet"/> (same length, overwritten) with
    /// the response alone: no gains, no dry. Offline use (analyses, tests): the native engine convolves on its own while
    /// playing. Never allocates.
    /// </summary>
    public void Process(ReadOnlySpan<float> input, Span<float> wet) => NativeAudio.Reverb(NativeHandle(), input, wet);

    /// <summary>Frees the native response unless the native engine holds it.</summary>
    public void Dispose()
    {
        if (!HandedToNative) FreeNative();
    }
}
