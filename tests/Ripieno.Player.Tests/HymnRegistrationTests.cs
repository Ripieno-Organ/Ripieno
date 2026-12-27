using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Tests;

public class HymnRegistrationTests
{
    private static string[] Pick(string[] names) => HymnRegistration.ForManual(names).Select(i => names[i]).ToArray();

    [Fact]
    public void Italian_great_gets_principal_8_and_octave_4() =>
        Assert.Equal(["GO  Principale 8'", "GO  Ottava 4'"], Pick(["GO  Principale 8'", "GO  Viola da Gamba 8'", "GO  Flauto a camino 8'", "GO  Voce umana 8'", "GO  Ottava 4'", "GO  Cornetto 2 2/3'", "GO  Ripieno 4 file 1 1/3'"]));

    [Fact]
    public void A_stop_divided_in_two_is_drawn_whole()
    {
        // Bureå funeral chapel: B = bass half, D = treble half, and one of the two spelt another way
        string[] names = ["Salicional 8' B", "Salicional 8' D", "Gedakt 8' B", "Gedackt 8' D", "Rörflöjt 4' B", "Rörflöjt 4' D"];
        Assert.Equal(["Salicional 8' B", "Salicional 8' D"], Pick(names));
        Assert.Equal(["Gedakt 8' B", "Gedackt 8' D"], Pick(names[2..4]));
    }

    [Fact]
    public void German_and_french_names_are_recognised()
    {
        Assert.Equal(["HW  Prinzipal 8'"], Pick(["HW  Gedackt 8'", "HW  Prinzipal 8'", "HW  Mixtur 4 fach"]));
        Assert.Equal(["I  Montre 8'", "I  Prestant 4'"], Pick(["I  Bourdon 16'", "I  Montre 8'", "I  Prestant 4'"]));
        Assert.Equal(["I  Principal 8 Fuß", "I  Octave 4 Fuß"], Pick(["I  Principal 8 Fuß", "I  Octave 4 Fuß"]));
    }

    [Fact]
    public void Noise_and_mutation_stops_are_never_chosen() =>
        Assert.Empty(Pick(["Stop attack noise PT  Principale 2'", "PT  Quinta 2 2/3'", "PT  Cimbalo 2 file 1'", "PT  Regale 8'"]));

    [Fact]
    public void Without_a_principal_8_a_flue_8_is_drawn() =>
        Assert.Equal(["PT  Bordone 8'"], Pick(["PT  Bordone 8'", "PT  Flauto 4'", "PT  Principale 2'", "PT  Regale 8'"]));

    [Fact]
    public void Pedal_gets_a_soft_16()
    {
        string[] pedal = ["P  Subbasso 16'", "P  Principale 8'", "P  Fagotto 16'"];
        Assert.Equal(0, HymnRegistration.ForPedal(pedal));
        Assert.Equal(0, HymnRegistration.ForPedal(["P Subbass 16'", "P Trompete 8'"]));
    }

    [Fact]
    public void The_great_is_the_manual_with_a_principal_8()
    {
        Assert.False(HymnRegistration.HasPrincipal8(["PT  Bordone 8'", "PT  Principale 2'", "PT  Flauto 4'"]));
        Assert.True(HymnRegistration.HasPrincipal8(["GO  Principale 8'", "GO  Ottava 4'"]));
    }
}

public class HymnRegistrationNoiseTests
{
    [Theory]
    [InlineData("Stop attack noise P  Subbasso 16'", true)]
    [InlineData("Key action Manual 1 Attack", true)]
    [InlineData("GO  Principale 8'", false)]
    public void Noise_stops_are_told_by_name(string name, bool noise) => Assert.Equal(noise, HymnRegistration.IsNoiseName(name));

    private static string[] Pick(string[] names, HymnSound sound) => HymnRegistration.ForManual(names, sound).Select(i => names[i]).ToArray();

    private static readonly string[] Italian =
        ["GO  Principale 8'", "GO  Flauto a camino 8'", "GO  Ottava 4'", "GO  Flauto in XII", "GO  Flauto 4'", "GO  Decimaquinta", "GO  Decimanona", "GO  Vigesimaseconda", "GO  Tromba 8'"];

    [Fact]
    public void A_named_sound_is_found_on_an_italian_great()
    {
        Assert.Equal(["GO  Flauto a camino 8'"], Pick(Italian, HymnSound.Dolce));
        Assert.Equal(["GO  Flauto a camino 8'", "GO  Flauto 4'"], Pick(Italian, HymnSound.Flauti));
        Assert.Equal(["GO  Principale 8'"], Pick(Italian, HymnSound.Principale));
        Assert.Equal(["GO  Principale 8'", "GO  Ottava 4'", "GO  Decimaquinta", "GO  Decimanona", "GO  Vigesimaseconda"], Pick(Italian, HymnSound.Ripieno));
    }

    [Fact]
    public void A_named_sound_is_found_on_german_and_french_manuals_and_the_pedal()
    {
        Assert.Equal(["HW  Prinzipal 8'", "HW  Oktave 4'", "HW  Superoktave 2'", "HW  Mixtur 4 fach"],
            Pick(["HW  Gedackt 8'", "HW  Prinzipal 8'", "HW  Oktave 4'", "HW  Superoktave 2'", "HW  Mixtur 4 fach", "HW  Trompete 8'"], HymnSound.Ripieno));
        Assert.Equal(["I  Bourdon 8'"], Pick(["I  Montre 8'", "I  Bourdon 8'", "I  Prestant 4'"], HymnSound.Dolce));
        string[] pedal = ["P  Subbasso 16'", "P  Principale 16'", "P  Ottava 8'", "P  Ottava 4'", "P  Tromba 8'"];
        Assert.Equal([0], HymnRegistration.ForPedal(pedal, HymnSound.Dolce));
        Assert.Equal([0, 2], HymnRegistration.ForPedal(pedal, HymnSound.PrincipaleOttava));
        Assert.Equal([1, 2, 3], HymnRegistration.ForPedal(pedal, HymnSound.Ripieno));
    }

    /// <summary>Bureå's Huvudverk and Pedal as written in the set (26 Dec 2026): «Flauti» drew the Principal, the ripieno had no 4' nor 2'.</summary>
    [Fact]
    public void A_named_sound_is_found_on_a_swedish_organ()
    {
        string[] great = ["Borduna 16'", "Principal 8'", "Quintadena 8'", "Gamba 8'", "Gedakt 8'", "Oktava 4'", "Rörflöjt 4'", "Gambette 4'", "Oktava 2'", "Flöjt 2'", "Sesquialtera II", "Mixtur V", "Trumpet 8'"];
        Assert.Equal(["Gedakt 8'"], Pick(great, HymnSound.Dolce));
        Assert.Equal(["Gedakt 8'", "Rörflöjt 4'"], Pick(great, HymnSound.Flauti));
        Assert.Equal(["Principal 8'"], Pick(great, HymnSound.Principale));
        Assert.Equal(["Principal 8'", "Oktava 4'"], Pick(great, HymnSound.PrincipaleOttava));
        Assert.Equal(["Principal 8'", "Oktava 4'", "Oktava 2'", "Mixtur V"], Pick(great, HymnSound.Ripieno));
        string[] pedal = ["Untersatz 32'", "Principal 16'", "Subbas 16'", "Violon 16'", "Principal 8'", "Gedakt 8'", "Oktava 4'", "Basun 16'"];
        Assert.Equal([2], HymnRegistration.ForPedal(pedal, HymnSound.Flauti));
        Assert.Equal([1, 4, 6], HymnRegistration.ForPedal(pedal, HymnSound.Ripieno));
    }
}
