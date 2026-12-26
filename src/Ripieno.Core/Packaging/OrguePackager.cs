using System.Text;
using Ripieno.Core.Io;

namespace Ripieno.Core.Packaging;

/// <summary>
/// "Esporta pacchetto": turns a .organ and every file it references into a GrandOrgue organ
/// package (.orgue) that GrandOrgue installs and loads without warnings.
/// <para>Format, as GrandOrgue reads it (refs/grandorgue, sources of 3.18.0; the archive code is
/// unchanged since 2023, so 3.16.3 is expected to behave the same):</para>
/// <list type="bullet">
/// <item>ZIP with STORED entries only: compression != 0 or compressed != uncompressed size is a
/// fatal "Only stored compression supported" (GOArchiveReader.cpp ReadFileRecord;
/// help/grandorgue.xml "organ_package_format"). No deflate, no encryption, no splitting.</item>
/// <item>ZIP64 fully supported (sizes, offsets, entry count via the ZIP64 end record + locator);
/// version_extract must be &lt;= 45; general-purpose flags may only use bits 1, 2, 4 and 11, so
/// a data descriptor (bit 3) is refused and the CRC must be in the local header. Local and
/// central headers must match (version, flags, method, date/time, CRC, sizes, name) or GO logs
/// "Mismatch of local and central header"; internal attributes must be 0 ("Unknown attributes");
/// only known extra fields are accepted; the CRC of every entry is verified at registration.
/// GOArchiveWriter.cpp writes exactly this layout (always ZIP64, flag 0x0800, version 45):
/// <see cref="GoZipWriter"/> copies it byte for byte.</item>
/// <item>Names: UTF-8 when flag 0x0800 is set (CP437 otherwise). '/' separators only; a name with
/// '\', a leading '/', "C:/", "//", "." or ".." components is fatal. Directory entries are
/// optional. Duplicates are fatal. GO stores names with '\' and looks files up by exact,
/// case-sensitive string (GOArchive::containsFile).</item>
/// <item>Paths in an ODF loaded from a package are resolved against the ARCHIVE ROOT, not against
/// the .organ's folder (GOLoaderFilename::Open, ROOT_ODF + FindArchiveContaining), after
/// wxFileName::Normalize(wxPATH_NORM_DOTS): so the .organ goes at the root and every path is
/// rewritten to its archive name with '\' separators and no "..". A file missing from the
/// package is a load error ("File %s is not found in the organ package archives").</item>
/// <item>organindex.ini (GOArchiveManager::ReadIndex, written like GOArchiveCreator::writePackageIndex):
/// [General] Title (required), DependencyCount (0-100, default 0), OrganCount (0-100, required);
/// [Organ001] Filename (archive path of the ODF, required), ChurchName (required),
/// OrganBuilder, RecordingDetails; [DependencyNNN] PackageID + Title only for packages that
/// depend on others (a stand-alone package writes DependencyCount=0). Same syntax as an ODF:
/// UTF-8 with BOM or ISO-8859-1, ';' starts a comment.</item>
/// <item>PackageID = SHA-1 of the whole .orgue file, upper-case hex (GOArchiveReader::GenerateFileHash,
/// GOHash): it is never written inside the package, GO computes it when registering.</item>
/// <item>Extensions known to GOArchiveCreator::checkExtension: wav, wv, png, gif, jpg, bmp, organ,
/// lower case ("extension with uppercase letters" warning). That check runs only when GO builds
/// a package; the loader opens images by content. We lower-case extensions anyway.</item>
/// <item>The packaged .organ is the ORIGINAL text (<see cref="OdfText"/>): same encoding (ISO-8859-1,
/// or UTF-8 when it has a BOM), line endings, comments, key order and unknown keys; only the values
/// of the keys GO opens as files (<see cref="OdfFileReferences.IsOdfFileKey"/>) are replaced by
/// their archive names, and the files to package are collected in the same textual pass. Re-writing
/// it through the model would lose what the model does not know (label images, extra keys...).
/// GOConfigFileReader accepts a plain or gzip-compressed .organ; a compressed source is stored
/// decompressed. GOArchiveCreator re-encodes WAVs with GOWave
/// and compresses the ODF only to save space; neither is needed for loading.</item>
/// <item>InfoFilename is ignored when the organ comes from a package (GOOrganController), so it
/// is dropped from the packaged ODF (the [Organ] line is removed).</item>
/// </list>
/// </summary>
public sealed class OrguePackager
{
    public const string IndexFileName = "organindex.ini";
    private const int MaxMissingListed = 8;
    private const long ProgressStep = 16L << 20;

