using Ripieno.Core.Models.Hw;

namespace Ripieno.Conversion.Mapping;

/// <summary>
/// Finds and checks the Hauptwerk sample-set root, i.e. the folder that holds
/// <c>OrganInstallationPackages</c> (on a standard install: HauptwerkSampleSetsAndComponents).
/// Used by the conversion wizard so a wrong folder is caught before converting, not in GrandOrgue.
/// </summary>
public static class SampleSetLocator
{
    public const string PackagesFolder = "OrganInstallationPackages";
    public const string DefinitionsFolder = "OrganDefinitions";

    /// <summary>
    /// Turns whatever folder the user picked into the sample-set root: the root itself,
    /// OrganInstallationPackages, one package folder inside it, or OrganDefinitions next to it.
    /// Null when none of these fits.
    /// </summary>
    public static string? NormalizeRoot(string? picked)
    {
        if (string.IsNullOrWhiteSpace(picked) || !Ripieno.Core.Io.OrganFiles.DirectoryExists(picked)) return null;
        var dir = new DirectoryInfo(Path.GetFullPath(picked));

        // Up to two levels: <root>\OrganInstallationPackages\001632 is the deepest sensible pick.
        for (int i = 0; i < 3 && dir != null; i++, dir = dir.Parent)
        {
            if (Ripieno.Core.Io.OrganFiles.DirectoryExists(Path.Combine(dir.FullName, PackagesFolder)))
                return dir.FullName;
            if (dir.Name.Equals(PackagesFolder, StringComparison.OrdinalIgnoreCase) && dir.Parent != null)
                return dir.Parent.FullName;
        }
        return null;
    }

    /// <summary>Sample-set root guessed from where the HW organ definition lives, or null.</summary>
    public static string? GuessRootFromOrganDefinition(string? hwOdfPath)
    {
        if (string.IsNullOrWhiteSpace(hwOdfPath)) return null;
        return NormalizeRoot(Path.GetDirectoryName(Path.GetFullPath(hwOdfPath)));
    }

    /// <summary>Samples whose first bytes are read to tell plain audio from files only Hauptwerk can open.</summary>
    private const int MaxProbes = 48;

    /// <summary>What to tell the user about an organ whose samples are protected.</summary>
    public static string ProtectedReason =>
        L.T("organo protetto da Hauptwerk: i suoi sample sono cifrati e solo Hauptwerk può leggerli, non lo posso convertire");

