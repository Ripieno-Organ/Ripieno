using Ripieno.Reader;

namespace Ripieno.Player.Tests;

/// <summary>
/// The staves of a system are in one key (1 Dec 2026, the hymn book's pages 138, 155, 35: a bass staff read with a
/// flat too many, the flat of a first note taken for a key, a second song in another key lower on the page).
/// </summary>
public class SystemKeyTests
{
    private static SystemReading System(params int[] fifths) =>
        new() { Staves = [.. fifths.Select(f => new StaffReading { Fifths = f })] };

    [Fact]
    public void AStaffReadWithAFlatMoreTakesTheKeyOfTheOthers()
    {
        var piece = new Piece { Clefs = ['G', 'G', 'F'], Fifths = [-2, -2, -3] };
        Assert.Equal([-2, -2, -2], piece.KeysOf(System(-2, -2, -3), 0, new() { [-2] = 5, [-3] = 1 }));
    }

    [Fact]
    public void TwoStavesThatDisagreeTakeWhatThePieceShowsMost()
    {
        var piece = new Piece { Clefs = ['G', 'F'], Fifths = [-2, -3] };
        Assert.Equal([-2, -2], piece.KeysOf(System(-2, -3), 0, new() { [-2] = 4, [-3] = 2 }));
    }

    [Fact]
    public void ASystemInAnotherKeyKeepsItsOwn()
    {
        // Five parts in one flat; lower on the page the organ alone in two flats (laid on the last two parts)
        var piece = new Piece { Clefs = ['G', 'G', 'G', 'G', 'F'], Fifths = [-1, -1, -1, -1, -1] };
        var keys = piece.KeysOf(System(-2, -2), 3, new() { [-1] = 5, [-2] = 3 });
        Assert.Equal([-2, -2], keys[3..]);
        Assert.Equal(-1, piece.FifthsOf(new Bar { Fifths = keys }, 0));   // a part the system does not print keeps the piece's key
    }

    [Fact]
    public void ATrumpetInBFlatKeepsItsOwnKey()
    {
        var piece = new Piece { Clefs = ['G', 'G', 'F'], Fifths = [1, -1, -1] };
        Assert.Equal([1, -1, -1], piece.KeysOf(System(1, -1, -1), 0, new() { [-1] = 4, [1] = 2 }));
    }
}
