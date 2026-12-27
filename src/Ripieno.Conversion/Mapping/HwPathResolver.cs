using Ripieno.Core.Io;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Mapping;

/// <summary>
/// Builds sample/image paths for the GrandOrgue ODF.
///
/// Hauptwerk sample sets are laid out as:
///   &lt;root&gt;\OrganDefinitions\*.Organ_Hauptwerk_xml
///   &lt;root&gt;\OrganInstallationPackages\&lt;InstallationPackageID padded to 6 digits&gt;\&lt;file&gt;
///
/// GrandOrgue resolves relative paths from the folder containing the .organ file, so the
/// canonical result (with the .organ saved in OrganDefinitions) is
///   ..\OrganInstallationPackages\001632\pipe\...\036-C.wav
/// When the output path is known, the path is made relative to the actual output folder instead.
/// </summary>
public class HwPathResolver
{
    private readonly string? _sampleSetRoot;
    private readonly string? _outputDir;

    public HwPathResolver(ConversionOptions options)
    {
        _sampleSetRoot = FindSampleSetRoot(options);
        _outputDir = string.IsNullOrEmpty(options.OutputPath)
            ? null
            : Path.GetDirectoryName(Path.GetFullPath(options.OutputPath));
    }

    public string? SampleSetRoot => _sampleSetRoot;

    /// <summary>Path of a file inside an installation package, as it must appear in the ODF.</summary>
    public string Resolve(int installationPackageId, string fileName)
    {
        string file = OrganPath.Local(fileName).TrimStart(Path.DirectorySeparatorChar);
        string packageDir = installationPackageId > 0
            ? Path.Combine("OrganInstallationPackages", installationPackageId.ToString("D6"))
            : "OrganInstallationPackages";

        if (_sampleSetRoot != null && _outputDir != null)
        {
            string target = Path.Combine(_sampleSetRoot, packageDir, file);
            // Spell the path as the filesystem does, or GrandOrgue warns about every file
            target = RealPathResolver.GetRealPath(target);
            string rel = Path.GetRelativePath(_outputDir, target);
            // Different drive: GetRelativePath returns the absolute target, which GrandOrgue accepts.
            return NormalizeSeparators(rel);
        }

        return NormalizeSeparators(Path.Combine("..", packageDir, file));
    }

    /// <summary>Absolute path on disk (for reading WAV metadata), or null when the root is unknown.</summary>
    public string? ResolveAbsolute(int installationPackageId, string fileName)
    {
        if (_sampleSetRoot == null) return null;
        string file = OrganPath.Local(fileName).TrimStart(Path.DirectorySeparatorChar);
        return Path.Combine(_sampleSetRoot, "OrganInstallationPackages",
            installationPackageId.ToString("D6"), file);
    }

    /// <summary>As the ODF writes paths: with «\».</summary>
    private static string NormalizeSeparators(string path) => path.Replace('/', '\\');

    private static string? FindSampleSetRoot(ConversionOptions options)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrEmpty(options.SampleSetBasePath)) candidates.Add(options.SampleSetBasePath);
        if (!string.IsNullOrEmpty(options.HwOdfPath))
        {
            var dir = Path.GetDirectoryName(Path.GetFullPath(options.HwOdfPath));
            if (dir != null) candidates.Add(dir);
        }

        // Same rule as the conversion wizard, so what it checked is what gets written
        foreach (var c in candidates)
        {
            var root = SampleSetLocator.NormalizeRoot(c);
            if (root != null) return root;
        }

        // Fallback: assume the HW ODF sits in <root>\OrganDefinitions
        foreach (var c in candidates)
        {
            var dir = new DirectoryInfo(c);
            if (dir.Name.Equals("OrganDefinitions", StringComparison.OrdinalIgnoreCase) && dir.Parent != null)
                return dir.Parent.FullName;
        }

        return candidates.Count > 0 ? Path.GetFullPath(Path.Combine(candidates[0], "..")) : null;
    }
}