    /// <summary>Runs <see cref="Package"/> on a worker thread.</summary>
    public Task<OrguePackageResult> PackageAsync(string organPath, string outputPath,
        IProgress<(long done, long total, string file)>? progress = null,
        CancellationToken cancellationToken = default, string? title = null) =>
        Task.Run(() => Package(organPath, outputPath, progress, cancellationToken, title), cancellationToken);

    /// <summary>
    /// Writes <paramref name="outputPath"/>. The archive is written next to it as ".tmp" and
    /// renamed at the end, so a failed or cancelled export never leaves a broken .orgue that
    /// GrandOrgue would try to register.
    /// </summary>
    /// <exception cref="OrguePackageException">Referenced files are missing, or the paths cannot be packaged.</exception>
    public OrguePackageResult Package(string organPath, string outputPath,
        IProgress<(long done, long total, string file)>? progress = null,
        CancellationToken cancellationToken = default, string? title = null)
    {
        organPath = Path.GetFullPath(organPath);
        outputPath = Path.GetFullPath(outputPath);
        string organDir = Path.GetDirectoryName(organPath)!;

        var odf = OdfText.Load(organPath);
        var plan = PlanEntries(odf.FileReferences(), organDir, Path.GetFileNameWithoutExtension(organPath) + ".organ");

        string tempOut = outputPath + ".tmp";
        try
        {
            byte[] odfBytes = odf.Rewrite(v => plan.OdfValueToArchiveName[v].Replace('/', '\\'), dropInfoFilename: true);
            byte[] indexBytes = BuildIndex(title, odf.OrganValue("ChurchName"), odf.OrganValue("OrganBuilder"),
                odf.OrganValue("RecordingDetails"), plan.OrganEntryName);

            long total = odfBytes.Length + plan.Files.Sum(f => f.Size);
            long done = 0, lastReport = 0;
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

            using (var zip = new GoZipWriter(tempOut))
            {
                progress?.Report((0, total, plan.OrganEntryName));
                zip.AddBytes(plan.OrganEntryName, odfBytes, DateTime.Now);
                done += odfBytes.Length;

                foreach (var file in plan.Files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report((done, total, file.ArchiveName));
                    lastReport = done;
                    zip.AddFile(file.ArchiveName, file.SourcePath, n =>
                    {
                        done += n;
                        if (done - lastReport >= ProgressStep)
                        {
                            lastReport = done;
                            progress?.Report((done, total, file.ArchiveName));
                        }
                    }, cancellationToken);
                }

                zip.AddBytes(IndexFileName, indexBytes, DateTime.Now);
                zip.Finish();
            }
            File.Move(tempOut, outputPath, overwrite: true);
            progress?.Report((total, total, string.Empty));

            return new OrguePackageResult(outputPath, plan.OrganEntryName, plan.Files.Count,
                plan.Files.Sum(f => f.Size), new FileInfo(outputPath).Length);
        }
        catch
        {
            TryDelete(tempOut);
            throw;
        }
    }

    // ------------------------------------------------------------------ planning

    internal sealed record PlannedFile(string SourcePath, string ArchiveName, long Size);

    internal sealed record Plan(string OrganEntryName, List<PlannedFile> Files,
        Dictionary<string, string> OdfValueToArchiveName);

    /// <summary>
    /// Resolves every reference against the .organ's folder and maps it below the deepest folder
    /// that contains all of them: that folder becomes the archive root, next to the .organ.
    /// </summary>
    internal static Plan PlanEntries(IReadOnlyList<string> values, string organDir, string organFileName)
    {
        var fullByValue = new Dictionary<string, string>(StringComparer.Ordinal);
        var missing = new List<string>();
        foreach (var v in values)
        {
            // Linux: the .organ may spell a file with another case than the disk
            string full = RealPathResolver.FindIgnoringCase(ResolveOdfPath(organDir, v));
            if (!File.Exists(full))
            {
                missing.Add(v);
                continue;
            }
            fullByValue[v] = RealPathResolver.GetRealPath(full);
        }
        if (missing.Count > 0) throw OrguePackageException.Missing(missing, MaxMissingListed);

        // One entry per file on disk, whatever spelling the ODF uses
        var distinct = fullByValue.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var segmentsByFull = distinct.ToDictionary(f => f, SplitPath, StringComparer.OrdinalIgnoreCase);
        int common = CommonDirectoryDepth(segmentsByFull.Values.ToList());

        string organEntry = LowerExtension(organFileName);
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { organEntry, IndexFileName };
        var archiveByFull = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<PlannedFile>();
        foreach (var full in distinct)
        {
            var seg = segmentsByFull[full];
            var parts = seg.Skip(common).ToList();
            if (common == 0) parts[0] = SanitizeRoot(parts[0]); // files on different drives
            parts[^1] = LowerExtension(parts[^1]);
            string name = string.Join('/', parts);
            if (!reserved.Add(name))
                throw new OrguePackageException(
                    $"Il file {full} finirebbe nel pacchetto con il nome riservato o già usato '{name}'.", []);
            GoZipWriter.ValidateName(name);
            archiveByFull[full] = name;
            files.Add(new PlannedFile(full, name, new FileInfo(full).Length));
        }
        files.Sort((a, b) => string.CompareOrdinal(a.ArchiveName, b.ArchiveName));

        var map = fullByValue.ToDictionary(kv => kv.Key, kv => archiveByFull[kv.Value], StringComparer.Ordinal);
        return new Plan(organEntry, files, map);
    }

