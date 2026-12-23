namespace Ripieno.Core.Synthesis;

/// <summary>What is kept of one real pipe: numbers only, never sample data.</summary>
public sealed class PipeMeasure
{
    public int Note { get; set; }
    /// <summary>Measured fundamental and its distance from equal temperament at A = 440.</summary>
    public double F0 { get; set; }
    public double Cents { get; set; }
    /// <summary>Steady amplitude of each harmonic (index 0 = fundamental), left and right, full scale = 1.</summary>
    public double[] AmpL { get; set; } = [];
    public double[] AmpR { get; set; } = [];
    /// <summary>Phase of the right side minus the left one, per harmonic.</summary>
    public double[] PhaseLR { get; set; } = [];
    /// <summary>Wind noise between the harmonics: power per Hz in third-octave bands (centres <see cref="SynthLayout.BandCentres"/>).</summary>
    public double[] Noise { get; set; } = [];
    /// <summary>Attack: amplitude of the first harmonics against their steady value, every <see cref="SynthLayout.AttackHop"/> samples.</summary>
    public double[][] Attack { get; set; } = [];
    /// <summary>Noise power of the attack against the steady noise, same hops.</summary>
    public double[] AttackNoise { get; set; } = [];
    /// <summary>Release: amplitude of the first harmonics against their steady value, every <see cref="SynthLayout.ReleaseHop"/> samples.</summary>
    public double[][] Release { get; set; } = [];
    public double[] ReleaseNoise { get; set; } = [];
    /// <summary>Window (samples) whose centre the release hops refer to.</summary>
    public int ReleaseWindow { get; set; }
    /// <summary>Slow unsteadiness of the speaking pipe: amplitude (fraction) and pitch (cents), standard deviations.</summary>
    public double AmpWobble { get; set; }
    public double PitchWobbleCents { get; set; }
    /// <summary>Slow sway of each harmonic on its own (fraction of its amplitude): what keeps a real pipe from sounding electric.</summary>
    public double[] HarmonicWobble { get; set; } = [];
}

public sealed class RankMeasure
{
    public string Source { get; set; } = "";
    public int Rate { get; set; }
    public List<PipeMeasure> Pipes { get; set; } = new();
}

/// <summary>Time grid of the measured curves and the noise bands, shared by the measure and the synthesis.</summary>
public static class SynthLayout
{
    public const int AttackHop = 192, AttackHops = 375, ReleaseHop = 480, MaxReleaseHops = 400, AttackHarmonics = 24, ReleaseHarmonics = 16;
    public static readonly double[] BandCentres = Enumerable.Range(-16, 30).Select(i => 1000 * Math.Pow(2, i / 3.0)).ToArray();
}
