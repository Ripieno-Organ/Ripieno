using System.Collections.Concurrent;
using Ripieno.Core.Audio;
using Ripieno.Core.Models.Hw;
using Ripieno.Conversion.Pipeline;
using Ripieno.Conversion.Steps;

namespace Ripieno.Conversion.Mapping;

/// <summary>
/// What the stop step reads from disk for every sample: its ODF path (spelled as on disk), its
/// absolute path and its WAV metadata. Thread-safe, so all the files can be read on every core
/// before the stops are built one by one; a file not read ahead is read on first use.
/// </summary>
public class SampleFileCache
{
    private readonly ConversionContext _context;
    private readonly WavMetadataReader _reader = new();
    private readonly ConcurrentDictionary<int, string> _samplePaths = new();      // HW SampleID -> ODF path
    private readonly ConcurrentDictionary<string, string> _fullPaths = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, WavSampleMetadata?> _metadata = new(StringComparer.OrdinalIgnoreCase);

    public SampleFileCache(ConversionContext context) => _context = context;

    /// <summary><see cref="BuildStopsStep.ResolveSamplePath"/>, once per sample.</summary>
    public string SamplePath(HwObject sample) =>
        _samplePaths.GetOrAdd(sample.Id, _ => BuildStopsStep.ResolveSamplePath(sample, _context));

    /// <summary><see cref="BuildStopsStep.ResolveFullSamplePath"/>, once per path.</summary>
    public string FullPath(string samplePath) =>
        string.IsNullOrEmpty(samplePath) ? string.Empty
            : _fullPaths.GetOrAdd(samplePath, p => BuildStopsStep.ResolveFullSamplePath(p, _context));

    /// <summary>WAV metadata of an absolute path, once per file.</summary>
    public WavSampleMetadata? Metadata(string fullPath) => _metadata.GetOrAdd(fullPath, _reader.ReadMetadata);
}
