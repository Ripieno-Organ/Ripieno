using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// The file window of the system (Windows, the Linux desktop, the Mac), for everything an import of organs asks: the files
/// (27 Dec 2026, user: at the first organ «ci si trova un po' spaesati da come vengono visti i file») and the folders
/// (28 Dec 2026, user: «in fase di importazione non più cartelle viste da Ripieno»: where the organs are, where the caches go).
/// Ripieno's own <see cref="TouchFilePicker"/> is for the canti, the Liturgia, the MIDI pieces and all that lives among the
/// canti, and is not a spare for this one: a system that gives no window is said as such.
/// </summary>
internal static class SystemFilePicker
{
    /// <summary>The files chosen, none when the window was left.</summary>
    public static async Task<IReadOnlyList<string>> Show(Window owner, PickRequest request, string kindsLabel, string allLabel)
    {
        try
        {
            var storage = owner.StorageProvider;
            if (!storage.CanOpen) throw new NotSupportedException(NoWindow);
            // The first time: the downloads, where a new organ is
            var start = request.Start != null ? await storage.TryGetFolderFromPathAsync(request.Start) : null;
            start ??= await storage.TryGetWellKnownFolderAsync(WellKnownFolder.Downloads);
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = request.Title, AllowMultiple = request.Mode == PickMode.OpenMany, SuggestedStartLocation = start,
                FileTypeFilter =
                [
                    new FilePickerFileType(kindsLabel) { Patterns = PatternsFor(request.Kinds, caseMatters: !OperatingSystem.IsWindows()) },
                    new FilePickerFileType(allLabel) { Patterns = ["*"] },
                ],
            });
            return files.Select(f => f.TryGetLocalPath()).OfType<string>().ToList();
        }
        catch (Exception ex)
        {
            await Refused(owner, request.Title, ex);
            return [];
        }
    }

    /// <summary>A folder chosen in the system's window, null when it was left.</summary>
    public static async Task<string?> Folder(Window owner, string title, string? startAt)
    {
        try
        {
            var storage = owner.StorageProvider;
            if (!storage.CanPickFolder) throw new NotSupportedException(NoWindow);
            var start = startAt != null ? await storage.TryGetFolderFromPathAsync(startAt) : null;
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false, SuggestedStartLocation = start });
            return folders.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault();
        }
        catch (Exception ex)
        {
            await Refused(owner, title, ex);
            return null;
        }
    }

    private static string NoWindow => L.T("questo sistema non dà la sua finestra dei file");

    private static Task Refused(Window owner, string title, Exception ex)
    {
        AudioLoadLog.AppendError("finestra dei file del sistema", ex);
        return TouchChoice.Tell(owner, title, L.F("La finestra dei file del sistema non si apre: {0}", ex.Message));
    }

    /// <summary>The patterns, in capitals too where the system tells «organo.ZIP» from «organo.zip».</summary>
    internal static IReadOnlyList<string> PatternsFor(IEnumerable<string> patterns, bool caseMatters) =>
        caseMatters ? patterns.SelectMany(p => new[] { p, p.ToUpperInvariant() }).Distinct().ToList() : patterns.ToList();
}
