using Ripieno.Core.Models.Go;
using Ripieno.Core.Models.Hw;
using Ripieno.Conversion.Mapping;

namespace Ripieno.Conversion.Pipeline;

public class ConversionContext
{
    public ConversionOptions Options { get; }
    public HwObjectGraph HwGraph { get; set; } = new();
    public GoOrgan GoOrgan { get; } = new();
    public IdMapper IdMapper { get; } = new();
    public List<string> Warnings { get; } = new();
    public List<string> Errors { get; } = new();
    public List<string> Log { get; } = new();

    /// <summary>Ranks retuned because their samples sound away from their stated pitch.</summary>
    public List<RankPitchCorrection> PitchCorrections { get; } = new();

    /// <summary>Samples tuned one by one from their audio (pitch method 3, AlignRankPitch).</summary>
    public int PitchAlignedPipes { get; set; }

    private HwPathResolver? _paths;
    private HwDisplayResolver? _display;

    /// <summary>Sample/image path builder (OrganInstallationPackages layout).</summary>
    public HwPathResolver Paths => _paths ??= new HwPathResolver(Options);

    /// <summary>Display graph helper; created lazily after the HW graph is loaded.</summary>
    public HwDisplayResolver Display => _display ??= new HwDisplayResolver(HwGraph);

    /// <summary>The pipe rows grouped by parent, built once.</summary>
    public HwPipeIndex Pipes => _pipes ??= new HwPipeIndex(HwGraph);
    private HwPipeIndex? _pipes;

    /// <summary>What the Hauptwerk switches and controls are worth in each state of the buttons.</summary>
    public HwSwitchLogic Logic => _logic ??= new HwSwitchLogic(HwGraph);
    private HwSwitchLogic? _logic;

    /// <summary>The levers with more than one sounding position.</summary>
    public HwLevers Levers => _levers ??= new HwLevers(HwGraph, Logic, Pipes);
    private HwLevers? _levers;

    /// <summary>GO switches computed from others (And/Not), by what they compute: one for each, whoever needs it (BuildSwitchesStep.Computed).</summary>
    internal Dictionary<string, int> ComputedSwitches { get; } = new();

    /// <summary>Pictures the conversion makes itself, written beside the .organ: file name -> content.</summary>
    public Dictionary<string, byte[]> GeneratedImages { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Hauptwerk DisplayPage converted to GrandOrgue Panel000 (0 = unknown).</summary>
    public int MainDisplayPageId { get; set; }

    /// <summary>
    /// Divisions that are halves of a keyboard (bass / treble, 8 Nov 2026): no keyboard of their own, fed by KeyActions from one.
    /// Each maps to the manual of that keyboard and may only sound the keys (MIDI notes) given here.
    /// </summary>
    public Dictionary<int, (int First, int Last)> DivisionKeyRanges { get; } = new();

    public ConversionContext(ConversionOptions options)
    {
        Options = options;
    }

    public void LogInfo(string message) => Log.Add(message);
    public void LogWarning(string message) { Warnings.Add(message); Log.Add($"WARNING: {message}"); }
    public void LogError(string message) { Errors.Add(message); Log.Add($"ERROR: {message}"); }
}

public class ConversionResult
{
    public GoOrgan? Organ { get; set; }
    public HwObjectGraph? HwGraph { get; set; }
    public bool Success { get; set; }
    public List<string> Warnings { get; } = new();
    public List<string> Errors { get; } = new();
    public List<string> Log { get; } = new();
    public List<RankPitchCorrection> PitchCorrections { get; } = new();
    public int PitchAlignedPipes { get; set; }
    public TimeSpan Duration { get; set; }
}

/// <param name="RankName">GrandOrgue rank name</param>
/// <param name="SampleOffsetCents">How far the samples sound from their stated pitch (the rank is tuned by the opposite)</param>
/// <param name="MeasuredPipes">Samples measured</param>
public record RankPitchCorrection(string RankName, double SampleOffsetCents, int MeasuredPipes);
