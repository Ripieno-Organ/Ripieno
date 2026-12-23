using System.IO;
using Ripieno.Player.Controls;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Score;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// The canto editor without its screen (<see cref="CantoEditing"/>, 19 Nov 2026), the same for the WPF and the Avalonia
/// program: bars chosen by two touches, sections marked, notes moved and undone, words written one stanza at a time, a
/// loose file saved as a canto, the question when closing. The boxes answer from a list.
/// </summary>
public class CantoEditingTests
{
    /// <summary>Boxes that answer from a queue (-1 = left without answering) and keep what they were asked.</summary>
    private sealed class Answers(params int[] answers) : ICantoBoxes
    {
        private readonly Queue<int> _answers = new(answers);
        public List<string> Asked { get; } = [];
        public Task<int> Ask(string title, string text, params string[] answers)
        {
            Asked.Add(title);
            return Task.FromResult(_answers.Count > 0 ? _answers.Dequeue() : -1);
        }
        public Task<string?> AskText(string title, string text, string initial) => Task.FromResult<string?>(null);
        public Task<List<int>?> AskStanzas(string title, IReadOnlyList<string> stanzas, IReadOnlyCollection<int> skipped) => Task.FromResult<List<int>?>(null);
    }

    private static string Note(string step, string one, string two, string syllabicOne = "single") =>
        $"<note><pitch><step>{step}</step><octave>4</octave></pitch><duration>1</duration><voice>1</voice>"
        + $"<lyric number=\"1\"><syllabic>{syllabicOne}</syllabic><text>{one}</text></lyric>"
        + $"<lyric number=\"2\"><syllabic>single</syllabic><text>{two}</text></lyric></note>";

    /// <summary>Four bars of 3/4, a melody with two stanzas under it.</summary>
    private static readonly string Hymn =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><score-partwise><part-list><score-part id=\"P1\"><part-name>S</part-name></score-part></part-list>"
        + "<part id=\"P1\"><measure number=\"1\"><attributes><divisions>1</divisions><time><beats>3</beats><beat-type>4</beat-type></time></attributes>"
        + Note("G", "Tu,", "Si") + Note("A", "quan", "che", "begin") + Note("B", "do", "sei", "end") + "</measure>"
        + "<measure number=\"2\">" + Note("C", "vie", "lo") + Note("D", "ni", "da") + Note("E", "a", "te") + "</measure>"
        + "<measure number=\"3\">" + Note("F", "noi", "tu") + Note("G", "can", "ci") + Note("A", "tia", "a") + "</measure>"
        + "<measure number=\"4\">" + Note("G", "mo", "mi") + Note("F", "con", "con") + Note("E", "te", "te") + "</measure>"
        + "</part></score-partwise>";

    private static void WithHymn(Action<OrganSession, string> test)
    {
        TestSupport.OnSta(() =>
        {
            var session = TestSupport.Session(new OrganController(TestSupport.TestOrgan(), new TestSupport.Silent()));
            string dir = Path.Combine(Path.GetTempPath(), "ripieno-canto-editing-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "inno.musicxml");
                File.WriteAllText(file, Hymn);
                test(session, file);
                session.StopHymn();
            }
            finally { Directory.Delete(dir, true); }
        });
    }

    [Fact]
    public void Two_touches_choose_the_bars_and_a_mark_makes_them_a_section()
    {
        WithHymn((session, file) =>
        {
            var ed = new CantoEditing(session, new RepertoireItem { Moment = "Ingresso", Path = file }, new Answers());
            var changes = new List<CantoChange>();
            ed.Updated += changes.Add;
            Assert.Equal(4, ed.Bars.Count);

            // The last bar first, then the first: the range is the same, and the hint asks for the last bar in between
            ed.TapBar(3, extend: false);
            Assert.Equal((3, 3), (ed.From, ed.To));
            Assert.Contains("ultima", ed.SelectionText);
            ed.TapBar(2, extend: false);
            Assert.Equal((2, 3), (ed.From, ed.To));
            Assert.Equal(L.F("Battute {0}–{1} di {2}", 2, 3, 4), ed.SelectionText);
            Assert.Contains(CantoChange.Selection, changes);

            // Shift always goes from the first touch of the last pair (bar 3), however the score was moved
            ed.TapBar(4, extend: true);
            Assert.Equal((3, 4), (ed.From, ed.To));

            ed.Mark(CantoSectionKind.Ritornello);
            Assert.True(ed.Dirty);
            Assert.True(ed.HasRefrain);
            Assert.Contains(ed.Canto.Sections, s => s.Kind == CantoSectionKind.Ritornello && s.FromBar == 3 && s.ToBar == 4);
            Assert.Contains(changes, c => c.HasFlag(CantoChange.Canto));
        });
    }

