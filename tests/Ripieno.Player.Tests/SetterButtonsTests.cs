using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Tests;

/// <summary>The setter elements of GO's consoles (drawn or built-in) and the extra panels of the built-in one.</summary>
public class SetterButtonsTests
{
    [Fact]
    public void Set_and_Full_toggle_and_stay_lit()
    {
        var o = CombinationSetterTests.Build();
        Assert.False(SetterButtons.State(o, "Set"));
        SetterButtons.Press(o, "Set");
        Assert.True(SetterButtons.State(o, "SET"));
        SetterButtons.Press(o, "full");
        Assert.True(o.StoreInvisible);
        Assert.True(SetterButtons.State(o, "Full"));
    }

    [Fact]
    public void Sequencer_buttons_move_and_the_displays_follow()
    {
        var o = CombinationSetterTests.Build();
        Assert.Equal("000", SetterButtons.Display(o, "SequencerLabel"));
        Assert.Equal("000", SetterButtons.LiveCaption(o, "Current"));
        Assert.True(SetterButtons.State(o, "Home"));

        SetterButtons.Press(o, "P10");
        SetterButtons.Press(o, "P1");
        Assert.Equal("011", SetterButtons.Display(o, "SEQUENCERLABEL"));
        Assert.False(SetterButtons.State(o, "Home"));
        Assert.True(SetterButtons.State(o, "L1"));
        Assert.False(SetterButtons.State(o, "L0"));

        SetterButtons.Press(o, "M1");
        SetterButtons.Press(o, "L7");
        Assert.Equal(7, o.Sequencer.Position % 10);
        SetterButtons.Press(o, "Home");
        Assert.Equal(0, o.Sequencer.Position);
    }

    [Fact]
    public void Banked_generals_and_their_label()
    {
        var o = CombinationSetterTests.Build();
        Assert.Equal(3, SetterButtons.GeneralNumber("General03"));
        Assert.Equal(50, SetterButtons.GeneralNumber("GENERAL50"));
        Assert.Null(SetterButtons.GeneralNumber("General51"));
        Assert.Null(SetterButtons.GeneralNumber("GeneralNext"));
        Assert.Null(SetterButtons.GeneralNumber("General1"));

        SetterButtons.Press(o, "Set");
        SetterButtons.Press(o, "General01");
        SetterButtons.Press(o, "General01");
        Assert.True(SetterButtons.State(o, "General01"));
        Assert.False(SetterButtons.State(o, "General02"));

        Assert.Equal("A", SetterButtons.Display(o, "GeneralLabel"));
        SetterButtons.Press(o, "GeneralNext");
        Assert.Equal("B", SetterButtons.Display(o, "GeneralLabel"));
    }

    [Fact]
    public void Crescendo_banks_step_and_display()
    {
        var o = CombinationSetterTests.Build();
        SetterButtons.Press(o, "CrescendoC");
        Assert.True(SetterButtons.State(o, "CrescendoC"));
        Assert.False(SetterButtons.State(o, "CrescendoA"));
        SetterButtons.Press(o, "CrescendoNext");
        Assert.Equal(o.Crescendo.Step.ToString(), SetterButtons.Display(o, "CrescendoLabel"));
        Assert.Equal(o.Crescendo.Step.ToString(), SetterButtons.LiveCaption(o, "CrescendoCurrent"));
        Assert.True(SetterButtons.State(o, "CrescendoOverride")); // GO's default
        SetterButtons.Press(o, "CrescendoOverride");
        Assert.False(SetterButtons.State(o, "CrescendoOverride"));
    }

    [Fact]
    public void Types_and_fixed_captions_have_no_live_value()
    {
        var o = CombinationSetterTests.Build();
        Assert.Null(SetterButtons.LiveCaption(o, "Prev"));
        Assert.Null(SetterButtons.Display(o, "Prev"));
        Assert.Null(SetterButtons.State(o, "Prev"));
        Assert.True(SetterButtons.IsDisplay("sequencerlabel"));
        Assert.False(SetterButtons.IsDisplay("Current"));
        SetterButtons.Press(o, "Scope");
        Assert.True(SetterButtons.State(o, "Scope"));
        Assert.False(SetterButtons.State(o, "Regular"));
    }

