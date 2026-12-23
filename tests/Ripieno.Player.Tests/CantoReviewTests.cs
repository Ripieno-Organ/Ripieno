using System.IO.Compression;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Tests;

/// <summary>The faults of the Canti review of 19 Dec 2026: a canto not read is never «no canto», a newer canto.json degrades, the sung end is played.</summary>
public sealed class CantoReviewTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "RipienoCantoReview-" + Guid.NewGuid().ToString("N"));

    public CantoReviewTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private static Canto Confirmed() => new()
    {
        Sections = [new() { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 2 }],
        Round = ["Strofa"],
    };

    private string Package(string name = "Canto")
    {
        string path = Path.Combine(_root, name + CantoPackage.Extension);
        CantoPackage.Save(path, [1, 2, 3], ".mid", Confirmed());
        return path;
    }

    private static void SetCantoJson(string package, string json)
    {
        using var zip = ZipFile.Open(package, ZipArchiveMode.Update);
        zip.GetEntry("canto.json")!.Delete();
        using var writer = new StreamWriter(zip.CreateEntry("canto.json").Open());
        writer.Write(json);
    }

    [Fact]
    public void A_canto_that_cannot_be_understood_is_an_error_not_a_missing_canto()
    {
        string path = Package();
        SetCantoJson(path, "{ \"Sections\": [ this is not json");
        Assert.Null(CantoPackage.LoadCanto(path));                                    // who only reads degrades
        Assert.Throws<InvalidDataException>(() => CantoPackage.ReadCanto(path));      // who writes back must know
        Assert.Throws<InvalidDataException>(() => CantoPackage.SaveRegistration(path, "Organo", ["a|b"]));

        string none = Path.Combine(_root, "Vuoto" + CantoPackage.Extension);
        CantoPackage.Save(none, [1], ".mid", new Canto { Round = [] });
        Assert.Null(CantoPackage.ReadCanto(none));                                    // really none: no error
        Assert.False(CantoPackage.SaveRegistration(none, "Organo", ["a|b"]));
    }

    [Fact]
    public void A_newer_canto_json_is_read_and_what_is_not_known_is_written_back()
    {
        string json = """
            {
              "Version": 9,
              "Sections": [ { "Name": "Strofa", "Kind": "Antifona", "FromBar": 1, "ToBar": 2, "Colour": "red" } ],
              "Round": null, "Before": null, "After": null, "SkipStanzas": null, "AlsoFor": null,
              "Attack": "Preludio",
              "Registrations": { "Forcalquier v2": [ "a|b" ] },
              "Mood": { "Dark": true }
            }
            """;
        var canto = Canto.FromJson(json)!;
        Assert.Equal(CantoSectionKind.Strofa, Assert.Single(canto.Sections).Kind);   // an unknown kind is a stanza
        Assert.Equal(CantoAttack.Nessuno, canto.Attack);
        Assert.Empty(canto.Round);
        Assert.Empty(canto.Before);
        Assert.Empty(canto.After);
        Assert.NotNull(canto.RegistrationFor("forcalquier V2"));                      // found whatever the capitals, after reading too

        string again = canto.ToJson();
        Assert.Contains("\"Mood\"", again);
        Assert.Contains("\"Colour\"", again);
    }

    [Fact]
    public void A_canto_replaced_by_another_music_keeps_nothing_of_the_old_one()
    {
        string path = Package("Gloria");
        CantoPackage.WriteExtras(path, new Dictionary<string, byte[]?> { ["pagina-1.png"] = [9, 9] });
        Assert.Equal(["pagina-1.png"], CantoPackage.ExtraNames(path));
        CantoPackage.SaveCanto(path, Confirmed());
        Assert.Equal(["pagina-1.png"], CantoPackage.ExtraNames(path));               // its own saves keep its pages

        string other = Path.Combine(_root, "Gloria.mid");
        File.WriteAllBytes(other, [7, 7]);
        CantoPackage.FromLooseFile(other, Confirmed(), path);                         // «Sostituisci»
        Assert.Empty(CantoPackage.ExtraNames(path));
        Assert.Equal([7, 7], CantoPackage.Music(path).Bytes);
        Assert.Empty(Directory.GetFiles(_root, "*.tmp"));
    }

    private static string Bar(int number, string step, string word) =>
        $"<measure number=\"{number}\">" + (number == 1 ? "<attributes><divisions>1</divisions><time><beats>4</beats><beat-type>4</beat-type></time></attributes>" : "")
        + $"<note><pitch><step>{step}</step><octave>4</octave></pitch><duration>4</duration><voice>1</voice>"
        + $"<lyric number=\"1\"><syllabic>single</syllabic><text>{word}</text></lyric></note></measure>";

    [Fact]
    public void A_sung_end_is_the_ending_when_more_rounds_are_laid_than_sung()
    {
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>S</part-name></score-part></part-list>"
            + "<part id=\"P1\">" + Bar(1, "C", "A") + Bar(2, "D", "ve") + Bar(3, "E", "A") + Bar(4, "F", "men") + "</part></score-partwise>";
        var song = MusicXmlSong.Read(System.Text.Encoding.UTF8.GetBytes(xml));
        var canto = new Canto
        {
            Sections =
            [
                new() { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 2 },
                new() { Name = "Coda 1", Kind = CantoSectionKind.Coda, FromBar = 3, ToBar = 3 },
                new() { Name = "Coda 2", Kind = CantoSectionKind.Coda, FromBar = 4, ToBar = 4 },
            ],
            Round = ["Strofa"],
            After = ["Coda"],
        };
        static List<int> Downs(MidiSong s) => s.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn).Select(e => e.Data1).ToList();

        // Read from top to bottom: the «A-men» follows in the song, both its parts
        var read = CantoRender.Render(song, canto, [1]);
        Assert.Null(read.Ending);
        Assert.Equal([60, 62, 64, 65], Downs(read.Song));

        // The Liturgia lays twelve rounds and sings three: the «A-men» is the ending the player plays after the last one
        var mass = CantoRender.Render(song, canto, Enumerable.Range(1, 12).ToList(), endInSong: false);
        Assert.Equal([64, 65], Downs(mass.Ending!));
        Assert.DoesNotContain(64, Downs(mass.Song));
    }

    [Fact]
    public void Each_coda_is_judged_by_itself_a_wordless_one_does_not_take_the_sung_amen_off_the_score()
    {
        // 21 Dec 2026, user (Ave Maria Sequeri): «Coda 1» = one bar without words, «Coda 2» = the «A-men»; the score stopped
        // at the end of the stanza and the Amen was played off it
        string bare = "<measure number=\"3\"><note><pitch><step>G</step><octave>4</octave></pitch><duration>4</duration><voice>1</voice></note></measure>";
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>S</part-name></score-part></part-list>"
            + "<part id=\"P1\">" + Bar(1, "C", "A") + Bar(2, "D", "ve") + bare + Bar(4, "F", "men") + "</part></score-partwise>";
        var song = MusicXmlSong.Read(System.Text.Encoding.UTF8.GetBytes(xml));
        var canto = new Canto
        {
            Sections =
            [
                new() { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 2 },
                new() { Name = "Coda 1", Kind = CantoSectionKind.Coda, FromBar = 3, ToBar = 3 },
                new() { Name = "Coda 2", Kind = CantoSectionKind.Coda, FromBar = 4, ToBar = 4 },
            ],
            Round = ["Strofa"],
            After = ["Coda"],
        };
        static List<int> Downs(MidiSong s) => s.Events.Where(e => e.Kind == MidiSongEventKind.NoteOn).Select(e => e.Data1).ToList();

        var read = CantoRender.Render(song, canto, [1]);
        Assert.Equal([60, 62, 65], Downs(read.Song));     // the sung coda scrolls in the score
        Assert.Equal([67], Downs(read.Ending!));          // the wordless one stays the organ's closing
    }
}
