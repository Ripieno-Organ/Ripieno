using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Ripieno.Player;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// A score brought into the moment's folder of the «Canti» page, on Avalonia (the WPF ScoreImport and the import part of
/// CantiPage): the file chosen (several pictures = the pages of one hymn), «Canto o solo musica?», a Gregorian chant
/// written as a score, a MuseScore PDF read directly, a scan or a scanned PDF cut on <see cref="ScanCropperPage"/> and read
/// by Ripieno's own reader with a percentage and «Annulla», the words read by PaddleOCR, a melody alone accompanied.
/// Every step and every word is the shared ScoreImport.Steps.cs; this only asks and waits with the Avalonia boxes.
/// </summary>
internal static class ScoreImportFlow
{
    /// <summary>
    /// Imports a piece into <paramref name="targetFolder"/> (the moment's folder, or its subfolder, chosen by the caller).
    /// Returns the path to go on with, null when the organist gave up or something stopped it (and was told why):
    /// <list type="bullet">
    /// <item>a .cantoRipieno inside <paramref name="targetFolder"/>: already saved (a canto copied under a free name, or a
    /// «Solo musica» MIDI/MusicXML saved as a confirmed piece);</item>
    /// <item>any other file: the music to set up in the canto editor, which saves the canto in <paramref name="targetFolder"/>
    /// (a reading lives in a work folder in %TEMP%\RipienoOmr with its pages, doubts and title beside it; a «Solo musica»
    /// reading has its whole-piece canto beside it as «nome.canto», which the editor takes).</item>
    /// </list>
    /// </summary>
    /// <param name="owner">The window the boxes and the scan page stand over.</param>
    /// <param name="targetFolder">Where the confirmed canto goes.</param>
    /// <param name="file">A file already chosen (one of «Da sistemare»); null = the organist chooses it now.</param>
    /// <param name="settings">Where the last folder of the file picker is remembered (the session's settings); null = not remembered.</param>
    public static async Task<string?> Run(Window owner, string targetFolder, string? file = null, PlayerSettings? settings = null)
    {
        IReadOnlyList<string> pages = [];
        if (file == null)
        {
            if (await Choose(owner, targetFolder, settings) is not { Count: > 0 } chosen) return null;
            if (!ScoreImport.CanTakeTogether(chosen))
            {
                await TouchChoice.Tell(owner, ScoreImport.OneAtATime.Title, ScoreImport.OneAtATime.Message);
                return null;
            }
            if (chosen.Count > 1) pages = chosen;
            file = chosen[0];
        }
        return (await Bring(owner, file, pages, targetFolder))?.Path;
    }

    /// <summary>Ripieno's picker, several pictures allowed; the files chosen (local paths).</summary>
    private static async Task<IReadOnlyList<string>?> Choose(Window owner, string targetFolder, PlayerSettings? settings)
    {
        string? last = settings?.MidiFolder is { Length: > 0 } f && Directory.Exists(f) ? f : null;
        var paths = await TouchFilePicker.Show(owner, new PickRequest(ScoreImport.ChooseTitle(targetFolder), PickMode.OpenMany, ScoreImport.Extensions)
            { Root = settings != null ? CantoLibrary.Root(settings) : null, Start = last, AllInArchive = true });
        if (paths is not { Count: > 0 }) return null;
        if (settings != null)
        {
            settings.MidiFolder = Path.GetDirectoryName(paths[0]);
            settings.Save();
        }
        return paths;
    }

