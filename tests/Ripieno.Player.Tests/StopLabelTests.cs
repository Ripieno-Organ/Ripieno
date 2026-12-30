using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Tests;

public class StopLabelTests
{
    [Theory]
    [InlineData("Flûte-Harmonique 8'", "Flûte-\nHarmonique\n8'")]
    [InlineData("Contrabbasso 16'", "Contrab-\nbasso\n16'")]
    [InlineData("Principale 8'", "Principale\n8'")]
    [InlineData("Sesquialtera", "Sesquial-\ntera")]
    [InlineData("Ripieno 3-4 file", "Ripieno 3-4 file")]
    public void Breaks_names_for_small_plates(string raw, string expected)
    {
        Assert.Equal(expected, StopLabel.Parse(raw).Text(true, broken: true));
    }

    [Theory]
    [InlineData("P - UNTERSATZ 32", "Untersatz", "32'")]
    [InlineData("HW - VIOL DI GAMBA 8", "Viol di Gamba", "8'")]
    [InlineData("HW - TERTIA 1 3/5", "Tertia", "1 3/5'")]
    [InlineData("HW - MIXTUR 2'", "Mixtur", "2'")]
    [InlineData("RP - SEXQUIALTERA", "Sexquialtera", "")]
    [InlineData("OW - UNDA MARIS", "Unda Maris", "")]
    [InlineData("Bourdon 8'", "Bourdon", "8'")]
    [InlineData("Principal 16", "Principal", "16'")]
    [InlineData("Quinte 10 2/3", "Quinte", "10 2/3'")]
    [InlineData("Cornet V", "Cornet", "V")]
    [InlineData("Mixtur 4f.", "Mixtur", "4f.")]
    [InlineData("Fourniture IV", "Fourniture", "IV")]
    [InlineData("Plein jeu harm.", "Plein jeu harm.", "")]
    [InlineData("Tremulant", "Tremulant", "")]
    [InlineData("II/I", "II/I", "")]
    [InlineData("II-I", "II-I", "")]
    [InlineData("II-PED", "II-PED", "")]
    [InlineData("DrawStop P. Flute 4", "Flute", "4'")]
    [InlineData("DrawStop 1. Prestant", "Prestant", "")]
    [InlineData("DrawStop 2. Trompette 2eme", "Trompette 2eme", "")]
    [InlineData("DrawStop Tirasse G.O.", "Tirasse G.O.", "")]
    [InlineData("DrawStop Coupler Rec.-Pos.", "Coupler Rec.-Pos.", "")]
    public void Splits_name_and_footage(string raw, string name, string footage)
    {
        var label = StopLabel.Parse(raw);
        Assert.Equal(name, label.Name);
        Assert.Equal(footage, label.Footage);
    }

    [Theory]
    [InlineData("OW - SCHARFF 1", "1")]   // a mixture: the number counts its ranks, it is no footage
    [InlineData("Mixtur 4", "4")]
    [InlineData("Cymbel 3", "3")]
    public void A_mixture_number_gets_no_foot_mark(string raw, string footage) =>
        Assert.Equal(footage, StopLabel.Parse(raw).Footage);

    [Fact]
    public void Mixed_case_names_are_kept_as_written()
    {
        Assert.Equal("Flûte harmonique", StopLabel.Parse("Flûte harmonique 8").Name);
        Assert.Equal("VOX humana", StopLabel.Parse("VOX humana 8").Name);
    }

    [Fact]
    public void Only_a_short_division_code_counts_as_a_prefix()
    {
        Assert.Equal("Voix céleste", StopLabel.Parse("REC - Voix céleste 8").Name);
        Assert.Equal("Viola - da gamba", StopLabel.Parse("Viola - da gamba 8").Name);
        Assert.Equal("Gedackt", StopLabel.Parse("Pos.: Gedackt 8").Name);
    }

    [Fact]
    public void Text_puts_the_footage_on_its_own_line_when_asked()
    {
        var label = StopLabel.Parse("P - SUBBASS 16");
        Assert.Equal("Subbass\n16'", label.Text(footageOnOwnLine: true));
        Assert.Equal("Subbass 16'", label.Text(footageOnOwnLine: false));
        Assert.Equal("Cymbel", StopLabel.Parse("RP - CYMBEL").Text(true));
    }

    [Fact]
    public void A_division_mark_without_separator_goes_when_its_stops_share_it()
    {
        // the user's composition (13 Dec 2026): «Ped Subbass 16'», «HW …» and «M. …» under Hauptwerk, «OW …», «BW …»
        string[] pedal = ["Ped Subbass 16'", "Ped Octavbass 8'", "Unione I-Ped"];
        var marks = StopLabel.DivisionMarks("Pedal", pedal);
        Assert.Equal(["Subbass 16'", "Octavbass 8'", "Unione I-Ped"], pedal.Select(n => StopLabel.WithoutMark(n, marks)));
        string[] great = ["HW Mixtur 1 1/3", "HW Octave 2'", "M. Quint 3'", "M. Speelfluit 4'", "Tremolo Grand'Organo"];
        marks = StopLabel.DivisionMarks("Hauptwerk", great);
        Assert.Equal(["Mixtur 1 1/3", "Octave 2'", "Quint 3'", "Speelfluit 4'", "Tremolo Grand'Organo"], great.Select(n => StopLabel.WithoutMark(n, marks)));
        string[] swell = ["Sw Bourdon 8", "Sw Hautbois 8", "Dw Fluit 4", "Dw Prestant 8"];
        marks = StopLabel.DivisionMarks("Swell", swell);
        Assert.Equal(["Bourdon 8", "Hautbois 8", "Fluit 4", "Prestant 8"], swell.Select(n => StopLabel.WithoutMark(n, marks)));
    }

    [Fact]
    public void The_separator_after_a_division_mark_goes_with_it()
    {
        // NEOCLASSIC on the Xeon (28 Dec 2026): the knobs read «- Untersatz 32'», the dash wrapped the long names
        string[] pedal = ["P - UNTERSATZ 32", "P - PRAESTANT 16", "P: SUBBASS 16"];
        var marks = StopLabel.DivisionMarks("Pedal", pedal);
        var labels = pedal.Select(n => StopLabel.Parse(StopLabel.WithoutMark(n, marks))).ToList();
        Assert.Equal(["Untersatz", "Praestant", "Subbass"], labels.Select(l => l.Name));
        Assert.Equal(["32'", "16'", "16'"], labels.Select(l => l.Footage));
    }

    [Fact]
    public void Real_words_and_lone_marks_stay()
    {
        string[] recit = ["Voix céleste 8", "Vox humana 8", "VOX angelica 8", "Unione II-I", "Unione III-I", "BW Regal 8", "Flûte 4"];
        var marks = StopLabel.DivisionMarks("Récit", recit);
        Assert.Equal(recit, recit.Select(n => StopLabel.WithoutMark(n, marks)));
    }

    [Fact]
    public void Couplers_to_the_pedal_keep_their_capitals()
    {
        Assert.Equal("II/P", StopLabel.Parse("II/P").Name);
        Assert.Equal("I/P", StopLabel.Parse("PED - I/P").Name);
        Assert.Equal("II/I", StopLabel.Parse("II/I").Name);
    }
}
