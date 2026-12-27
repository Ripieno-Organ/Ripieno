using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Ripieno.Core.Io;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Packaging;
using Ripieno.Core.Parsing.Go;

namespace Ripieno.Core.Tests;

/// <summary>
/// The .orgue must install and load in GrandOrgue with zero warnings: the archive is checked
/// against the rules of GOArchiveReader.cpp, the paths against how GOLoaderFilename resolves
/// them inside a package (from the archive root, exact spelling).
/// </summary>
public class OrguePackagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ripieno-orgue-" + Guid.NewGuid().ToString("N"));
    private string OrganDir => Path.Combine(_root, "Organ");
    private string OrganPath => Path.Combine(OrganDir, "Test Organ.organ");
    private string OutPath => Path.Combine(_root, "out", "Test Organ.orgue");

    public OrguePackagerTests()
    {
        Directory.CreateDirectory(OrganDir);
        RealPathResolver.ClearCache();
    }

    public void Dispose()
    {
        RealPathResolver.ClearCache();
        try { Directory.Delete(_root, true); } catch (IOException) { }
    }

    // ------------------------------------------------------------------ fixture

    private void WriteFile(string relativeToRoot, string content) =>
        WriteFile(relativeToRoot, Encoding.ASCII.GetBytes(content));

    private void WriteFile(string relativeToRoot, byte[] content)
    {
        // named the Windows way («Samples\Principale\036.wav»): on Linux that would be one file name
        string p = Path.Combine(_root, Ripieno.Core.Io.OrganPath.Local(relativeToRoot));
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, content);
    }

    /// <summary>A two-pipe rank with a release, a DUMMY pipe, a panel image, a drawstop and a manual key bitmap, all in sibling folders.</summary>
    private void WriteOrgan(Action<GoOrgan>? tweak = null)
    {
        WriteFile(@"Samples\Principale\036.wav", "RIFF-036");
        WriteFile(@"Samples\Principale\037.WAV", "RIFF-037");
        WriteFile(@"Samples\Principale\rel036.wav", "RIFF-rel");
        WriteFile(@"Images\fondo.png", "PNG-fondo");
        WriteFile(@"Images\tasto.bmp", "BMP-tasto");
        WriteFile(@"Images\registro.png", "PNG-registro");

        var organ = new GoOrgan { ChurchName = "Chiesa di Prova", OrganBuilder = "Callido", RecordingDetails = "2026", HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "W" });
        var rank = new GoRank { Name = "Principale", NumberOfLogicalPipes = 3 };
        var p1 = new GoPipe { PipeNumber = 1, SamplePath = @"..\Samples\Principale\036.wav" };
        p1.Releases.Add(new GoPipeRelease { SamplePath = @"..\Samples\Principale\rel036.wav" });
        rank.Pipes.Add(p1);
        rank.Pipes.Add(new GoPipe { PipeNumber = 2, SamplePath = @"..\Samples\Principale\037.WAV" });
        rank.Pipes.Add(new GoPipe { PipeNumber = 3, SamplePath = "DUMMY" });
        organ.Ranks.Add(rank);
        var manual = new GoManual { Name = "Grand'Organo" };
        manual.Stops.Add(new GoStop { Name = "Principale 8'", NumberOfAccessiblePipes = 3 });
        manual.Stops[0].RankRefs.Add(new GoStopRankRef { RankNumber = 1 });
        organ.Manuals.Add(manual);

        var panel = new GoPanel { Name = "Consolle" };
        panel.Images.Add(new GoPanelImage { ImagePath = @"..\Images\fondo.png" });
        var stopEl = new GoPanelElement { ElementType = PanelElementType.Stop, ManualIndex = 1, ElementIndex = 1,
            ImageOn = @"..\Images\registro.png", ImageOff = @"..\images\REGISTRO.png" };
        var manualEl = new GoPanelElement { ElementType = PanelElementType.Manual, ManualIndex = 1 };
        manualEl.ExtraSettings["ImageOn_C"] = @"..\Images\tasto.bmp";
        manualEl.ExtraSettings["Width_C"] = "12";
        panel.Elements.Add(stopEl);
        panel.Elements.Add(manualEl);
        organ.Panels.Add(panel);

        tweak?.Invoke(organ);
        new OdfWriter().Write(organ, OrganPath);
    }

    private static Dictionary<string, byte[]> ReadEntries(string orgue)
    {
        using var zip = ZipFile.OpenRead(orgue);
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var e in zip.Entries)
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms); // .NET verifies the CRC at the end of the entry
            result.Add(e.FullName, ms.ToArray());
        }
        return result;
    }

    // ------------------------------------------------------------------ tests

    [Fact]
    public void Crc32MatchesTheZipCheckValue()
    {
        Assert.Equal(0xCBF43926u, Crc32.Compute("123456789"u8));
        var big = new byte[1000];
        for (int i = 0; i < big.Length; i++) big[i] = (byte)(i * 7);
        Assert.Equal(Crc32.Compute(big), Crc32.Append(Crc32.Compute(big.AsSpan(0, 333)), big.AsSpan(333)));
    }

    [Fact]
    public void PackagesTheOrganAndEveryReferencedFileOnce()
    {
        WriteOrgan();

        var result = new OrguePackager().Package(OrganPath, OutPath);

        var entries = ReadEntries(OutPath);
        Assert.Equal(new[]
        {
            "Images/fondo.png", "Images/registro.png", "Images/tasto.bmp",
            "Samples/Principale/036.wav", "Samples/Principale/037.wav", "Samples/Principale/rel036.wav",
            "Test Organ.organ", "organindex.ini",
        }, entries.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal("RIFF-037", Encoding.ASCII.GetString(entries["Samples/Principale/037.wav"]));
        Assert.Equal(6, result.FileCount);
        Assert.Equal("Test Organ.organ", result.OrganEntryName);
        Assert.Equal(new FileInfo(OutPath).Length, result.PackageBytes);
        Assert.False(File.Exists(OutPath + ".tmp"));
    }

    [Fact]
    public void WritesTheIndexOfAStandAlonePackage()
    {
        WriteOrgan();

        new OrguePackager().Package(OrganPath, OutPath, title: "Prova Ripieno");

        byte[] raw = ReadEntries(OutPath)["organindex.ini"];
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, raw[..3]);
        string ini = Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
        Assert.Equal(
            "[General]\nTitle=Prova Ripieno\nDependencyCount=0\nOrganCount=1\n" +
            "[Organ001]\nFilename=Test Organ.organ\nChurchName=Chiesa di Prova\n" +
            "OrganBuilder=Callido\nRecordingDetails=2026\n", ini);
    }

    [Fact]
    public void RewritesThePathsSoTheyResolveFromTheArchiveRoot()
    {
        WriteOrgan();
        new OrguePackager().Package(OrganPath, OutPath);
        var entries = ReadEntries(OutPath);

        string inner = Path.Combine(_root, "inner.organ");
        File.WriteAllBytes(inner, entries["Test Organ.organ"]);
        var organ = new OdfReader().Read(inner);

        var pipes = organ.Ranks[0].Pipes;
        Assert.Equal(@"Samples\Principale\036.wav", pipes[0].SamplePath);
        Assert.Equal(@"Samples\Principale\rel036.wav", pipes[0].Releases[0].SamplePath);
        Assert.Equal(@"Samples\Principale\037.wav", pipes[1].SamplePath);
        Assert.Equal("DUMMY", pipes[2].SamplePath);
        Assert.Equal(@"Images\fondo.png", organ.Panels[0].Images[0].ImagePath);
        // two spellings of the same file on disk: one entry, one name
        Assert.Equal(@"Images\registro.png", organ.Panels[0].Elements[0].ImageOn);
        Assert.Equal(@"Images\registro.png", organ.Panels[0].Elements[0].ImageOff);
        Assert.Equal(@"Images\tasto.bmp", organ.Panels[0].Elements[1].ExtraSettings["ImageOn_C"]);
        Assert.Equal("12", organ.Panels[0].Elements[1].ExtraSettings["Width_C"]);
        Assert.Equal("Chiesa di Prova", organ.ChurchName);

        // GOLoaderFilename looks every path up in the archive by exact name, '\' as separator
        foreach (var path in OdfFileReferences.Collect(organ))
        {
            Assert.DoesNotContain("..", path);
            Assert.Contains(path.Replace('\\', '/'), entries.Keys);
        }
    }

    [Fact]
    public void KeepsTheOriginalOdfTextAndRewritesOnlyTheFileReferences()
    {
        WriteFile(@"Samples\a.wav", "RIFF-a");
        WriteFile(@"Samples\b.wav", "RIFF-b");
        WriteFile(@"Images\label.png", "PNG-label");
        WriteFile(@"Images\key.bmp", "BMP-key");
        WriteFile(@"Organ\info.html", "<html/>");
        const string original =
            "; Organo scritto a mano, non da Ripieno\r\n" +
            "[Organ]\r\n" +
            "ChurchName=San Zeno à Verona\r\n" +
            "InfoFilename=info.html\r\n" +
            "UnknownOrganKey=qualcosa\r\n" +
            "\r\n" +
            "[Rank001]\r\n" +
            "Name=Principale\r\n" +
            "Pipe001=..\\Samples\\a.wav ; commento dopo il valore\r\n" +
            "Pipe001AttackCount=1\r\n" +
            "Pipe001Attack001=..\\Samples\\b.wav\r\n" +
            "Pipe002=DUMMY\r\n" +
            "Pipe003=REF:001:001:001\r\n" +
            "[Label001]\r\n" +
            "Name=Etichetta\r\n" +
            "Image=  ..\\Images\\label.png  \r\n" +
            "UnknownLabelKey=..\\Images\\label.png\r\n" +
            "[Panel001Element001]\n" +
            "Type=Manual\n" +
            "Key001ImageOn=..\\Images\\key.bmp\n" +
            "Key001ImageOff=../GO:manual01Off_C\n" +
            "image=..\\Images\\non-un-file.png\n";
        File.WriteAllBytes(OrganPath, Encoding.Latin1.GetBytes(original));

        var result = new OrguePackager().Package(OrganPath, OutPath);

        var entries = ReadEntries(OutPath);
        string expected = original
            .Replace("InfoFilename=info.html\r\n", "")
            .Replace("Pipe001=..\\Samples\\a.wav ;", "Pipe001=Samples\\a.wav ;")
            .Replace("Pipe001Attack001=..\\Samples\\b.wav", "Pipe001Attack001=Samples\\b.wav")
            .Replace("Image=  ..\\Images\\label.png  ", "Image=  Images\\label.png  ")
            .Replace("Key001ImageOn=..\\Images\\key.bmp", "Key001ImageOn=Images\\key.bmp");
        Assert.Equal(expected, Encoding.Latin1.GetString(entries["Test Organ.organ"]));
        Assert.Equal(new[]
        {
            "Images/key.bmp", "Images/label.png", "Samples/a.wav", "Samples/b.wav",
            "Test Organ.organ", "organindex.ini",
        }, entries.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.Equal(4, result.FileCount);
        string ini = Encoding.UTF8.GetString(entries["organindex.ini"], 3, entries["organindex.ini"].Length - 3);
        Assert.Contains("ChurchName=San Zeno à Verona\n", ini);
    }

    [Fact]
    public void FollowsTheZipRulesOfGrandOrgue()
    {
        WriteOrgan();
        new OrguePackager().Package(OrganPath, OutPath);

        GoArchiveRules.Check(File.ReadAllBytes(OutPath));
    }

    [Fact]
    public void MissingFilesFailWithTheirListAndNoPackage()
    {
        WriteOrgan(o => o.Ranks[0].Pipes[1].SamplePath = @"..\Samples\Principale\manca.wav");

        var ex = Assert.Throws<OrguePackageException>(() => new OrguePackager().Package(OrganPath, OutPath));

        Assert.Equal(new[] { @"..\Samples\Principale\manca.wav" }, ex.MissingFiles);
        Assert.Contains("non esiste", ex.Message);
        Assert.Contains("manca.wav", ex.Message);
        Assert.False(File.Exists(OutPath));
        Assert.False(File.Exists(OutPath + ".tmp"));
    }

    [Fact]
    public void ReportsProgressUpToTheTotal()
    {
        WriteOrgan();
        var reports = new List<(long done, long total, string file)>();

        new OrguePackager().Package(OrganPath, OutPath, new SyncProgress(reports.Add));

        Assert.NotEmpty(reports);
        var last = reports[^1];
        Assert.Equal(last.total, last.done);
        Assert.Contains(reports, r => r.file == "Samples/Principale/036.wav");
    }

    [Fact]
    public void CancellationLeavesNoFile()
    {
        WriteOrgan();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => new OrguePackager().Package(OrganPath, OutPath, null, cts.Token));
        Assert.False(File.Exists(OutPath));
        Assert.False(File.Exists(OutPath + ".tmp"));
    }

    private sealed class SyncProgress(Action<(long, long, string)> onReport) : IProgress<(long done, long total, string file)>
    {
        public void Report((long done, long total, string file) value) => onReport(value);
    }

    /// <summary>
    /// The checks of GOArchiveReader.cpp (ReadEndRecord, ReadCentralDirectory, ReadFileRecord),
    /// failing where GrandOrgue would log an error.
    /// </summary>
    private static class GoArchiveRules
    {
        private static uint U32(byte[] b, long o) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan((int)o));
        private static ushort U16(byte[] b, long o) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan((int)o));
        private static ulong U64(byte[] b, long o) => BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan((int)o));

        public static void Check(byte[] f)
        {
            long end = f.Length - 22;
            Assert.Equal(0x06054b50u, U32(f, end));
            Assert.Equal(0, U16(f, end + 20)); // no comment
            long loc = end - 20;
            Assert.Equal(0x07064b50u, U32(f, loc));
            Assert.Equal(1u, U32(f, loc + 16)); // disk_count
            long end64 = (long)U64(f, loc + 8);
            Assert.Equal(0x06064b50u, U32(f, end64));
            Assert.True(U16(f, end64 + 14) <= 45);
            Assert.True(U64(f, end64 + 4) + (ulong)end64 + 12 < (ulong)end); // "Malformed zip64 end record"
            ulong count = U64(f, end64 + 32);
            Assert.Equal(count, U64(f, end64 + 24));
            long dirSize = (long)U64(f, end64 + 40);
            long dir = (long)U64(f, end64 + 48);
            Assert.Equal(end64, dir + dirSize);

            var names = new HashSet<string>(StringComparer.Ordinal);
            long pos = dir;
            for (ulong i = 0; i < count; i++)
            {
                Assert.Equal(0x02014b50u, U32(f, pos));
                int nameLen = U16(f, pos + 28), extraLen = U16(f, pos + 30), commentLen = U16(f, pos + 32);
                Assert.Equal(0, U16(f, pos + 36)); // internal attributes
                long usize = U32(f, pos + 24), csize = U32(f, pos + 20), offset = U32(f, pos + 42);
                long x = pos + 46 + nameLen, xEnd = x + extraLen;
                while (x < xEnd)
                {
                    ushort type = U16(f, x), size = U16(f, x + 2);
                    Assert.Equal(1, type); // only the ZIP64 record here
                    long p = x + 4, left = size;
                    if (usize == 0xFFFFFFFF) { usize = (long)U64(f, p); p += 8; left -= 8; }
                    if (csize == 0xFFFFFFFF) { csize = (long)U64(f, p); p += 8; left -= 8; }
                    if (offset == 0xFFFFFFFF) { offset = (long)U64(f, p); p += 8; left -= 8; }
                    Assert.Equal(0, left); // "Excess information in zip64 extended information record"
                    x += 4 + size;
                }

                // local header
                Assert.Equal(0x04034b50u, U32(f, offset));
                ushort version = U16(f, offset + 4), flags = U16(f, offset + 6), method = U16(f, offset + 8);
                Assert.Equal(U16(f, pos + 6), version);
                Assert.Equal(U16(f, pos + 8), flags);
                Assert.Equal(U16(f, pos + 10), method);
                Assert.Equal(U16(f, pos + 12), U16(f, offset + 10)); // time
                Assert.Equal(U16(f, pos + 14), U16(f, offset + 12)); // date
                Assert.Equal(U32(f, pos + 16), U32(f, offset + 14)); // crc
                Assert.True(version <= 45);
                Assert.Equal(0, method);
                Assert.Equal(usize, csize);
                Assert.Equal(0, flags & 0b1111011111101001);
                int lNameLen = U16(f, offset + 26), lExtraLen = U16(f, offset + 28);
                Assert.Equal(nameLen, lNameLen);
                Assert.True(f.AsSpan((int)offset + 30, nameLen).SequenceEqual(f.AsSpan((int)pos + 46, nameLen)));
                long lu = U32(f, offset + 22), lc = U32(f, offset + 18);
                long lx = offset + 30 + nameLen;
                if (lExtraLen > 0)
                {
                    Assert.Equal(1, U16(f, lx));
                    long p = lx + 4, left = U16(f, lx + 2);
                    if (lu == 0xFFFFFFFF) { lu = (long)U64(f, p); p += 8; left -= 8; }
                    if (lc == 0xFFFFFFFF) { lc = (long)U64(f, p); p += 8; left -= 8; }
                    Assert.Equal(0, left);
                }
                Assert.Equal(usize, lu);
                Assert.Equal(csize, lc);

                string name = Encoding.UTF8.GetString(f, (int)pos + 46, nameLen);
                GoZipWriter.ValidateName(name); // the separator rules
                Assert.True(names.Add(name), "Duplicate file " + name);
                long data = offset + 30 + nameLen + lExtraLen;
                Assert.True(data + usize <= pos, "Incomplete file content");
                Assert.Equal(U32(f, pos + 16), Crc32.Compute(f.AsSpan((int)data, (int)usize)));

                pos += 46 + nameLen + extraLen + commentLen;
            }
            Assert.Equal(dir + dirSize, pos); // "Excess data in the central directory"
        }
    }
}
