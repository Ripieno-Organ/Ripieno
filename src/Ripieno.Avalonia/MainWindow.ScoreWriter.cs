using Ripieno.Avalonia.Pages;
using Ripieno.Avalonia.ScoreWriter;
using Ripieno.Player;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// «Scrivi», the organ score writer (30 Nov 2026), in the frame over the console like the Liturgia: from the console's
/// button it opens on what was left there; from the Canti («Nuovo brano…») a page of its own on an empty score that saves
/// in the moment's folder and goes back to the Canti at «Fatto ›».
/// </summary>
public sealed partial class MainWindow
{
    private ScoreWriterPage? _scoreWriter, _cantiWriter;

    /// <summary>True while «Scrivi» is shown: the computer keys are its shortcuts, not an organ keyboard.</summary>
    private bool ScoreWriterShown => _overlay?.IsVisible == true && _overlayHost.Content is { } shown
        && (ReferenceEquals(shown, _scoreWriter?.View) || ReferenceEquals(shown, _cantiWriter?.View));

    /// <summary>The score being worked on (changed, not saved or closed), null = none (1 Dec 2026, user: the Partitura tab stays red, as the Canti).</summary>
    private ScoreWriterPage? OpenScoreWork => _cantiWriter is { WorkOpen: true } ? _cantiWriter : _scoreWriter is { WorkOpen: true } ? _scoreWriter : null;

    /// <summary>The score left in the editor (changed or saved, not closed): the Partitura tab and «Editor partiture» go back to it.</summary>
    private ScoreWriterPage? ScoreInEditor => OpenScoreWork ?? _cantiWriter ?? (_scoreWriter is { HasScore: true } ? _scoreWriter : null);

    /// <summary>
    /// The score's music keeps playing on the console (5 Dec 2026, user: «lasciala andare»), but not under another page that
    /// plays (Canti, Liturgia, Prove…) nor on another organ: <paramref name="shown"/> = the page coming up, null = the organ goes.
    /// </summary>
    private void StopScoreMusicUnless(global::Avalonia.Controls.Control? shown)
    {
        if (_scoreWriter is { } a && !ReferenceEquals(shown, a.View)) a.StopMusic();
        if (_cantiWriter is { } b && !ReferenceEquals(shown, b.View)) b.StopMusic();
    }

    /// <summary>Back into the editor where the work was left (the Partitura tab, «Nuova partitura…»).</summary>
    private void ReopenScoreWork(OrganSession session)
    {
        if (ScoreInEditor is not { } page) return;
        ShowOverlay(session, L.T("Editor partiture"), page.View);
    }

    /// <param name="saveFolder">From the Canti: where the new piece is saved; null = the console's own writer.</param>
    /// <param name="written">From the Canti: the music saved at «Fatto ›».</param>
    internal void ShowScoreWriter(OrganSession session, string? saveFolder = null, Func<string, Task>? written = null)
    {
        if (session.Organ == null) return;
        session.SilenceBarPiece();
        if (OpenScoreWork != null) { ReopenScoreWork(session); return; }   // never start over on a score in progress
        ScoreWriterPage page;
        if (saveFolder != null)
        {
            page = _cantiWriter = new ScoreWriterPage(session, saveFolder, async music =>
            {
                _cantiWriter = null;
                ShowCanti(session);
                if (written != null) await written(music);
            });
            page.Closed += () => { if (ReferenceEquals(_cantiWriter, page)) _cantiWriter = null; ShowConsole(session); };
            page.StartNew();
        }
        else
        {
            if (_scoreWriter == null)
            {
                var made = _scoreWriter = new ScoreWriterPage(session);
                made.Closed += () => { if (ReferenceEquals(_scoreWriter, made)) _scoreWriter = null; ShowConsole(session); };
                // «Metti nei Canti…» › «Prepara ora il canto»: the score is saved, the writer is done, the Canti set it up
                made.PrepareInCanti = (moment, music) =>
                {
                    if (ReferenceEquals(_scoreWriter, made)) _scoreWriter = null;
                    ShowCanti(session, moment, then: canti => _ = canti.TakeWritten(music));
                    return Task.CompletedTask;
                };
                // «Apri…» on a confirmed canto: the Canti open it and send its music back here as «Modifica nell'Editor partiture»
                made.OpenCanto = canto =>
                {
                    if (ReferenceEquals(_scoreWriter, made)) _scoreWriter = null;
                    ShowCanti(session, CantoLibrary.MomentOf(session.Settings, canto), then: canti => canti.EditInScoreEditor(canto));
                };
            }
            page = _scoreWriter;
        }
        ShowOverlay(session, L.T("Editor partiture"), page.View);
    }

    /// <summary>
    /// «Modifica nell'Editor partiture» of the canto editor (2 Dec 2026, user: from the Canti back into our editor):
    /// the canto's music <paramref name="file"/> opens in «Scrivi»; «Fatto ›» hands the saved file to
    /// <paramref name="back"/> and shows the Canti again, the canto still open in its editor.
    /// </summary>
    internal void ShowScoreWriterOnCanto(OrganSession session, string file, Func<string, Task<string?>> back)
    {
        if (session.Organ == null) return;
        if (OpenScoreWork != null) { ReopenScoreWork(session); return; }
        // Each save hands the music to the canto (saved with it); «Fatto ›» saves and goes back to the canto
        var page = _cantiWriter = new ScoreWriterPage(session, Path.GetDirectoryName(file), _ =>
        {
            _cantiWriter = null;
            ShowCanti(session);
            return Task.CompletedTask;
        }, forCanto: true, saved: back);
        page.Closed += () => { if (ReferenceEquals(_cantiWriter, page)) _cantiWriter = null; ShowCanti(session); };
        page.StartOn(file);
        ShowOverlay(session, L.T("Editor partiture"), page.View);
    }
}
