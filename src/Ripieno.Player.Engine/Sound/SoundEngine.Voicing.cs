namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// Hauptwerk's voicing (8 Nov 2026): the organist's own loudness and tuning for each pipe, on top of what the sample set
/// gives. The loudness acts at once, also on the notes sounding (read every block); the tuning on the next note.
/// </summary>
public sealed partial class SoundEngine
{
    private float[] _voicingGain = [], _voicingCents = [];
    private float[] _blockVoicingGain = [];   // the gains the plan of the block names (engine.rs works the voices' levels out from them)

    /// <summary>
    /// The voicing of every pipe (indexed as <see cref="OrganSound.Pipes"/>): linear gain and cents. Empty arrays = none.
    /// Called from any thread; the arrays are taken as they are, the caller hands new ones for every change.
    /// </summary>
    public void SetVoicing(float[] gain, float[] cents)
    {
        Volatile.Write(ref _voicingGain, gain);
        Volatile.Write(ref _voicingCents, cents);
    }

    /// <summary>The voicing's gain of a pipe as the engine has it now, 1 = none: for the checks that it got there.</summary>
    public float VoicingGainOf(int pipe) => Volatile.Read(ref _voicingGain) is { } gain && (uint)pipe < (uint)gain.Length ? gain[pipe] : 1f;

    private volatile bool _asRecorded;
    private float[] _tuning = [];          // the voicing with «Come registrato» on top, made once for an organ and a voicing
    private float[]? _tuningVoicing;
    private OrganSound? _tuningOrgan;

    /// <summary>
    /// The cents of every pipe that the keys add to its tuning: the organist's voicing, and with «Come registrato»
    /// what takes each pipe's own tuning away. Called by the thread that makes the plans; nothing is made while
    /// neither the organ nor the voicing changes.
    /// </summary>
    private float[] TuningCents()
    {
        var voicing = Volatile.Read(ref _voicingCents);
        var organ = _organ;
        if (!_asRecorded || organ == null)
        {
            // Nothing of an organ is kept past its use: this was the last thing holding a whole organ unloaded in memory
            _tuningOrgan = null;
            _tuningVoicing = null;
            _tuning = [];
            return voicing;
        }
        if (!ReferenceEquals(voicing, _tuningVoicing) || !ReferenceEquals(organ, _tuningOrgan))
        {
            _tuning = RecordedPitch.With(organ.Pipes, voicing);
            _tuningVoicing = voicing;
            _tuningOrgan = organ;
        }
        return _tuning;
    }
}
