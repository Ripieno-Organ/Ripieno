namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// Stereo for a set recorded in mono, from where the pipes stand: on a C/C# chest the C side
/// (C, D, E, F#, G#, A#) is on the left and the C# side on the right, the largest pipes at the
/// outer ends and the smallest in the middle. Each pipe gets a fixed place; the engine scales it
/// by the width and pans only mono samples (a stereo recording already has its own image).
/// </summary>
public static class SimulatedStereo
{
    private const int LowestKey = 36, HighestKey = 96;
    private const float InnerMost = 0.15f;   // the top treble still leans a little to its side

    /// <summary>Place of a pipe, -1 (left) .. +1 (right); 0 for noises.</summary>
    public static float PanOf(PipeSound pipe)
    {
        if (pipe.NoiseKind != Ripieno.Core.Models.Go.GoNoiseKind.None) return 0f;
        int key = Math.Clamp(pipe.MidiKey, LowestKey, HighestKey);
        float outward = 1f - (key - LowestKey) / (float)(HighestKey - LowestKey) * (1f - InnerMost);
        return pipe.MidiKey % 2 == 0 ? -outward : outward;   // MIDI 60 is C: even keys on the C side
    }

    /// <summary>
    /// Constant-power gains for a place: 1/1 in the middle, the sum of powers always 2. Worked out by the native engine,
    /// which pans the voices by it (engine.rs, pan_gains): one owner.
    /// </summary>
    public static unsafe (float Left, float Right) Gains(float pan)
    {
        float left, right;
        NativeAudio.ripieno_pan_gains(pan, &left, &right);
        return (left, right);
    }
}
