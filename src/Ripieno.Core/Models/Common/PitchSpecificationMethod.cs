namespace Ripieno.Core.Models.Common;

public enum PitchSpecificationMethod
{
    None = 0,
    FromSampleMetadata = 1,
    TremulantWaveform2 = 2,
    FromAttributes = 3,
    ExactFrequency = 4,
    TremulantWaveform5 = 5
}
