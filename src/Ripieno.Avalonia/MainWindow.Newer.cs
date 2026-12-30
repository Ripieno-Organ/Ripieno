using Ripieno.Avalonia.Pages;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

public sealed partial class MainWindow
{
    /// <summary>
    /// A newer Ripieno was opened while this one runs (Linux; <see cref="SingleInstance"/> hears it, <see cref="LinuxLauncher"/>
    /// has already moved the icons): change over now, or at the next start. A score being written is saved first, as when leaving.
    /// </summary>
    internal async Task OfferNewer()
    {
        if (_filming || _askingExit || LinuxLauncher.Pointed is not { Version: { } version, File: { } file } || !System.IO.File.Exists(file)) return;
        _askingExit = true;
        try
        {
            if (!await TouchChoice.Confirm(this, LinuxLauncher.NewerTitle, LinuxLauncher.NewerText(version), WorkFolderChoice.RestartNow, OrganImportFlow.Later)) return;
            await RestartAsync(file);
        }
        finally { _askingExit = false; }
    }

    /// <summary>
    /// Every work not saved asked for before Ripieno closes, the ONE list: the scores being written
    /// (<see cref="ScoreWriter.ScoreWriterPage.CanLeave"/>) and the canto open in the Canti. False = the user stays.
    /// </summary>
    private async Task<bool> MayLeaveWork()
    {
        foreach (var writer in new[] { _cantiWriter, _scoreWriter })
            if (writer is { WorkOpen: true } && !await writer.CanLeave()) return false;
        if (_canti != null && !await _canti.CanLeave()) return false;
        // The files of a recording still being made behind («Nascondi»): waited for
        if (_session?.Recording.Making is { IsCompleted: false } making)
            await TouchChoice.WhileBusy(this, Ripieno.Player.Services.RecordingSession.MakingTitle, _ => making.Wait());
        return true;
    }

    /// <summary>
    /// Ripieno started again (a language, the work folder, a newer file): what is not saved is asked first (30 Dec 2026: from
    /// the settings it closed at once, a score being written lost with it).
    /// </summary>
    internal async Task RestartAsync(string? file = null)
    {
        try
        {
            if (await MayLeaveWork()) SingleInstance.Restart(file);
        }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("riavvio", ex);
            await TouchChoice.Tell(this, L.T("Non riesco a riavviare Ripieno"), ex.Message);
        }
    }
}
