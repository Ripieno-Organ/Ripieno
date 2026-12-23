using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Tests;

public class DivisionTitleTests
{
    [Theory]
    [InlineData(new[] { "Prinzipal 8", "Gedackt 8", "Octave 4", "Mixtur IV", "Trompete 8" }, OrganLanguage.German)]
    [InlineData(new[] { "Montre 8", "Bourdon 8", "Prestant 4", "Doublette 2", "Cromorne 8" }, OrganLanguage.French)]
    [InlineData(new[] { "Principale 8", "Ottava 4", "Decimaquinta", "Voce umana", "Flauto in VIII" }, OrganLanguage.Italian)]
    [InlineData(new[] { "Open Diapason 8", "Stopped Diapason 8", "Fifteenth 2", "Trumpet 8" }, OrganLanguage.English)]
    [InlineData(new[] { "Prestant 8", "Holpijp 8", "Octaaf 4", "Roerfluit 4", "Mixtuur" }, OrganLanguage.Dutch)]
    [InlineData(new[] { "Principal 8", "Rörflöjt 8", "Oktava 4", "Spetsflöjt 2" }, OrganLanguage.Swedish)]
    public void The_language_is_the_one_the_stops_are_named_in(string[] stops, OrganLanguage expected)
    {
        Assert.Equal(expected, DivisionTitle.DetectLanguage(stops));
    }

    [Fact]
    public void Unknown_names_fall_back_to_Italian()
    {
        Assert.Equal(OrganLanguage.Italian, DivisionTitle.DetectLanguage(["Stop A", "Stop B"]));
    }

    [Theory]
    [InlineData("Pedal", DivisionRole.Pedal)]
    [InlineData("PED", DivisionRole.Pedal)]
    [InlineData("HW", DivisionRole.Great)]
    [InlineData("Grand Orgue", DivisionRole.Great)]
    [InlineData("Great", DivisionRole.Great)]
    [InlineData("Hoofdwerk", DivisionRole.Great)]
    [InlineData("OB", DivisionRole.Upper)]
    [InlineData("Oberwerk", DivisionRole.Upper)]
    [InlineData("RP", DivisionRole.BackPositive)]
    [InlineData("Rückpositiv", DivisionRole.BackPositive)]
    [InlineData("Récit expressif", DivisionRole.Swell)]
    [InlineData("SW", DivisionRole.Swell)]
    [InlineData("Positiv", DivisionRole.Positive)]
    [InlineData("Choir", DivisionRole.Positive)]
    [InlineData("Brustwerk", DivisionRole.Breast)]
    [InlineData("Solo", DivisionRole.Solo)]
    [InlineData("Echo", DivisionRole.Echo)]
    [InlineData("First Manual", DivisionRole.Unknown)]
    public void The_role_comes_from_the_keyboard_name(string manual, DivisionRole expected)
    {
        Assert.Equal(expected, DivisionTitle.Role(manual));
    }

    [Theory]
    [InlineData("HW", OrganLanguage.German, "Hauptwerk")]
    [InlineData("HW", OrganLanguage.French, "Grand-Orgue")]
    [InlineData("HW", OrganLanguage.Italian, "Grand'Organo")]
    [InlineData("RP", OrganLanguage.Dutch, "Rugwerk")]
    [InlineData("SW", OrganLanguage.English, "Swell")]
    [InlineData("PED", OrganLanguage.Swedish, "Pedal")]
    [InlineData("Pedal", OrganLanguage.Italian, "Pedale")]
    public void A_known_division_is_named_in_the_language_of_the_stops(string manual, OrganLanguage language, string expected)
    {
        Assert.Equal(expected, DivisionTitle.For(manual, language));
    }

    [Fact]
    public void An_unknown_division_keeps_its_own_name()
    {
        Assert.Equal("First Manual", DivisionTitle.For("First Manual", OrganLanguage.German));
    }

    [Theory]
    [InlineData("1.low", 1, OrganLanguage.German, "Hauptwerk")]
    [InlineData("2.low", 2, OrganLanguage.German, "II. Manual")]
    [InlineData("Manual 3", 3, OrganLanguage.Italian, "Manuale III")]
    [InlineData("Clavier 2", 2, OrganLanguage.French, "Clavier II")]
    public void An_unknown_keyboard_is_named_by_its_place_the_first_being_the_main_one(string manual, int number, OrganLanguage language, string expected)
    {
        Assert.Equal(expected, DivisionTitle.For(manual, language, number));
    }
}
