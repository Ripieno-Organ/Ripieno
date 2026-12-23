using System.IO;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Score.Omr;
using Ripieno.Player.Engine.Score.Pdf;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>What became of an imported file: where it is now and what is left to do with it.</summary>
internal enum ImportedAs
{
    /// <summary>A .cantoRipieno copied into the moment's folder: confirmed already, the editor may open it.</summary>
    CantoCopied,
    /// <summary>A «Solo musica» MIDI or MusicXML saved as a confirmed package in the moment's folder: nothing else to do.</summary>
    PieceSaved,
    /// <summary>Music to set up and check in the canto editor, which saves the canto in the moment's folder.</summary>
    MusicToCheck,
}

/// <summary>An import's outcome: <paramref name="Path"/> = the saved canto, or the music to open in the editor.</summary>
internal sealed record ImportedScore(string Path, ImportedAs As, bool WholePiece = false, bool Read = false);

/// <summary>One step of an import: its value, or why it stopped (a title and a message to tell the organist).</summary>
internal readonly record struct ImportStep<T>(T? Value, string? FailTitle = null, string? FailMessage = null)
{
    public bool Failed => FailTitle != null;
    public static ImportStep<T> Fail(string title, string message) => new(default, title, message);
}

/// <summary>
/// The part of <see cref="ScoreImport"/> that does not draw (19 Nov 2026, Avalonia port): the files understood, the
/// work folders, the free names, the questions and every step from a file to music, shared by the WPF program and the
/// Avalonia one. Each front end only asks the questions and waits with its own boxes.
/// </summary>
internal sealed partial class ScoreImport
{
    /// <summary>Every file the import understands, for the file dialogs.</summary>
    internal const string FileFilter = "Canti, MIDI, partiture, gregoriano, PDF e scansioni (*.cantoRipieno;*.mid;*.midi;*.mxl;*.musicxml;*.gabc;*.pdf;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp)|*.cantoRipieno;*.mid;*.midi;*.mxl;*.musicxml;*.gabc;*.pdf;*.png;*.jpg;*.jpeg;*.tif;*.tiff;*.bmp";

    /// <summary>The extensions of <see cref="FileFilter"/>, for the pickers that take a list.</summary>
    internal static IReadOnlyList<string> Extensions { get; } =
        [CantoPackage.Extension, ".mid", ".midi", ".mxl", ".musicxml", ".gabc", ".pdf", ".png", ".jpg", ".jpeg", ".tif", ".tiff", ".bmp"];

