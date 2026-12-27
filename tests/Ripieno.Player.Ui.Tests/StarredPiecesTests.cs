using Ripieno.Player.Engine.Liturgy;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The playlist of the phone (24 Dec 2026): the stars in order, a piece put earlier or later.</summary>
public sealed class StarredPiecesTests
{
    [Fact]
    public void APieceTakesThePlaceOfAnotherAndTheRestMovesAlong()
    {
        List<string> starred = [];
        foreach (string p in new[] { "a", "b", "c", "d" }) StarredPieces.Set(starred, "x/" + p + ".cantoRipieno", true);
        Assert.True(StarredPieces.MoveTo(starred, "x/d.cantoRipieno", "x/b.cantoRipieno"));
        Assert.Equal(["a.cantoRipieno", "d.cantoRipieno", "b.cantoRipieno", "c.cantoRipieno"], starred);
        Assert.True(StarredPieces.MoveTo(starred, "a.cantoRipieno", "D.cantoRipieno"));
        Assert.Equal(["d.cantoRipieno", "a.cantoRipieno", "b.cantoRipieno", "c.cantoRipieno"], starred);
        Assert.False(StarredPieces.MoveTo(starred, "none.cantoRipieno", "a.cantoRipieno"));
        Assert.False(StarredPieces.MoveTo(starred, "a.cantoRipieno", "a.cantoRipieno"));
    }
}
