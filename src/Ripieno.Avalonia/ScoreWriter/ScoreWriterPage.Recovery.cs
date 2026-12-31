using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.ScoreWriter.IO;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// The score not saved yet copied by itself a few seconds after each change, and offered again when Ripieno ended before it
/// was saved (30 Dec 2026). <see cref="ScoreCopies"/> = owner of the copies; the user's file is written by «Salva» alone.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    private static readonly TimeSpan CopyAfter = TimeSpan.FromSeconds(5), CopyAfterLetGo = TimeSpan.FromMinutes(1);
    private readonly ScoreCopy _copy = new();
    private DispatcherTimer? _copyTimer;
    private string? _canto;   // the canto whose music this is, by its name

    /// <summary>After every change of the score or of its being saved (<see cref="UpdateChrome"/>).</summary>
    private void FollowCopy()
    {
        if (_ed.Dirty) CopyIn(CopyAfter);
        else
        {
            _copyTimer?.Stop();
            _copy.Drop();
        }
    }

    private void CopyIn(TimeSpan wait)
    {
        if (ScoreCopies.Folder == null || _copyTimer is { IsEnabled: true }) return;
        if (_copyTimer == null)
        {
            _copyTimer = new DispatcherTimer();
            _copyTimer.Tick += (_, _) => { _copyTimer.Stop(); if (_ed.Dirty) _ = CopyNow(); };
        }
        _copyTimer.Interval = wait;
        _copyTimer.Start();
    }

    internal Task CopyNow() => _copy.Keep(MusicXmlWriter.Build(_ed.Score), _ed.Score.Title, ForCanto ? null : _ed.FilePath, _canto);

    /// <summary>
    /// «Non salvare»: the copy goes too. The page may stay after all (the next question answered «Annulla»): it is copied
    /// again then, later than Ripieno takes to close.
    /// </summary>
    private void LetGo()
    {
        _copyTimer?.Stop();
        _copy.Drop();
        CopyIn(CopyAfterLetGo);
    }

    /// <summary>The scores left unsaved, offered one by one before «Nuova partitura / Apri». True = one is on the page.</summary>
    private async Task<bool> OfferLeft()
    {
        foreach (var kept in ScoreCopies.Left())
        {
            string what = kept.Canto is { } canto
                ? L.F("Ripieno si è chiuso prima che salvassi la musica del canto «{0}». Ho la copia delle {1:HH:mm} del {1:d}.\n\nPer rimetterla nel canto aprilo nei Canti e scegli «Modifica nell'Editor partiture». Qui si apre come partitura a parte.", canto, kept.Saved)
                : L.F("Ripieno si è chiuso prima che salvassi «{0}». Ho la copia delle {1:HH:mm} del {1:d}: il tuo file, se c'era, è rimasto com'era.", kept.Title, kept.Saved);
            int answer = await TouchChoice.Ask(Owner, L.T("Partitura non salvata"), what,
                kept.Canto == null ? L.T("Riprendi la partitura") : L.T("Aprila come partitura a parte"), L.T("Buttala via"), L.T("Non ora"));
            if (answer == 0 && await Resume(kept, kept.Canto == null && File.Exists(kept.File) ? kept.File : null)) return true;
            if (answer == 1) await ThrowAway(kept);
        }
        return false;
    }

    private async Task ThrowAway(KeptScore kept)
    {
        if (await TouchChoice.Confirm(Owner, L.T("Partitura non salvata"), L.F("Butto via la copia di «{0}»? Non si può riavere.", kept.Title), L.T("Buttala via"), L.T("Annulla")))
            ScoreCopies.Delete(kept);
    }

    /// <summary>The canto just opened had changes that were never saved: put back on the page, if the user wants them.</summary>
    private async Task OfferLeftOfCanto()
    {
        if (ScoreCopies.Left().FirstOrDefault(k => k.Canto != null && string.Equals(k.Canto, _canto, StringComparison.OrdinalIgnoreCase)) is not { } kept) return;
        int answer = await TouchChoice.Ask(Owner, L.T("Partitura non salvata"),
            L.F("Ripieno si è chiuso prima che salvassi la musica di questo canto. Ho la copia delle {0:HH:mm} del {0:d}: la riprendo al posto di quella che vedi? Il canto cambia solo quando salvi.", kept.Saved),
            L.T("Riprendi la partitura"), L.T("Buttala via"), L.T("Non ora"));
        if (answer == 0) await Resume(kept, _ed.FilePath);
        else if (answer == 1) await ThrowAway(kept);
    }

    /// <param name="file">The file «Salva» writes; null = it asks where.</param>
    internal async Task<bool> Resume(KeptScore kept, string? file)
    {
        try
        {
            _ed.Load(MusicXmlReader.Load(ScoreCopies.MusicOf(kept)), file);
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            await TouchChoice.Tell(Owner, L.T("Impossibile aprire il file"), ex.Message);
            return false;
        }
        _copy.Adopt(kept);
        _ed.Dirty = true;
        UpdateChrome();
        FirstBarChosen();
        return true;
    }
}
