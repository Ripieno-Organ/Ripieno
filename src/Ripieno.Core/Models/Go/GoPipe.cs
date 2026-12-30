namespace Ripieno.Core.Models.Go;

public class GoPipe
{
    public int PipeNumber { get; set; }  // 1-based
    public string SamplePath { get; set; } = string.Empty;  // relative path or "DUMMY"
    public bool LoadRelease { get; set; } = true;
    public float AmplitudeLevel { get; set; }
    public float Gain { get; set; }
    public float PitchTuning { get; set; }
    public float PitchCorrection { get; set; }
    public int HarmonicNumber { get; set; }  // 0 = use rank default
    public int TrackerDelay { get; set; }
    public int IsTremulant { get; set; }  // -1, 0, 1
    public int AttackVelocity { get; set; }
    public int MaxKeyPressTime { get; set; }  // -1 = no limit
    public int MidiKeyNumber { get; set; }  // override MIDI mapping (0 = default)
    public float MidiPitchFraction { get; set; }
    public bool AcceptsRetuning { get; set; } = true;
    public int AttackStart { get; set; }
    public int CuePoint { get; set; } = -1;
    public int ReleaseEnd { get; set; } = -1;
    public int LoopCrossfadeLength { get; set; }
    public int ReleaseCrossfadeLength { get; set; }

    /// <summary>
    /// The wind a Hauptwerk organ gives this pipe (<see cref="GoWind"/>): the id of the compartment it draws from (0 = none),
    /// the air it takes in kg/s at <see cref="WindAtInches"/> (0 = at its compartment's own pressure), and how much of the
    /// wind's pitch and loudness it follows (1 = all).
    /// </summary>
    public int WindCompartment { get; set; }
    public double WindFlow { get; set; }
    public double WindAtInches { get; set; }
    public double WindPitchShare { get; set; } = 1;
    public double WindLevelShare { get; set; } = 1;

    // Additional attacks and releases
    public List<GoPipeAttack> Attacks { get; private set; } = new();
    public List<GoPipeRelease> Releases { get; private set; } = new();

    // Loop definitions
    public List<GoPipeLoop> Loops { get; private set; } = new();

    public bool IsDummy => string.Equals(SamplePath, "DUMMY", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(SamplePath);
    public bool IsReference => SamplePath.StartsWith("REF:");

    /// <summary>Deep copy: the same samples for another key (missing notes of a stop).</summary>
    public GoPipe Clone()
    {
        var copy = (GoPipe)MemberwiseClone();
        copy.Attacks = Attacks.Select(a => (GoPipeAttack)a.ShallowCopy()).ToList();
        copy.Releases = Releases.Select(r => (GoPipeRelease)r.ShallowCopy()).ToList();
        copy.Loops = Loops.Select(l => new GoPipeLoop { LoopStart = l.LoopStart, LoopEnd = l.LoopEnd }).ToList();
        return copy;
    }
}

public class GoPipeAttack
{
    internal object ShallowCopy() => MemberwiseClone();

    public string SamplePath { get; set; } = string.Empty;
    public bool LoadRelease { get; set; } = true;
    public int AttackVelocity { get; set; }
    public int MaxKeyPressTime { get; set; } = -1;
    public int IsTremulant { get; set; }
    public int AttackStart { get; set; }
    public int CuePoint { get; set; } = -1;
    public int ReleaseEnd { get; set; } = -1;
    public int LoopCrossfadeLength { get; set; }
    public int ReleaseCrossfadeLength { get; set; }
}

public class GoPipeRelease
{
    internal object ShallowCopy() => MemberwiseClone();

    public string SamplePath { get; set; } = string.Empty;
    public int MaxKeyPressTime { get; set; } = -1;
    public int IsTremulant { get; set; }
    public int ReleaseCrossfadeLength { get; set; }
    public int ReleaseEnd { get; set; } = -1;
}

public class GoPipeLoop
{
    public int LoopStart { get; set; }
    public int LoopEnd { get; set; }
}