    internal static bool IsImage(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".tif" or ".tiff" or ".bmp";

    /// <summary>A MIDI or MusicXML: music as it is, that a «Solo musica» piece takes without the editor.</summary>
    internal static bool IsPlainMusic(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".mid" or ".midi" or ".mxl" or ".musicxml" or ".xml";

    /// <summary>Several files chosen together are the pages of one hymn only when they are all pictures (7 Nov 2026).</summary>
    internal static bool CanTakeTogether(IReadOnlyList<string> files) => files.Count <= 1 || files.All(IsImage);

    // ------------------------------------------------------------------ the questions, the same words in both programs

    internal static (string Title, string Message) OneAtATime => (L.T("Un brano alla volta"),
        L.T("Insieme si possono scegliere solo le immagini delle pagine di uno stesso brano (foto o scansioni). Un PDF, un MIDI o un MusicXML si importano uno per volta."));

    /// <summary>The title of the file dialog, with the moment the piece goes in.</summary>
    internal static string ChooseTitle(string folder) =>
        L.F("Il brano da importare in: {0} (per più pagine scegli tutte le immagini con Ctrl)", L.T(Path.GetFileName(folder)));

    /// <summary>7 Nov 2026, user: not everything is a hymn (Bach at the Uscita): answers «Canto» = 0, «Solo musica» = 1.</summary>
    internal static (string Title, string Message, string[] Answers) KindQuestion => (L.T("Canto o solo musica?"),
        L.T("«Canto»: si segnano introduzione, strofe e ritornello e il coro canta.\n\n«Solo musica»: un brano d'organo (per esempio Bach) che si suona una volta, dalla prima all'ultima battuta."),
        [L.T("Canto"), L.T("Solo musica"), L.T("Annulla")]);

    /// <summary>The answers of the two questions on the accompaniment: hands alone = 0, hands and feet = 1, melody alone = 2; anything else leaves.</summary>
    internal static string[] AccompanyAnswers => [L.T("Armonizza per le mani sole"), L.T("Armonizza con la pedaliera"), L.T("Solo la melodia"), L.T("Annulla")];

    private static string AccompanyChoices => L.T("«Con la pedaliera»: il basso dell'armonia va su un rigo per i piedi e le mani tengono le voci di mezzo, come suona un organista.\n\n«Solo la melodia»: l'organo suona il canto a una voce. L'armonizzazione si può scrivere, riscrivere o togliere anche dopo, con «Accompagnamento…».");

    /// <summary>The organ accompaniment of a chant (14 Nov 2026; with the pedal 25 Nov): answers as <see cref="AccompanyAnswers"/>.</summary>
    internal static (string Title, string Message, string[] Answers) GabcQuestion => (L.T("Canto gregoriano"),
        L.T("Ripieno può scrivere sotto la melodia gli accordi dell'organo nel modo del canto, pochi e tenuti, come nei libri d'accompagnamento; li vedi nella partitura e puoi cambiarli.") + "\n\n" + AccompanyChoices,
        AccompanyAnswers);

    /// <summary>
    /// Asked when a canto comes as a melody alone (25 Nov 2026, user: «importare una partitura con una voce singola e
    /// chiedere di armonizzarla»; before, the accompaniment was written without asking): answers as <see cref="AccompanyAnswers"/>.
    /// </summary>
    internal static (string Title, string Message, string[] Answers) AccompanyQuestion => (L.T("Melodia sola"),
        L.T("Questo brano ha la melodia sola. Ripieno può armonizzarla: sceglie gli accordi dalla tonalità e dalla melodia, con le cadenze a fine frase, e li scrive sotto come righi dell'organo, che vedi, senti e correggi.") + "\n\n" + AccompanyChoices,
        AccompanyAnswers);

    /// <summary>True for a MusicXML that is a melody alone, not yet harmonised: <see cref="AccompanyQuestion"/> is asked.</summary>
    internal static bool IsBareMelody(string music)
    {
        if (!Engine.Midi.MusicXmlSong.IsMusicXml(music)) return false;
        try
        {
            byte[] bytes = File.ReadAllBytes(music);
            return Engine.Score.MelodyAccompaniment.IsBareMelody(bytes) && !Engine.Score.MelodyAccompaniment.HasAccompaniment(bytes);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException) { return false; }
    }

    /// <summary>A PDF that MuseScore did not write: read it as a picture? «Converti» = 0.</summary>
    internal static (string Title, string Message, string[] Answers) ScanPdfQuestion => (L.T("Questo PDF non ha note scritte come caratteri"),
        L.T("Ripieno legge direttamente i PDF esportati da MuseScore. Questo sembra una scansione o un PDF di un altro programma: posso convertirlo riconoscendo le note dall'immagine (qualche errore da controllare)."),
        [L.T("Converti"), L.T("Annulla")]);

    internal static string ReadingTitle => L.T("Conversione in corso");
    internal static string PdfPagesTitle => L.T("Preparo le pagine del PDF");
    internal static string WordsTitle => L.T("Leggo le parole");
    internal static string Leave => L.T("Annulla");
    internal static string Ok => L.T("Va bene");

    // ------------------------------------------------------------------ the steps

    /// <summary>A .cantoRipieno into <paramref name="target"/> under the next free name (never replacing one there); as it is when already there.</summary>
    internal static ImportStep<string> CopyCanto(string file, string target)
    {
        string copy = Path.Combine(target, Path.GetFileName(file));
        if (string.Equals(copy, file, StringComparison.OrdinalIgnoreCase)) return new(file);
        // An import never replaces a canto already there: the next free name (10 Nov 2026, user)
        copy = FreeName(target, Path.GetFileNameWithoutExtension(file), Path.GetExtension(file));
        try { File.Copy(file, copy, overwrite: false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ImportStep<string>.Fail(L.T("Non riesco a copiare il canto"), ex.Message); }
        return new(copy);
    }

    /// <summary>A MIDI or MusicXML organ piece as a confirmed «Solo musica» package in <paramref name="target"/>, without the editor.</summary>
    internal static ImportStep<string> SavePiece(string file, string target)
    {
        // An import never replaces a piece already there: the next free name (10 Nov 2026, user)
        string package = FreeName(target, Path.GetFileNameWithoutExtension(file), CantoPackage.Extension);
        try
        {
            var song = Engine.Midi.MusicXmlSong.LoadAny(file);
            CantoPackage.FromLooseFile(file, Canto.WholePiece(Path.GetFileName(file), new BarMap(song).Count), package);
            return new(package);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            AudioLoadLog.AppendError("brano non importato", ex);
            return ImportStep<string>.Fail(L.T("Non riesco a leggere il brano"), ex.Message);
        }
    }

    /// <summary>
    /// A Gregorian chant in GABC (GregoBase, 14 Nov 2026) written as a MusicXML score with its words in a work folder.
    /// </summary>
    internal static ImportStep<string> FromGabc(string file, bool accompany = false, bool pedal = false)
    {
        string target = Path.Combine(WorkFolder(file), Path.GetFileNameWithoutExtension(file) + ".musicxml");
        try
        {
            Engine.Score.GabcScore.Convert(file, target, accompany, pedal);
            return new(target);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            AudioLoadLog.AppendError("canto gregoriano non letto", ex);
            return ImportStep<string>.Fail(L.T("Non riesco a leggere il canto gregoriano"), ex.Message);
        }
    }

    /// <summary>
    /// A canto that came as a melody alone (the psalm of the Sunday sheet) gets its organ accompaniment written under it at
    /// once (17 Nov 2026, user: «mi devi generare l'accompagnamento»). A reading made by Ripieno is changed where it is; the
    /// organist's own file is never touched, the accompanied score is a copy in a work folder. <c>Written</c> = tell the
    /// organist (<see cref="AccompanimentWritten"/>). Anything else comes back as it is.
    /// </summary>
    internal static (string Music, bool Written) Accompanied(string music, bool ownReading, bool pedal = false)
    {
        if (!Engine.Midi.MusicXmlSong.IsMusicXml(music)) return (music, false);
        try
        {
            byte[] bytes = File.ReadAllBytes(music);
            if (!Engine.Score.MelodyAccompaniment.IsBareMelody(bytes) || Engine.Score.MelodyAccompaniment.HasAccompaniment(bytes)) return (music, false);
            byte[] written = Engine.Score.MelodyAccompaniment.Add(bytes, pedal);
            string target = ownReading ? music : Path.Combine(WorkFolder(music), Path.GetFileName(music));
            File.WriteAllBytes(target, written);
            return (target, true);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            // Without the accompaniment the canto is still good: the melody alone, as it came
            AudioLoadLog.AppendError("accompagnamento non scritto all'importazione", ex);
            return (music, false);
        }
    }

    /// <summary>A PDF read for the music MuseScore wrote in it (5 Nov 2026: notes and words as drawn, no recognition).</summary>
    internal static ImportStep<PdfScore> ReadPdf(string pdf)
    {
        try { return new(PdfScoreReader.Read(pdf)); }
        catch (Exception ex)
        {
            AudioLoadLog.AppendError("PDF non letto", ex);
            return ImportStep<PdfScore>.Fail(L.T("Non riesco a leggere il PDF"), ex.Message);
        }
    }

    /// <summary>The music of a MuseScore PDF written as MusicXML in a work folder, and what to tell the organist about it.</summary>
    internal static ImportStep<(string Music, string Title, string Message)> SavePdf(PdfScore score, string pdf)
    {
        string target = Path.Combine(WorkFolder(pdf), Path.GetFileNameWithoutExtension(pdf) + ".mxl");
        try { PdfScoreXml.Save(score, target); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("partitura dal PDF non salvata", ex);
            return ImportStep<(string, string, string)>.Fail(L.T("Non riesco a salvare la partitura"), ex.Message);
        }
        string checks = score.Warnings.Count == 0 ? L.T("Nessun dubbio: tutto letto.") : L.F("Da controllare:\n• {0}", string.Join("\n• ", score.Warnings.Distinct().Take(6)));
        return new((target, L.T("Partitura letta dal PDF"),
            L.F("{0} battute, {1} note, {2}. Ora segna le parti con «Canto…».\n\n{3}", score.MeasureLengths.Count, score.NoteCount, string.Join(", ", score.Parts.Select(p => p.Name)), checks)));
    }

    /// <summary>The pages of a scanned PDF drawn as pictures in «pdf» inside <paramref name="work"/>.</summary>
    internal static Task<IReadOnlyList<string>> DrawPdfPages(string pdf, string work, IProgress<double> progress, CancellationToken cancel) =>
        Task.Run(() => PdfPages.Render(pdf, Path.Combine(work, "pdf"), progress, cancel));

    /// <summary>The cut pages read by Ripieno's own reader (18 Nov 2026: the only reader of scans).</summary>
    internal static Task<OwnReading> ReadPages(IReadOnlyList<string> cuts, string work, string title, IProgress<double> progress, CancellationToken cancel) =>
        Task.Run(() => OwnReader.Read(cuts, Path.Combine(work, "lettore"), title, progress, cancel));

    /// <summary>A task waited for that ended badly: logged, and what to tell («La pagina non è stata convertita»...).</summary>
    internal static ImportStep<T> Outcome<T>(Task<T> task, string log, string failTitle)
    {
        if (!task.IsFaulted) return new(task.Result);
        var ex = task.Exception!.GetBaseException();
        AudioLoadLog.AppendError(log, ex);
        return ImportStep<T>.Fail(failTitle, ex.Message);
    }

    internal static ImportStep<OwnReading> ReadOutcome(Task<OwnReading> task) => Outcome(task, "lettore di Ripieno", L.T("La pagina non è stata convertita"));
    internal static ImportStep<IReadOnlyList<string>> PdfPagesOutcome(Task<IReadOnlyList<string>> task) => Outcome(task, "pagine del PDF non disegnate", L.T("Non riesco a leggere il PDF"));

    /// <summary>
    /// The reading checked and kept in its work folder as «nome.mxl», with the doubts, the pages shown beside the score in the
    /// editor (every one of them, 11 Nov 2026) and the title the page said (offered as the canto's name).
    /// </summary>
    internal static ImportStep<(string Target, OmrScoreReport Report)> SaveReading(OwnReading own, IReadOnlyList<string> cuts, string file, string work)
    {
        string target = Path.Combine(work, Path.GetFileNameWithoutExtension(file) + ".mxl");
        try
        {
            var report = OmrScoreCheck.CleanAndCheck(own.MusicXmlPath, target);
            OmrSidecar.SaveDoubts(target, report);
            OmrSidecar.SaveScans(target, cuts);
            string titleFile = Path.ChangeExtension(cuts[0], ".titolo.txt");
            string titleTarget = OmrSidecar.TitleFor(target);
            // In the reading's own folder the cut and the score share a name: the title is then already where it belongs
            if (string.Equals(Path.GetFullPath(titleFile), Path.GetFullPath(titleTarget), StringComparison.OrdinalIgnoreCase)) { }
            else if (File.Exists(titleFile)) File.Copy(titleFile, titleTarget, overwrite: true);
            else if (File.Exists(titleTarget)) File.Delete(titleTarget);
            return new((target, report));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            AudioLoadLog.AppendError("partitura dalla scansione non salvata", ex);
            return ImportStep<(string, OmrScoreReport)>.Fail(L.T("Non riesco a salvare la partitura"), ex.Message);
        }
    }

    /// <summary>
    /// What the organist is told when the reading could not read the page (<see cref="OmrScoreReport.Unreadable"/>): nothing is
    /// imported. 24 Nov 2026, user: «se ha qualità bassa evita di importare e di' che serve una qualità maggiore»; 3 Dec 2026:
    /// judged on the reading, not on the size of the picture.
    /// </summary>
    internal static (string Title, string Message) Unreadable(OmrScoreReport report) =>
        (L.T("Non riesco a leggere la scansione"),
         report.Notes == 0 || report.Measures == 0
            ? L.T("Non ho trovato note sulla pagina. Non la importo.\n\nRifai la scansione a 300 dpi, una pagina alla volta, oppure fotografa una pagina sola, vicina e dritta. Se hai il PDF originale, usa quello.")
            : L.F("Di {0} battute lette, {1} non tornano: la scansione non si legge abbastanza bene. Non la importo.\n\nRifai la scansione a 300 dpi, una pagina alla volta, oppure fotografa una pagina sola, vicina e dritta. Se hai il PDF originale, usa quello.", report.Measures, report.DoubtfulBars.Distinct().Count()));
    /// <summary>The words of a scan read from the page itself (10 Nov 2026), started on a worker.</summary>
    internal static Task<LyricRefinement?> ReadWords(OwnReading own, string target, IProgress<double> progress, CancellationToken cancel) =>
        Task.Run(() => OwnReader.ReadWords(own, target, progress, cancel));

    /// <summary>
    /// What still needs an eye after the words were read: <paramref name="task"/> null = the organist stopped it; the
    /// score keeps the words it had when the reading failed (the reason goes to the log).
    /// </summary>
    internal static List<string> WordDoubts(Task<LyricRefinement?>? task, string target)
    {
        if (task == null) return [L.T("lettura delle parole annullata: restano quelle della prima lettura, confrontale con la pagina")];
        if (task.IsFaulted)
        {
            AudioLoadLog.AppendError("parole lette dalla pagina", task.Exception!.GetBaseException());
            return [L.T("le parole non si sono potute leggere dalla pagina: sono quelle della prima lettura, confrontale con la pagina")];
        }
        if (task.Result is not { } result) return [];
        AudioLoadLog.AppendNote("parole lette dalla pagina", $"{target}: {result.SyllablesChanged} sillabe diverse dalla prima lettura, {result.SyllablesAdded} in più");
        return result.Doubts.ToList();
    }

    /// <summary>What the organist is told once a scan was read: the summary, what was mended, what to check on the page.</summary>
    internal static (string Title, string Message) ScanReport(string target, OmrScoreReport report, IReadOnlyList<string> wordDoubts)
    {
        // The stanzas as the words were read
        try { report = report with { Stanzas = Engine.Score.StanzaWords.Sung(target).Count }; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Xml.XmlException) { AudioLoadLog.AppendError("strofe della partitura letta", ex); }
        var notes = report.Doubts.Concat(wordDoubts).Distinct().Take(8).ToList();
        string checks = notes.Count == 0
            ? L.T("Le battute tornano tutte. Confronta lo stesso le parole con la pagina: la lettura ottica sbaglia qualche lettera.")
            : L.F("Da controllare sulla pagina:\n• {0}", string.Join("\n• ", notes));
        if (report.Repairs.Count > 0) checks = L.F("Sistemato da solo:\n• {0}", string.Join("\n• ", report.Repairs.Take(4))) + "\n\n" + checks;
        return (L.T("Partitura letta dalla scansione"), L.F("{0} Ora si apre il canto con la pagina a fianco.\n\n{1}", report.Summary(), checks));
    }

    // ------------------------------------------------------------------ work folders and names

    internal static readonly string WorkRoot = Path.Combine(Path.GetTempPath(), "RipienoOmr");

    /// <summary>
    /// A new folder of its own for one reading of <paramref name="source"/>. 10 Nov 2026 (user): the .mxl read from a photo or a
    /// PDF is only the music on its way into the .cantoRipieno saved in the archive, so it is written here with the page,
    /// the doubts and the title, never beside the photo; two readings of the same photo never meet. Folders older than
    /// <see cref="KeepDays"/> days are deleted each time a new reading starts.
    /// </summary>
    internal static string WorkFolder(string source)
    {
        TidyWork();
        string stem = Path.Combine(WorkRoot, $"{Path.GetFileNameWithoutExtension(source)}-{DateTime.Now:yyyyMMdd-HHmmss}");
        string folder = stem;
        for (int n = 2; Directory.Exists(folder); n++) folder = $"{stem}-{n}";
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>True when <paramref name="music"/> is a reading kept in a work folder (not the organist's own file).</summary>
    internal static bool IsWork(string music) =>
        Path.GetFullPath(music).StartsWith(Path.GetFullPath(WorkRoot) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    internal const int KeepDays = 3;

    /// <summary>The readings of before go: an unsaved one stays <see cref="KeepDays"/> days, then nothing is left of it.</summary>
    internal static void TidyWork(string? root = null)
    {
        root ??= WorkRoot;
        try
        {
            if (!Directory.Exists(root)) return;
            foreach (var dir in new DirectoryInfo(root).EnumerateDirectories())
                if (dir.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-KeepDays))
                    try { dir.Delete(true); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } // in use: next time
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>«name+extension» in <paramref name="folder"/>, else «name (2)», «name (3)»… : an import never replaces what is there.</summary>
    internal static string FreeName(string folder, string name, string extension)
    {
        for (int n = 1; ; n++)
        {
            string stem = n == 1 ? name : $"{name} ({n})";
            if (!File.Exists(Path.Combine(folder, stem + extension)) && !Directory.EnumerateFiles(folder, stem + ".*" + extension).Any())
                return Path.Combine(folder, stem + extension);
        }
    }
}
