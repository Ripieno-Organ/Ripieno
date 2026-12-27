using Avalonia.Controls;
using Avalonia.VisualTree;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// The pages of video 08, «Canti»: «Adeste fideles» (tools/video/adeste, put in «Scaricati» by video.ps1) really read from its
/// PDF, set up in the canto editor, saved, chosen in the Liturgia. Its being heard is a film (make_film.py, «clip»).
/// </summary>
internal static partial class Shots
{
    /// <summary>Titles of the public domain for the archive seen in the video, with their moments and season (only the names are seen).</summary>
    private static readonly (string Title, string[] Moments, string? Season)[] VideoCantos =
    [
        ("Christus vincit", ["Ingresso", "Finale"], null), ("Iubilate Deo", ["Ingresso"], null), ("Laudate Dominum", ["Ingresso", "Finale"], null),
        ("Veni Creator Spiritus", ["Ingresso"], "Pentecoste"), ("Puer natus in Bethlehem", ["Ingresso"], "Natale"), ("Rorate caeli", ["Ingresso"], "Avvento"),
        ("Adoro te devote", ["Comunione"], null), ("Ave verum corpus", ["Comunione"], null), ("Ubi caritas", ["Offertorio", "Comunione"], null),
        ("Panis angelicus", ["Comunione"], null), ("Iesu dulcis memoria", ["Comunione"], null), ("Attende Domine", ["Offertorio"], "Quaresima"),
        ("Salve Regina", ["Canto mariano"], null), ("Ave maris stella", ["Canto mariano"], null), ("Regina caeli", ["Canto mariano"], "Pasqua"),
    ];

