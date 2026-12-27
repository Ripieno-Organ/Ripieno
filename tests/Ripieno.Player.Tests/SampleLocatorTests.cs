using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player.Tests;

/// <summary>Samples whose folders are not where the .organ says are found in the subfolders of the .organ's folder.</summary>
public class SampleLocatorTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ripieno-locator-" + Guid.NewGuid().ToString("N"));

    public SampleLocatorTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, true); } catch (IOException) { }
    }

    private string Touch(string relative)
    {
        string path = Path.Combine(_folder, Ripieno.Core.Io.OrganPath.Local(relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, []);
        return path;
    }

    private static GoOrgan Organ(params string[] paths)
    {
        var odf = new GoOrgan();
        var rank = new GoRank();
        foreach (string p in paths) rank.Pipes.Add(new GoPipe { SamplePath = p });
        odf.Ranks.Add(rank);
        return odf;
    }

    [Fact]
    public void A_missing_folder_is_found_below_the_organ_matching_the_most_folders_from_the_end()
    {
        string principal = Touch(@"Forcalquier\Pipe\Principal8\036-c.wav");
        Touch(@"Forcalquier\Pipe\Bourdon8\036-c.wav");
        string flute = Touch(@"Forcalquier\Pipe\Flute4\037-c#.wav");
        var odf = Organ(@"OrganInstallationPackages\002107\Pipe\Principal8\036-c.wav", @"D:\Altrove\Flute4\037-c#.wav");

        int redirected = SampleLocator.Fix(Path.Combine(_folder, "Forcalquier.organ"), odf);

        Assert.Equal(2, redirected);
        Assert.Equal(principal, odf.Ranks[0].Pipes[0].SamplePath, ignoreCase: true);
        Assert.Equal(flute, odf.Ranks[0].Pipes[1].SamplePath, ignoreCase: true);
        Assert.Single(odf.LoadWarnings);
    }

    [Fact]
    public void An_organ_laid_out_right_is_not_touched_and_a_doubtful_match_stays_missing()
    {
        Touch(@"Pipe\Principal8\036-c.wav");
        var right = Organ(@"Pipe\Principal8\036-c.wav");
        Assert.Equal(0, SampleLocator.Fix(Path.Combine(_folder, "a.organ"), right));
        Assert.Equal(@"Pipe\Principal8\036-c.wav", right.Ranks[0].Pipes[0].SamplePath);
        Assert.Empty(right.LoadWarnings);

        Touch(@"Pipe\Bourdon8\036-c.wav");
        var doubtful = Organ(@"Altro\036-c.wav");   // two files with that name, neither folder matches: which pipe?
        Assert.Equal(0, SampleLocator.Fix(Path.Combine(_folder, "b.organ"), doubtful));
        Assert.Equal(@"Altro\036-c.wav", doubtful.Ranks[0].Pipes[0].SamplePath);
    }
}
