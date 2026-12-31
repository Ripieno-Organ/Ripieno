using System.IO;
using System.Text.Json;

namespace Ripieno.Player.Services;

/// <summary>How the organs of the home page are put in order.</summary>
public enum LibrarySort
{
    /// <summary>As before: used organs first (latest on top), then the others by name.</summary>
    Current,

    /// <summary>The latest loaded first; the never loaded ones by the date of their file, newest first.</summary>
    Recent,

    /// <summary>The order the user dragged them into.</summary>
    Manual,
}

/// <summary>
/// What the home page remembers besides the organs: the chosen order, the manual order and the organs taken off the list.
/// One small file in the settings folder, apart from the player settings.
/// </summary>
public sealed class LibraryPrefs
{
    public LibrarySort Sort { get; set; } = LibrarySort.Current;

    /// <summary>Organ paths in the order of the manual arrangement.</summary>
    public List<string> ManualOrder { get; set; } = new();

    /// <summary>Organs taken off the list by the user (their files stay where they are); loading one again brings it back.</summary>
    public List<string> Hidden { get; set; } = new();

    private static string FilePath => Path.Combine(PlayerSettings.Folder, "library.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static LibraryPrefs Load()
    {
        try
        {
            return Ripieno.Core.Io.SafeFile.Read(FilePath, text => JsonSerializer.Deserialize<LibraryPrefs>(text, Json)) ?? new LibraryPrefs();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A damaged file only loses the order: start from the defaults
            AudioLoadLog.AppendError("libreria non letta", ex);
        }
        return new LibraryPrefs();
    }

    /// <summary>Set by --confronto (19 Nov 2026): the pictures of the pages are taken beside a Ripieno in use, which owns this file.</summary>
    public static bool ReadOnly { get; set; }

    public void Save()
    {
        if (ReadOnly) return;
        try
        {
            Directory.CreateDirectory(PlayerSettings.Folder);
            Ripieno.Core.Io.SafeFile.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not being able to remember the order is not worth interrupting the music
            AudioLoadLog.AppendError("libreria non salvata", ex);
        }
    }

    /// <summary>An organ just made (a composition) goes first in the hand-made order too; saved.</summary>
    public void PutFirst(string path)
    {
        ManualOrder.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        ManualOrder.Insert(0, path);
        Save();
    }

    public bool IsHidden(string path) => Hidden.Contains(path, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the home page shows the organ file <paramref name="path"/>: a cache or a composition whenever it is on the disk, as the
    /// bin deletes them for good (30 Dec 2026: a composition made again under the name of one binned stayed hidden); a .organ unless taken off the list.
    /// </summary>
    public bool Shows(string path) => OrganRemoval.IsCache(path) || Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(path) || !IsHidden(path);

    public void Hide(string path)
    {
        if (!IsHidden(path)) Hidden.Add(path);
        ManualOrder.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
    }

    public void Unhide(string path) => Hidden.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// A new order chosen; «Manuale» starts from the order on screen (<paramref name="onScreen"/>), so nothing jumps when the
    /// user takes over. False = nothing changed. The caller saves.
    /// </summary>
    public bool ChooseSort(LibrarySort sort, IEnumerable<string> onScreen)
    {
        if (sort == Sort) return false;
        if (sort == LibrarySort.Manual) ManualOrder = onScreen.ToList();
        Sort = sort;
        return true;
    }

    /// <summary>
    /// Order by hand: the card <paramref name="moved"/> takes the place of <paramref name="target"/> in the order on screen
    /// (the others shift by one), kept as the manual order (the caller saves). Returns the new order; the same list when nothing moves.
    /// </summary>
    public List<string> Move(IReadOnlyList<string> onScreen, string moved, string target)
    {
        var order = onScreen.ToList();
        int from = order.FindIndex(p => string.Equals(p, moved, StringComparison.OrdinalIgnoreCase));
        int to = order.FindIndex(p => string.Equals(p, target, StringComparison.OrdinalIgnoreCase));
        if (from < 0 || to < 0 || from == to) return order;
        order.RemoveAt(from);
        order.Insert(to, onScreen[from]);
        ManualOrder = order;
        return order;
    }

    /// <summary>The items in the order <paramref name="sort"/> asks for.</summary>
    public static List<T> Order<T>(IEnumerable<T> items, Func<T, string> path, Func<T, string> name, Func<T, DateTime?> lastUsed,
        Func<T, DateTime> fileTime, LibrarySort sort, IReadOnlyList<string> manual)
    {
        var all = items.ToList();
        var byName = StringComparer.CurrentCultureIgnoreCase;
        List<T> Used() => all.OrderByDescending(i => lastUsed(i) ?? DateTime.MinValue).ThenBy(name, byName).ToList();
        switch (sort)
        {
            case LibrarySort.Recent:
                return all.OrderByDescending(i => lastUsed(i) is not null).ThenByDescending(i => lastUsed(i) ?? fileTime(i)).ThenBy(name, byName).ToList();
            case LibrarySort.Manual:
                // The arranged ones first in their order; new organs after them, as they were
                var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < manual.Count; i++) rank.TryAdd(manual[i], i);
                return Used().OrderBy(i => rank.GetValueOrDefault(path(i), int.MaxValue)).ToList();
            default:
                return Used();
        }
    }

    /// <summary>
    /// Forgets what the player kept about one organ: its place in the recent list, the MIDI, audio and look settings, the stored
    /// combinations and the picture of its card. The organ's own files are never touched. The caller saves the settings.
    /// </summary>
    public static void ForgetOrganSettings(PlayerSettings settings, string organPath)
    {
        settings.RecentOrgans.RemoveAll(r => string.Equals(r.Path, organPath, StringComparison.OrdinalIgnoreCase));
        settings.OrganViews.Remove(organPath);
        settings.OrganAudios.Remove(organPath);
        settings.OrganLoads.Remove(organPath);
        settings.ManualChannels.Remove(organPath);
        settings.EnclosureControllers.Remove(organPath);
        settings.ManualMidi.Remove(organPath);
        settings.EnclosureMidi.Remove(organPath);
        settings.ControlMidi.Remove(organPath);
        settings.VolumeMidi.Remove(organPath);
        settings.OneKeyboards.Remove(organPath);
        if (string.Equals(settings.StartupOrgan, organPath, StringComparison.OrdinalIgnoreCase)) settings.StartupOrgan = null;
        TryDelete(CombinationStore.FileFor(organPath));
        TryDelete(OrganPictureFiles.PathFor(organPath));
        TryDelete(OrganPictureFiles.PathFor(organPath, original: true));
    }

    internal static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file that cannot be deleted now stays: harmless
        }
    }
}
