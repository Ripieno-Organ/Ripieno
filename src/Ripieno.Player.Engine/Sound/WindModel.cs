namespace Ripieno.Player.Engine.Sound;

/// <summary>How much the wind sags under load: three ready-made depths for <see cref="WindSettings.Depth"/>.</summary>
public enum WindPreset { Steady, Natural, Lively }

/// <summary>
/// The wind model, the thing Hauptwerk has and GrandOrgue has not: when many pipes of one windchest
/// speak together the reservoir cannot keep up, the pressure sags a little and recovers, and with it
/// the pipes get slightly softer and flatter. These are its settings; the model itself (the reservoir of every
/// windchest, moved once per block) is the engine's: native\ripieno-audio, wind.rs.
/// </summary>
public sealed class WindSettings
{
    private float _depth = 0.5f;

    public bool Enabled { get; set; } = true;

    /// <summary>0 = no sag at all, 1 = twice the natural sag; 0.5 is natural (about -6 cents, -0.6 dB at full load).</summary>
    public float Depth { get => _depth; set => _depth = Math.Clamp(value, 0f, 1f); }

    public WindPreset Preset
    {
        get => _depth <= 0.3f ? WindPreset.Steady : _depth >= 0.75f ? WindPreset.Lively : WindPreset.Natural;
        set => Depth = value switch { WindPreset.Steady => 0.25f, WindPreset.Lively => 0.85f, _ => 0.5f };
    }

    /// <summary>
    /// Wind the reservoir of a windchest supplies without strain, in "average pipes" (a middle-C pipe
    /// needs 1, a 16' bass pipe about 4, a tiny treble pipe 0.25). At this load the sag is half the maximum.
    /// </summary>
    public float Capacity { get; set; } = 25f;
}
