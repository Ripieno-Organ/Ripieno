using System.IO;
using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// What the «Canti» page reads (one source for the WPF and the Avalonia page): the moments in the order of the Mass, the
/// moments read from the tags inside the cantos with their counts, confirmed cantos apart from the files to set up, «Cerca», the bin.
/// </summary>
public sealed class CantiFoldersTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "RipienoCantiFolders-" + Guid.NewGuid().ToString("N"));
    private readonly string _comunione;

    public CantiFoldersTests()
    {
        _comunione = Path.Combine(_root, "Comunione");
        Directory.CreateDirectory(Path.Combine(_comunione, "Speciali", "Notte"));
        Directory.CreateDirectory(Path.Combine(_root, "Ingresso"));
        Directory.CreateDirectory(Path.Combine(_root, "_Cestino"));
        Directory.CreateDirectory(Path.Combine(_root, "Zeta"));
        File.WriteAllText(Path.Combine(_comunione, "Pange lingua.cantoRipieno"), "");
        File.WriteAllText(Path.Combine(_comunione, "Pange lingua.mxl"), "");            // packaged already: not to set up
        File.WriteAllText(Path.Combine(_comunione, "Ubi caritas.mid"), "");
        File.WriteAllText(Path.Combine(_comunione, "Ubi caritas.mxl"), "");               // the .mxl wins over the .mid
        File.WriteAllText(Path.Combine(_comunione, "Speciali", "Adeste.cantoRipieno"), "");
        File.WriteAllText(Path.Combine(_comunione, "Speciali", "Notte", "Alma Redemptoris.pdf"), "");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void ArchiveForClimbsOutOfAMomentAndItsSubfolders()
    {
        // 18 Dec 2026: «Canti\Ingresso\Avvento» was saved as the archive and got the moment folders made inside it
        string canti = Path.Combine(_root, "Canti");
        Assert.Equal(canti, CantoLibrary.ArchiveFor(canti));
        Assert.Equal(canti, CantoLibrary.ArchiveFor(Path.Combine(canti, "Ingresso")));
        Assert.Equal(canti, CantoLibrary.ArchiveFor(Path.Combine(canti, "Ingresso", "Avvento") + "\\"));
        Assert.Equal(canti, CantoLibrary.ArchiveFor(Path.Combine(canti, "Comunione", "Speciali", "Notte")));
    }

    [Fact]
    public void TheMomentsOfTheCatalogueWithTheirCountsThenTheArchivesOwnThenThoseWithout()
    {
        var settings = new PlayerSettings { SongsFolder = _root };
        Package(_root, "Ave Maria", c => c.SetMoments(["Rosario", "Comunione"]));        // a name the catalogue does not know
        Package(_root, "Senza niente");
        var moments = CantiFolders.Moments(CantoLibrary.All(settings), _root, null);
        var names = moments.Select(m => m.Name).ToList();
        Assert.True(names.IndexOf("Ingresso") < names.IndexOf("Comunione"));              // the order of the Mass
        Assert.Equal(["Rosario", CantiFolders.NoMoment], names[^2..]);                    // then the archive's own, last «Senza momento»
        Assert.DoesNotContain("Zeta", names);                                             // a folder is no moment any more
        Assert.Equal(3, moments.First(m => m.Name == "Comunione").Count);                 // Pange lingua, Adeste, Ave Maria
        Assert.Equal(0, moments.First(m => m.Name == "Ingresso").Count);
        Assert.Equal(1, moments[^1].Count);
        // A celebration shows its own moments only, in the order of its rite
        var sunday = CantiFolders.Moments(CantoLibrary.All(settings), _root, Ripieno.Player.Engine.Liturgy.Celebrations.All[0].Name);
        Assert.Equal(Ripieno.Player.Engine.Liturgy.Celebrations.All[0].Moments.Distinct(), sunday.Select(m => m.Name));
    }

    [Fact]
    public void AMomentShowsItsCantosWhereverTheyLieThenTheFilesToSetUp()
    {
        var settings = new PlayerSettings { SongsFolder = _root };
        Package(_root, "Mira il tuo popolo", c => { c.SetMoments(["Canto mariano", "Comunione"]); c.Season = "Maggio"; });
        File.WriteAllText(Path.Combine(_root, "Sciolto.mid"), "");
        var all = CantoLibrary.All(settings);
        var listing = CantiFolders.ListFor(all, _root, "Comunione");
        Assert.Equal([("", "Pange lingua"), ("Maggio", "Mira il tuo popolo"), ("Speciali", "Adeste")], listing.Confirmed.Select(c => (c.Group, c.Title)));
        // The files still lying in the moment's old folder, at any depth; the one in the archive's folder is not of this moment
        Assert.Equal(["Ubi caritas.mxl", "Alma Redemptoris.pdf"], listing.Loose.Select(l => Path.GetFileName(l.Path)));
        Assert.Equal("MXL", listing.Loose[0].Kind);

        var none = CantiFolders.ListFor(all, _root, CantiFolders.NoMoment);
        Assert.Empty(none.Confirmed);
        Assert.Equal(["Sciolto.mid"], none.Loose.Select(l => Path.GetFileName(l.Path)));   // the top folder only
        Assert.True(CantiFolders.ListFor(all, _root, "Kyrie").Empty);
        Assert.True(CantiFolders.NeedsTidy(all));                                          // cantos still lie in folders
    }

    [Fact]
    public void AConfirmedCantoGoesBackToSetUpKeepingEverythingAndIsConfirmedAgain()
    {
        // 21 Dec 2026, user: «l'opzione che riporta il canto da confermato a invece da confermare perché c'è qualcosa da rivedere»
        var settings = new PlayerSettings { SongsFolder = _root };
        string path = Package(_root, "Nome dolcissimo", c => { c.SetMoments(["Comunione", "Canto mariano"]); c.Labels = ["Maria"]; });
        Assert.Null(CantoLibrary.SetToFix(path, true));
        var listing = CantiFolders.ListFor(CantoLibrary.All(settings), _root, "Comunione");
        Assert.DoesNotContain(listing.Confirmed, c => c.Title == "Nome dolcissimo");
        var back = listing.Loose[0];                                           // first among what is still to set up
        Assert.Equal(("Nome dolcissimo", true, true), (back.Title, back.Confirmed, back.ToFix));
        var tags = Ripieno.Player.Engine.Liturgy.CantoPackage.TagsOf(path);
        Assert.Equal(["Comunione", "Canto mariano"], tags.Moments);            // nothing set up is lost
        Assert.Equal(["Maria", Ripieno.Player.Engine.Liturgy.PieceCard.ToFixLabel], tags.Card!.Labels);
        Assert.DoesNotContain(CantoLibrary.For(settings, "Comunione"), c => c.Path == path);   // 24 Dec 2026: the Liturgia picks only confirmed cantos

        Assert.Null(CantoLibrary.SetToFix(path, false));
        Assert.Contains(CantoLibrary.For(settings, "Comunione"), c => c.Path == path);
        listing = CantiFolders.ListFor(CantoLibrary.All(settings), _root, "Comunione");
        Assert.Contains(listing.Confirmed, c => c.Title == "Nome dolcissimo" && !c.ToFix);
        Assert.Equal(["Maria"], Ripieno.Player.Engine.Liturgy.CantoPackage.TagsOf(path).Card!.Labels);
    }

    [Fact]
    public void WhatIsNotConfirmedIsListedTogetherWhateverItsMoment()
    {
        // 30 Dec 2026, user: «serve anche una sezione non approvati ovunque siano impostati come momento»
        var settings = new PlayerSettings { SongsFolder = _root };
        Package(_root, "Confermato senza momento");
        foreach (var (title, moments) in new[] { ("Nome dolcissimo", new[] { "Comunione", "Canto mariano" }), ("Rimandato", []) })
            Assert.Null(CantoLibrary.SetToFix(Package(_root, title, c => c.SetMoments(moments)), true));
        File.WriteAllText(Path.Combine(_root, "Sciolto.mid"), "");
        File.WriteAllText(Path.Combine(_root, "_Cestino", "Buttato.mid"), "");
        var all = CantoLibrary.All(settings);
        var loose = CantiFolders.AllLooseFiles(all, _root);
        var list = CantiFolders.ToFix(all, _root, loose);
        string none = CantiFolders.MomentTitle(CantiFolders.NoMoment);
        Assert.Equal(
        [
            ("Comunione", "Ubi caritas"), ("Comunione, Canto mariano", "Nome dolcissimo"),
            (Path.Combine("Comunione", "Speciali", "Notte"), "Alma Redemptoris"), (none, "Rimandato"), (none, "Sciolto"),
        ], list.Select(p => (p.Group, p.Title)).OrderBy(p => p.Group == none).ThenBy(p => p.Title == "Alma Redemptoris").ToList());
        Assert.True(File.Exists(Path.Combine(_comunione, "Pange lingua.mxl")));              // the walk only reads
        // «Senza momento» keeps the confirmed ones that say none
        Assert.Equal(["Confermato senza momento"], CantiFolders.ListFor(all, _root, CantiFolders.NoMoment).Confirmed.Select(c => c.Title));
        // no moment of the lists, so no picker shows it as one
        Assert.DoesNotContain(CantiFolders.ToFixEverywhere, CantiFolders.Moments(all, _root, null).Select(m => m.Name));
    }

    [Fact]
    public void CercaLooksInEveryFieldAndEveryListReadsTheSameText()
    {
        // 19 Dec 2026, user: «le ricerche siano fatte … su tutti i campi», «unico punto ssot dove canti prove liturgia e apertura midi attingono»
        var settings = new PlayerSettings { SongsFolder = _root };
        string bach = Package(_root, "Bach, Ach Gott und Herr BWV 693", c => { c.MusicOnly = true; c.SetMoments(["Uscita"]); });
        Package(_root, "Mira il tuo popolo", c => { c.SetMoments(["Canto mariano"]); c.Labels = ["processione"]; });
        var all = CantoLibrary.All(settings);

        var found = Assert.Single(CantiFolders.Found(all, ["kirnberger"]));               // the collection, read off the BWV number
        Assert.Equal(bach, found.Path);
        Assert.Equal("Corale · Corali Kirnberger", found.Detail);
        Assert.Equal(bach, Assert.Single(CantiFolders.Found(all, ["corale", "bach"])).Path);
        Assert.Equal("Mira il tuo popolo", Assert.Single(CantiFolders.Found(all, ["mariano"])).Title);      // the moment
        Assert.Equal("Mira il tuo popolo", Assert.Single(CantiFolders.Found(all, ["process"])).Title);      // a label
        Assert.Empty(CantiFolders.Found(all, ["buxtehude"]));

        // «Scegli canto…» of the Liturgia and of Prove, and the file picker of «Suona MIDI»: the same words
        var words = PieceSearch.Words("kirnberger");
        var uscita = Assert.Single(CantoLibrary.For(settings, "Uscita"));
        Assert.True(PieceSearch.Matches(uscita.SearchText, words));
        Assert.Equal("Bach", uscita.Group);                                               // an organ piece under its composer
        Assert.Contains(CantoLibrary.Whole(settings)!, e => e.Path == bach && PieceSearch.Matches(e.SearchText, words));
        Assert.True(PieceSearch.Matches(CantoLibrary.SearchTextOf(bach), words));
        Assert.Equal("Ubi caritas", CantoLibrary.SearchTextOf(Path.Combine(_comunione, "Ubi caritas.mid")));   // any other file: its name
    }

    [Fact]
    public void RemovedPiecesGoToTheBinWithTheFilesBesideThemNeverOverwritten()
    {
        var settings = new PlayerSettings { SongsFolder = _root };
        File.WriteAllText(Path.Combine(_root, "_Cestino", "Ubi caritas.mid"), "older");
        Assert.Null(CantiFolders.Remove(settings, Path.Combine(_comunione, "Ubi caritas.mxl")));
        Assert.False(File.Exists(Path.Combine(_comunione, "Ubi caritas.mid")));
        // One number for the piece and what goes with it (19 Dec 2026): the files of one piece stay together in the bin
        Assert.True(File.Exists(Path.Combine(_root, "_Cestino", "Ubi caritas (2).mxl")));
        Assert.True(File.Exists(Path.Combine(_root, "_Cestino", "Ubi caritas (2).mid")));
        Assert.Equal("older", File.ReadAllText(Path.Combine(_root, "_Cestino", "Ubi caritas.mid")));
    }

    [Fact]
    public void AnotherPieceWhoseNameOnlyStartsTheSameIsNotAFileOfTheCanto()
    {
        File.WriteAllText(Path.Combine(_comunione, "Pange lingua.22.pdf"), "");           // another piece
        File.WriteAllText(Path.Combine(_comunione, "Pange lingua.pdf"), "");              // its printed score
        File.WriteAllText(Path.Combine(_comunione, "Pange lingua.scansione.png"), "");    // its scanned page
        var files = CantoLibrary.FilesOf(Path.Combine(_comunione, "Pange lingua.cantoRipieno")).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(["Pange lingua.cantoRipieno", "Pange lingua.mxl", "Pange lingua.pdf", "Pange lingua.scansione.png"], files);
    }

    [Fact]
    public void ARenamedCantoIsFoundByItsOldNameAndAPieceSaysItsOwnMoment()
    {
        var settings = new PlayerSettings { SongsFolder = _root };
        string old = Path.Combine(_comunione, "scan_0012.cantoRipieno"), named = Path.Combine(_comunione, "Speciali", "Adeste.cantoRipieno");
        Assert.Null(CantoLibrary.Find(settings, Path.GetFileName(old)));
        Assert.True(CantoLibrary.NoteRename(settings, old, named));
        Assert.Equal(named, CantoLibrary.Find(settings, "SCAN_0012.cantoRipieno"));        // the repertoire's old name
        Assert.False(CantoLibrary.NoteRename(settings, named, named));

        // Opened from «Cerca» while another moment is shown: the moment is the one of its own folder
        Assert.Equal("Comunione", CantoLibrary.MomentOf(settings, named));
        Assert.Null(CantoLibrary.MomentOf(settings, Path.Combine(Path.GetTempPath(), "fuori.mid")));
        Assert.DoesNotContain("_Cestino", CantoLibrary.Groups(_root));                     // one rule for the folders shown
    }

    [Fact]
    public void ThePiecePickerShowsTheArchiveByMomentsFromTheSameTags()
    {
        // 20 Dec 2026, user: «prima avevo le cartelle e andavo in quelli di uscita, ora come faccio a capirlo?»
        string uscita = Package(_root, "Toccata", c => c.SetMoments(["Uscita"]));
        string loose = Package(_root, "Senza niente");
        var picker = new PieceFolders(_root, [".cantoRipieno", ".mid"], byMoments: true);
        var folders = picker.FoldersOf(_root).ToList();
        var names = folders.Select(f => f.Name).ToList();
        Assert.True(names.IndexOf("Comunione") < names.IndexOf("Uscita"));                // the order of the Mass
        Assert.Equal(CantiFolders.MomentTitle(CantiFolders.NoMoment), names[^1]);          // «Senza momento» last
        Assert.DoesNotContain("Ingresso", names);                                         // nothing tagged with it: not shown
        Assert.DoesNotContain("Zeta", names);                                             // real folders are not walked
        Assert.Empty(picker.PiecesOf(_root));                                             // every piece is under its moment
        string place = folders.First(f => f.Name == "Uscita").Path;
        Assert.Equal([uscita], picker.PiecesOf(place));
        Assert.Equal((1, false), picker.Count(place));
        Assert.Equal(_root, picker.Up(place).Target);
        Assert.EndsWith("Uscita", picker.Breadcrumb(place));
        Assert.Equal([loose], picker.PiecesOf(folders[^1].Path));
        Assert.Equal("Uscita", picker.WhereText(uscita));
        // Saving or choosing a folder still walks the real folders
        Assert.Contains("Zeta", new PieceFolders(_root, [".cantoRipieno"]).FoldersOf(_root).Select(f => f.Name));
    }

    [Fact]
    public void TheIndexIsKnownWithoutTheNetworkAndFollowsTheArchive()
    {
        // 20 Dec 2026, user: the Canti page on the server archive opened slowly since the tags
        string gone = Package(_root, "Da togliere", c => c.SetMoments(["Uscita"]));
        string kept = Package(_root, "Resta", c => c.SetMoments(["Uscita"]));
        Package(Path.Combine(_root, "_Cestino"), "Buttato", c => c.SetMoments(["Uscita"]));
        var first = CantoLibrary.All(_root);
        Assert.DoesNotContain(first, c => c.Title == "Buttato");
        var known = CantoLibrary.Known(_root);
        Assert.NotNull(known);
        Assert.True(CantoLibrary.SameIndex(first, known));                                 // what the page shows at once
        Assert.Null(CantoLibrary.Known(Path.Combine(_root, "Altrove")));                  // nothing read there yet

        File.Delete(gone);
        Assert.Null(CantoLibrary.SetMoments(new PlayerSettings { SongsFolder = _root }, kept, ["Ingresso"]));
        var second = CantoLibrary.All(_root);
        Assert.DoesNotContain(second, c => c.Path == gone);                               // forgotten once it is not there
        Assert.Equal(["Ingresso"], second.Single(c => c.Path == kept).Moments);           // a changed package is read again
        Assert.False(CantoLibrary.SameIndex(first, second));
        Assert.True(CantoLibrary.SameIndex(second, CantoLibrary.Known(_root)!));
    }

    [Fact]
    public void TheSeasonChosenInTheMomentsBoxIsWrittenAndListed()
    {
        // 20 Dec 2026, user: «come faccio a inserirlo nell'Avvento» (no writer of the season until then)
        var settings = new PlayerSettings { SongsFolder = _root };
        string canto = Package(_root, "Innalzate nei cieli", c => c.SetMoments(["Ingresso"]));
        Assert.Null(CantoLibrary.SetMoments(settings, canto, ["Ingresso"], "Avvento"));
        Assert.Equal("Avvento", CantoLibrary.All(_root).Single(c => c.Path == canto).Group);
        Assert.Null(CantoLibrary.SetMoments(settings, canto, ["Ingresso", "Comunione"]));     // moments alone keep the season
        Assert.Equal("Avvento", CantoLibrary.SeasonOf(settings, canto));
        Assert.Null(CantoLibrary.SetMoments(settings, canto, ["Ingresso"], null));            // «Tutto l'anno»
        Assert.Equal("", CantoLibrary.SeasonOf(settings, canto));
    }

    [Fact]
    public void TheIndexFileGivesBackWhatWasRead()
    {
        var card = new Ripieno.Player.Engine.Liturgy.PieceCard("J. S. Bach", "Corale", "Orgelbüchlein", "BWV 599", ["Avvento"]);
        var when = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc).AddTicks(7);
        var json = CantoLibrary.IndexToJson(
        [
            new(@"\\server\Canti\Nun komm.cantoRipieno", (when, new Ripieno.Player.Engine.Liturgy.CantoPackage.Tags(["Uscita"], [], null, true, card))),
            new(@"\\server\Canti\Mira.cantoRipieno", (when, new Ripieno.Player.Engine.Liturgy.CantoPackage.Tags(["Canto mariano", "Comunione"], ["Offertorio"], "Maggio"))),
        ]);
        var back = CantoLibrary.IndexFromJson(json);
        var bach = back[@"\\SERVER\canti\nun komm.cantoRipieno"];                            // paths without case, as Windows
        Assert.Equal(when, bach.Written);
        Assert.Equal(["Uscita"], bach.Tags.Moments);
        Assert.True(bach.Tags.MusicOnly);
        Assert.Equal(card.Words, bach.Tags.Card!.Words);
        var mira = back[@"\\server\Canti\Mira.cantoRipieno"].Tags;
        Assert.Equal(["Canto mariano", "Comunione"], mira.Moments);
        Assert.Equal(["Offertorio"], mira.AlsoFor);
        Assert.Equal("Maggio", mira.Season);
        Assert.Null(mira.Card);
        Assert.Empty(CantoLibrary.IndexFromJson("""{"Format":999,"Packages":{}}"""));        // another format: read again
    }

    private static string Package(string folder, string name, Action<Ripieno.Player.Engine.Liturgy.Canto>? tags = null)
    {
        var canto = new Ripieno.Player.Engine.Liturgy.Canto { Round = [] };
        tags?.Invoke(canto);
        string path = Path.Combine(folder, name + ".cantoRipieno");
        Ripieno.Player.Engine.Liturgy.CantoPackage.Save(path, [1, 2, 3], ".mid", canto);
        return path;
    }

    [Fact]
    public void TheTagsInsideTheCantoSayItsMomentsAndTheFolderOnlyWhenItHasNone()
    {
        // 19 Dec 2026, user: «unica cartella canti con il tag all'interno del canto del momento»
        var settings = new PlayerSettings { SongsFolder = _root };
        string old = Package(Path.Combine(_comunione, "Speciali"), "Vecchio", c => c.AlsoFor = ["Offertorio"]);
        string flat = Package(_root, "Mira il tuo popolo", c => { c.SetMoments(["Canto mariano", "Comunione"]); c.Season = "Maggio"; });
        string moved = Package(Path.Combine(_root, "Ingresso"), "Spostato", c => c.SetMoments(["Offertorio"]));
        string binned = Package(Path.Combine(_root, "_Cestino"), "Buttato", c => c.SetMoments(["Comunione"]));

        Assert.Equal(["Comunione", "Offertorio"], CantoLibrary.MomentsOf(settings, old));
        Assert.Equal("Speciali", CantoLibrary.SeasonOf(settings, old));
        Assert.Equal(["Canto mariano", "Comunione"], CantoLibrary.MomentsOf(settings, flat));
        Assert.Equal("Canto mariano", CantoLibrary.MomentOf(settings, flat));
        Assert.Equal("Maggio", CantoLibrary.SeasonOf(settings, flat));
        Assert.Equal(["Offertorio"], CantoLibrary.MomentsOf(settings, moved));             // the tag, not the folder it still lies in

        var comunione = CantoLibrary.For(settings, "Comunione");
        Assert.Equal([("", "Pange lingua", null), ("Maggio", "Mira il tuo popolo", null), ("Speciali", "Adeste", null), ("Speciali", "Vecchio", null)],
            comunione.Select(c => (c.Group, c.Title, c.From)));
        Assert.DoesNotContain(comunione, c => c.Path == binned);
        Assert.Equal([("", "Spostato", null), ("Speciali", "Vecchio", "Comunione")], CantoLibrary.For(settings, "Offertorio").Select(c => (c.Group, c.Title, c.From)));
        Assert.Empty(CantoLibrary.For(settings, "Ingresso"));
    }

    [Fact]
    public void ATaggedCantoMovedToAnotherMomentFolderTakesThatMomentAsItsTag()
    {
        // Until the archive is one folder «Sposta…» still moves between moments: the tag is the truth, so it follows
        var settings = new PlayerSettings { SongsFolder = _root };
        static void Confirmed(Ripieno.Player.Engine.Liturgy.Canto c) =>
            c.Sections.Add(new Ripieno.Player.Engine.Liturgy.CantoSection { Name = "Strofa", FromBar = 1, ToBar = 2 });
        string tagged = Package(_comunione, "Con i tag", c => { Confirmed(c); c.SetMoments(["Comunione", "Canto mariano"]); });
        string plain = Package(_comunione, "Senza tag", c => { Confirmed(c); c.AlsoFor = ["Canto mariano"]; });

        tagged = CantoLibrary.Move(tagged, Path.Combine(_root, "Ingresso"));
        plain = CantoLibrary.Move(plain, Path.Combine(_root, "Ingresso"));
        Assert.Equal(["Ingresso", "Canto mariano"], CantoLibrary.MomentsOf(settings, tagged));
        Assert.Equal(["Ingresso", "Canto mariano"], CantoLibrary.MomentsOf(settings, plain));
        Assert.Empty(Ripieno.Player.Engine.Liturgy.CantoPackage.TagsOf(plain).Moments);      // a canto of before the tags is left as it is

        // Within the same moment (a season folder) nothing is rewritten
        tagged = CantoLibrary.Move(tagged, Path.Combine(_root, "Ingresso", "Avvento"));
        Assert.Equal(["Ingresso", "Canto mariano"], CantoLibrary.MomentsOf(settings, tagged));
    }

    [Fact]
    public void WritingTheMomentsEmptiesAnchePerAndACantoOfBeforeKeepsReading()
    {
        var canto = new Ripieno.Player.Engine.Liturgy.Canto { AlsoFor = ["Comunione"] };
        canto.SetMoments(["Offertorio", "offertorio", " ", "Comunione"]);
        Assert.Equal(["Offertorio", "Comunione"], canto.Moments);
        Assert.Empty(canto.AlsoFor);
        var read = Ripieno.Player.Engine.Liturgy.Canto.FromJson("""{ "File": "x", "Moments": null }""")!;
        Assert.Empty(read.Moments);
        Assert.Null(read.Season);
    }

    [Fact]
    public void MomentsAreReadDownEachColumnAndTheColumnsLeaveTheCantosTheirRoom()
    {
        Assert.Equal(1, CantiFolders.MomentColumns(15, 1280));
        Assert.Equal(3, CantiFolders.MomentColumns(43, 1920));
        Assert.Equal(3, CantiFolders.MomentColumns(43, double.NaN));
        Assert.Equal(1, CantiFolders.MomentColumns(43, 1080));   // upright screen: one column, the cantos keep «Momenti…» and the bin
        Assert.Equal(2, CantiFolders.MomentColumns(43, 1280));
        int rows = CantiFolders.MomentRows(43, 3);
        Assert.Equal(15, rows);
        Assert.Equal(1 * 3 + 0, CantiFolders.MomentCell(1, rows, 3));   // the second moment under the first
        Assert.Equal(0 * 3 + 1, CantiFolders.MomentCell(15, rows, 3));  // the sixteenth at the top of the second column
    }

    [Fact]
    public void ANewCantoGoesInTheArchivesOneFolderAndAFileAlreadyInsideIsConfirmedBesideItself()
    {
        string inside = Path.Combine(_comunione, "Speciali", "Notte", "Alma Redemptoris.pdf");
        Assert.Equal(Path.Combine(_comunione, "Speciali", "Notte"), CantiFolders.TargetFor(inside, _root));
        Assert.Equal(_root, CantiFolders.TargetFor(@"C:\altrove\x.mid", _root));
        Assert.Equal(_root, CantiFolders.TargetFor(null, _root));
    }

    [Fact]
    public void MomentiWritesTheTagsAtOnceWithTheMainMomentFirst()
    {
        var settings = new PlayerSettings { SongsFolder = _root };
        string canto = Package(_comunione, "Vecchio");                                     // a canto of before the tags: Comunione by its folder
        Assert.Null(CantoLibrary.SetMoments(settings, canto, ["Ingresso", "Comunione"]));
        Assert.Equal(["Comunione", "Ingresso"], CantoLibrary.MomentsOf(settings, canto));
        Assert.Null(CantoLibrary.SetMoments(settings, canto, ["Ingresso"]));
        Assert.Equal(["Ingresso"], CantoLibrary.MomentsOf(settings, canto));               // the tag, not the folder it still lies in
    }
}
