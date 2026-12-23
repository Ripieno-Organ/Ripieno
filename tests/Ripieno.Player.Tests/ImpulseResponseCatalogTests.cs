using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

public class ImpulseResponseCatalogTests
{
    private static string AssetsFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "assets", "ImpulseResponses"))) dir = dir.Parent;
        return dir == null ? "" : Path.Combine(dir.FullName, "assets", "ImpulseResponses");
    }

    [Fact]
    public void Bundled_rooms_all_load_with_their_credits()
    {
        string folder = AssetsFolder();
        Assert.NotEqual("", folder);
        var rooms = ImpulseResponseCatalog.Load(folder);
        Assert.Equal(8, rooms.Count);
        foreach (var r in rooms)
        {
            Assert.Contains("CC BY 4.0", r.Licence);
            Assert.StartsWith("https://", r.LicenceUrl);
            Assert.NotEqual("", r.Author);
            Assert.True(r.Rt60 > 0);
            Assert.Contains("modificato", r.CreditLine);
            // each one must be a response the convolution can actually read
            var ir = ConvolutionReverb.Load(ImpulseResponseCatalog.PathOf(r, folder), 48000);
            Assert.True(ir.Frames > 0);
        }
    }

    [Fact]
    public void Missing_folder_gives_an_empty_catalog()
    {
        Assert.Empty(ImpulseResponseCatalog.Load(Path.Combine(Path.GetTempPath(), "no-such-ir-folder")));
    }
}
