using System.Xml.Linq;
using Ripieno.Player.Engine.Recording;
using Ripieno.Player.Engine.Score;

namespace Ripieno.Player.Tests;

public class ScoreBuilderTests
{
    private static readonly string[] Manuals = ["Grand'Organo", "Positivo", "Pedale"];
    private static readonly ScoreOptions Options = new(Bpm: 80, Title: "Prova", PedalManual: 2);
    private const double Quarter = 60.0 / 80; // seconds at 80 BPM

    private static NoteEvent Note(int manual, int midi, double onQuarters, double lengthQuarters) =>
        new(manual, Manuals[manual], midi, onQuarters * Quarter, (onQuarters + lengthQuarters) * Quarter);

    private static XElement Parse(string xml) => XDocument.Parse(xml).Root!;

    private static IEnumerable<XElement> Measures(XElement root, int part) => root.Elements("part").ElementAt(part).Elements("measure");

    private static IEnumerable<XElement> Notes(XElement measure, string voice) =>
        measure.Elements("note").Where(n => (n.Element("voice")?.Value ?? "1") == voice);

    /// <summary>Every bar of every voice adds up to the full bar: that is what makes a file open anywhere.</summary>
    private static void AssertBarsComplete(XElement root, ScoreOptions options)
    {
        foreach (var part in root.Elements("part"))
        {
            // divisions per quarter as the file states them: triplets make the grid finer
            int divisions = int.Parse(part.Elements("measure").First().Element("attributes")!.Element("divisions")!.Value);
            int barUnits = options.BeatsPerBar * 4 * divisions / options.BeatUnit;
            foreach (var measure in part.Elements("measure"))
            {
                var voices = measure.Elements("note").Select(n => n.Element("voice")?.Value ?? "1").Distinct();
                foreach (var voice in voices)
                {
                    int sum = Notes(measure, voice).Where(n => n.Element("chord") == null).Sum(n => int.Parse(n.Element("duration")!.Value));
                    Assert.True(sum == barUnits, $"part {part.Attribute("id")?.Value} bar {measure.Attribute("number")?.Value} voice {voice}: {sum} units, expected {barUnits}");
                }
                Assert.DoesNotContain(measure.Elements("note"), n => n.Element("duration")!.Value == "0");
            }
        }
    }

    private static string Step(XElement note) => note.Element("pitch")!.Element("step")!.Value;
    private static string? Alter(XElement note) => note.Element("pitch")!.Element("alter")?.Value;

    private static List<NoteEvent> Melody(int[] pitches, double[] lengths)
    {
        var notes = new List<NoteEvent>();
        double at = 0;
        for (int i = 0; i < pitches.Length; i++) { notes.Add(Note(0, pitches[i], at, lengths[i])); at += lengths[i]; }
        return notes;
    }

