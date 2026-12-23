using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Ripieno.Avalonia.Pages;

namespace Ripieno.Player.Services;

/// <summary>
/// «Dove metto la cache?» on Avalonia: the same folders and words as the WPF program (PackageFolderChoice.Folders.cs,
/// shared), shown as a touch box; «Altra cartella…» opens Ripieno's folder picker.
/// </summary>
internal static partial class PackageFolderChoice
{
    /// <summary>The folder chosen, or null when the user cancelled. Asked on the UI thread.</summary>
    public static async Task<string?> AskAsync(Window owner, PlayerSettings settings, string organ, string? current, long neededBytes)
    {
        var folders = FoldersFor(settings, current);
        if (folders.Count == 1) return folders[0];
        int pick = await TouchChoice.Ask(owner, QuestionTitle, Question(organ, current, neededBytes), Answers(folders, current, neededBytes));
        if (pick >= 0 && pick < folders.Count) return folders[pick];
        if (pick != folders.Count) return null;
        return await TouchFilePicker.Open(owner, new PickRequest(OtherFolderTitle(organ), PickMode.Folder, []) { Start = folders[0] }) is { } path
            ? KeepOther(settings, path) : null;
    }
}
