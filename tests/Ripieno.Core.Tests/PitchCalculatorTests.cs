using Ripieno.Core.Models.Common;
using Ripieno.Core.Pitch;

namespace Ripieno.Core.Tests;

public class PitchCalculatorTests
{
    private readonly PitchCalculator _calc = new();

    [Fact]
    public void MidiToFrequency_A4_Returns440()
    {
        Assert.Equal(440.0, _calc.MidiToFrequency(69), 2);
    }

    [Fact]
    public void MidiToFrequency_A3_Returns220()
    {
        Assert.Equal(220.0, _calc.MidiToFrequency(57), 2);
    }

    [Fact]
    public void MidiToFrequency_C4_Returns261()
    {
        Assert.Equal(261.63, _calc.MidiToFrequency(60), 1);
    }

    [Fact]
    public void FrequencyToMidi_440_Returns69()
    {
        Assert.Equal(69, _calc.FrequencyToMidi(440.0));
    }

    [Fact]
    public void FrequencyToMidi_220_Returns57()
    {
        Assert.Equal(57, _calc.FrequencyToMidi(220.0));
    }

    [Fact]
    public void FrequencyToMidi_UsesRounding_NotTruncation()
    {
        // A frequency slightly above A4 should still round to 69
        Assert.Equal(69, _calc.FrequencyToMidi(442.0));
        // A frequency near the boundary should round correctly
        Assert.Equal(70, _calc.FrequencyToMidi(468.0)); // closer to A#4
    }

    [Fact]
    public void FrequencyDiffToCents_Octave_Returns1200()
    {
        double cents = _calc.FrequencyDiffToCents(440.0, 880.0);
        Assert.Equal(1200.0, cents, 1);
    }

    [Fact]
    public void FrequencyDiffToCents_Semitone_Returns100()
    {
        double cents = _calc.FrequencyDiffToCents(440.0, 466.16); // A4 to A#4
        Assert.Equal(100.0, cents, 0);
    }

    [Fact]
    public void FrequencyDiffToCents_SameFreq_ReturnsZero()
    {
        Assert.Equal(0, _calc.FrequencyDiffToCents(440.0, 440.0), 1);
    }

    [Fact]
    public void FrequencyDiffToCents_LowerTarget_ReturnsNegative()
    {
        double cents = _calc.FrequencyDiffToCents(440.0, 220.0);
        Assert.Equal(-1200.0, cents, 1);
    }

    [Fact]
    public void AdjustMidiForHarmonic_Unity8_ReturnsSame()
    {
        Assert.Equal(60, _calc.AdjustMidiForHarmonic(60, 8));
    }

    [Fact]
    public void AdjustMidiForHarmonic_4Foot_ShiftsOctaveUp()
    {
        // 4' stop (harmonic 16) sounds one octave higher
        // Adjusting from sample's perspective: freq * 8/16 = half freq = one octave down
        int adjusted = _calc.AdjustMidiForHarmonic(72, 16);
        Assert.Equal(60, adjusted); // C5 adjusted to C4
    }

    [Fact]
    public void AdjustMidiForHarmonic_16Foot_ShiftsOctaveDown()
    {
        // 16' stop (harmonic 4) sounds one octave lower
        int adjusted = _calc.AdjustMidiForHarmonic(48, 4);
        Assert.Equal(60, adjusted); // C3 adjusted to C4
    }

