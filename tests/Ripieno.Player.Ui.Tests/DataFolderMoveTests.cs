using System.IO;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>12 Nov 2026: the old «Ripieno Virtual Organ Studio» data folder becomes «Ripieno» in the saved settings.</summary>
public class DataFolderMoveTests
{
    private const string Old = @"C:\Users\x\Documents\Ripieno Virtual Organ Studio";
    private const string New = @"C:\Users\x\Documents\Ripieno";

    [Fact]
    public void RewritesTheOldFolderInEverySpelling()
    {
        string json = """
            {
              "SongsFolder": "C:\\Users\\x\\Documents\\Ripieno Virtual Organ Studio\\Canti",
              "Slash": "C:/Users/x/Documents/Ripieno Virtual Organ Studio/Organi/a.ripieno",
              "Root": "C:\\Users\\x\\Documents\\Ripieno Virtual Organ Studio"
            }
            """;
        string done = DataFolderMove.Replace(json, Old, New);
        Assert.Contains(@"""C:\\Users\\x\\Documents\\Ripieno\\Canti""", done);
        Assert.Contains(@"""C:/Users/x/Documents/Ripieno/Organi/a.ripieno""", done);
        Assert.Contains(@"""C:\\Users\\x\\Documents\\Ripieno""", done);
        Assert.DoesNotContain("Virtual Organ Studio", done);
    }

    [Fact]
    public void LeavesOtherFoldersWithTheOldNameAlone()
    {
        // The repo on the share is also called «Ripieno Virtual Organ Studio»: its organs must keep their paths
        string json = """
            { "a": "M:\\Progetti\\Ripieno Virtual Organ Studio\\Sampleset\\Pibrac.organ",
              "b": "C:\\Users\\x\\Documents\\Ripieno Virtual Organ Studio 2\\x" }
            """;
        Assert.Equal(json, DataFolderMove.Replace(json, Old, New));
    }

    [Fact]
    public void RewritesTheSettingsFilesInTheFolder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ripieno-move-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "Repertori"));
        try
        {
            string escaped = Old.Replace(@"\", @"\\");
            File.WriteAllText(Path.Combine(folder, "settings.json"), $"{{ \"CacheRoot\": \"{escaped}\\\\Organi\" }}");
            File.WriteAllText(Path.Combine(folder, "Repertori", "Domenica.json"), $"{{ \"Path\": \"{escaped}\\\\Canti\\\\Santo.cantoRipieno\" }}");
            DataFolderMove.RewritePaths(folder, Old, New);
            Assert.DoesNotContain("Virtual Organ Studio", File.ReadAllText(Path.Combine(folder, "settings.json")));
            Assert.DoesNotContain("Virtual Organ Studio", File.ReadAllText(Path.Combine(folder, "Repertori", "Domenica.json")));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
