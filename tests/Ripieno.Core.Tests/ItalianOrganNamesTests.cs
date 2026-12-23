using Ripieno.Core.Models.Go;
using Ripieno.Core.Naming;
using Xunit;

namespace Ripieno.Core.Tests;

public class ItalianOrganNamesTests
{
    [Theory]
    [InlineData("Principal 8", "Principale 8")]
    [InlineData("Open Diapason 8'", "Principale 8'")]
    [InlineData("Stopped Diapason 8'", "Bordone 8'")]
    [InlineData("Bourdon 16'", "Bordone 16'")]
    [InlineData("Gedackt 8'", "Bordone 8'")]
    [InlineData("Harmonic Flute 4'", "Flauto armonico 4'")]
    [InlineData("Mixture IV", "Ripieno IV")]
    [InlineData("Nazard 2 2/3", "Nasardo 2 2/3")]
    [InlineData("Tierce 1 3/5", "Decimasettima 1 3/5")]
    [InlineData("Quint 2 2/3", "Duodecima 2 2/3")]
    [InlineData("Quint 1 1/3", "Decimanona 1 1/3")]
    [InlineData("Octave 4", "Ottava 4")]
    [InlineData("Octave 2", "Decimaquinta 2")]
    [InlineData("Larigot 1 1/3", "Decimanona 1 1/3")]
    [InlineData("Cornopean 8'", "Tromba 8'")]
    [InlineData("Vox Humana 8'", "Voce umana 8'")]
    [InlineData("Trumpet 8'", "Tromba 8'")]
    [InlineData("Clarion 4'", "Chiarina 4'")]
    [InlineData("Salicional 8'", "Salicionale 8'")]
    [InlineData("Voix Celeste 8'", "Voce celeste 8'")]
    [InlineData("Subbass 16'", "Subbasso 16'")]
    [InlineData("Fifteenth 2'", "Decimaquinta 2'")]
    [InlineData("Tremulant", "Tremolo")]
    [InlineData("Great", "Grand'Organo")]
    [InlineData("Swell", "Espressivo")]
    [InlineData("Zimbel III", "Ripieno III")]
    [InlineData("Cymbale IV", "Ripieno IV")]
    [InlineData("Pedal", "Pedale")]
    public void Translate_KnownNames(string input, string expected)
    {
        var result = ItalianOrganNames.Translate(input);
        Assert.Equal(expected, result.Text);
        Assert.True(result.IsComplete, $"'{input}' reported unknown words: {string.Join(", ", result.UnknownWords)}");
    }

    [Theory]
    [InlineData("Swell to Great", "Unione Espressivo-Grand'Organo")]
    [InlineData("Great to Pedal", "Unione Grand'Organo-Pedale")]
    public void Translate_Couplers(string input, string expected)
        => Assert.Equal(expected, ItalianOrganNames.Translate(input).Text);

    [Fact]
    public void Translate_KeepsUnknownWordsAndFlagsThem()
    {
        var result = ItalianOrganNames.Translate("Rauschpfeife 2'");

        Assert.Equal("Rauschpfeife 2'", result.Text);
        Assert.False(result.IsComplete);
        Assert.Contains("Rauschpfeife", result.UnknownWords);
    }

    [Fact]
    public void Translate_LeavesPitchAndRomanNumeralsAlone()
    {
        Assert.Equal("Ripieno III-IV", ItalianOrganNames.Translate("Mixture III-IV").Text);
        Assert.Equal("Duodecima 2 2/3'", ItalianOrganNames.Translate("Quint 2 2/3'").Text);
    }

    [Fact]
    public void Propose_CoversStopsManualsAndCouplers_AndAppliesOnlyWhenAsked()
    {
        var organ = new GoOrgan();
        var great = new GoManual { Name = "Great" };
        great.Stops.Add(new GoStop { Name = "Principal 8" });
        great.Couplers.Add(new GoCoupler { Name = "Swell to Great" });
        organ.Manuals.Add(great);
        organ.Ranks.Add(new GoRank { Name = "Trumpet 8" });
        organ.Tremulants.Add(new GoTremulant { Name = "Tremulant" });

        var proposals = OrganNameTranslator.Propose(organ);

        Assert.Equal("Grand'Organo", proposals.Single(p => p.Kind == NameTargetKind.Manual).NewName);
        Assert.Equal("Principale 8", proposals.Single(p => p.Kind == NameTargetKind.Stop).NewName);
        Assert.Equal("Tromba 8", proposals.Single(p => p.Kind == NameTargetKind.Rank).NewName);

        // Nothing changes until Apply is called.
        Assert.Equal("Great", great.Name);

        foreach (var p in proposals) p.Apply(p.NewName);

        Assert.Equal("Grand'Organo", great.Name);
        Assert.Equal("Principale 8", great.Stops[0].Name);
        Assert.Equal("Tromba 8", organ.Ranks[0].Name);
        Assert.Equal("Tremolo", organ.Tremulants[0].Name);
    }

    [Fact]
    public void UpdatePanelLabels_RewritesLabelsThatSpellTheOldName()
    {
        var organ = new GoOrgan();
        var panel = new GoPanel();
        panel.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Stop, LabelText = "Principal 8" });
        panel.Elements.Add(new GoPanelElement { ElementType = PanelElementType.Stop, LabelText = string.Empty });
        organ.Panels.Add(panel);

        int updated = OrganNameTranslator.UpdatePanelLabels(organ,
            new Dictionary<string, string> { ["Principal 8"] = "Principale 8" });

        Assert.Equal(1, updated);
        Assert.Equal("Principale 8", panel.Elements[0].LabelText);
        Assert.Equal(string.Empty, panel.Elements[1].LabelText);
    }
}
