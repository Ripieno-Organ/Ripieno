using Ripieno.Core.Io;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// GrandOrgue logs a warning for every file whose spelling in the ODF differs from the one on
/// disk, so paths have to be written with the real casing.
/// </summary>
public class RealPathResolverTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gos-realpath-" + Guid.NewGuid().ToString("N"));

    public RealPathResolverTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Images", "Keys"));
        File.WriteAllText(Path.Combine(_dir, "Images", "Keys", "Up-CF.bmp"), "x");
        RealPathResolver.ClearCache();
    }

    public void Dispose()
    {
        RealPathResolver.ClearCache();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void FixesTheCaseOfFileAndDirectories()
    {
        string wrong = Path.Combine(_dir, "images", "keys", "up-cf.BMP");
        string real = RealPathResolver.GetRealPath(wrong);

        Assert.EndsWith(Path.Combine("Images", "Keys", "Up-CF.bmp"), real);
    }

    [Fact]
    public void LeavesAnAlreadyCorrectPathAlone()
    {
        string correct = Path.Combine(_dir, "Images", "Keys", "Up-CF.bmp");

        Assert.Equal(correct, RealPathResolver.GetRealPath(correct));
    }

    [Fact]
    public void ReturnsMissingPathUnchanged()
    {
        string missing = Path.Combine(_dir, "Images", "Keys", "absent.bmp");

        Assert.Equal(missing, RealPathResolver.GetRealPath(missing));
    }

    [Fact]
    public void ReturnsEmptyPathUnchanged() => Assert.Equal("", RealPathResolver.GetRealPath(""));
}
