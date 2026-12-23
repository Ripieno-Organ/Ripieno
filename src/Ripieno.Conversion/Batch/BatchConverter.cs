using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;
using Ripieno.Core.Models.Hw;
using Ripieno.Core.Parsing.Hw;

namespace Ripieno.Conversion.Batch;

/// <summary>A Hauptwerk organ found in OrganDefinitions, and where its .organ goes.</summary>
public record BatchCandidate(string HwOdfPath, string OutputPath, bool AlreadyConverted)
{
    public string Name => Path.GetFileName(HwOdfPath) is var f && f.EndsWith(BatchConverter.HwExtension, StringComparison.OrdinalIgnoreCase)
        ? f[..^BatchConverter.HwExtension.Length]
        : Path.GetFileNameWithoutExtension(HwOdfPath);
}

public enum BatchOutcome { Converted, Skipped, Failed }

public record BatchItemResult(BatchOutcome Outcome, string Message);

public class BatchSettings
{
    public MissingNotesMode MissingNotes { get; set; } = MissingNotesMode.Off;
    public bool AllPerspectives { get; set; }

    /// <summary>
    /// Convert an organ even when some of its samples are missing (those pipes stay silent).
    /// Off by default: the single-organ wizard asks first, a batch has nobody to ask.
    /// </summary>
    public bool AllowMissingSamples { get; set; }

    /// <summary>
    /// Only the console is wanted (RipienoCheck's console check, 11 Dec 2026): the samples may all be missing, the
    /// packages too, and nothing is measured from the audio.
    /// </summary>
    public bool ConsoleOnly { get; set; }
}

/// <summary>
/// Converts, one after the other, the Hauptwerk organs of an OrganDefinitions folder. Each .organ
/// is written next to its XML (the canonical spot: sample paths start with ..\), and an organ
/// whose sample set is not installed is skipped with the reason instead of producing an organ
/// GrandOrgue cannot load.
/// </summary>
public class BatchConverter
{
    public const string HwExtension = ".Organ_Hauptwerk_xml";

    private readonly string _codeMapPath;

    public BatchConverter(string codeMapPath) => _codeMapPath = codeMapPath;

    /// <summary>
    /// Every Hauptwerk organ in the folder, by name; "already converted" means a .organ with the
    /// same name sits next to it.
    /// </summary>
    public static IReadOnlyList<BatchCandidate> Scan(string definitionsDir)
    {
        if (!Directory.Exists(definitionsDir)) return Array.Empty<BatchCandidate>();
        return Directory.EnumerateFiles(definitionsDir)
            .Where(f => f.EndsWith(HwExtension, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)
            .Select(f =>
            {
                string output = Path.ChangeExtension(f, ".organ");
                return new BatchCandidate(f, output, File.Exists(output));
            })
            .ToList();
    }

    /// <summary>
    /// Why this organ must not be converted, or null when it can be. Checked before the (long)
    /// conversion: the organ must look like an organ and its samples must be on disk.
    /// </summary>
    public static BatchItemResult? ReasonToSkip(HwObjectGraph graph, string? sampleRoot, bool allowMissingSamples, bool consoleOnly = false)
    {
        int stops = graph.GetObjectCount("Stop"), samples = graph.GetObjectCount("Sample");
        if (stops == 0 || samples == 0)
            return new(BatchOutcome.Skipped, L.F("non sembra un organo Hauptwerk ({0} registri, {1} sample)", stops, samples));
        if (sampleRoot == null)
            return new(BatchOutcome.Skipped, L.F("accanto a OrganDefinitions non c'è {0}", SampleSetLocator.PackagesFolder));

        var check = SampleSetLocator.Check(graph, sampleRoot);
        if (consoleOnly) return null;
        if (check.IsProtected)
            return new(BatchOutcome.Skipped, SampleSetLocator.ProtectedReason);
        if (check.MissingPackages.Count > 0)
            return new(BatchOutcome.Skipped, L.F("sample set non installato (mancano i pacchetti {0})",
                string.Join(", ", check.MissingPackages.Select(p => p.ToString("D6")))));
        if (check.FoundSamples == 0)
            return new(BatchOutcome.Skipped, L.F("nessuno dei {0} sample è sul disco", check.TotalSamples));
        if (!check.AllFound && !allowMissingSamples)
            return new(BatchOutcome.Skipped, L.F("mancano {0} sample su {1} " +
                "(convertilo con la procedura guidata per vedere quali)", check.MissingSamples, check.TotalSamples));
        return null;
    }

    public async Task<BatchItemResult> ConvertAsync(BatchCandidate candidate, BatchSettings settings,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        string? root;
        try
        {
            progress?.Report(L.T("lettura e controllo dei sample..."));
            var graph = await Task.Run(() =>
                new HwXmlReader(HwAttributeCodeMap.LoadFromFile(_codeMapPath)).Parse(candidate.HwOdfPath), ct);
            root = SampleSetLocator.GuessRootFromOrganDefinition(candidate.HwOdfPath);
            var skip = await Task.Run(() => ReasonToSkip(graph, root, settings.AllowMissingSamples, settings.ConsoleOnly), ct);
            if (skip != null) return skip;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new(BatchOutcome.Failed, L.T("file illeggibile: ") + ex.Message);
        }

        var options = new ConversionOptions
        {
            HwOdfPath = candidate.HwOdfPath,
            OutputPath = candidate.OutputPath,
            SampleSetBasePath = root!,
            AttributeCodeMapPath = _codeMapPath,
            MissingNotes = settings.MissingNotes,
            AllPerspectives = settings.AllPerspectives,
            AlignRankPitch = !settings.ConsoleOnly,
        };

        try
        {
            var result = await Task.Run(() => new ConversionPipeline().ExecuteAsync(options, progress, ct), ct);
            // The pipeline turns a cancellation into a failed result: keep it a cancellation
            ct.ThrowIfCancellationRequested();
            if (!result.Success || result.Organ == null)
                return new(BatchOutcome.Failed, result.Errors.FirstOrDefault() ?? L.T("conversione non riuscita"));

            var organ = result.Organ;
            string warnings = result.Warnings.Count > 0 ? L.F(", {0} avvisi", result.Warnings.Count) : "";
            return new(BatchOutcome.Converted,
                L.F("{0} manuali, {1} registri, {2} file di canne{3}", organ.Manuals.Count, organ.Manuals.Sum(m => m.Stops.Count), organ.Ranks.Count, warnings));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            return new(BatchOutcome.Failed, ex.Message);
        }
        finally
        {
            // Big organs hold hundreds of MB of objects: let them go before the next one
            GC.Collect();
        }
    }
}
