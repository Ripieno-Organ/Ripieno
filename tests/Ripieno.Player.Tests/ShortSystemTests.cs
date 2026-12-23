using Ripieno.Reader;

namespace Ripieno.Player.Tests;

/// <summary>
/// A system with fewer staves than the piece is laid on the parts it stands for (21 Dec 2026, «Cantico dell'agnello»:
/// Solo + organ between systems of S, C, T, B + organ; the organ was laid on tenor and bass and its part stayed empty).
/// </summary>
public class ShortSystemTests
{
    private static StaffReading Staff(char clef, bool lower = false) => new() { Clef = clef, OctaveLower = lower };

    // S, C, T (treble with 8), B, organ (treble + bass, braced)
    private static Piece Choir() => new() { Clefs = ['G', 'G', 'G', 'F', 'G', 'F'], OctaveLower = [2], Keyboards = [4] };

    [Fact]
    public void ASoloOverTheOrganGoesToItsClefAndTheBracedPairToTheOrgan()
    {
        var system = new SystemReading { Staves = [Staff('G', lower: true), Staff('G'), Staff('F')], Braces = [1] };
        Assert.Equal([2, 4, 5], Choir().StavesOf(system));
    }

    [Fact]
    public void TheOrganAloneStaysAsTheSliceLaidIt()
    {
        var system = new SystemReading { Staves = [Staff('G'), Staff('F')], Braces = [0] };
        Assert.Equal([4, 5], Choir().StavesOf(system));
    }
}
