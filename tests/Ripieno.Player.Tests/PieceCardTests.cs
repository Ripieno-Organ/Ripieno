using Ripieno.Player.Engine.Liturgy;
using Xunit;

namespace Ripieno.Player.Tests;

/// <summary>
/// The piece's card (19 Dec 2026, user: «catalogare con più informazioni possibili»): what a title says by itself, what
/// is written by hand winning over it, and the card kept inside the canto.
/// </summary>
public class PieceCardTests
{
    [Theory]
    [InlineData("Bach, Ach Gott und Herr BWV 693", "Bach", "Corale", "Corali Kirnberger", "BWV 693")]
    [InlineData("Toccata e fuga in re minore bwv565", "Bach", "Toccata", "", "BWV 565")]
    [InlineData("Ich ruf zu dir BWV 639", "Bach", "Corale", "Orgelbüchlein", "BWV 639")]
    [InlineData("Mozart, Fantasia K. 594", "Mozart", "", "", "K. 594")]
    [InlineData("Buxtehude Praeludium BuxWV 137", "Buxtehude", "", "", "BuxWV 137")]
    [InlineData("Mendelssohn, Sonata Op. 65", "Mendelssohn", "", "", "Op. 65")]
    [InlineData("Symbolum 77", "", "", "", "")]
    [InlineData("Dal 1970 in poi, canto", "", "", "", "")]
    public void ATitleSaysComposerAndCatalogueAndForBachFormAndCollection(string title, string composer, string form, string collection, string catalogue)
    {
        var card = PieceCard.Recognise(title);
        Assert.Equal((composer, form, collection, catalogue), (card.Composer, card.Form, card.Collection, card.Catalogue));
    }

    [Fact]
    public void TheToFixMarkIsALabelPutOnOnceAndTakenOffAlone()
    {
        var card = new PieceCard(Labels: ["Maria"]);
        Assert.False(card.ToFix);
        var marked = card.WithToFix(true).WithToFix(true);
        Assert.Equal(["Maria", PieceCard.ToFixLabel], marked.Labels);
        Assert.True(new PieceCard(Labels: [" da sistemare "]).ToFix);
        Assert.Equal(["Maria"], marked.WithToFix(false).Labels);
    }

    [Fact]
    public void WhatIsWrittenWinsOverWhatIsRecognisedAndEveryFieldIsSearched()
    {
        var written = PieceCard.Empty.With(1, " Fantasia corale ").With(4, "Natale, processione, natale");
        Assert.Equal("Fantasia corale", written.Form);
        Assert.Equal(["Natale", "processione"], written.Labels);
        var card = written.Or(PieceCard.Recognise("Bach, Ach Gott und Herr BWV 693"));
        Assert.Equal(("Bach", "Fantasia corale", "Corali Kirnberger"), (card.Composer, card.Form, card.Collection));
        Assert.Equal("Bach Fantasia corale Corali Kirnberger BWV 693 Natale processione", card.Words);
        Assert.Equal("Natale, processione", card.Field(4));
        Assert.Equal(5, PieceCard.FieldNames.Count);
    }

    [Fact]
    public void TheCardIsKeptInsideTheCanto()
    {
        var canto = new Canto { Round = [] };
        canto.Card = new PieceCard("Mozart", "Fantasia", "", "K. 608", ["concerto"]);
        var read = Canto.FromJson(canto.ToJson())!;
        Assert.Equal(canto.Card.Words, read.Card.Words);
        Assert.Null(read.Collection);                                                      // an empty field is not written
    }
}
