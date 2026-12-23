namespace Ripieno.Core.Pitch;

using Models.Common;

public class PitchCalculator : IPitchCalculator
{
    private const double CentsPerSemitone = 100.0;
    private const double SemitonesPerOctave = 12.0;
    private const int A4MidiNote = 69;
    private const int UnityHarmonic = 8; // 8' = unison pitch
    private const int TuningSchemeCentsDeviation = 3;
    private const int TuningSchemeFixedHz = 4;

    /// <summary>
    /// Convert MIDI note number to frequency in Hz.
    /// Formula: f = a4 * 2^((midi - 69) / 12)
    /// </summary>
    public double MidiToFrequency(int midiNote, double a4Frequency = 440.0)
    {
        return a4Frequency * Math.Pow(2.0, (midiNote - A4MidiNote) / SemitonesPerOctave);
    }

    /// <summary>
    /// Convert MIDI note number with pitch fraction to frequency.
    /// Pitch fraction is in cents (0-99).
    /// </summary>
    public double MidiToFrequency(int midiNote, int pitchFractionCents, double a4Frequency = 440.0)
    {
        double semitones = (midiNote - A4MidiNote) + (pitchFractionCents / CentsPerSemitone);
        return a4Frequency * Math.Pow(2.0, semitones / SemitonesPerOctave);
    }

    /// <summary>
    /// Convert frequency to nearest MIDI note number.
    /// Formula: midi = 69 + 12 * log2(f / a4)
    /// Uses Math.Round (NOT truncation - this is the OdfEdit bug fix).
    /// </summary>
    public int FrequencyToMidi(double frequency, double a4Frequency = 440.0)
    {
        if (frequency <= 0) return 0;
        double midiExact = A4MidiNote + SemitonesPerOctave * Math.Log2(frequency / a4Frequency);
        return (int)Math.Round(midiExact);
    }

    /// <summary>
    /// Calculate the difference in cents between two frequencies.
    /// Positive result means targetHz is higher than referenceHz.
    /// Formula: cents = 1200 * log2(target / reference)
    /// Uses Math.Round for integer cents (fixes OdfEdit truncation bug).
    /// </summary>
    public double FrequencyDiffToCents(double referenceHz, double targetHz)
    {
        if (referenceHz <= 0 || targetHz <= 0) return 0;
        return 1200.0 * Math.Log2(targetHz / referenceHz);
    }

    /// <summary>
    /// Adjust a MIDI note for harmonic number.
    /// When a pipe sounds at a different harmonic than 8' (unison),
    /// the actual frequency differs from what the MIDI note implies.
    /// Example: A 4' stop (harmonic 16) sounds one octave higher.
    /// </summary>
    public int AdjustMidiForHarmonic(int sampleMidiNote, int harmonicNumber, double basePitchHz = 440.0)
    {
        if (harmonicNumber <= 0 || harmonicNumber == UnityHarmonic)
            return sampleMidiNote;

        double freq = MidiToFrequency(sampleMidiNote, basePitchHz);
        double adjustedFreq = freq * UnityHarmonic / harmonicNumber;
        return FrequencyToMidi(adjustedFreq, basePitchHz);
    }

    /// <summary>
    /// Pitch tuning (cents) that makes GrandOrgue, in its default "original temperament", sound a
    /// pipe where Hauptwerk does: equal temperament at A=440 times the pipe's harmonic ratio.
    /// GrandOrgue plays a sample as recorded in that mode, so the whole gap between the sample's
    /// real pitch and the target must be written, cents included. Rounding it to semitones (as
    /// OdfEdit does) left each sample set at its own recording pitch: manuals built from different
    /// sets ended up tens of cents apart.
    /// </summary>
    public PitchTuningResult CalculatePipePitchTuning(PipePitchContext ctx)
    {
        if (ctx.SpecMethod is PitchSpecificationMethod.None
            or PitchSpecificationMethod.TremulantWaveform2
            or PitchSpecificationMethod.TremulantWaveform5)
        {
            return PitchTuningResult.NoTuning;
        }

        int pipeHarmonic = ctx.HarmonicNumber > 0 ? ctx.HarmonicNumber : UnityHarmonic;
        // Where Hauptwerk puts the pipe, in semitones from A4=440
        double targetSemitones = ctx.PipeMidiNote - A4MidiNote
            + SemitonesPerOctave * Math.Log2(pipeHarmonic / (double)UnityHarmonic);
        if (ctx.TuningScheme == TuningSchemeCentsDeviation)
            targetSemitones += ctx.TuningDeviation / CentsPerSemitone;
        else if (ctx.TuningScheme == TuningSchemeFixedHz && ctx.TuningDeviation > 0)
            targetSemitones = SemitonesPerOctave * Math.Log2(ctx.TuningDeviation / 440.0);

        // Where the sample actually sounds, in the same unit
        double sampleSemitones;
        string source;
        switch (ctx.SpecMethod)
        {
            case PitchSpecificationMethod.FromSampleMetadata:
            case PitchSpecificationMethod.FromAttributes:
            {
                if (ctx.SampleMidiNote <= 0) return PitchTuningResult.NoTuning;
                int sampleHarmonic = ctx.SampleHarmonicNumber > 0 ? ctx.SampleHarmonicNumber : UnityHarmonic;
                double fraction = ctx.SpecMethod == PitchSpecificationMethod.FromSampleMetadata
                    ? ctx.MidiPitchFraction : ctx.MeasuredSampleOffsetCents;
                sampleSemitones = ctx.SampleMidiNote + fraction / CentsPerSemitone - A4MidiNote
                    + SemitonesPerOctave * Math.Log2(sampleHarmonic / (double)UnityHarmonic);
                source = $"MIDI {ctx.SampleMidiNote}{(fraction != 0 ? $" {fraction:+0.0;-0.0}c" : "")}";
                break;
            }

            case PitchSpecificationMethod.ExactFrequency:
            {
                if (ctx.SamplePitchHz <= 0) return PitchTuningResult.NoTuning;
                sampleSemitones = SemitonesPerOctave * Math.Log2(ctx.SamplePitchHz / 440.0);
                source = $"{ctx.SamplePitchHz:F2} Hz";
                break;
            }

            default:
                return PitchTuningResult.NoTuning;
        }

        // Tenths of a cent: finer than anyone can hear, keeps the ODF readable
        double cents = Math.Round((targetSemitones - sampleSemitones) * CentsPerSemitone, 1);
        string diagnostic = $"sample {source}, pipe MIDI {ctx.PipeMidiNote} harmonic {pipeHarmonic}, delta {cents:F1} cents";

        // GO supports ±1800 cents
        if (Math.Abs(cents) > PitchTuningResult.MaxCents)
            return PitchTuningResult.Invalid(cents, $"Pitch tuning {cents} cents exceeds ±1800 range. {diagnostic}");

        return new PitchTuningResult
        {
            PitchTuningCents = cents,
            IsValid = true,
            PipeHarmonicNumber = pipeHarmonic != UnityHarmonic ? pipeHarmonic : 0,
            DiagnosticMessage = diagnostic
        };
    }
}
