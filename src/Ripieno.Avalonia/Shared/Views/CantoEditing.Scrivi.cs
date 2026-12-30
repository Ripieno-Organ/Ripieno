using System.IO;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Score;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// «Modifica nell'Editor partiture» in the canto editor (2 Dec 2026, user: from the Canti back into our own score editor).
/// The canto's music goes to a work folder, «Scrivi» opens it, and at its
/// «Fatto ›» the saved MusicXML becomes the canto's music again: sections, order, stops, speed and stanzas stay.
/// </summary>
public sealed partial class CantoEditing
{
    /// <summary>The window opens «Scrivi» on a music file and calls back with the file saved there (null = no button).</summary>
    public Action<string, Func<string, Task<string?>>>? OpenInScrivi { get; set; }

    /// <summary>Where the music sent to «Scrivi» is written (emptied at every send).</summary>
    internal string ScriviFolder { get; set; } = System.IO.Path.Combine(OrganSession.WorkFolder, "Scrivi");

    /// <summary>«Scrivi» reads MusicXML only: a MIDI canto has no button.</summary>
    public bool CanOpenInScrivi => OpenInScrivi != null && !ScoreWorkFile.IsMidi(StoredExtension());

    public async Task SendToScrivi()
    {
        if (OpenInScrivi is not { } open || LoadMusicBytes() is not { } music) return;
        try
        {
            string file = ScoreWorkFile.Export(ScriviFolder, Name, music, StoredExtension());
            Session.StopHymnNow();
            open(file, TakeFromScrivi);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("canto non aperto in Scrivi", ex);
            await Tell(L.T("Editor partiture"), L.F("Non riesco ad aprire il canto nell'Editor partiture: {0}", ex.Message));
        }
    }

    /// <summary>The MusicXML saved in «Scrivi» becomes the canto's music (read first: a file Ripieno cannot play replaces nothing). Null = done, else why not: the editor says it and keeps the work.</summary>
    private async Task<string?> TakeFromScrivi(string saved)
    {
        if (LoadMusicBytes() is not { } old) return NoteHint;
        try
        {
            byte[] music = await File.ReadAllBytesAsync(saved);
            _ = MusicXmlSong.Read(music);
            int barsBefore = Bars.Count;
            if (!WriteMusic(music, CantoPackage.IsPackage(Path) ? System.IO.Path.GetExtension(saved).ToLowerInvariant() : null)) return NoteHint;
            PushUndo(old);
            Unpick();
            ShowHint(Bars.Count == barsBefore
                ? L.F("Partitura ripresa dall'Editor partiture alle {0:HH:mm}: parti e strofe restano quelle di prima.", DateTime.Now)
                : L.F("Partitura ripresa dall'Editor partiture: le battute ora sono {0} (prima {1}). Controlla che le parti del canto comincino e finiscano dove devono.", Bars.Count, barsBefore));
            return null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException or FormatException or ArgumentException)
        {
            AudioLoadLog.AppendError("partitura da Scrivi non ripresa", ex);
            return ex.Message;
        }
    }

    private Task Tell(string title, string text) => _boxes.Ask(title, text, L.T("Va bene"));

    /// <summary>The kind of the canto's music: inside a package by its entry, else by the loose file's name.</summary>
    private string StoredExtension() => CantoPackage.IsPackage(Path) ? CantoPackage.Music(Path).Extension : System.IO.Path.GetExtension(Path).ToLowerInvariant();
}