    private static async Task CantiVideoPages(string root, string downloads, PlayerSettings settings, int width, int height, Func<string, Control, int, Task> draw)
    {
        const string title = "Adeste fideles", moment = "Ingresso", season = "Natale";
        string pdf = Path.Combine(downloads, title + ".pdf"), archive = Path.Combine(root, L.Pick("Canti", "Songs"));
        if (Directory.Exists(archive)) Directory.Delete(archive, true);   // this folder is only ever made here, a few lines below
        Directory.CreateDirectory(archive);
        settings.SongsFolder = archive;
        settings.MidiFolder = downloads;
        using var session = new OrganSession(touchUserFiles: false, settings);

        // The steps of ScoreImportFlow for a PDF without notes as characters: its page drawn, read by Ripieno's reader, then the words
        string work = Path.Combine(Path.GetTempPath(), "RipienoScatti", "VideoCanti", L.Pick("it", "en"));
        if (Directory.Exists(work)) Directory.Delete(work, true);   // only ever made here
        Directory.CreateDirectory(work);
        var quiet = new Progress<double>();
        var pages = await ScoreImport.DrawPdfPages(pdf, work, quiet, default);
        var own = await ScoreImport.ReadPages(pages, work, title, quiet, default);
        var (music, report) = ScoreImport.SaveReading(own, pages, pdf, work).Value;
        if (report.Unreadable) throw new InvalidDataException("Il PDF del video non si legge");
        var words = ScoreImport.ReadWords(own, music, quiet, default);
        await words;
        var (readTitle, readMessage) = ScoreImport.ScanReport(music, report, ScoreImport.WordDoubts(words, music));
        Console.WriteLine(readMessage);
        foreach (var (name, moments, when) in VideoCantos)
        {
            var other = new Canto { Season = when };
            other.SetMoments(moments);
            CantoPackage.FromLooseFile(music, other, Path.Combine(archive, name + CantoPackage.Extension));
        }

        Control Page(string? search = null)
        {
            var page = new CantiPage(session, () => { });
            page.Show(moment);
            var host = new PageHost(page.View);
            if (search != null)
                host.AttachedToVisualTree += (_, _) => global::Avalonia.Threading.DispatcherTimer.RunOnce(() =>
                    host.GetVisualDescendants().OfType<TextBox>().First(b => b.IsEffectivelyVisible && b.Bounds.Width > 200).Text = search, TimeSpan.FromMilliseconds(1500));
            return host;
        }
        Control Box(Control box) => new Grid { Children = { Page(), TouchBox.Layer(box) } };

        await draw("pagina", Page(), 3000);
        await draw("cerca", Page("ave"), 3500);
        var request = new PickRequest(ScoreImport.ChooseTitle(archive), PickMode.OpenMany, ScoreImport.Extensions) { Root = archive, Start = downloads, AllInArchive = true };
        await draw("scelta file", Box(TouchFilePicker.Create(request, new PieceFolders(archive, request.Kinds), downloads, _ => { }, null, width * 0.9, height * 0.9)), 2500);
        var (kindTitle, kindMessage, kindAnswers) = ScoreImport.KindQuestion;
        await draw("canto o musica", Box(TouchChoice.AskContent(kindTitle, kindMessage, kindAnswers, _ => { })), 2500);
        var (scanTitle, scanMessage, scanAnswers) = ScoreImport.ScanPdfQuestion;
        await draw("converti", Box(TouchChoice.AskContent(scanTitle, scanMessage, scanAnswers, _ => { })), 2500);
        await draw("riquadro", new ScanCropperPage(null, pages, work, Path.GetFileName(pdf), ScanCropperPage.FirstPage(pages[0])!, _ => { }).View, 1000);
        var (waiting, progress) = TouchChoice.WaitContent(ScoreImport.ReadingTitle, ScoreImport.Leave, () => { });
        progress(0.62);
        await draw("lettura", Box(waiting), 2500);
        await draw("letto", Box(TouchChoice.AskContent(readTitle, readMessage, [L.T("Va bene")], _ => { })), 2500);

        CantoEditorPage Editor(string tab, bool marked = true)
        {
            var page = new CantoEditorPage(session, new RepertoireItem { Moment = moment, Path = music, Verses = 3 }, archive, () => { });
            if (marked) MarkAdeste(page.Editing);
            page.ShowTab(tab);
            return page;
        }
        await draw("editor bozza", new PageHost(Editor("Parti", marked: false).View), 1500);
        await draw("editor", new PageHost(Editor("Parti").View), 1500);
        await draw("editor note", new PageHost(Editor("Note").View), 1500);
        await draw("editor parole", new PageHost(Editor("Parole").View), 1500);
        var ready = Editor("Parti");
        await draw("momenti", new Grid { Children = { new PageHost(ready.View), TouchBox.Layer(CantoMomentsBox.Content(title, [moment, "Finale"], season, _ => { })) } }, 1000);
        var saving = Editor("Parti");
        saving.Editing.Canto.SetMoments([moment, "Finale"]);
        saving.Editing.Canto.Season = season;
        // (without a stanza «Salva» would ask, in a window on the user's screen)
        if (saving.Editing.Canto.Sections.All(s => s.Kind != CantoSectionKind.Strofa)) throw new InvalidDataException("Il canto del video non ha strofe");
        if (!await saving.Editing.Save()) throw new InvalidOperationException("Il canto del video non si salva");
        await draw("salvato", new PageHost(saving.View), 1000);
        await draw("confermato", Page(), 3000);
        await draw("liturgia", new Grid { Children = { new PageHost(new LiturgyPage(session, LiturgyShots.Buttons(), Celebrations.NewRepertoire(L.T("Natale (giorno)"), Celebrations.Find("Natale (giorno)") ?? Celebrations.All[0])).View),
            TouchBox.Layer(CantoPickerBox.Create(moment, CantoLibrary.For(settings, moment), null, "Natale (giorno)", canOpenCanti: true, _ => { }, settings)) } }, 1000);

        // What is heard at the end is filmed («clip» of canti.json): the canto really tried in its editor, the first stanza alone
        CantoPackage.Change(Path.Combine(archive, title + CantoPackage.Extension), canto => canto.SkipStanzas = [2, 3]);
    }

    /// <summary>The stanza, then the refrain from «Venite adoremus», the last beat of bar 13 as Ripieno counts them (the upbeat is bar 1).</summary>
    private static void MarkAdeste(CantoEditing editing)
    {
        var (canto, bars) = (editing.Canto, editing.Bars);
        canto.Sections.Clear();
        CantoEdit.Mark(canto, bars, 1, 13, CantoSectionKind.Strofa);
        CantoEdit.Mark(canto, bars, 14, bars.Count, CantoSectionKind.Ritornello);
        CantoEdit.ShiftStart(canto, bars, canto.Sections.Single(s => s.Kind == CantoSectionKind.Ritornello), -1);
        editing.SetRefrainFirst(false);   // sung after each stanza, not before the first
    }
}