    /// <summary>The steps of an import, as the WPF ScoreImport.Bring takes them (the same shared steps and words).</summary>
    internal static async Task<ImportedScore?> Bring(Window owner, string file, IReadOnlyList<string> pages, string target)
    {
        if (CantoPackage.IsPackage(file))
            return await Told(owner, ScoreImport.CopyCanto(file, target)) is { } copy ? new ImportedScore(copy, ImportedAs.CantoCopied) : null;
        var (kindTitle, kindMessage, kindAnswers) = ScoreImport.KindQuestion;
        int kind = await TouchChoice.Ask(owner, kindTitle, kindMessage, kindAnswers);
        if (kind is not (0 or 1)) return null;
        // A Gregorian chant (.gabc, 14 Nov 2026) becomes a MusicXML score with its words first, then goes on like one
        if (Ripieno.Player.Engine.Score.GabcScore.IsGabc(file))
        {
            var (title, message, answers) = ScoreImport.GabcQuestion;
            int accompany = await TouchChoice.Ask(owner, title, message, answers);
            if (accompany is not (0 or 1 or 2)) return null;
            if (await Told(owner, ScoreImport.FromGabc(file, accompany != 2, pedal: accompany == 1)) is not { } chant) return null;
            file = chant;
        }
        if (kind == 1 && ScoreImport.IsPlainMusic(file))
            return await Told(owner, ScoreImport.SavePiece(file, target)) is { } piece ? new ImportedScore(piece, ImportedAs.PieceSaved) : null;
        var (music, read) = pages.Count > 1 ? (await FromScan(owner, pages.OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase).ToList()), true) : await Music(owner, file);
        if (music == null) return null;
        if (kind == 0)
        {
            // A canto with the melody alone: asked whether to harmonise it, for the hands or with the feet too (an organ
            // piece is played as written)
            if (ScoreImport.IsBareMelody(music))
            {
                var (title, message, answers) = ScoreImport.AccompanyQuestion;
                int accompany = await TouchChoice.Ask(owner, title, message, answers);
                if (accompany is not (0 or 1 or 2)) return null;
                if (accompany != 2) music = ScoreImport.Accompanied(music, ownReading: read, pedal: accompany == 1).Music;
            }
        }
        else if (ScoreImport.IsWork(music)) WholePieceBeside(music);
        return new ImportedScore(music, ImportedAs.MusicToCheck, WholePiece: kind == 1, Read: read);
    }

    /// <summary>
    /// A «Solo musica» reading carries its canto beside it: everything once (what the WPF editor's WholePiece does), so the
    /// one path <see cref="Run"/> gives is enough to open it as an organ piece.
    /// </summary>
    private static void WholePieceBeside(string music)
    {
        try
        {
            var song = Ripieno.Player.Engine.Midi.MusicXmlSong.LoadAny(music);
            File.WriteAllText(Canto.PathFor(music), Canto.WholePiece(Path.GetFileName(music), new BarMap(song).Count).ToJson());
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            AudioLoadLog.AppendError("brano intero non segnato sulla lettura", ex);
        }
    }

    /// <summary>The music for <paramref name="file"/>: a chant, a PDF or a scan read (Read = true), anything else as it is.</summary>
    private static async Task<(string? Music, bool Read)> Music(Window owner, string file)
    {
        string? music;
        if (Ripieno.Player.Engine.Score.GabcScore.IsGabc(file)) music = await Told(owner, ScoreImport.FromGabc(file));
        else if (file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) music = await FromPdf(owner, file);
        else if (ScoreImport.IsImage(file)) music = await FromScan(owner, [file]);
        else return (file, false);
        return (music, music != null);
    }

    /// <summary>A step's value; when it stopped, the organist is told why and null comes back.</summary>
    private static async Task<T?> Told<T>(Window owner, ImportStep<T> step)
    {
        if (step.Failed) await TouchChoice.Tell(owner, step.FailTitle!, step.FailMessage ?? "");
        return step.Value;
    }

    /// <summary>
    /// A PDF exported by MuseScore read into MusicXML (5 Nov 2026); a PDF with no music font is offered to the scan reader.
    /// </summary>
    private static async Task<string?> FromPdf(Window owner, string pdf)
    {
        if (await Told(owner, ScoreImport.ReadPdf(pdf)) is not { } score) return null;
        if (!score.HasMusic)
        {
            var (question, why, answers) = ScoreImport.ScanPdfQuestion;
            return await TouchChoice.Ask(owner, question, why, answers) == 0 ? await FromScan(owner, [pdf]) : null;
        }
        var (target, title, message) = await Told(owner, ScoreImport.SavePdf(score, pdf));
        if (target == null) return null;
        await TouchChoice.Tell(owner, title, message);
        return target;
    }

    /// <summary>
    /// Scanned pages (one picture, several pictures of one hymn, or a scanned PDF drawn page by page) cut on the scan page,
    /// read by Ripieno's own reader, checked, their words read: the .mxl in its work folder, or null.
    /// </summary>
    private static async Task<string?> FromScan(Window owner, IReadOnlyList<string> pages)
    {
        string file = pages[0];
        string work = ScoreImport.WorkFolder(file);
        IReadOnlyList<string> images = pages;
        if (pages.Count == 1 && file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            if (await Waited(owner, ScoreImport.PdfPagesTitle, (progress, cancel) => ScoreImport.DrawPdfPages(file, work, progress, cancel)) is not { } drawing) return null;
            if (await Told(owner, ScoreImport.PdfPagesOutcome(drawing)) is not { } drawn) return null;
            images = drawn;
        }
        if (await ScanCropperPage.AskPages(owner, images, work, Path.GetFileName(file)) is not { Count: > 0 } cuts) return null;
        if (await Waited(owner, ScoreImport.ReadingTitle, (progress, cancel) => ScoreImport.ReadPages(cuts, work, Path.GetFileNameWithoutExtension(file), progress, cancel)) is not { } reading) return null;
        if (await Told(owner, ScoreImport.ReadOutcome(reading)) is not { } own) return null;
        var (target, report) = await Told(owner, ScoreImport.SaveReading(own, cuts, file, work));
        if (target == null) return null;
        if (report.Unreadable)
        {
            var (badTitle, badMessage) = ScoreImport.Unreadable(report);
            await TouchChoice.Tell(owner, badTitle, badMessage);
            return null;
        }
        var words = await Waited(owner, ScoreImport.WordsTitle, (progress, cancel) => ScoreImport.ReadWords(own, target, progress, cancel));
        var (title, message) = ScoreImport.ScanReport(target, report, ScoreImport.WordDoubts(words, target));
        await TouchChoice.Tell(owner, title, message);
        return target;
    }

    /// <summary>
    /// A long step waited for with its percentage (10 Nov 2026, user: the reading is waited for; the only way out is «Annulla»,
    /// which stops the work). The task once it ended, well or badly; null when the organist stopped it.
    /// </summary>
    internal static async Task<Task<T>?> Waited<T>(Window owner, string title, Func<IProgress<double>, CancellationToken, Task<T>> start)
    {
        double fraction = 0;
        using var cancel = new CancellationTokenSource();
        var task = start(new Progress<double>(p => fraction = p), cancel.Token);
        await TouchChoice.Wait(owner, title, () => fraction, task, ScoreImport.Leave);
        if (task.IsCompleted) return task;
        cancel.Cancel();
        // The work stops at its next check; it is not waited for longer than that, and never on the interface thread
        await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(10)));
        _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        return null;
    }
}