    /// <summary>
    /// True for a WAV (RIFF, RF64) or WavPack file, false for anything else (an encrypted sample),
    /// null when the file is too short to tell or cannot be read.
    /// </summary>
    public static bool? IsReadableAudio(string path)
    {
        try
        {
            using var stream = Ripieno.Core.Io.OrganFiles.OpenRead(path);
            Span<byte> head = stackalloc byte[4];
            if (stream.Length < 12 || stream.ReadAtLeast(head, 4, throwOnEndOfStream: false) < 4) return null;
            return head.SequenceEqual("RIFF"u8) || head.SequenceEqual("RF64"u8) || head.SequenceEqual("wvpk"u8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Every sample file the organ definition refers to, as a path relative to the sample-set root
    /// (OrganInstallationPackages\001632\pipe\...\036-C.wav): what «Carica nuovo organo» must find in the archives.
    /// </summary>
    public static IReadOnlyList<string> SampleFiles(HwObjectGraph graph)
    {
        // Only what a pipe plays: tremulant waveforms (often from «Hauptwerk Standard Components», package 000001, which no
        // archive carries) are not converted, and asking for them would leave the import incomplete for ever
        var played = PlayedSampleIds(graph);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<string>();
        foreach (var sample in graph.GetObjectsByType("Sample"))
        {
            if (played.Count > 0 && !played.Contains(sample.Id)) continue;
            string file = sample.GetString("SampleFilename") ?? sample.GetString("c") ?? "";
            if (string.IsNullOrWhiteSpace(file)) continue;
            int packageId = sample.GetInt("InstallationPackageID", sample.GetInt("b"));
            string rel = packageId > 0
                ? Path.Combine(PackagesFolder, packageId.ToString("D6"), LocalFile(file))
                : Path.Combine(PackagesFolder, LocalFile(file));
            if (seen.Add(rel)) files.Add(rel);
        }
        return files;
    }

    /// <summary>A file name of the definition («pipe\036-C.wav», «/pipe/036-C.wav») as a path of this system below its package.</summary>
    private static string LocalFile(string file) => Ripieno.Core.Io.OrganPath.Local(file).TrimStart(Path.DirectorySeparatorChar);

    /// <summary>Ids of the samples a pipe plays (attack or release); empty when the organ has no such objects.</summary>
    private static HashSet<int> PlayedSampleIds(HwObjectGraph graph) =>
        graph.GetObjectsByType("Pipe_SoundEngine01_AttackSample")
            .Concat(graph.GetObjectsByType("Pipe_SoundEngine01_ReleaseSample"))
            .Select(s => s.GetInt("SampleID", s.GetInt("c")))
            .ToHashSet();

    /// <summary>
    /// The installation packages the organ needs, by id, with their names (RequiredInstallationPackage): a composite organ
    /// (Custom Organ Design Module) names the sample sets it borrows ranks from («Caen», «Doesburg»...).
    /// </summary>
    public static IReadOnlyDictionary<int, string> PackageNames(HwObjectGraph graph)
    {
        var names = new Dictionary<int, string>();
        foreach (var p in graph.GetObjectsByType("RequiredInstallationPackage"))
        {
            int id = p.GetInt("InstallationPackageID", p.GetInt("a"));
            string name = p.GetString("Name") ?? p.GetString("b") ?? "";
            if (id > 0 && name.Trim().Length > 0) names[id] = name.Trim();
        }
        return names;
    }

    /// <summary>
    /// Checks that every sample the organ definition refers to exists under <paramref name="root"/>,
    /// and reads the first bytes of a few of them to recognise a protected sample set.
    /// </summary>
    public static SampleSetCheckResult Check(HwObjectGraph graph, string root)
    {
        var result = new SampleSetCheckResult();
        var checkedPackages = new Dictionary<int, bool>();
        // The same samples SampleFiles asks for (9 Nov 2026, Forcalquier from «Carica nuovo organo»: its 116 tremulant waveforms are not
        // played by any pipe, the import rightly left them in the archive and this check then refused the conversion)
        var played = PlayedSampleIds(graph);

        foreach (var sample in graph.GetObjectsByType("Sample"))
        {
            if (played.Count > 0 && !played.Contains(sample.Id)) continue;
            string file = sample.GetString("SampleFilename") ?? sample.GetString("c") ?? "";
            if (string.IsNullOrWhiteSpace(file)) continue;
            int packageId = sample.GetInt("InstallationPackageID", sample.GetInt("b"));

            string packageDir = packageId > 0
                ? Path.Combine(root, PackagesFolder, packageId.ToString("D6"))
                : Path.Combine(root, PackagesFolder);
            if (!checkedPackages.TryGetValue(packageId, out bool packageExists))
            {
                packageExists = Ripieno.Core.Io.OrganFiles.DirectoryExists(packageDir);
                checkedPackages[packageId] = packageExists;
                if (!packageExists) result.MissingPackages.Add(packageId);
            }

            result.TotalSamples++;
            if (file.EndsWith(".hbw", StringComparison.OrdinalIgnoreCase)) result.HbwSamples++;
            // Linux: Hauptwerk definitions are written on Windows, where the case of a name does not count
            string full = Ripieno.Core.Io.RealPathResolver.FindIgnoringCase(Path.Combine(packageDir, LocalFile(file)));
            if (packageExists && Ripieno.Core.Io.OrganFiles.Exists(full))
            {
                result.FoundSamples++;
                if (result.ProbedSamples < MaxProbes && IsReadableAudio(full) is bool readable)
                {
                    result.ProbedSamples++;
                    if (!readable) result.ProtectedSamples++;
                }
            }
            else
            {
                result.MissingFiles.Add(full);
            }
        }

        result.MissingPackages.Sort();
        return result;
    }
}

public class SampleSetCheckResult
{
    public int TotalSamples { get; set; }
    public int FoundSamples { get; set; }
    public int MissingSamples => TotalSamples - FoundSamples;

    /// <summary>Installation package IDs whose folder is absent (6-digit folder names).</summary>
    public List<int> MissingPackages { get; } = new();

    /// <summary>Every missing file, full path, in the order the organ definition lists them.</summary>
    public List<string> MissingFiles { get; } = new();

    public bool AllFound => TotalSamples > 0 && MissingSamples == 0;

    /// <summary>Found samples whose first bytes were read, and how many of them are not plain audio.</summary>
    public int ProbedSamples { get; set; }
    public int ProtectedSamples { get; set; }

    /// <summary>Samples in Hauptwerk's encrypted format by their name (.hbw), whether on disk or not.</summary>
    public int HbwSamples { get; set; }

    /// <summary>
    /// Hauptwerk's encrypted samples: most of them named .hbw, or most of those read no WAV nor WavPack.
    /// </summary>
    public bool IsProtected => HbwSamples * 2 > TotalSamples
        || (ProbedSamples >= 3 && ProtectedSamples * 10 >= ProbedSamples * 8);
}
