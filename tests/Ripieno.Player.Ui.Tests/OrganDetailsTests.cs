using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>The column of the chosen organ on the home page.</summary>
public sealed class OrganDetailsTests
{
    [Fact]
    public void Ranks_are_counted_as_the_load_does_with_the_stops_that_hold_their_own_pipes()
    {
        var odf = TestSupport.TestOrgan();   // one [Rank] section, shared by 9 stops
        foreach (var name in new[] { "Viola 8", "Quinta 2 2/3" })
        {
            var own = new GoRank { Name = name };
            own.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = name + ".wav" });
            odf.Manuals[1].Stops.Add(new GoStop { Name = name, NumberOfAccessiblePipes = 1, InlineRank = own });
        }

        var details = OrganDetails.Of(odf, "");

        Assert.Equal(11, details.Stops);
        Assert.Equal(3, details.Ranks);
        Assert.Equal(new OrganRanks(odf).Ranks.Count, details.Ranks);
    }
}
