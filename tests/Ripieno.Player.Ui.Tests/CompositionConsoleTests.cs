using System.IO;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Services;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// A composition's «Console originale» = the look chosen when it was made (20 Dec 2026, user: «solo quella scelta in fase
/// di creazione diventa la sua originale, poi se uno la sceglie diversa è quella impostata a tema»).
/// </summary>
public sealed class CompositionConsoleTests
{
    [Fact]
    public void TheWorkingOrganOfACompositionIsKnownByItsPath()
    {
        string work = Path.Combine(Path.GetTempPath(), "RipienoWork");
        var c = new OrganComposition { Name = "Buckeburg & Noordborek" };
        string organ = CompositionBuilder.OrganPathOf(Path.Combine(work, "Composizioni", "b.ripienoComposizione"), c, work);
        Assert.True(CompositionBuilder.IsWorkOrgan(organ, work));
        Assert.False(CompositionBuilder.IsWorkOrgan(Path.Combine(work, "Aperti", "Azzio", "Azzio.organ"), work));
        Assert.False(CompositionBuilder.IsWorkOrgan(null, work));
    }

    [Fact]
    public void TheLookOfTheStepBecomesTheOriginalAndTheThemedOneIsKept()
    {
        var chosen = new OrganView { ThemeName = "Noce gotico", Themed = true };
        var made = CompositionConsole.AfterStep(null, chosen);
        Assert.Equal("Noce gotico", made.Original!.ThemeName);
        Assert.False(made.Themed);                                         // the main console is the original
        Assert.False(CompositionConsole.OffersThemed(made));               // no other look chosen yet: only «Console originale»

        made.ThemeName = "Legno chiaro";                                   // a theme chosen afterwards in «Aspetto»
        Assert.True(CompositionConsole.OffersThemed(made));                // now both cards
        Assert.Equal("Noce gotico", CompositionConsole.StepStart(made).ThemeName);   // the step starts from the original

        var again = CompositionConsole.AfterStep(made, new OrganView { ThemeName = "Rovere" });
        Assert.Equal("Rovere", again.Original!.ThemeName);
        Assert.Equal("Legno chiaro", again.ThemeName);                     // the themed look stays
        Assert.Null(again.Original.Original);
    }
}
