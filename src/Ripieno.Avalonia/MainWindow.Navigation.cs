using Ripieno.Avalonia.Pages;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// The one door of the organ's pages (5 Dec 2026, user: «la navigazione ssot, unico posto per non fare confusione»):
/// every button that opens Canti, Liturgia, Prove, the Editor partiture or a score to read asks <see cref="MayOpen"/>,
/// which asks the rules of <see cref="PageDoors"/> and carries out the answer. No page checks the others by itself.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>A canto is open in the Canti editor (21 Nov 2026, user: «Canti» stays red until the work is saved or closed).</summary>
    private bool CantoWorkOpen => _canti is { EditorOpen: true };

    /// <summary>The work that holds the organist to a page (the Canti's editor counts as the Canti's work).</summary>
    private OpenWork CurrentWork =>
        _cantiWriter is { } writer ? (writer.WorkOpen ? OpenWork.CantiScore : OpenWork.CantiScoreSaved)
        : CantoWorkOpen ? OpenWork.Canto
        : _scoreWriter is { WorkOpen: true } ? OpenWork.Score
        : _rehearsal is { HasCanto: true } ? OpenWork.Rehearsal
        : OpenWork.None;

    /// <summary>
    /// True when the page <paramref name="to"/> may open now. Otherwise the answer is carried out here: the editor
    /// reopened where the work was left, the Liturgia's music stopped after asking, or a refusal that offers to go to
    /// the page holding the organist.
    /// </summary>
    private async Task<bool> MayOpen(OrganSession session, Door to)
    {
        if (session.Organ == null) return false;
        var answer = PageDoors.Decide(new DoorState(CurrentWork, session.StandPieceStarted, session.HymnOrigin, session.StandHasPiece, session.BarMusicPlaying), to);
        switch (answer.Verdict)
        {
            case Verdict.Open:
                LastSession.Note(page: to.ToString());
                if (answer.DropEditor && _cantiWriter is { } saved)
                {
                    saved.StopMusic();
                    _cantiWriter = null;
                }
                return true;
            case Verdict.ResumeEditor:
                ReopenScoreWork(session);
                return false;
            default:
                if (answer.GoTo is not { } goTo) await TouchChoice.Tell(this, answer.Title, answer.Text);
                else if (await TouchChoice.Ask(this, answer.Title, answer.Text, PageDoors.RefuseAnswers(goTo)) == 0) GoTo(session, goTo);
                return false;
        }
    }

    /// <summary>«Vai a …» of a refusal: the page that holds the organist, through its own button.</summary>
    private void GoTo(OrganSession session, Door door)
    {
        switch (door)
        {
            case Door.Canti: OpenCanti(session); break;
            case Door.Liturgy: ShowLiturgy(session); break;
            case Door.Rehearsal: ShowRehearsal(session); break;
            case Door.Editor: OpenScrivi(session); break;
            default: ShowConsole(session); break;
        }
    }
}
