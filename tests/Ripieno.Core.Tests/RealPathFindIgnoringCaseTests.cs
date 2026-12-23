using Ripieno.Core.Io;

namespace Ripieno.Core.Tests;

/// <summary>A sample named in a Windows-made .organ with another case than on disk is still found (Linux, 20 Nov 2026).</summary>
public class RealPathFindIgnoringCaseTests
{
    [Fact]
    public void FileSpelledWithOtherCaseIsFound()
    {
        string root = Path.Combine(Path.GetTempPath(), $"case-{Guid.NewGuid():N}");
        string real = Path.Combine(root, "pipes", "bourdon", "036-c.wav");
        Directory.CreateDirectory(Path.GetDirectoryName(real)!);
        File.WriteAllBytes(real, [1]);
        try
        {
            string written = Path.Combine(root, "Pipes", "Bourdon", "036-C.WAV");
            string found = RealPathResolver.FindIgnoringCase(written);
            Assert.True(File.Exists(found));
            // Linux: the real spelling; Windows/macOS: the path as given, which the file system finds anyway
            if (OperatingSystem.IsLinux()) Assert.Equal(real, found);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void MissingFileIsGivenBackUnchanged()
    {
        string missing = Path.Combine(Path.GetTempPath(), $"case-{Guid.NewGuid():N}", "Nope.wav");
        Assert.Equal(missing, RealPathResolver.FindIgnoringCase(missing));
    }
}
