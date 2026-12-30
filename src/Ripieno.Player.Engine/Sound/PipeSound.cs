using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Sound;

/// <summary>Everything the audio thread needs to sound one pipe; built once at load time.</summary>
public sealed class PipeSound
{
    public required AttackSection[] Attacks { get; init; }
    public ReleaseSection[] Releases { get; init; } = [];

    /// <summary>
    /// A pipe played live by the native engine from its numbers instead of a sample (no attacks, no releases): the key
    /// starts it, the key up lets it die along its own release in the same voice. Null for every sampled pipe.
    /// </summary>
    public SynthTable? Live { get; init; }

    /// <summary>
    /// Linear gain: product of the AmplitudeLevel percentages times the summed Gain dB (and, for a pipe that feeds simulated
    /// microphones, the trim of its stop: <see cref="MicrophoneSimulation.FeedTrimDb"/>, set once after the load).
    /// </summary>
    public float Gain { get; set; } = 1f;

    /// <summary>Summed PitchTuning of organ, windchest, rank and pipe (GrandOrgue "original temperament").</summary>
    public float PitchCents { get; init; }

    /// <summary>The pipe's own PitchTuning inside <see cref="PitchCents"/>: what <see cref="RecordedPitch"/> takes away.</summary>
    public float OwnPitchCents { get; init; }

    /// <summary>The PitchTuning of the pipe's rank and windchest inside <see cref="PitchCents"/>: what <see cref="RecordedPitch"/> leaves.</summary>
    public float KeptPitchCents { get; init; }

    /// <summary>GrandOrgue's AcceptsRetuning: false keeps the pipe out of temperaments (e.g. noises, bells).</summary>
    public bool AcceptsRetuning { get; init; } = true;

    public int Windchest { get; init; }

    /// <summary>
    /// Index of the pipe this one is another microphone's recording of (the first perspective of its
    /// group), or -1 when it stands alone. All the perspectives of a physical pipe sound at one pitch:
    /// the engine draws their random detune once (29 Oct 2026: drawn per voice, the three microphones
    /// of a pipe beat on the high partials and the mixtures sounded metallic).
    /// </summary>
    public int PhysicalPipe { get; set; } = -1;

    /// <summary>Index in <see cref="OrganSound.Microphones"/> of the microphone that recorded this pipe, -1 for a set recorded with one.</summary>
    public int Microphone { get; set; } = -1;

    /// <summary>MIDI note of the pipe; sets GrandOrgue's default release crossfade.</summary>
    public int MidiKey { get; init; } = 60;

    /// <summary>A percussive pipe without loops plays to its end even after the key is released.</summary>
    public bool Percussive { get; init; }

    /// <summary>
    /// GrandOrgue's HasIndependentRelease (percussive pipes): at the key release the release sample
    /// starts on its own while the attack rings on - how noises sound a push after a pull.
    /// </summary>
    public bool IndependentRelease { get; set; }

    /// <summary>Which noise of the set this pipe is (blower, drawstop or key action); None for a real pipe.</summary>
    public Ripieno.Core.Models.Go.GoNoiseKind NoiseKind { get; set; }

    /// <summary>
    /// GrandOrgue's get_fader_length: when the ODF gives no ReleaseCrossfadeLength the attack fades out
    /// in 184 ms for the bass, down to 6 ms in the treble.
    /// </summary>
    public int DefaultCrossfadeMs
    {
        get
        {
            if (MidiKey <= 0 || MidiKey >= 133) return 46;
            if (MidiKey < 42) return 184;
            if (MidiKey > 86) return 6;
            return 184 - (int)((MidiKey - 42f) / 44f * 178f);
        }
    }
}

/// <summary>
/// An attack sample. <see cref="TremulantState"/> follows GrandOrgue's IsTremulant: -1 plays
/// whatever the tremulant does, 0 only with it off, 1 only with a wave tremulant on.
/// </summary>
public sealed class AttackSection
{
    public required SampleData Sample { get; init; }
    public int TremulantState { get; init; } = -1;
    public int ReleaseCrossfadeMs { get; init; }

    /// <summary>
    /// Phase alignment used when a held note switches to this attack because the wave tremulant
    /// changed (GrandOrgue aligns within the first 1/20 s of the section); null = start at 0.
    /// </summary>
    public ReleaseAlignTable? Aligner { get; set; }
}

public sealed class ReleaseSection
{
    public required SampleData Sample { get; init; }

    /// <summary>First frame played: the file's cue point when it has one (the release recorded after the attack), otherwise 0.</summary>
    public int Start { get; init; }
    public int TremulantState { get; init; } = -1;

    /// <summary>Longest key press (ms) this release is meant for; -1 = any.</summary>
    public int MaxKeyPressTime { get; init; } = -1;
    public int CrossfadeMs { get; init; }

    /// <summary>Phase alignment against the attacks it follows; null = start at <see cref="Start"/>.</summary>
    public ReleaseAlignTable? Aligner { get; set; }

    /// <summary>
    /// For a release cut off while still audible: how fast it was dying away, as a natural-log
    /// decay per sample frame (<see cref="ReleaseExtension"/>); 0 = the release ends on its own.
    /// </summary>
    public float ExtensionDecay { get; set; }
}
