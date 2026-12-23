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
}
