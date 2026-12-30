using System.IO;
using System.Text.Json;
using Ripieno.Core.Io;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The review of every function of 30 Dec 2026: what the user made is never lost, one test for each way it was.</summary>
[Collection("Repertori")]
public sealed class NothingLostTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "RipienoNothingLost-" + Guid.NewGuid().ToString("N"));
    private readonly string _repertoires = RepertoireStore.Folder;

    public NothingLostTests()
    {
        Directory.CreateDirectory(_dir);
        RepertoireStore.Folder = In("Repertori");
    }

    public void Dispose()
    {
        RepertoireStore.Folder = _repertoires;
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string In(params string[] parts) => Path.Combine([_dir, .. parts]);

    private string Write(string text, params string[] parts)
    {
        string path = In(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    // ------------------------------------------------------------------ files of data

    [Fact]
    public void A_file_that_could_not_be_read_is_kept_aside_before_it_is_written_over()
    {
        string file = Write("{ rotto", "memorie.json");
        Assert.ThrowsAny<JsonException>(() => SafeFile.Read(file, text => JsonSerializer.Deserialize<int[]>(text)));
        SafeFile.WriteAllText(file, "[1]");
        Assert.Equal([1], SafeFile.Read(file, text => JsonSerializer.Deserialize<int[]>(text)));
        Assert.Equal("{ rotto", File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "*.rotto"))));
        SafeFile.WriteAllText(file, "[2]");                       // read well since: nothing more to keep
        Assert.Single(Directory.GetFiles(_dir, "*.rotto"));
        Assert.Null(SafeFile.Read(In("non c'è.json"), text => text));
    }

    [Fact]
    public void A_file_held_by_another_program_is_waited_for_and_never_replaced_blind()
    {
        if (!OperatingSystem.IsWindows()) return;   // elsewhere an open file can be read
        string file = Write("buono", "settings.json");
        var held = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None);
        var freed = Task.Run(async () => { await Task.Delay(400); held.Dispose(); });
        Assert.Equal("buono", SafeFile.Read(file, text => text));   // a moment, and it is read
        freed.Wait();
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => SafeFile.Read(file, text => text));
            Assert.ThrowsAny<IOException>(() => SafeFile.WriteAllText(file, "vuoto"));
        }
        SafeFile.WriteAllText(file, "nuovo");
        Assert.Equal("buono", File.ReadAllText(Assert.Single(Directory.GetFiles(_dir, "*.rotto"))));
    }

    // ------------------------------------------------------------------ the work folder moved

    [Fact]
    public void Memories_voicing_and_a_composition_s_look_follow_the_work_folder()
    {
        // (a name with an accent and an apostrophe: the settings write them as ò and ')
        string old = In("Nicolò D'Angelo", "Ripieno"), now = In("disco", "lavoro"), settings = In("impostazioni"), choice = Path.Combine(settings, "cartella-lavoro.txt");
        string organ = Write("organo", "Nicolò D'Angelo", "Ripieno", "Aperti", "Azzio", "Azzio.organ");
        var c = new OrganComposition { Name = "Mia" };
        string composition = Path.Combine(old, "Composizioni", "Mia" + OrganComposition.Extension);
        Directory.CreateDirectory(Path.GetDirectoryName(composition)!);
        c.Write(composition);
        string mine = CompositionBuilder.OrganPathOf(composition, c, old);
        foreach (string opened in new[] { organ, mine })
        {
            SafeFileIn(CombinationStore.FileIn(Path.Combine(settings, "Combinations"), opened), "memorie di " + Path.GetFileName(opened));
            SafeFileIn(CombinationStore.FileIn(Path.Combine(settings, "Intonazione"), opened), "intonazione di " + Path.GetFileName(opened));
        }
        string saved = Write(JsonSerializer.Serialize(new Dictionary<string, string> { [organ] = "tema A", [mine] = "tema M" }), "impostazioni", "settings.json");

        Assert.Null(WorkFolderChoice.Change(now, old, [], choice, old));
        Assert.True(WorkFolderChoice.FinishMove(now, choice, settings));

        string organNow = Path.Combine(now, "Aperti", "Azzio", "Azzio.organ");
        string mineNow = CompositionBuilder.OrganPathOf(Path.Combine(now, "Composizioni", "Mia" + OrganComposition.Extension), c, now);
        var keys = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(saved))!;
        Assert.Equal(("tema A", "tema M"), (keys.GetValueOrDefault(organNow), keys.GetValueOrDefault(mineNow)));
        foreach (string opened in new[] { organNow, mineNow })
        {
            Assert.Equal("memorie di " + Path.GetFileName(opened), File.ReadAllText(CombinationStore.FileIn(Path.Combine(settings, "Combinations"), opened)));
            Assert.Equal("intonazione di " + Path.GetFileName(opened), File.ReadAllText(CombinationStore.FileIn(Path.Combine(settings, "Intonazione"), opened)));
        }
        Assert.Equal("Mia", OrganComposition.Read(Path.Combine(now, "Composizioni", "Mia" + OrganComposition.Extension)).Name);
        Assert.False(Directory.Exists(Path.Combine(old, "Composizioni")));
    }

    private static void SafeFileIn(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        SafeFile.WriteAllText(path, text);
    }

    [Fact]
    public void A_move_that_stops_half_way_loses_nothing_and_a_second_choice_forgets_no_folder()
    {
        if (!OperatingSystem.IsWindows()) return;   // a file held open cannot be made elsewhere
        string a = In("A"), b = In("B"), c = In("C"), settings = In("impostazioni"), choice = Path.Combine(settings, "cartella-lavoro.txt");
        string mine = Write("{\"Name\":\"Mia\"}", "A", "Composizioni", "Mia" + OrganComposition.Extension);
        string big = Write("campioni", "A", "Aperti", "Grande", "misure.bin");
        Assert.Null(WorkFolderChoice.Change(b, a, [], choice, a));
        using (File.Open(big, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.False(WorkFolderChoice.FinishMove(b, choice, settings));
        Assert.True(File.Exists(mine) && File.Exists(big));                                 // nothing deleted before all is copied
        Assert.Empty(Directory.GetFiles(b, "*.tmp", SearchOption.AllDirectories));
        Assert.Null(WorkFolderChoice.Change(c, b, [], choice, a));                          // another disk, the first move still to be done
        Assert.True(WorkFolderChoice.FinishMove(c, choice, settings));
        Assert.True(File.Exists(Path.Combine(c, "Composizioni", "Mia" + OrganComposition.Extension)));
        Assert.Equal("campioni", File.ReadAllText(Path.Combine(c, "Aperti", "Grande", "misure.bin")));
        Assert.False(File.Exists(mine));
    }

    // ------------------------------------------------------------------ settings

    [Fact]
    public void The_loading_choices_of_an_organ_opened_from_a_cache_are_really_forgotten()
    {
        string cache = Write("", "Azzio" + WholeOrganPack.Extension), organ = Write("", "Aperti", "Azzio", "Azzio.organ");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(organ)!, WholeOrganPack.MarkerName), cache + "|1");
        var settings = new PlayerSettings();
        settings.KeepLoad(organ, new OrganLoad());
        Assert.True(settings.LoadFor(cache).Chosen);
        OrganReset.Keep(settings, organ, new ResetGroups(Load: true));
        Assert.False(settings.LoadFor(cache).Chosen);
    }

    // ------------------------------------------------------------------ repertoires

    private static OrganSession Session() => TestSupport.Session(new OrganController(TestSupport.TestOrgan(), new TestSupport.Silent()));

    [Fact]
    public void A_repertoire_is_never_put_in_the_place_of_another()
    {
        var ready = Repertoire.New("Natale");
        ready.Items[0].Path = "Adeste.cantoRipieno";
        Assert.True(RepertoireStore.Save(ready));
        RepertoireStore.Save(Repertoire.New("Domenica"));
        var stand = new OrganistStand(Session());
        Assert.NotNull(OrganistStand.TakenMessage(" natale "));
        Assert.Null(stand.Create("natale", Celebrations.All[0]));
        stand.Open("Domenica");
        Assert.Null(stand.Rename("Natale"));
        Assert.Equal("Adeste.cantoRipieno", RepertoireStore.Load("Natale")!.Items[0].Path);
        Assert.Equal(["Domenica", "Natale"], RepertoireStore.Names());
        // its own name in other capitals, and a free one, are taken
        Assert.Null(OrganistStand.TakenMessage("DOMENICA", except: "Domenica"));
        Assert.Equal("DOMENICA", stand.Rename("DOMENICA"));
        Assert.Equal("Pasqua", stand.Rename("Pasqua"));
        Assert.Equal(["Natale", "Pasqua"], RepertoireStore.Names());
    }

    [Fact]
    public void A_repertoire_that_cannot_be_read_is_said_and_left_as_it_is()
    {
        string file = Write("{ tagliato", "Repertori", "Domenica.json");
        var stand = new OrganistStand(Session());
        stand.Open("Domenica");
        Assert.NotNull(stand.UnreadMessage);
        stand.Repertoire.Items[0].Path = "Altro.cantoRipieno";
        stand.Save();
        Assert.Equal("{ tagliato", File.ReadAllText(file));
        RepertoireStore.Save(Repertoire.New("Buono"));
        stand.Open("Buono");
        Assert.Null(stand.UnreadMessage);
    }

    [Fact]
    public void A_canto_waiting_on_the_stand_goes_with_its_organ()
    {
        string file = In("Salmo.musicxml");
        File.WriteAllBytes(file, TestSupport.Satb());
        var session = Session();
        session.LoadHymn(file, 1, false, null, 1, answers: true);
        Assert.NotNull(session.Hymn);
        session.RememberHymnStops(["1:Principale 8"]);
        Assert.Equal(["1:Principale 8"], session.HymnSavedStops);
        session.Unload();
        Assert.Null(session.Hymn);
        Assert.False(session.StandPieceStarted);
    }

    [Fact]
    public void The_title_of_a_canto_written_on_Windows_is_read_everywhere() =>
        Assert.Equal("Santo", new RepertoireItem { Path = @"C:\Canti\Comunione\Santo.cantoRipieno" }.Title);

    // ------------------------------------------------------------------ cantos

    [Fact]
    public void A_user_or_a_parish_folder_named_like_a_moment_is_no_moment()
    {
        string canti = In("Gloria", "Documenti", "Ripieno", "Canti");
        Assert.Equal(canti, CantoLibrary.ArchiveFor(canti));
        Assert.Equal(canti, CantoLibrary.ArchiveFor(Path.Combine(canti, "Ingresso", "Avvento")));
        Assert.Equal(In("Natale", "Canti"), CantoLibrary.ArchiveFor(In("Natale", "Canti")));
    }

    private string Package(string folder, string name, params string[] moments)
    {
        string music = In(Guid.NewGuid().ToString("N") + ".musicxml");
        File.WriteAllBytes(music, TestSupport.Satb());
        Directory.CreateDirectory(folder);
        var canto = new Canto { Round = [] };
        canto.SetMoments(moments);
        return CantoPackage.FromLooseFile(music, canto, Path.Combine(folder, name + CantoPackage.Extension));
    }

    [Fact]
    public void A_renamed_canto_is_found_and_never_its_namesake_in_the_bin()
    {
        string root = In("Canti"), thrown = Package(Path.Combine(root, "_Cestino"), "Santo"), renamed = Package(root, "Santo (Gen Verde)");
        var settings = new PlayerSettings { SongsFolder = root };
        Assert.Null(CantoLibrary.Find(settings, Path.GetFileName(thrown)));
        CantoLibrary.NoteRename(settings, Path.Combine(root, "Santo" + CantoPackage.Extension), renamed);
        Assert.Equal(renamed, CantoLibrary.Find(settings, "Santo" + CantoPackage.Extension));
    }

    [Fact]
    public void A_canto_that_could_not_be_opened_once_keeps_its_moments()
    {
        if (!OperatingSystem.IsWindows()) return;   // a file held open cannot be made elsewhere
        string root = In("Canti"), santo = Package(root, "Santo", "Santo");
        var settings = new PlayerSettings { SongsFolder = root };
        using (File.Open(santo, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.Null(CantoPackage.ReadTags(santo));
            Assert.Empty(CantoLibrary.All(settings).Single().Moments);
        }
        Assert.Equal(["Santo"], CantoLibrary.All(settings).Single().Moments);
    }

    // ------------------------------------------------------------------ organs

    [Fact]
    public void A_new_source_never_takes_the_name_of_one_already_in()
    {
        var c = new OrganComposition { Name = "x" };
        Assert.Equal(0, c.LastSource);
        c.Sources.Add(new CompositionSource { Id = "F01", Cache = "a" });
        c.Sources.Add(new CompositionSource { Id = "F03", Cache = "c" });
        Assert.Equal(3, c.LastSource);
        c.SourceMeasures["F05"] = new SourceMeasure(0, 0, "");   // of one whose stops were all taken off
        Assert.Equal(5, c.LastSource);
        string file = In("x" + OrganComposition.Extension);
        c.Write(file);
        Assert.Equal(5, OrganComposition.Read(file).LastSource);
        Assert.DoesNotContain("LastSource", File.ReadAllText(file));
    }

    [Fact]
    public void The_bin_says_which_compositions_play_from_the_cache()
    {
        string cache = Write("", "Pibrac" + WholeOrganPack.Extension), other = Write("", "Serina" + WholeOrganPack.Extension);
        var c = new OrganComposition { Name = "Piccolo organo" };
        c.Sources.Add(new CompositionSource { Id = "F01", Cache = cache });
        string file = In("Piccolo organo" + OrganComposition.Extension);
        c.Write(file);
        var before = OrganVariants.Compositions;
        OrganVariants.Compositions = () => [file];
        try
        {
            Assert.Equal(["Piccolo organo"], OrganVariants.CompositionsUsing(cache));
            Assert.Contains("Piccolo organo", OrganRemoval.Plan(cache, "Pibrac").Confirm!.Text);
            Assert.DoesNotContain("Piccolo organo", OrganRemoval.Plan(other, "Serina").Confirm!.Text);
        }
        finally { OrganVariants.Compositions = before; }
    }

    // ------------------------------------------------------------------ the system

    [Fact]
    public void A_card_is_found_again_when_only_its_number_has_changed()
    {
        const string saved = "M-Track: USB Audio (hw:2,0)";
        Assert.Equal(1, PortAudioOut.IndexOf(["HDA Intel (hw:0,0)", "M-Track: USB Audio (hw:1,0)"], saved));
        Assert.Equal(1, PortAudioOut.IndexOf(["M-Track: USB Audio (hw:1,0)", saved], saved));              // the very same name first
        Assert.Equal(-1, PortAudioOut.IndexOf(["M-Track: USB Audio (hw:1,0)", "M-Track: USB Audio (hw:3,0)"], saved));   // two: the user chooses
        Assert.Equal(-1, PortAudioOut.IndexOf(["HDA Intel (hw:0,0)"], saved));
        Assert.Equal(-1, PortAudioOut.IndexOf(["Altoparlanti"], "Cuffie"));
        Assert.Equal(-1, PortAudioOut.IndexOf(["Altoparlanti"], null));
    }

    [Fact]
    public void A_tool_of_the_system_that_hangs_is_closed()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Assert.Null(OperatingSystem.IsWindows() ? SystemTool.Run("ping", "-n", "30", "127.0.0.1") : SystemTool.Run("sleep", "30"));
        Assert.True(clock.Elapsed.TotalSeconds < 10, clock.Elapsed.ToString());
        Assert.NotNull(OperatingSystem.IsWindows() ? SystemTool.Run("cmd", "/c", "ver") : SystemTool.Run("uname"));
        Assert.Null(SystemTool.Run("non-esiste-questo-programma"));
    }
}
