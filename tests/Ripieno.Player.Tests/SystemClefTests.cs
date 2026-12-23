using Ripieno.Reader;

namespace Ripieno.Player.Tests;

/// <summary>
/// A staff is named by the clef of its own system (1 Dec 2026, the hymn book's pages 39, 54, 182: «3 voci pari» with
/// two treble staves printed after «4 voci dispari» - the lower staff was read in the bass clef most systems show).
/// </summary>
public class SystemClefTests
{
    [Fact]
    public void ABarTakesTheClefItsSystemShows()
    {
        var piece = new Piece { Clefs = ['G', 'F'], Fifths = [0, 0] };
        Assert.Equal('G', piece.ClefOf(new Bar { Clefs = ['G', 'G'] }, 1));
        Assert.Equal('F', piece.ClefOf(new Bar { Clefs = ['G', 'F'] }, 1));
    }

    [Fact]
    public void APartTheSystemDoesNotPrintKeepsThePieceClef()
    {
        var piece = new Piece { Clefs = ['G', 'F'], Fifths = [0, 0] };
        Assert.Equal('F', piece.ClefOf(new Bar(), 1));
        Assert.Equal('G', piece.ClefOf(new Bar { Clefs = ['\0', 'G'] }, 0));
    }
}
