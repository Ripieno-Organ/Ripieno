using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The stanzas' box (one source for the WPF and the Avalonia box): columns, and the stanzas left out.</summary>
public sealed class StanzaChoiceTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(5, 3)]
    [InlineData(6, 3)]
    [InlineData(9, 4)]
    public void FewStanzasSideBySideManyInFourColumns(int stanzas, int columns) => Assert.Equal(columns, StanzaChoice.Columns(stanzas));

    [Fact]
    public void TheStanzasNotLitAreLeftOutButTheFirstIsAlwaysSung()
    {
        Assert.Equal([2, 4], StanzaChoice.Skipped([true, false, true, false]));
        Assert.Equal([2, 3], StanzaChoice.Skipped([false, false, false]));
        Assert.Empty(StanzaChoice.Skipped([true, true]));
    }
}