    /// <summary>A path as written in an ODF (Windows separators, relative to the .organ) made absolute.</summary>
    internal static string ResolveOdfPath(string organDir, string value)
    {
        string p = OrganPath.Local(value.Trim());
        return Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(organDir, p));
    }

    /// <summary>Root ("D:\", "\\nas\share\") followed by each folder and the file name.</summary>
    private static string[] SplitPath(string full)
    {
        string root = Path.GetPathRoot(full) ?? string.Empty;
        var rest = full[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        return [root, .. rest];
    }

    private static int CommonDirectoryDepth(List<string[]> paths)
    {
        if (paths.Count == 0) return 0;
        int depth = paths.Min(p => p.Length - 1); // directories only, never the file name
        for (int i = 0; i < depth; i++)
        {
            string s = paths[0][i];
            if (paths.Any(p => !string.Equals(p[i], s, StringComparison.OrdinalIgnoreCase)))
                return i;
        }
        return depth;
    }

    private static string SanitizeRoot(string root)
    {
        var name = new string(root.Where(char.IsLetterOrDigit).ToArray());
        return name.Length > 0 ? name : "root";
    }

    private static string LowerExtension(string fileName)
    {
        string ext = Path.GetExtension(fileName);
        return ext.Length == 0 ? fileName : fileName[..^ext.Length] + ext.ToLowerInvariant();
    }

    // ------------------------------------------------------------------ index

    /// <summary>organindex.ini of a stand-alone package with one organ, as GOArchiveCreator writes it (UTF-8 + BOM, LF).</summary>
    internal static byte[] BuildIndex(string? title, string churchName, string organBuilder,
        string recordingDetails, string organEntryName)
    {
        string church = Clean(churchName);
        if (church.Length == 0) church = Path.GetFileNameWithoutExtension(organEntryName);
        string packageTitle = Clean(title);
        if (packageTitle.Length == 0) packageTitle = church;

        var sb = new StringBuilder();
        sb.Append("[General]\n");
        sb.Append("Title=").Append(packageTitle).Append('\n');
        sb.Append("DependencyCount=0\n");
        sb.Append("OrganCount=1\n");
        sb.Append("[Organ001]\n");
        sb.Append("Filename=").Append(organEntryName.Replace('/', '\\')).Append('\n');
        sb.Append("ChurchName=").Append(church).Append('\n');
        sb.Append("OrganBuilder=").Append(Clean(organBuilder)).Append('\n');
        sb.Append("RecordingDetails=").Append(Clean(recordingDetails)).Append('\n');
        return [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(sb.ToString())];
    }

    private static string Clean(string? s) =>
        (s ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

/// <summary>What <see cref="OrguePackager"/> wrote.</summary>
/// <param name="PackagePath">The .orgue file.</param>
/// <param name="OrganEntryName">Name of the .organ inside the package (at the archive root).</param>
/// <param name="FileCount">Referenced files copied (samples, images), each once.</param>
/// <param name="FileBytes">Their total size.</param>
/// <param name="PackageBytes">Size of the .orgue.</param>
public sealed record OrguePackageResult(string PackagePath, string OrganEntryName,
    int FileCount, long FileBytes, long PackageBytes);

/// <summary>The package cannot be built; <see cref="MissingFiles"/> lists the ODF paths not found on disk.</summary>
public sealed class OrguePackageException : Exception
{
    public IReadOnlyList<string> MissingFiles { get; }

    public OrguePackageException(string message, IReadOnlyList<string> missingFiles) : base(message)
        => MissingFiles = missingFiles;

    internal static OrguePackageException Missing(List<string> missing, int maxListed)
    {
        var sb = new StringBuilder();
        sb.Append(missing.Count == 1
            ? "Impossibile creare il pacchetto: 1 file citato dall'organo non esiste:"
            : $"Impossibile creare il pacchetto: {missing.Count} file citati dall'organo non esistono:");
        foreach (var m in missing.Take(maxListed)) sb.Append("\n - ").Append(m);
        if (missing.Count > maxListed) sb.Append($"\n ... e altri {missing.Count - maxListed}.");
        return new OrguePackageException(sb.ToString(), missing);
    }
}