    [Fact]
    public void Coro_offers_the_lines_of_the_score_and_keeps_the_answers()
    {
        WithHymn((session, file) =>
        {
            var ed = new CantoEditing(session, new RepertoireItem { Moment = "Ingresso", Path = file }, new Answers());
            var choice = ed.ChoirChoice(out string? problem);
            Assert.Null(problem);
            Assert.NotNull(choice);
            var line = Assert.Single(choice.Lines);
            Assert.Equal([RehearsalModel.LineText(line), ChoirPartsChoice.NoLine, ChoirPartsChoice.CancelText], choice.Answers);

            Assert.True(choice.Answer(ChoirVoice.Tenore, 0));
            Assert.Equal(line.Key, choice.Chosen[ChoirVoice.Tenore]);
            Assert.Equal(RehearsalModel.LineText(line), choice.Describe(ChoirVoice.Tenore));
            Assert.False(choice.Answer(ChoirVoice.Tenore, 2));   // «Annulla»: nothing changes
            Assert.Equal(line.Key, choice.Chosen[ChoirVoice.Tenore]);
            Assert.True(choice.Answer(ChoirVoice.Tenore, 1));    // «nessun rigo»
            Assert.False(choice.Chosen.ContainsKey(ChoirVoice.Tenore));
            Assert.Equal(ChoirPartsChoice.NoLine, choice.Describe(ChoirVoice.Tenore));

            choice.UseGuess();   // a single line is the melody: the soprano sings it
            Assert.Equal(ChoirParts.Guess(choice.Lines), choice.Chosen);
            ed.SetChoirParts(choice.Chosen);
            Assert.True(ed.Dirty);
            Assert.Equal(choice.Chosen, ChoirParts.Of(ed.Canto, choice.Lines));
        });
    }

    [Fact]
    public void A_note_moved_is_written_and_undone()
    {
        WithHymn((session, file) =>
        {
            var ed = new CantoEditing(session, new RepertoireItem { Moment = "Ingresso", Path = file }, new Answers());
            Assert.True(ed.MusicEditable);
            ed.NoteTapped(0, 67);   // the G of bar 1
            Assert.Equal(67, ed.Picked?.Midi);
            Assert.Equal(0, ed.ChosenStanza);   // its words are shown, none chosen
            Assert.Equal(["Tu,", "Si"], ed.Syllables);

            ed.MovePicked(1);
            Assert.Equal(68, ed.Picked?.Midi);
            Assert.Equal(68, MusicXmlEdit.Notes(File.ReadAllBytes(file)).First(n => !n.Rest).Midi);
            Assert.True(ed.CanUndo);

            ed.Undo();
            Assert.Equal(67, MusicXmlEdit.Notes(File.ReadAllBytes(file)).First(n => !n.Rest).Midi);
            Assert.False(ed.CanUndo);
            Assert.Null(ed.Picked);
        });
    }

    [Fact]
    public void A_rest_touched_is_chosen_in_its_own_voice_even_beside_a_note_of_the_other()
    {
        WithHymn((session, file) =>
        {
            // Bar 1 gets a second voice: a rest under the G, then two notes
            string second = "<backup><duration>3</duration></backup>"
                + "<note><rest/><duration>1</duration><voice>2</voice></note>"
                + "<note><pitch><step>D</step><octave>4</octave></pitch><duration>1</duration><voice>2</voice></note>"
                + "<note><pitch><step>D</step><octave>4</octave></pitch><duration>1</duration><voice>2</voice></note>";
            File.WriteAllText(file, Hymn.Replace("</measure><measure number=\"2\">", second + "</measure><measure number=\"2\">"));
            var ed = new CantoEditing(session, new RepertoireItem { Moment = "Ingresso", Path = file }, new Answers());
            var rest = MusicXmlEdit.Notes(File.ReadAllBytes(file)).Single(n => n.Rest);

            // The touch as the score sends it: the rest's start and staff, the nearest note being the G of voice 1
            ed.Placed(new PlaceTap(0, 0, 4, 0, 67, OnRest: true, RestPart: rest.Part, RestStaff: rest.Staff));
            Assert.Equal((rest.Part, rest.Staff, 2, 0L), ed.Cursor);
            Assert.Null(ed.Picked);

            // No note near to say the voice (an empty staff): the rest is chosen all the same
            ed.NotesShown(false);
            ed.Placed(new PlaceTap(0, 0, 4, 0, -1, OnRest: true, RestPart: rest.Part, RestStaff: rest.Staff));
            Assert.Equal((rest.Part, rest.Staff, 2, 0L), ed.Cursor);
        });
    }

