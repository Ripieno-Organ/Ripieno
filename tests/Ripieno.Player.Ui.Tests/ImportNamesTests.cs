using System.IO;
using Ripieno.Player.Views;
using Xunit;

namespace Ripieno.Player.Ui.Tests;

/// <summary>10 Nov 2026, user: an import never replaces what is there, and a reading is only on its way into the canto.</summary>
public class ImportNamesTests
{
    [Fact]
    public void An_import_takes_the_next_free_name_and_never_mixes_with_numbered_pieces()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ripieno-names-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            Assert.Equal(Path.Combine(folder, "Santo.cantoRipieno"), ScoreImport.FreeName(folder, "Santo", ".cantoRipieno"));
            File.WriteAllText(Path.Combine(folder, "Santo.cantoRipieno"), "");
            Assert.Equal(Path.Combine(folder, "Santo (2).cantoRipieno"), ScoreImport.FreeName(folder, "Santo", ".cantoRipieno"));
            // only an extra piece of «Santo (2)» is left: that name is still taken
            File.WriteAllText(Path.Combine(folder, "Santo (2).2.cantoRipieno"), "");
            Assert.Equal(Path.Combine(folder, "Santo (3).cantoRipieno"), ScoreImport.FreeName(folder, "Santo", ".cantoRipieno"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Two_readings_of_one_photo_get_folders_of_their_own_away_from_the_photo()
    {
        string a = ScoreImport.WorkFolder(@"C:\Foto\zx-80.jpg"), b = ScoreImport.WorkFolder(@"C:\Foto\zx-80.jpg");
        try
        {
            Assert.NotEqual(a, b);
            Assert.True(Directory.Exists(a) && Directory.Exists(b));
            Assert.StartsWith(ScoreImport.WorkRoot, a);
        }
        finally { Directory.Delete(a, true); Directory.Delete(b, true); }
    }

    [Fact]
    public void Old_readings_are_deleted_and_recent_ones_stay()
    {
        string root = Path.Combine(Path.GetTempPath(), "ripieno-tidy-" + Guid.NewGuid().ToString("N"));
        string old = Directory.CreateDirectory(Path.Combine(root, "vecchia")).FullName;
        string recent = Directory.CreateDirectory(Path.Combine(root, "recente")).FullName;
        File.WriteAllText(Path.Combine(old, "a.mxl"), "");
        Directory.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-(ScoreImport.KeepDays + 1)));
        try
        {
            ScoreImport.TidyWork(root);
            Assert.False(Directory.Exists(old));
            Assert.True(Directory.Exists(recent));
        }
        finally { Directory.Delete(root, true); }
    }
}
