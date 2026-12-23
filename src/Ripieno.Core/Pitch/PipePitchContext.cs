using Ripieno.Core.Models.Common;

namespace Ripieno.Core.Pitch;

public record PipePitchContext
{
    /// <summary>Expected MIDI note for this pipe position in the rank</summary>
    public int PipeMidiNote { get; init; }

    /// <summary>Pitch specification method from HW sample</summary>
    public PitchSpecificationMethod SpecMethod { get; init; }

    /// <summary>MIDI note from HW Pitch_NormalMIDINoteNumber or from sample metadata</summary>
    public int SampleMidiNote { get; init; }

    /// <summary>Exact sample pitch in Hz from HW Pitch_ExactSamplePitch</summary>
    public double SamplePitchHz { get; init; }

    /// <summary>
    /// Original organ pitch in Hz from HW Pitch_OriginalOrgan_PitchHz. Informational only: Hauptwerk
    /// tunes to it only when playing at original organ pitch, which the conversion does not model.
    /// </summary>
    public double PipePitchHz { get; init; }

    /// <summary>Harmonic number from HW Pitch_Tempered_RankBasePitch64ftHarmonicNum (8 = unison)</summary>
    public int HarmonicNumber { get; init; } = 8;

    /// <summary>
    /// HW Pipe Pitch_Tempered_BaseTuningSchemeCode, as the sample sets use it: 3 = equal
    /// temperament shifted by <see cref="TuningDeviation"/> cents (Unda maris), 4 = a fixed
    /// frequency of <see cref="TuningDeviation"/> Hz (noises). Anything else: equal temperament.
    /// </summary>
    public int TuningScheme { get; init; }

    /// <summary>HW Pipe Pitch_Tempered_BaseTuningDeviation: cents for scheme 3, Hz for scheme 4</summary>
    public double TuningDeviation { get; init; }

    /// <summary>Organ base pitch from HW AudioEngine_BasePitchHz (default 440)</summary>
    public double OrganBasePitchHz { get; init; } = 440.0;

    /// <summary>Cents above <see cref="SampleMidiNote"/> from the WAV smpl chunk (0 to &lt;100)</summary>
    public double MidiPitchFraction { get; init; }

    /// <summary>
    /// Harmonic the sample's MIDI note refers to, HW Sample Pitch_RankBasePitch64ftHarmonicNum
    /// (8 = the note is the sounding pitch)
    /// </summary>
    public int SampleHarmonicNumber { get; init; } = 8;

    /// <summary>
    /// Cents the sample really sounds away from the pitch the XML states for it, measured from the
    /// audio (<see cref="Audio.SamplePitchDetector"/>): a rank recorded at a=392 in a composite set
    /// is about -200. Only used with <see cref="PitchSpecificationMethod.FromAttributes"/>.
    /// </summary>
    public double MeasuredSampleOffsetCents { get; init; }
}