    [Fact]
    public void A_canto_that_is_not_read_is_never_saved_over_without_asking()
    {
        WithHymn((session, file) =>
        {
            var canto = new Canto { Sections = [new() { Name = "Strofa", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = 4 }], Round = ["Strofa"], Speed = 0.8 };
            string package = CantoPackage.FromLooseFile(file, canto);
            using (var zip = System.IO.Compression.ZipFile.Open(package, System.IO.Compression.ZipArchiveMode.Update))
            {
                zip.GetEntry("canto.json")!.Delete();
                using var writer = new StreamWriter(zip.CreateEntry("canto.json").Open());
                writer.Write("{ \"Sections\": [ broken");
            }
            byte[] before = File.ReadAllBytes(package);

            var boxes = new Answers(0);   // «Annulla» to «Il canto di prima non si legge»
            var ed = new CantoEditing(session, new RepertoireItem { Moment = "Ingresso", Path = package }, boxes);
            Assert.True(ed.Dirty);        // a draft is shown
            Assert.False(ed.Save().GetAwaiter().GetResult());
            Assert.Equal(["Il canto di prima non si legge"], boxes.Asked);
            Assert.Equal(before, File.ReadAllBytes(package));
        });
    }

    [Fact]
    public void Undo_keeps_the_newest_steps_when_it_is_full()
    {
        WithHymn((session, file) =>
        {
            var ed = new CantoEditing(session, new RepertoireItem { Moment = "Ingresso", Path = file }, new Answers());
            byte[] original = File.ReadAllBytes(file);
            byte[] newest = MusicXmlEdit.Shift(original, MusicXmlEdit.Notes(original).First(n => !n.Rest).Index, 2);
            for (int i = 0; i < 100; i++) ed.PushUndo(original);
            ed.PushUndo(newest);   // the 101st step: the oldest goes, not this one
            ed.Undo();
            Assert.Equal(69, MusicXmlEdit.Notes(File.ReadAllBytes(file)).First(n => !n.Rest).Midi);
        });
    }

    [Fact]
    public void A_syllable_is_written_in_its_stanza_and_an_emptied_one_comes_back()
    {
        WithHymn((session, file) =>
        {
            var ed = new CantoEditing(session, new RepertoireItem { Moment = "Ingresso", Path = file }, new Answers());
            string Syllable(int slot, int stanza) => StanzaWords.SyllableAt(File.ReadAllBytes(file), slot, stanza);

            ed.LyricTapped(0, verse: 1);
            Assert.Equal(0, ed.Slot);
            Assert.Equal(2, ed.ChosenStanza);
            Assert.Null(ed.Picked);   // a syllable touched picks no note

            Assert.Equal("Si", ed.LeaveWord(2, ""));   // emptied by mistake: shown back, nothing written
            Assert.Equal("Si", Syllable(0, 2));
            Assert.Null(ed.LeaveWord(2, "No"));
            Assert.Equal("No", Syllable(0, 2));
            Assert.Equal("Tu,", Syllable(0, 1));

            ed.EnterWord(2, "");   // Invio on the empty box takes it off and goes on
            Assert.Equal("", Syllable(0, 2));
            Assert.Equal(1, ed.Slot);
            Assert.Equal(["quan-", "che"], ed.Syllables);
        });
    }

    [Fact]
    public void A_loose_file_is_saved_as_a_canto_and_closing_asks_only_when_something_changed()
    {
        WithHymn((session, file) =>
        {
            var boxes = new Answers(1);   // «Non salvare»
            var item = new RepertoireItem { Moment = "Ingresso", Path = file };
            var ed = new CantoEditing(session, item, boxes);
            Assert.True(ed.Dirty);   // a first draft is not saved yet
            Assert.True(ed.Save().Result);
            Assert.False(ed.Dirty);
            Assert.EndsWith(CantoPackage.Extension, ed.Path);
            Assert.True(File.Exists(ed.Path));
            Assert.Equal(ed.Path, item.Path);
            Assert.Equal(L.T("Salvato ✓"), ed.SaveLabel);

            Assert.True(ed.Close().Result);   // nothing changed since: no question
            Assert.Empty(boxes.Asked);
            ed.SetSpeed(1.2);
            Assert.True(ed.Close().Result);   // «Non salvare»
            Assert.Single(boxes.Asked);
            Assert.NotEqual(1.2, Canto.Beside(ed.Path)?.Speed ?? 1.0);   // what was not saved stays out
        });
    }
}
