using System.IO;
using Ripieno.Core.Synthesis;
using Xunit;

namespace Ripieno.Core.Tests;

public class SynthesizedOrganTests
{
    [Fact]
    public void PackThenUnpack_GivesBackTheOrganFolder_AndAChangedFileUnpacksAfresh()
    {
        string root = Path.Combine(Path.GetTempPath(), "ripieno-sintesi-test-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            string folder = Path.Combine(root, "organo");
            Directory.CreateDirectory(Path.Combine(folder, "Pedale", "Basso 8 Vicino"));
            File.WriteAllText(Path.Combine(folder, "Organo.organ"), "[Organ]");
            File.WriteAllText(Path.Combine(folder, "Pedale", "Basso 8 Vicino", SynthesizedSamples.FileName), "{}");
            Directory.CreateDirectory(Path.Combine(folder, "Immagini"));
            File.WriteAllText(Path.Combine(folder, "Immagini", "anteprima.png"), "x");

            string file = Path.Combine(root, "Prova" + SynthesizedOrgan.Extension);
            SynthesizedOrgan.Pack(folder, file);
            Assert.True(SynthesizedOrgan.Is(file));
            Assert.Equal("Organo", SynthesizedOrgan.OrganName(file));

            string work = Path.Combine(root, "lavoro");
            string organ = SynthesizedOrgan.Unpack(file, work);
            Assert.Equal("[Organ]", File.ReadAllText(organ));
            string unpacked = Path.GetDirectoryName(organ)!;
            Assert.True(File.Exists(Path.Combine(unpacked, "Pedale", "Basso 8 Vicino", SynthesizedSamples.FileName)));
            Assert.False(File.Exists(Path.Combine(unpacked, "Immagini", "anteprima.png")));
            Assert.Equal(organ, SynthesizedOrgan.Unpack(file, work));

            // A new version of the organ: a fresh folder, the old one deleted
            File.WriteAllText(Path.Combine(folder, "Organo.organ"), "[Organ] nuovo");
            File.Delete(file);
            SynthesizedOrgan.Pack(folder, file);
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
            string again = SynthesizedOrgan.Unpack(file, work);
            Assert.Equal("[Organ] nuovo", File.ReadAllText(again));
            Assert.Single(Directory.GetDirectories(work));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
