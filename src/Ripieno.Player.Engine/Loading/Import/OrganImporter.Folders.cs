namespace Ripieno.Player.Engine.Loading.Import;

/// <summary>What the question «where does the package go?» needs to show.</summary>
/// <param name="Organ">The organ (or set of organs) being imported.</param>
/// <param name="Current">The folder its package is in now (imported again), or null for a new organ.</param>
/// <param name="NeededBytes">About how much the package will take; 0 when it cannot be told (an organ read from a folder).</param>
public sealed record FolderQuestion(string Organ, string? Current, long NeededBytes);

/// <summary>
/// Which organ folder the package goes to (12 Nov 2026, user: with more than one folder of packages the import asks where):
/// asked once the organ is known, so an import that goes on (a half-made package) never asks and stays where it began.
/// </summary>
public sealed partial class OrganImporter
{
    /// <summary>
    /// Asks the folder of a new package (or of an organ imported again: choosing another folder moves it there); null = cancel.
    /// Not set = <see cref="Destination"/>. Called on the import's thread.
    /// </summary>
    public Func<FolderQuestion, string?>? ChooseFolder { get; init; }

    /// <summary>The folder chosen for this import (or the one of the half-made package it goes on with).</summary>
    private string? _chosen;

    /// <summary>Every folder where a package (finished or half-made) of the user may be.</summary>
    private IEnumerable<string> AllFolders => new[] { _chosen, Destination, cacheRoot }.Concat(Libraries)
        .OfType<string>().Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>The half-made package named <paramref name="fileName"/> in any organ folder (or in an old «Importazioni»), or null.</summary>
    private string? StartedPartial(string fileName) =>
        AllFolders.SelectMany(f => new[] { f, Path.Combine(f, "Importazioni") }).Select(f => Path.Combine(f, fileName)).FirstOrDefault(File.Exists);

    /// <summary>Goes on in the folder of a half-made package: the finished one goes beside it (not in an old «Importazioni»).</summary>
    private void ContinueIn(string partial)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(partial))!;
        if (string.Equals(Path.GetFileName(dir), "Importazioni", StringComparison.OrdinalIgnoreCase)) dir = Path.GetDirectoryName(dir)!;
        _chosen = dir;
    }

    /// <summary>Asks where the package goes; false = the user cancelled.</summary>
    private bool PickFolder(string organ, string? currentPackage, IEnumerable<ImportSource> sources)
    {
        if (ChooseFolder == null) return true;
        string? current = currentPackage == null ? null : Path.GetDirectoryName(Path.GetFullPath(currentPackage));
        if (ChooseFolder(new FolderQuestion(organ, current, Needed(sources))) is not { } folder) return false;
        Directory.CreateDirectory(folder);
        _chosen = folder;
        return true;
    }

    /// <summary>About the size of the package: the samples of the archives times <see cref="PackageShare"/> (0 for an organ in a folder).</summary>
    internal static long Needed(IEnumerable<ImportSource> sources) =>
        (long)(sources.Where(s => s is not FolderSource)
            .Sum(s => s.Entries.Where(e => SampleExtensions.Contains(Path.GetExtension(e.Path))).Sum(e => e.Size)) * PackageShare);

    private static bool SameFolder(string file, string folder) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(file)), Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
