using Ripieno.Conversion.Mapping;

namespace Ripieno.Conversion.Pipeline;

public class ConversionOptions
{
    public string HwOdfPath { get; set; } = string.Empty;
    public string OutputPath { get; set; } = string.Empty;
    public string SampleSetBasePath { get; set; } = string.Empty;

    // Pitch correction options
    public bool PitchFromSampleMetadata { get; set; } = true;
    public bool PitchFromSampleFilename { get; set; }
    public bool PitchFromAttributes { get; set; } = true;

    /// <summary>
    /// Measure how every sample really sounds when the XML only states its key (sample pitch
    /// method 3) and tune each pipe onto equal temperament, like Hauptwerk does. Composite sets mix
    /// ranks recorded at different organ pitches and temperaments (SP Great Baroque: a whole tone
    /// apart). See <see cref="Mapping.RankPitchAligner"/>.
    /// </summary>
    public bool AlignRankPitch { get; set; } = true;

    // Tremulant handling
    public TremulantConversionMode TremulantMode { get; set; } = TremulantConversionMode.Integrated;

    /// <summary>
    /// Keys of a stop that its rank has no pipe for: silent (as in Hauptwerk), or played from the
    /// nearest pipe transposed, or from the pipe an octave away.
    /// </summary>
    public MissingNotesMode MissingNotes { get; set; } = MissingNotesMode.Off;

    /// <summary>
    /// Composite sample sets record each rank from several microphone positions (DIR/DIFF/DIST).
    /// True (default) converts them all, played together on the same keys like Hauptwerk does,
    /// each lowered so the sum keeps the stop's loudness; false keeps the first one only, which is
    /// usually the close microphone (DIR): bright and dry, the "metallic" sound. Needs more RAM.
    /// </summary>
    public bool AllPerspectives { get; set; } = true;

    // Content options
    // Hauptwerk noises, converted as hidden GrandOrgue stops (BuildNoisesStep)
    public bool ConvertKeyboardNoise { get; set; } = true;
    public bool ConvertStopActionNoise { get; set; } = true;
    public bool ConvertBlowerNoise { get; set; } = true;
    public bool ConvertUnusedRanks { get; set; }
    public bool ConvertCouplers { get; set; } = true;
    public bool ConvertCombinations { get; set; } = true;

    // Display options
    public bool ConvertPanels { get; set; } = true;
    public bool ConvertLabels { get; set; } = true;

    // Path to HW attribute code map file
    public string? AttributeCodeMapPath { get; set; }
}

public enum TremulantConversionMode
{
    None,       // skip tremmed samples
    Integrated, // tremmed+untremmed in same rank with IsTremulant flags
    Separated   // tremmed in dedicated ranks with Wave tremulant switch
}