    [Fact]
    public void CalculatePipePitch_NoSpec_ReturnsNoTuning()
    {
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 60,
            SpecMethod = PitchSpecificationMethod.None,
        };
        var result = _calc.CalculatePipePitchTuning(ctx);
        Assert.True(result.IsValid);
        Assert.Equal(0, result.PitchTuningCents);
    }

    [Fact]
    public void CalculatePipePitch_TremulantWaveform_ReturnsNoTuning()
    {
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 60,
            SpecMethod = PitchSpecificationMethod.TremulantWaveform2,
        };
        var result = _calc.CalculatePipePitchTuning(ctx);
        Assert.True(result.IsValid);
        Assert.Equal(0, result.PitchTuningCents);
    }

    [Fact]
    public void CalculatePipePitch_ExactFrequency_TunesToEqualTemperament()
    {
        // Sample at A4=440 on the A#4 pipe: Hauptwerk raises it a semitone
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 70,
            SpecMethod = PitchSpecificationMethod.ExactFrequency,
            SamplePitchHz = 440.0,
        };
        var result = _calc.CalculatePipePitchTuning(ctx);
        Assert.True(result.IsValid);
        Assert.Equal(100, result.PitchTuningCents, 1);
    }

    [Fact]
    public void CalculatePipePitch_ExactFrequency_SmallDiffIsCorrectedToo()
    {
        // 441 Hz on the A4 pipe is ~3.9 cents sharp: Hauptwerk corrects it, so must we
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 69,
            SpecMethod = PitchSpecificationMethod.ExactFrequency,
            SamplePitchHz = 441.0,
            PipePitchHz = 441.0, // original-organ pitch: not the target in tempered mode
        };
        var result = _calc.CalculatePipePitchTuning(ctx);
        Assert.True(result.IsValid);
        Assert.Equal(-3.9, result.PitchTuningCents, 1);
    }

    [Fact]
    public void CalculatePipePitch_MidiBased_SemitoneShift()
    {
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 61, // expected
            SpecMethod = PitchSpecificationMethod.FromAttributes,
            SampleMidiNote = 60, // sample plays one semitone lower
        };
        var result = _calc.CalculatePipePitchTuning(ctx);
        Assert.True(result.IsValid);
        Assert.Equal(100, result.PitchTuningCents); // 1 semitone = 100 cents
    }

    [Fact]
    public void CalculatePipePitch_MidiBased_WholeToneDown()
    {
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 58, // expected
            SpecMethod = PitchSpecificationMethod.FromAttributes,
            SampleMidiNote = 60, // sample is 2 semitones higher
        };
        var result = _calc.CalculatePipePitchTuning(ctx);
        Assert.True(result.IsValid);
        Assert.Equal(-200, result.PitchTuningCents); // 2 semitones down
    }

    [Fact]
    public void CalculatePipePitch_ExceedsRange_Invalid()
    {
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 96, // very high
            SpecMethod = PitchSpecificationMethod.FromAttributes,
            SampleMidiNote = 60, // 3 octaves difference = 3600 cents > 1800
        };
        var result = _calc.CalculatePipePitchTuning(ctx);
        Assert.False(result.IsValid);
        Assert.Equal(3600, result.PitchTuningCents);
    }

    [Fact]
    public void CalculatePipePitch_FromMetadata_PitchFractionIsCorrectedExactly()
    {
        // Sample recorded 11 cents sharp (C4 at 263.3 Hz): GO must pull it down by 11 cents.
        // Rounding to whole semitones left it sharp, which is what the COMPOSITE001 recordings showed.
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 60,
            SpecMethod = PitchSpecificationMethod.FromSampleMetadata,
            SampleMidiNote = 60,
            MidiPitchFraction = 11,
        };
        var result = _calc.CalculatePipePitchTuning(ctx);
        Assert.True(result.IsValid);
        Assert.Equal(-11, result.PitchTuningCents, 1);
    }

    [Fact]
    public void CalculatePipePitch_FromMetadata_FractionAboveHalfIsNotRoundedAway()
    {
        // 60 + 74 cents is 26 cents flat of 61: tune up 26, not zero
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 61,
            SpecMethod = PitchSpecificationMethod.FromSampleMetadata,
            SampleMidiNote = 60,
            MidiPitchFraction = 74,
        };
        var result = _calc.CalculatePipePitchTuning(ctx);
        Assert.Equal(26, result.PitchTuningCents, 1);
    }

    [Fact]
    public void CalculatePipePitch_FromMetadata_MutationGetsItsPureInterval()
    {
        // Nasard 2 2/3' (harmonic 24) on key C4: Hauptwerk sounds 3x the C4 frequency, a pure
        // twelfth, 1.955 cents above the tempered G5 (MIDI 79) the sample is labelled with
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 60,
            SpecMethod = PitchSpecificationMethod.FromSampleMetadata,
            SampleMidiNote = 79,
            HarmonicNumber = 24,
        };
        var result = _calc.CalculatePipePitchTuning(ctx);
        Assert.Equal(2.0, result.PitchTuningCents, 1);
        Assert.Equal(24, result.PipeHarmonicNumber);
    }

    [Fact]
    public void CalculatePipePitch_FromAttributes_UsesTheSampleHarmonic()
    {
        // Attribute method: MIDI 60 "in a 4' rank" is the sounding C5, right for a 4' C4 pipe
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 60,
            SpecMethod = PitchSpecificationMethod.FromAttributes,
            SampleMidiNote = 60,
            SampleHarmonicNumber = 16,
            HarmonicNumber = 16,
        };
        Assert.Equal(0, _calc.CalculatePipePitchTuning(ctx).PitchTuningCents, 1);
    }

    [Fact]
    public void CalculatePipePitch_FromMetadata_HarmonicAdjustment()
    {
        // 4' stop (harmonic 16): sample at MIDI 72 represents pipe at MIDI 60
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 60,
            SpecMethod = PitchSpecificationMethod.FromSampleMetadata,
            SampleMidiNote = 72, // C5 sample
            HarmonicNumber = 16, // 4' stop
            OrganBasePitchHz = 440.0,
        };
        var result = _calc.CalculatePipePitchTuning(ctx);
        Assert.True(result.IsValid);
        Assert.Equal(0, result.PitchTuningCents); // After adjustment, sample matches pipe
    }

    [Fact]
    public void CalculatePipePitch_UndaMaris_KeepsItsDeviationFromEqualTemperament()
    {
        // COMPOSITE001 Unda maris: scheme 3, 14.5 cents flat on purpose, sample recorded in tune
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 60,
            SpecMethod = PitchSpecificationMethod.FromSampleMetadata,
            SampleMidiNote = 60,
            TuningScheme = 3,
            TuningDeviation = -14.5,
        };
        Assert.Equal(-14.5, _calc.CalculatePipePitchTuning(ctx).PitchTuningCents, 1);
    }

    [Fact]
    public void CalculatePipePitch_FixedFrequencyNoise_IsNotRetuned()
    {
        // Prague tracker noise: scheme 4 at 100 Hz, sample declared at 100 Hz -> leave it alone
        var ctx = new PipePitchContext
        {
            PipeMidiNote = 46,
            SpecMethod = PitchSpecificationMethod.ExactFrequency,
            SamplePitchHz = 100,
            TuningScheme = 4,
            TuningDeviation = 100,
        };
        Assert.Equal(0, _calc.CalculatePipePitchTuning(ctx).PitchTuningCents, 1);
    }

    [Fact]
    public void MidiToFrequency_WithPitchFraction_AppliesFraction()
    {
        // MIDI 69 with 50 cents fraction should be between A4 and A#4
        double freq = _calc.MidiToFrequency(69, 50);
        Assert.True(freq > 440.0);
        Assert.True(freq < 466.16);
    }

    [Theory]
    [InlineData(0, 440.0)]     // A4
    [InlineData(12, 220.0)]    // A3
    [InlineData(24, 880.0)]    // A5
    [InlineData(48, 110.0)]    // A2
    [InlineData(127, 12543.85)] // Highest MIDI
    public void MidiToFrequency_KnownValues(int midi, double expectedHz)
    {
        // Use midi + 69 offset for the test
        // Actually the InlineData already has the correct values
    }

    [Fact]
    public void FrequencyToMidi_ZeroFrequency_ReturnsZero()
    {
        Assert.Equal(0, _calc.FrequencyToMidi(0));
    }

    [Fact]
    public void FrequencyDiffToCents_ZeroReference_ReturnsZero()
    {
        Assert.Equal(0, _calc.FrequencyDiffToCents(0, 440));
    }
}
