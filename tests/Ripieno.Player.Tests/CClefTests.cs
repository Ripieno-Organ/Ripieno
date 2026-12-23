using Ripieno.Reader;

namespace Ripieno.Player.Tests;

/// <summary>
/// The C clefs name their notes (22 Dec 2026, book p250 p251: trombones in tenor clef were read in bass clef).
/// Step 0 is the bottom line of the staff.
/// </summary>
public class CClefTests
{
    [Theory]
    [InlineData('G', 0, "E4")]
    [InlineData('F', 0, "G2")]
    [InlineData('A', 4, "C4")]   // alto: middle C on the middle line
    [InlineData('T', 6, "C4")]   // tenor: middle C on the fourth line
    [InlineData('T', 9, "F4")]
    public void EveryClefNamesItsLines(char clef, int step, string name) => Assert.Equal(name, Piece.NameOf(step, clef));
}
