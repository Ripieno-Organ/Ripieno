using Ripieno.Core.Parsing.Go;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// 10 Nov 2026: a .ripieno package read as an .organ took Ripieno from 6 to 11 GB with no organ loaded. A binary file
/// is refused at once; a real organ definition still reads.
/// </summary>
public class OdfReaderBinaryTests
{
    [Fact]
    public void A_binary_file_is_refused_without_being_read()
    {
        string path = Path.Combine(Path.GetTempPath(), $"binary-{Guid.NewGuid():N}.ripieno");
        try
        {
            var bytes = new byte[64 * 1024];
            new Random(1).NextBytes(bytes);
            bytes[10] = 0;
            File.WriteAllBytes(path, bytes);
            Assert.Throws<InvalidDataException>(() => new OdfReader().Read(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void A_text_organ_still_reads()
    {
        string path = Path.Combine(Path.GetTempPath(), $"text-{Guid.NewGuid():N}.organ");
        try
        {
            File.WriteAllText(path, "[Organ]\nChurchName=Prova\nNumberOfManuals=0\n", System.Text.Encoding.Latin1);
            Assert.Equal("Prova", new OdfReader().Read(path).ChurchName);
        }
        finally { File.Delete(path); }
    }
}