    [Fact]
    public void A_scale_of_eight_quarters_fills_two_bars()
    {
        var notes = Enumerable.Range(0, 8).Select(i => Note(0, 60 + i, i, 1)).ToList();
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));

        Assert.Equal("score-partwise", root.Name.LocalName);
        Assert.Equal("Prova", root.Element("work")!.Element("work-title")!.Value);
        Assert.Equal("4", root.Descendants("divisions").First().Value);
        Assert.Equal("80", root.Descendants("sound").First().Attribute("tempo")!.Value);
        Assert.Single(root.Element("part-list")!.Elements("score-part"));
        Assert.Equal("Grand'Organo", root.Element("part-list")!.Descendants("part-name").First().Value);

        var measures = Measures(root, 0).ToList();
        Assert.Equal(2, measures.Count);
        Assert.All(measures, m => Assert.Equal(4, m.Elements("note").Count()));
        Assert.All(measures.SelectMany(m => m.Elements("note")), n => Assert.Equal("quarter", n.Element("type")!.Value));
        Assert.Equal("C", measures[0].Elements("note").First().Element("pitch")!.Element("step")!.Value);
        Assert.Equal("4", measures[0].Elements("note").First().Element("pitch")!.Element("octave")!.Value);
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void Simultaneous_notes_become_a_chord()
    {
        var notes = new List<NoteEvent> { Note(0, 60, 0, 2), Note(0, 64, 0, 2), Note(0, 67, 0, 2) };
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));

        var bar = Measures(root, 0).First();
        var chordNotes = bar.Elements("note").Where(n => n.Element("pitch") != null).ToList();
        Assert.Equal(3, chordNotes.Count);
        Assert.Null(chordNotes[0].Element("chord"));
        Assert.NotNull(chordNotes[1].Element("chord"));
        Assert.NotNull(chordNotes[2].Element("chord"));
        Assert.All(chordNotes, n => Assert.Equal("half", n.Element("type")!.Value));
        Assert.Contains(bar.Elements("note"), n => n.Element("rest") != null); // the second half of the bar
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void Each_manual_gets_its_own_part_and_the_pedal_is_last_in_bass_clef()
    {
        var notes = new List<NoteEvent> { Note(2, 36, 0, 4), Note(0, 72, 0, 1), Note(1, 64, 1, 1) };
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));

        var names = root.Element("part-list")!.Descendants("part-name").Select(n => n.Value).ToList();
        Assert.Equal(["Grand'Organo", "Positivo", "Pedale"], names);
        Assert.Equal(3, root.Elements("part").Count());
        var pedalClef = Measures(root, 2).First().Element("attributes")!.Element("clef")!;
        Assert.Equal("F", pedalClef.Element("sign")!.Value);
        Assert.Equal("4", pedalClef.Element("line")!.Value);
        Assert.Equal("G", Measures(root, 0).First().Element("attributes")!.Element("clef")!.Element("sign")!.Value);
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void A_note_across_the_bar_line_is_written_as_two_tied_notes()
    {
        var notes = new List<NoteEvent> { Note(0, 60, 0, 1), Note(0, 62, 3, 2) }; // D: last beat of bar 1 into the first of bar 2
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));

        var measures = Measures(root, 0).ToList();
        Assert.Equal(2, measures.Count);
        var first = measures[0].Elements("note").Last();
        var second = measures[1].Elements("note").First();
        Assert.Equal("D", first.Element("pitch")!.Element("step")!.Value);
        Assert.Equal("start", first.Element("tie")!.Attribute("type")!.Value);
        Assert.Equal("stop", second.Element("tie")!.Attribute("type")!.Value);
        Assert.Equal("quarter", first.Element("type")!.Value);
        Assert.Equal("quarter", second.Element("type")!.Value);
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void Leading_silence_is_dropped_and_lengths_snap_to_the_grid()
    {
        // Played 2.3 s late, slightly early and slightly long: lands on beat 1 as a quarter
        var notes = new List<NoteEvent> { new(0, Manuals[0], 60, 2.3, 2.3 + Quarter * 1.08) };
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));

        var bar = Measures(root, 0).Single();
        var note = bar.Elements("note").First();
        Assert.NotNull(note.Element("pitch"));
        Assert.Equal("quarter", note.Element("type")!.Value);
        Assert.Equal("4", note.Element("duration")!.Value);
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void Overlapping_notes_go_to_a_second_voice_with_rests_filling_the_gaps()
    {
        var notes = new List<NoteEvent> { Note(0, 60, 0, 4), Note(0, 67, 1, 1), Note(0, 69, 2, 1) };
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));

        var bar = Measures(root, 0).Single();
        Assert.Single(Notes(bar, "1"), n => n.Element("pitch") != null);
        Assert.Equal(2, Notes(bar, "2").Count(n => n.Element("pitch") != null));
        Assert.NotNull(bar.Element("backup"));
        Assert.True(Notes(bar, "2").Count(n => n.Element("rest") != null) >= 2); // a beat before and after
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void Empty_bars_between_notes_hold_a_whole_measure_rest()
    {
        var notes = new List<NoteEvent> { Note(0, 60, 0, 1), Note(0, 60, 8, 1) };
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));

        var measures = Measures(root, 0).ToList();
        Assert.Equal(3, measures.Count);
        var rest = measures[1].Elements("note").Single();
        Assert.Equal("yes", rest.Element("rest")!.Attribute("measure")!.Value);
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void Sharps_and_dotted_values_are_spelled()
    {
        var notes = new List<NoteEvent> { Note(0, 61, 0, 1.5), Note(0, 66, 1.5, 0.5) };
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));

        var bar = Measures(root, 0).Single();
        var first = bar.Elements("note").First();
        Assert.Equal("C", first.Element("pitch")!.Element("step")!.Value);
        Assert.Equal("1", first.Element("pitch")!.Element("alter")!.Value);
        Assert.Equal("quarter", first.Element("type")!.Value);
        Assert.Single(first.Elements("dot"));
        Assert.Equal("eighth", bar.Elements("note").ElementAt(1).Element("type")!.Value);
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void No_notes_still_gives_a_valid_empty_score()
    {
        var root = Parse(ScoreBuilder.ToMusicXml([], Manuals, Options));
        Assert.Empty(root.Elements("part"));
        Assert.NotNull(root.Element("part-list"));
    }

    [Fact]
    public void Eighth_note_triplets_are_written_as_triplets()
    {
        double third = 1.0 / 3;
        var notes = new List<NoteEvent>
        {
            Note(0, 60, 0, 1),
            Note(0, 62, 1, third), Note(0, 64, 1 + third, third), Note(0, 65, 1 + 2 * third, third),
            Note(0, 67, 2, 1), Note(0, 69, 3, 1),
        };
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));

        Assert.Equal("12", root.Descendants("divisions").First().Value); // lcm(4, 3) per quarter
        var bar = Measures(root, 0).Single();
        var tuplets = bar.Elements("note").Where(n => n.Element("time-modification") != null).ToList();
        Assert.Equal(3, tuplets.Count);
        Assert.All(tuplets, n =>
        {
            Assert.Equal("eighth", n.Element("type")!.Value);
            Assert.Equal("4", n.Element("duration")!.Value);
            Assert.Equal("3", n.Element("time-modification")!.Element("actual-notes")!.Value);
            Assert.Equal("2", n.Element("time-modification")!.Element("normal-notes")!.Value);
        });
        Assert.Equal("start", tuplets[0].Element("notations")!.Element("tuplet")!.Attribute("type")!.Value);
        Assert.Equal("stop", tuplets[2].Element("notations")!.Element("tuplet")!.Attribute("type")!.Value);
        Assert.Equal(["C", "D", "E", "F", "G", "A"], bar.Elements("note").Select(Step));
        // The straight quarters around them stay plain quarters
        Assert.Equal("12", bar.Elements("note").First().Element("duration")!.Value);
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void Straight_sixteenths_slightly_off_stay_binary()
    {
        var notes = new List<NoteEvent> { Note(0, 60, 0, 0.25), Note(0, 62, 0.27, 0.25), Note(0, 64, 0.49, 0.25), Note(0, 65, 0.76, 0.25) };
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));
        Assert.Equal("4", root.Descendants("divisions").First().Value);
        Assert.Empty(root.Descendants("time-modification"));
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void A_piece_in_G_major_gets_one_sharp_and_spells_F_sharp()
    {
        // G B D G | A C E F# | D G: the tonic triad held longest, F# the leading tone
        var notes = Melody([67, 71, 74, 79, 69, 72, 76, 78, 74, 79], [2, 1, 1, 2, 1, 1, 1, 1, 2, 4]);
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));

        var key = root.Descendants("key").First();
        Assert.Equal("1", key.Element("fifths")!.Value);
        Assert.Equal("major", key.Element("mode")!.Value);
        var fSharp = root.Descendants("note").First(n => n.Element("pitch") != null && Step(n) == "F");
        Assert.Equal("1", Alter(fSharp));
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void A_piece_in_F_major_gets_one_flat_and_spells_B_flat()
    {
        // F A C F | G Bb A G | C F
        var notes = Melody([65, 69, 72, 77, 67, 70, 69, 67, 72, 77], [2, 1, 1, 2, 1, 1, 1, 1, 2, 4]);
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));

        Assert.Equal("-1", root.Descendants("key").First().Element("fifths")!.Value);
        var bFlat = root.Descendants("note").First(n => n.Element("pitch") != null && Step(n) == "B");
        Assert.Equal("-1", Alter(bFlat));
        Assert.DoesNotContain(root.Descendants("alter"), a => a.Value == "1"); // no A# anywhere
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void Without_key_detection_the_key_is_C_with_sharps()
    {
        var notes = Melody([65, 69, 72, 77, 67, 70, 69, 67, 72, 77], [2, 1, 1, 2, 1, 1, 1, 1, 2, 4]);
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options with { DetectKey = false }));
        Assert.Equal("0", root.Descendants("key").First().Element("fifths")!.Value);
        Assert.Contains(root.Descendants("note"), n => n.Element("pitch") != null && Step(n) == "A" && Alter(n) == "1");
    }

    [Fact]
    public void Three_independent_lines_on_one_manual_become_three_voices()
    {
        var notes = new List<NoteEvent>
        {
            Note(0, 72, 0, 1), Note(0, 74, 1, 1), Note(0, 76, 2, 1), Note(0, 77, 3, 1), // soprano in quarters
            Note(0, 67, 0, 2), Note(0, 65, 2, 2),                                     // alto in halves
            Note(0, 60, 0, 4),                                                        // a held bass
        };
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options with { DetectKey = false }));

        var bar = Measures(root, 0).Single();
        Assert.Equal(["1", "2", "3"], bar.Elements("note").Select(n => n.Element("voice")!.Value).Distinct());
        Assert.Equal(4, Notes(bar, "1").Count(n => n.Element("pitch") != null));
        Assert.Equal(2, Notes(bar, "2").Count(n => n.Element("pitch") != null));
        Assert.Single(Notes(bar, "3"), n => n.Element("pitch") != null);
        Assert.Equal(2, bar.Elements("backup").Count());
        Assert.Empty(bar.Descendants("staves"));
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void A_wide_manual_is_written_on_a_grand_staff()
    {
        var notes = new List<NoteEvent> { Note(0, 76, 0, 4), Note(0, 40, 0, 2), Note(0, 43, 2, 2) };
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options with { DetectKey = false }));

        var bar = Measures(root, 0).Single();
        var attributes = bar.Element("attributes")!;
        Assert.Equal("2", attributes.Element("staves")!.Value);
        var clefs = attributes.Elements("clef").ToList();
        Assert.Equal(["1", "2"], clefs.Select(c => c.Attribute("number")!.Value));
        Assert.Equal(["G", "F"], clefs.Select(c => c.Element("sign")!.Value));

        var pitched = bar.Elements("note").Where(n => n.Element("pitch") != null).ToList();
        Assert.All(pitched, n => Assert.Equal(int.Parse(n.Element("pitch")!.Element("octave")!.Value) >= 4 ? "1" : "2", n.Element("staff")!.Value));
        Assert.All(bar.Elements("note"), n => Assert.NotNull(n.Element("staff")));
        Assert.Single(bar.Elements("backup"));
        AssertBarsComplete(root, Options);
    }

    [Fact]
    public void The_pedal_never_gets_a_grand_staff()
    {
        var notes = new List<NoteEvent> { Note(2, 36, 0, 2), Note(2, 64, 2, 2) };
        var root = Parse(ScoreBuilder.ToMusicXml(notes, Manuals, Options));
        Assert.Empty(root.Descendants("staves"));
        Assert.Equal("F", Measures(root, 0).First().Element("attributes")!.Element("clef")!.Element("sign")!.Value);
    }

    [Theory]
    [InlineData(16, 4, "whole", 0)]
    [InlineData(6, 4, "quarter", 1)]
    [InlineData(7, 4, "quarter", 2)]
    [InlineData(5, 4, "quarter", 0)]
    public void Durations_decompose_into_written_values(int units, int division, string firstType, int firstDots)
    {
        var pieces = ScoreBuilder.Decompose(units, division);
        Assert.Equal(firstType, pieces[0].Type);
        Assert.Equal(firstDots, pieces[0].Dots);
        Assert.Equal(units, pieces.Sum(p => p.Units));
    }
}
