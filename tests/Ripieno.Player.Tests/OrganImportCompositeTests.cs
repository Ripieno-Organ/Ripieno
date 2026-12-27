using System.IO.Compression;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Tests;

/// <summary>
/// Composite organs (8 Nov 2026): a GrandOrgue .organ or a Hauptwerk organ that plays the samples of several sample sets
/// (SantissimoComposite, SP Great Romantic) takes them from the archives of those sets beside it, however these lay out
/// their folders, and from the organs already in the library.
/// </summary>
public sealed class OrganImportCompositeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-composite-" + Guid.NewGuid().ToString("N"));
    private string Library => Path.Combine(_dir, "Organi");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static byte[] Wav(int seed)
    {
        var random = new Random(seed);
        var s = new double[4000];
        for (int i = 0; i < s.Length; i++) s[i] = 0.5 * (random.NextDouble() * 2 - 1);
        return TestWav.Build(s, 48000, 16, 1, loops: [(100, 3000)], unityNote: 60 + seed);
    }

    private static void Zip(string path, params (string Entry, byte[] Bytes)[] files)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entry, bytes) in files)
        {
            using var s = z.CreateEntry(entry).Open();
            s.Write(bytes);
        }
    }

    [Fact]
    public async Task GrandOrgueComposite_TakesEachSetFromTheArchivesBesideIt_WhateverTheirFolders()
    {
        // The composite reads two sets: a Hauptwerk package (002709) and a GrandOrgue set in its own folder
        string[] keys =
        [
            @"OrganInstallationPackages\002709\pipe\Bourdon8\036-C.wav",
            @"OrganInstallationPackages\002709\pipe\Bourdon8\037-C#.wav",
            @"OrganInstallationPackages\Data - Giubiasco\Principale\036-C.wav",
            @"OrganInstallationPackages\Data - Giubiasco\Principale\037-C#.wav",
        ];
        string folder = Path.Combine(_dir, "Santissimo");
        Directory.CreateDirectory(folder);
        var organ = new GoOrgan { ChurchName = "Composito", HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var manual = new GoManual { Name = "G" };
        for (int n = 0; n < keys.Length; n++)
        {
            var rank = new GoRank { Name = "R" + n, NumberOfLogicalPipes = 1 };
            // GrandOrgue composites mix both slashes
            rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = n % 2 == 0 ? keys[n].Replace('\\', '/') : keys[n] });
            organ.Ranks.Add(rank);
            var stop = new GoStop { Name = "S" + n, NumberOfAccessiblePipes = 1 };
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = n + 1 });
            manual.Stops.Add(stop);
        }
        organ.Manuals.Add(manual);
        string organFile = Path.Combine(folder, "SantissimoComposite.organ");
        new OdfWriter().Write(organ, organFile);

        // Este: the Hauptwerk layout; Giubiasco: the GrandOrgue set's own folder in front; Altro: an unrelated organ
        Zip(Path.Combine(folder, "Este.CompPkg.Hauptwerk.zip"),
            ("OrganInstallationPackages/002709/pipe/Bourdon8/036-C.wav", Wav(0)),
            ("OrganInstallationPackages/002709/pipe/Bourdon8/037-C#.wav", Wav(1)));
        Zip(Path.Combine(folder, "Giubiasco_GrandOrgue.zip"),
            ("Giubiasco/Giubiasco.organ", "[Organ]"u8.ToArray()),
            ("Giubiasco/Data - Giubiasco/Principale/036-C.wav", Wav(2)),
            ("Giubiasco/Data - Giubiasco/Principale/037-C#.wav", Wav(3)));
        Zip(Path.Combine(folder, "Altro.zip"),
            ("Altro/pipe/Bourdon8/036-C.wav", Wav(7)),
            ("Altro/Principale/036-C.wav", Wav(8)));

        // The user picks the composite alone
        var result = await new OrganImporter(Path.Combine(_dir, "cache"), null) { Destination = Library }
            .ImportAsync([organFile], null, null, CancellationToken.None);

        Assert.True(result.Outcome == ImportOutcome.Done, result.Message + " " + string.Join(" | ", result.Missing));
        using var pack = WholeOrganPack.TryOpen(result.Package!)!;
        Assert.Equal(keys.Length, pack.Count);
        for (int n = 0; n < keys.Length; n++)
        {
            var expected = WavLoader.Decode(Wav(n), "w", fullResolution: true, mono: false);
            // the package spells its keys as this system spells paths
            Assert.True(expected.Data.AsSpan().SequenceEqual(pack.Read(Ripieno.Core.Io.OrganPath.Local(keys[n]), true, false)!.Data), keys[n]);
        }
    }

    [Fact]
    public async Task GrandOrgueComposite_WithoutTheArchivesOfASet_NamesTheSetsThatAreMissing()
    {
        string folder = Path.Combine(_dir, "Solo");
        Directory.CreateDirectory(folder);
        var organ = new GoOrgan { ChurchName = "Composito", HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var manual = new GoManual { Name = "G" };
        string[] keys = [@"OrganInstallationPackages\002709\a\1.wav", @"OrganInstallationPackages\002070\b\2.wav", @"OrganInstallationPackages\002070\b\3.wav"];
        for (int n = 0; n < keys.Length; n++)
        {
            var rank = new GoRank { Name = "R" + n, NumberOfLogicalPipes = 1 };
            rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = keys[n] });
            organ.Ranks.Add(rank);
            var stop = new GoStop { Name = "S" + n, NumberOfAccessiblePipes = 1 };
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = n + 1 });
            manual.Stops.Add(stop);
        }
        organ.Manuals.Add(manual);
        string organFile = Path.Combine(folder, "C.organ");
        new OdfWriter().Write(organ, organFile);

        var result = await new OrganImporter(Path.Combine(_dir, "cache"), null) { Destination = Library }
            .ImportAsync([organFile], null, null, CancellationToken.None);

        Assert.Equal(ImportOutcome.Incomplete, result.Outcome);
        Assert.Contains("2 sample set", result.Message);
        Assert.Contains("pacchetto Hauptwerk 002070: 2 file", result.Missing);
        Assert.Contains("pacchetto Hauptwerk 002709: 1 file", result.Missing);
    }

    /// <summary>Stands for Ripieno.Conversion: an organ on the given samples, with the names of its packages.</summary>
    private sealed class FakeHauptwerk(string[] samples) : IHauptwerkConverter
    {
        // as Ripieno.Conversion gives them: paths of this system below the sample-set root
        public IReadOnlyList<string> SampleFiles(string xmlPath) => [.. samples.Select(Ripieno.Core.Io.OrganPath.Local)];

        public IReadOnlyDictionary<int, string> PackageNames(string xmlPath) =>
            new Dictionary<int, string> { [1234] = "Caen", [5678] = "Doesburg" };

        public Task<string?> ConvertAsync(string xmlPath, string outputOrgan, IProgress<string>? progress, CancellationToken cancel)
        {
            var organ = new GoOrgan { ChurchName = Path.GetFileName(xmlPath).Split('.')[0], HasPedals = false };
            organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
            var manual = new GoManual { Name = "G" };
            for (int n = 0; n < samples.Length; n++)
            {
                var rank = new GoRank { Name = "R" + n, NumberOfLogicalPipes = 1 };
                rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = samples[n] });
                organ.Ranks.Add(rank);
                var stop = new GoStop { Name = "S" + n, NumberOfAccessiblePipes = 1 };
                stop.RankRefs.Add(new GoStopRankRef { RankNumber = n + 1 });
                manual.Stops.Add(stop);
            }
            organ.Manuals.Add(manual);
            new OdfWriter().Write(organ, outputOrgan);
            return Task.FromResult<string?>(null);
        }
    }

    [Fact]
    public async Task HauptwerkComposite_ReadsTheSetsAlreadyInTheLibrary_AndNamesWhatIsStillMissing()
    {
        string caen1 = @"OrganInstallationPackages\001234\pipe\a.wav", caen2 = @"OrganInstallationPackages\001234\pipe\b.wav";
        string doesburg = @"OrganInstallationPackages\005678\pipe\c.wav";
        // Caen is in the library already
        string caenZip = Path.Combine(_dir, "in", "Caen.zip");
        Zip(caenZip, ("OrganDefinitions/Caen.Organ_Hauptwerk_xml", "<Hauptwerk/>"u8.ToArray()),
            ("OrganInstallationPackages/001234/pipe/a.wav", Wav(0)), ("OrganInstallationPackages/001234/pipe/b.wav", Wav(1)));
        var caen = await new OrganImporter(Path.Combine(_dir, "cache"), new FakeHauptwerk([caen1, caen2])) { Destination = Library }
            .ImportAsync([caenZip], null, null, CancellationToken.None);
        Assert.True(caen.Outcome == ImportOutcome.Done, caen.Message);

        // The composite alone: Caen comes from the library, Doesburg is missing and named
        string compXml = Path.Combine(_dir, "comp", "Romantic.Organ_Hauptwerk_xml");
        Directory.CreateDirectory(Path.GetDirectoryName(compXml)!);
        File.WriteAllText(compXml, "<Hauptwerk/>");
        var importer = new OrganImporter(Path.Combine(_dir, "cache"), new FakeHauptwerk([caen1, doesburg, caen2])) { Destination = Library };
        var half = await importer.ImportAsync([compXml], null, null, CancellationToken.None);
        Assert.Equal(ImportOutcome.Incomplete, half.Outcome);
        Assert.Equal([Ripieno.Core.Io.OrganPath.Local(doesburg)], half.Missing);   // one file: named as it is

        // Doesburg's archive completes it, and Caen is read from its package, not copied
        string doesburgZip = Path.Combine(_dir, "in2", "Doesburg.zip");
        Zip(doesburgZip, ("OrganInstallationPackages/005678/pipe/c.wav", Wav(2)));
        var whole = await importer.ImportAsync([doesburgZip], null, null, CancellationToken.None);
        Assert.True(whole.Outcome == ImportOutcome.Done, whole.Message);
        using var pack = WholeOrganPack.TryOpen(whole.Package!)!;
        Assert.Contains(Path.GetFullPath(caen.Package!), pack.SamplesPackages.Select(Path.GetFullPath));
        Assert.Equal(3, pack.Count);
        var c = WavLoader.Decode(Wav(2), "c", fullResolution: true, mono: false);
        Assert.True(c.Data.AsSpan().SequenceEqual(pack.Read(Ripieno.Core.Io.OrganPath.Local(doesburg), true, false)!.Data));
    }

    [Fact]
    public void MissingLines_NameEachHauptwerkPackage()
    {
        string[] missing = [@"OrganInstallationPackages\001704\a\1.wav", @"OrganInstallationPackages\001704\a\2.wav", @"OrganInstallationPackages\000890\x.wav"];
        var names = new Dictionary<int, string> { [1704] = "Caen", [890] = "Utrecht" };
        Assert.Equal(["Utrecht (pacchetto Hauptwerk 000890): 1 file", "Caen (pacchetto Hauptwerk 001704): 2 file"],
            OrganImporter.MissingLines(missing, names));
    }
}
