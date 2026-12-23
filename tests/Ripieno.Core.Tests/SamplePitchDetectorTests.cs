using Ripieno.Core.Audio;
using Ripieno.Core.Models.Common;
using Ripieno.Core.Pitch;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// SP Great Baroque: the XML says every sample is the key in its file name, but ranks recorded at
/// other organ pitches sound a whole tone off (C at 234 or 292 Hz). The pitch is measured from the audio.
/// </summary>
public class SamplePitchDetectorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gos-pitch-" + Guid.NewGuid().ToString("N"));
    private readonly SamplePitchDetector _detector = new();
    private const double MiddleC = 261.6256;

    public SamplePitchDetectorTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static double Cents(double hz, double reference) => 1200 * Math.Log2(hz / reference);

    /// <summary>Organ-like tone: harmonics with the given levels, a little noise, 24-bit stereo.</summary>
    private string WriteTone(string name, double f0, double[] harmonics, double seconds = 2.0, int rate = 48000, bool silent = false)
    {
        string path = Path.Combine(_dir, name);
        int frames = (int)(seconds * rate);
        var rnd = new Random(7);
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8); w.Write(36 + frames * 6); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate);
        w.Write(rate * 6); w.Write((short)6); w.Write((short)24);
        w.Write("data"u8); w.Write(frames * 6);
        for (int i = 0; i < frames; i++)
        {
            double t = i / (double)rate, v = 0;
            if (!silent)
            {
                for (int k = 0; k < harmonics.Length; k++) v += harmonics[k] * Math.Sin(2 * Math.PI * f0 * (k + 1) * t + k);
                v = v * 0.2 + (rnd.NextDouble() - 0.5) * 0.002;
            }
            int s = (int)Math.Clamp(v * 8388607, -8388608, 8388607);
            for (int ch = 0; ch < 2; ch++) { w.Write((byte)s); w.Write((byte)(s >> 8)); w.Write((byte)(s >> 16)); }
        }
        return path;
    }

    [Theory]
    [InlineData(234.0)]   // rank recorded at a=392 under the key C: -194 cents
    [InlineData(292.2)]   // rank recorded at a=490: +191 cents
    [InlineData(261.6256)]
    [InlineData(263.3)]   // a few cents sharp
    public void FindsThePitchNearTheStatedKey(double realHz)
    {
        string wav = WriteTone("c.wav", realHz, new[] { 1.0, 0.6, 0.3, 0.2, 0.1 });
        double? hz = _detector.Detect(wav, MiddleC);
        Assert.NotNull(hz);
        Assert.InRange(Cents(hz!.Value, realHz), -1.5, 1.5);
    }

    /// <summary>
    /// Mutations are written under the key they are drawn on (Tierce 060-C.wav sounds E two octaves
    /// up): the pitch found must be the key's, so a pure mutation keeps its pure interval. The search
    /// is centred on the organ pitch the other ranks of the same recording give, a little off.
    /// </summary>
    [Theory]
    [InlineData(3, 0.0)]     // Nasard 2 2/3
    [InlineData(5, 0.0)]     // Tierce 1 3/5
    [InlineData(6, 0.0)]     // Larigot 1 1/3
    [InlineData(5, -194.0)]  // Tierce from an organ at a=392
    [InlineData(6, 191.0)]   // Larigot from an organ at a=490
    [InlineData(6, -194.0)]
    [InlineData(5, 191.0)]
    public void Mutation_IsMeasuredAtTheKeyItIsDrawnOn(int harmonic, double organOffsetCents)
    {
        double key = MiddleC * Math.Pow(2, organOffsetCents / 1200);
        string wav = WriteTone("mut.wav", key * harmonic, new[] { 1.0, 0.3, 0.1 });
        double? hz = _detector.Detect(wav, MiddleC * Math.Pow(2, (organOffsetCents + 25) / 1200), 100);
        Assert.NotNull(hz);
        Assert.InRange(Cents(hz!.Value, key), -2, 2);
    }

    /// <summary>Why the wide search must not decide alone: a Tierce reads as the key a major third up.</summary>
    [Fact]
    public void WideSearch_TakesATierceForTheThirdAbove()
    {
        string wav = WriteTone("tierce.wav", MiddleC * 5, new[] { 1.0, 0.3, 0.1 });
        double? hz = _detector.Detect(wav, MiddleC);
        Assert.NotNull(hz);
        Assert.InRange(Cents(hz!.Value, MiddleC), 380, 392);
    }

    [Fact]
    public void PitchOutsideTheRange_IsNotMeasured()
    {
        string wav = WriteTone("far.wav", MiddleC * Math.Pow(2, 150 / 1200.0), new[] { 1.0, 0.6, 0.3 });
        Assert.Null(_detector.Detect(wav, MiddleC, 50));
    }

    [Fact]
    public void WeakFundamental_StillTheFundamental()
    {
        // Reed-like: the 2nd and 3rd harmonics much louder than the fundamental
        string wav = WriteTone("reed.wav", 234.0, new[] { 0.1, 1.0, 0.9, 0.5, 0.4, 0.3, 0.2 });
        double? hz = _detector.Detect(wav, MiddleC);
        Assert.NotNull(hz);
        Assert.InRange(Cents(hz!.Value, 234.0), -2, 2);
    }

    [Fact]
    public void LowPipe_32Hz()
    {
        string wav = WriteTone("low.wav", 32.0 * Math.Pow(2, -190 / 1200.0), new[] { 0.5, 1.0, 0.8, 0.6, 0.4, 0.3 });
        double? hz = _detector.Detect(wav, 32.703);
        Assert.NotNull(hz);
        Assert.InRange(Cents(hz!.Value, 32.0 * Math.Pow(2, -190 / 1200.0)), -3, 3);
    }

    [Fact]
    public void Silence_IsNotMeasured()
    {
        string wav = WriteTone("silent.wav", 0, Array.Empty<double>(), silent: true);
        Assert.Null(_detector.Detect(wav, MiddleC));
    }

    [Fact]
    public void MissingFile_IsNotMeasured()
    {
        Assert.Null(_detector.Detect(Path.Combine(_dir, "none.wav"), MiddleC));
    }

    [Fact]
    public void MeasuredOffset_BecomesPitchTuning()
    {
        // Sample stated as MIDI 60, really 194 cents flat: GrandOrgue must raise it by 194
        var result = new PitchCalculator().CalculatePipePitchTuning(new PipePitchContext
        {
            PipeMidiNote = 60,
            SpecMethod = PitchSpecificationMethod.FromAttributes,
            SampleMidiNote = 60,
            MeasuredSampleOffsetCents = -194,
        });
        Assert.Equal(194.0, result.PitchTuningCents, 1);
    }
}