    [Fact]
    public void Midi_learn_names_the_console_pistons()
    {
        var o = CombinationSetterTests.Build();
        Assert.Equal((-1, 4), SetterButtons.PistonOf(o, new GoControlRef(GoControlKind.General, 4)));
        Assert.Equal((2, 3), SetterButtons.PistonOf(o, new GoControlRef(GoControlKind.Divisional, 3, 2)));
        Assert.Equal((-1, 0), SetterButtons.PistonOf(o, new GoControlRef(GoControlKind.Setter, 0, SetterName: "GC")));
        Assert.Equal((-1, -2), SetterButtons.PistonOf(o, new GoControlRef(GoControlKind.Setter, 0, SetterName: "Set")));
        Assert.Null(SetterButtons.PistonOf(o, new GoControlRef(GoControlKind.Setter, 0, SetterName: "Next")));
        Assert.Null(SetterButtons.PistonOf(o, new GoControlRef(GoControlKind.Stop, 1, 1)));
    }

    [Fact]
    public void Lit_covers_setter_buttons_and_leaves_held_only_ones_to_the_view()
    {
        var o = CombinationSetterTests.Build();
        Assert.Null(SetterButtons.Lit(o, new GoControlRef(GoControlKind.Setter, 0, SetterName: "Next")));
        Assert.False(SetterButtons.Lit(o, new GoControlRef(GoControlKind.General, 1)));
        o.SetMode = true;
        Assert.True(SetterButtons.Lit(o, new GoControlRef(GoControlKind.Setter, 0, SetterName: "Set")));
        Assert.Null(SetterButtons.Lit(o, new GoControlRef(GoControlKind.Stop, 1, 1)));
    }

    // ------------------------------------------------------------------ enclosure click and extra panels

    [Theory]
    [InlineData(100, null)]   // outside the mouse rectangle
    [InlineData(10, 0)]       // the top edge of the mouse rectangle closes
    [InlineData(25, 63)]      // half way up the top third
    [InlineData(40, 127)]     // the middle
    [InlineData(65, 95)]      // a quarter of the way down the bottom third
    [InlineData(79, 6)]       // the last row of the mouse rectangle
    public void Enclosure_click_jumps_to_the_top_middle_or_bottom_position(int y, int? expected)
    {
        var item = new GoEnclosureItem(new PixelRect(0, 0, 46, 100), 0, ["a", "b"], [null, null], 0, 0,
            new PixelRect(0, 10, 46, 70), 30, 50, null);
        Assert.Equal(expected, item.ValueAt(20, y == 100 ? 120 : y));
    }

    private const string TwoPanels = """
        [Organ]
        ChurchName=Chiesa
        NumberOfPanels=2

        [Panel001]
        Name=Rumori

        [Panel002]
        Name=Effetti
        """;

    [Fact]
    public void Panel_names_list_the_main_panel_then_the_extra_ones()
    {
        string path = Path.Combine(Path.GetTempPath(), $"gopanels-{Guid.NewGuid():N}.organ");
        File.WriteAllText(path, TwoPanels);
        IReadOnlyDictionary<string, OdfSection> sections;
        try { sections = OdfReader.ParseSections(path); }
        finally { File.Delete(path); }
        Assert.Equal(["Chiesa", "Rumori", "Effetti"], GoPanelLayout.PanelNames(sections));
        Assert.Equal(["Chiesa", "Rumori", "Effetti"], GoPanelLayout.Build(sections, _ => null).Select(s => s.Name));
    }

    [Fact]
    public void Setter_captions_are_Italian_and_numbers_stay_numbers()
    {
        Assert.Equal("Prec.", SetterButtons.Caption("Prev"));
        Assert.Equal("Succ.", SetterButtons.Caption("NEXT"));
        Assert.Equal("Attuale", SetterButtons.Caption("Current"));
        Assert.Equal("Inserisci", SetterButtons.Caption("Insert"));
        Assert.Equal("Elimina", SetterButtons.Caption("Delete"));
        Assert.Equal("Tutto", SetterButtons.Caption("Full"));
        Assert.Equal("G.C.", SetterButtons.Caption("GC"));
        Assert.Equal("7", SetterButtons.Caption("L7"));
        Assert.Equal("3", SetterButtons.Caption("General03"));
        Assert.Equal("B", SetterButtons.Caption("CrescendoB"));
        Assert.Equal("Sconosciuto", SetterButtons.Caption("Sconosciuto"));   // not ours: shown as the ODF names it
    }
}
