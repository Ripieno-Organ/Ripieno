using System.IO;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.Player.Services;

/// <summary>
/// «Dove metto la cache?» without the drawing: which folders are offered and in what order, what each button says, when
/// the question is asked at all. Shared by the WPF and the Avalonia program (each shows the question its own way).
/// </summary>
internal static partial class PackageFolderChoice
{
    /// <summary>
    /// An organ in its own folder gets its package after its first load (12 Nov 2026, user: with more than one folder of
    /// packages, ask where): true when that question is due before loading <paramref name="organPath"/>.
    /// </summary>
    public static bool NeedsAsking(PlayerSettings settings, string organPath)
    {
        if (organPath.EndsWith(WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase) || WholeOrganPack.PackageNextTo(organPath) != null) return false;
        // A composition has no cache of its own: it reads those of its sources
        if (Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(organPath)) return false;
        if (!settings.LoadFor(organPath).WholeOrganCache || settings.PackageFolders().Count < 2) return false;
        return OrganSession.PackageOf(organPath) == null;
    }

    /// <summary>The folders to offer, in order; one only = nothing to ask.</summary>
    public static List<string> FoldersFor(PlayerSettings settings, string? current) => Order(settings.PackageFolders(), current, settings.CacheRoot);

    /// <summary>
    /// One folder only is not asked about, unless the organ does not fit on its disk (28 Dec 2026, clean Ubuntu on a small
    /// partition: the import failed as «disk full» and sent the user to the settings): then the question comes with that one
    /// folder, marked «forse non basta», and «Altra cartella…» to take another disk at once.
    /// </summary>
    internal static bool MustAsk(IReadOnlyList<string> folders, long neededBytes, Func<string, long?>? freeBytes = null) =>
        folders.Count != 1 || (neededBytes > 0 && (freeBytes ?? Ripieno.Core.Io.Disk.FreeBytes)(folders[0]) is { } free && free < neededBytes);

    public static string QuestionTitle => L.T("Dove metto la cache?");

    public static string Question(string organ, string? current, long neededBytes)
    {
        string need = neededBytes > 0 ? L.F(" Servono circa {0}.", SizeText.Of(neededBytes)) : "";
        string now = current != null ? L.T(" Se scegli un'altra cartella, la cache di prima viene spostata lì (non resta una copia).") : "";
        return L.F("«{0}»: in quale cartella degli organi salvo la cache Ripieno?", organ) + need + now + L.T(" Con «Altra cartella…» la metti su un altro disco.");
    }

    /// <summary>One answer per folder, then «Altra cartella…» (index = folders.Count) and «Annulla».</summary>
    public static string[] Answers(IReadOnlyList<string> folders, string? current, long neededBytes) =>
        folders.Select(f => Label(f, current, neededBytes)).Append(L.T("Altra cartella…")).Append(L.T("Annulla")).ToArray();

    public static string OtherFolderTitle(string organ) => L.F("Dove salvare la cache di {0}", organ);

    /// <summary>A folder chosen with «Altra cartella…» becomes an organ folder, so the package shows in the library.</summary>
    public static string KeepOther(PlayerSettings settings, string chosen)
    {
        Ripieno.Player.Views.GeneralSettings.AddOrganFolder(settings, chosen);
        return chosen;
    }

    /// <summary>The folder the organ is in now first, else the packages folder; the others after, as they are listed.</summary>
    internal static List<string> Order(IReadOnlyList<string> folders, string? current, string packagesFolder)
    {
        var list = folders.ToList();
        string first = current ?? packagesFolder;
        int at = list.FindIndex(f => Same(f, first));
        if (at > 0) { list.RemoveAt(at); list.Insert(0, first); }
        else if (at < 0 && current != null) list.Insert(0, current);
        return list;
    }

    internal static string Label(string folder, string? current, long neededBytes)
    {
        string text = folder;
        if (current != null && Same(folder, current)) text += L.T("  ·  è qui adesso");
        if (Directory.Exists(folder) && OrganImporter.FreeBytes(folder) is { } free)
        {
            text += L.F("  ·  {0} liberi", SizeText.Of(free));
            if (neededBytes > 0 && free < neededBytes) text += L.T(", forse non basta");
        }
        else if (!Directory.Exists(folder)) text += L.T("  ·  non raggiungibile");
        return text;
    }


    private static bool Same(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
}
