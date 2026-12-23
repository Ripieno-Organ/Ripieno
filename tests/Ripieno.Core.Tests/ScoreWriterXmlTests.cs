using System.Xml.Linq;
using Ripieno.ScoreWriter.IO;
using Ripieno.ScoreWriter.Model;

namespace Ripieno.Core.Tests;

/// <summary>«Editor partiture» MusicXML: slur numbers and implicit bars as MuseScore reads them.</summary>
public class ScoreWriterXmlTests
{
    private static MusicEvent Note(DurationType t, int midi) =>
        new() { Type = t, Notes = [new Note { Pitch = Ripieno.ScoreWriter.Model.Pitch.FromMidi(midi, 0, true) }] };

    [Fact]
    public void Two_slurs_at_once_in_the_two_hands_of_one_part_get_different_numbers()
    {
        var sc = Score.Create(1, "Prova", "", 0, new TimeSig(), 1);   // M.D. + M.S., one «Organo» part
        foreach (int s in new[] { 0, 1 })
        {
            var a = Note(DurationType.Half, s == 0 ? 72 : 48);
            var b = Note(DurationType.Half, s == 0 ? 74 : 50);
            a.SlurStart = true;
            b.SlurStop = true;
            sc.Measures[0].Staves[s].V1 = [a, b];
        }
        var slurs = MusicXmlWriter.Build(sc).Descendants("slur")
            .Select(x => ((string)x.Attribute("type")!, (int)x.Attribute("number")!)).ToList();
        Assert.Equal([("start", 1), ("stop", 1), ("start", 2), ("stop", 2)], slurs);
    }

    [Fact]
    public void A_slur_number_is_used_again_once_its_slur_has_ended()
    {
        var sc = Score.Create(4, "Prova", "", 0, new TimeSig(), 3);
        for (int m = 0; m < 3; m++)
        {
            var a = Note(DurationType.Half, 60);
            var b = Note(DurationType.Half, 62);
            a.SlurStart = true;
            b.SlurStop = true;
            sc.Measures[m].Staves[0].V1 = [a, b];
        }
        var numbers = MusicXmlWriter.Build(sc).Descendants("slur").Select(x => (int)x.Attribute("number")!).Distinct();
        Assert.Equal([1], numbers);
    }

    [Fact]
    public void Only_the_pickup_and_the_uncounted_half_of_a_split_bar_are_implicit()
    {
        var sc = Score.Create(4, "Prova", "", 0, new TimeSig(), 4);
        sc.Measures[0].LengthOverride = 480;                           // pickup
        sc.Measures[0].Staves[0].V1 = [MusicEvent.MeasureRest(480)];
        sc.Measures[2].LengthOverride = 960;                           // bar 2 split in two halves
        sc.Measures[2].Staves[0].V1 = [MusicEvent.MeasureRest(960)];
        sc.Measures[3].LengthOverride = 960;
        sc.Measures[3].Staves[0].V1 = [MusicEvent.MeasureRest(960)];
        var bars = MusicXmlWriter.Build(sc).Descendants("measure")
            .Select(x => ((string)x.Attribute("number")!, (string?)x.Attribute("implicit"))).ToList();
        Assert.Equal([("0", "yes"), ("1", null), ("2", null), ("2", "yes")], bars);
    }
}
