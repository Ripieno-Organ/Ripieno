using System.Diagnostics;
using System.IO.Compression;
using Ripieno.Core.Audio;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Tests;

/// <summary>
/// «Importa organo» (7 Nov 2026): an organ inside a zip or a 7-Zip archive (solid, in volumes, in several archives) goes
/// straight into its package, file by file in memory, bit for bit as from the WAVs on disk.
/// </summary>
public sealed class OrganImportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-import-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_dir, "cache");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void Files_chosen_together_are_grouped_by_organ()
    {
        string At(string folder, string name) => Path.Combine(_dir, folder, name);
        string[] files = [At("a", "Pibrac.zip"), At("a", "Nordheim_Part2.rar"), At("a", "Nordheim_Part1.rar"), At("a", "Skinner.part1.rar"), At("a", "Skinner.part2.rar"),
            At("a", "Uno.organ"), At("a", "Due.organ"), At("b", "Nordheim_Part1.rar"), At("a", "Pibrac.zip")];
        var sets = OrganImporter.SetsOf(files).Select(g => string.Join("+", g.Select(Path.GetFileName))).ToList();
        Assert.Equal(["Pibrac.zip", "Nordheim_Part2.rar+Nordheim_Part1.rar", "Skinner.part1.rar+Skinner.part2.rar", "Uno.organ", "Due.organ", "Nordheim_Part1.rar"], sets);
    }

    /// <summary>A RAR still being copied was said not to be a RAR (27 Dec 2026).</summary>
    [Theory]
    [InlineData("Rar5.rar", true)]
    [InlineData("Test.nonsolid.7z", true)]
    [InlineData("zip", true)]
    [InlineData("SOURCES.md", false)]
    public async Task A_chosen_archive_cut_short_is_said_incomplete(string name, bool archive)
    {
        Directory.CreateDirectory(_dir);
        byte[] whole;
        if (name == "zip")
        {
            MakeOrgan(_dir);
            string zip = Path.Combine(_dir, "whole.zip");
            ZipFile.CreateFromDirectory(Path.Combine(_dir, "Foo"), zip);
            whole = File.ReadAllBytes(zip);
        }
        else whole = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", "Archives", name));
        string cut = Path.Combine(_dir, "cut-" + name);
        File.WriteAllBytes(cut, whole[..(whole.Length / 2)]);
        var result = await new OrganImporter(Cache, null).ImportAsync([cut], null, null, CancellationToken.None);
        Assert.Equal(ImportOutcome.Failed, result.Outcome);
        Assert.Equal(ImportSource.WhyNotOpened(cut), result.Message);
        Assert.Equal(archive, result.Message.Contains("incompleto"));
    }

    private static readonly string[] WavNames = ["Pipes/m16.wav", "Pipes/s16.wav", "Pipes/m24.wav", "Pipes/s24.wav"];

    private static byte[] Wav(string name, int seed)
    {
        var random = new Random(seed);
        int channels = name.Contains("/s") ? 2 : 1, bits = name.Contains("24") ? 24 : 16;
        var s = new double[6000 * channels];
        for (int i = 0; i < s.Length; i++) s[i] = 0.5 * (random.NextDouble() * 2 - 1);
        return TestWav.Build(s, 48000, bits, channels, loops: [(100, 3000)], unityNote: 60 + seed);
    }

    /// <summary>The organ folder «Foo» in <paramref name="parent"/>: Foo/T.organ and its WAVs in Foo/Pipes.</summary>
    internal static string MakeOrgan(string parent)
    {
        string folder = Path.Combine(parent, "Foo");
        Directory.CreateDirectory(Path.Combine(folder, "Pipes"));
        var organ = new GoOrgan { ChurchName = "Organo di prova", HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var manual = new GoManual { Name = "G" };
        for (int n = 0; n < WavNames.Length; n++)
        {
            File.WriteAllBytes(Path.Combine(folder, WavNames[n].Replace('/', Path.DirectorySeparatorChar)), Wav(WavNames[n], n));
            var rank = new GoRank { Name = "R" + n, NumberOfLogicalPipes = 1 };
            rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = WavNames[n].Replace('/', '\\') });
            organ.Ranks.Add(rank);
            var stop = new GoStop { Name = "S" + n, NumberOfAccessiblePipes = 1 };
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = n + 1 });
            manual.Stops.Add(stop);
        }
        organ.Manuals.Add(manual);
        string path = Path.Combine(folder, "T.organ");
        new OdfWriter().Write(organ, path);
        return folder;
    }

    /// <summary>A «~» in the folder in memory makes every GetFullPath ask the disk (25 Dec 2026: 14 s on Giubiasco).</summary>
    [Fact]
    public void FolderInMemory_NeverLooksLikeAShortName() => Assert.DoesNotContain('~', OrganImporter.StageName("Organo~1"));

    private void AssertPackageMatches(string? package, string folder)
    {
        Assert.NotNull(package);
        using var pack = WholeOrganPack.TryOpen(package!);
        Assert.NotNull(pack);
        Assert.Equal("T.organ", pack!.OrganFile);
        Assert.Equal("Organo di prova", pack.OrganName);
        Assert.Equal(WavNames.Length, pack.Count);
        foreach (string name in WavNames)
        {
            var wav = WavLoader.Load(Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar)), fullResolution: true, mono: false);
            var packed = pack.Read(name.Replace('/', Path.DirectorySeparatorChar), fullResolution: true, mono: false)!;
            Assert.True(wav.Data.AsSpan().SequenceEqual(packed.Data), name);
            Assert.Equal(wav.Low == null, packed.Low == null);
            if (wav.Low != null) Assert.True(wav.Low.AsSpan().SequenceEqual(packed.Low!), name + " bit bassi");
            Assert.Equal(wav.Loops, packed.Loops);
            Assert.Equal(wav.MidiUnityNote, packed.MidiUnityNote);
        }
        // The package is the whole organ: it opens with nothing else around
        string organ = WholeOrganPack.Unpack(package!, Cache);
        Assert.True(File.Exists(organ));
    }

    [Fact]
    public async Task ZipWithFolderInFront_BecomesAWholePackage()
    {
        string folder = MakeOrgan(Path.Combine(_dir, "src"));
        string zip = Path.Combine(_dir, "organo.zip");
        ZipFile.CreateFromDirectory(folder, zip, CompressionLevel.Optimal, includeBaseDirectory: true);

        var result = await new OrganImporter(Cache, null).ImportAsync([zip], null, null, CancellationToken.None);

        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        AssertPackageMatches(result.Package, folder);
        Assert.Empty(new OrganImporter(Cache, null).Pending());
    }

    [Fact]
    public async Task TwoOrgansOfTheSameFiles_ShareTheSamplesOfTheFirstPackage()
    {
        // 8 Nov 2026: one archive, two organs on the same WAVs: «Tutti» makes one package of sounds and a light one beside it
        string folder = MakeOrgan(Path.Combine(_dir, "src"));
        string second = File.ReadAllText(Path.Combine(folder, "T.organ")).Replace("ChurchName=Organo di prova", "ChurchName=Secondo organo");
        File.WriteAllText(Path.Combine(folder, "U.organ"), second);
        string zip = Path.Combine(_dir, "due.zip");
        ZipFile.CreateFromDirectory(folder, zip, CompressionLevel.Optimal, includeBaseDirectory: true);
        var asked = new List<string>();

        var result = await new OrganImporter(Cache, null) { Choose = labels => { asked.AddRange(labels); return 0; } }
            .ImportAsync([zip], null, null, CancellationToken.None);

        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        Assert.Empty(asked);   // several organs on the same samples are one set: no question
        var packages = Directory.GetFiles(Cache, "*" + WholeOrganPack.Extension).OrderBy(p => p).ToList();
        Assert.Equal(2, packages.Count);          // two organs in the library...
        string sounds = Assert.Single(Directory.GetFiles(Cache, "*" + WholeOrganPack.SoundsExtension));   // ...on one package of sounds
        var opened = packages.Select(p => WholeOrganPack.TryOpen(p)!).ToList();
        try
        {
            Assert.All(opened, p => { Assert.NotNull(p); Assert.Equal(Path.GetFullPath(sounds), Path.GetFullPath(p.SamplesPackage!)); });
            Assert.NotEqual(opened[0].OrganName, opened[1].OrganName);
            foreach (var light in opened)
            {
                Assert.Equal(WavNames.Length, light.Count);   // it sees the samples of the set
                Assert.True(new FileInfo(light.FilePath).Length < new FileInfo(sounds).Length / 4, "il pacchetto dell'organo non deve avere i suoni");
                foreach (string name in WavNames)
                {
                    var wav = WavLoader.Load(Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar)), fullResolution: true, mono: false);
                    var packed = light.Read(name.Replace('/', Path.DirectorySeparatorChar), fullResolution: true, mono: false)!;
                    Assert.True(wav.Data.AsSpan().SequenceEqual(packed.Data), name);
                }
                Assert.True(File.Exists(WholeOrganPack.Unpack(light.FilePath, Cache)));   // both open as organs
            }
            // every organ is listed as a user of the sounds, which is what keeps them when one is deleted
            Assert.Equal(2, WholeOrganPack.LightPackagesOf(Cache, sounds).Count);
            Assert.Equal(Path.GetFullPath(sounds), Path.GetFullPath(WholeOrganPack.SamplesPackageOf(packages[0])!));
        }
        finally { foreach (var p in opened) p.Dispose(); }
    }

    /// <summary>A copy of the organ folder with another organ file and name (same WAVs, same dates), as a zip.</summary>
    private string MakeSecondOrganZip(string folder, string churchName, string extraWav = "")
    {
        string copy = Path.Combine(_dir, "src2", "Foo");
        Directory.CreateDirectory(Path.Combine(copy, "Pipes"));
        foreach (string f in Directory.GetFiles(Path.Combine(folder, "Pipes"))) File.Copy(f, Path.Combine(copy, "Pipes", Path.GetFileName(f)));
        string text = File.ReadAllText(Path.Combine(folder, "T.organ")).Replace("ChurchName=Organo di prova", "ChurchName=" + churchName);
        if (extraWav.Length > 0)
        {
            File.WriteAllBytes(Path.Combine(copy, "Pipes", extraWav), Wav("Pipes/m16.wav", 9));
            text = text.Replace("Pipe001=Pipes\\m16.wav", "Pipe001=Pipes\\" + extraWav);   // the first rank plays the new one
        }
        File.WriteAllText(Path.Combine(copy, "Altro.organ"), text);
        string zip = Path.Combine(_dir, "secondo.zip");
        ZipFile.CreateFromDirectory(copy, zip, CompressionLevel.Optimal, includeBaseDirectory: true);
        return zip;
    }

    [Fact]
    public async Task AnOrganImportedLater_UsesTheSamplesAlreadyInTheLibraryAndAddsOnlyWhatIsNew()
    {
        // 8 Nov 2026: the second organ of a set imported at another time reads the first one's samples, nothing is copied or merged
        string folder = MakeOrgan(Path.Combine(_dir, "src"));
        string first = Path.Combine(_dir, "primo.zip");
        ZipFile.CreateFromDirectory(folder, first, CompressionLevel.Optimal, includeBaseDirectory: true);
        var r1 = await new OrganImporter(Cache, null).ImportAsync([first], null, null, CancellationToken.None);
        Assert.True(r1.Outcome == ImportOutcome.Done, r1.Message);
        long firstSize = new FileInfo(r1.Package!).Length;

        var r2 = await new OrganImporter(Cache, null).ImportAsync([MakeSecondOrganZip(folder, "Secondo organo", "extra.wav")], null, null, CancellationToken.None);
        Assert.True(r2.Outcome == ImportOutcome.Done, r2.Message);

        using var a = WholeOrganPack.TryOpen(r1.Package!)!;
        using var b = WholeOrganPack.TryOpen(r2.Package!)!;
        Assert.Equal([a.FilePath], b.SamplesPackages);                    // it reads the first package...
        Assert.Equal(WavNames.Length + 1, b.Count);                       // ...and sees its four samples and its own new one
        Assert.True(new FileInfo(b.FilePath).Length < firstSize / 2, "il secondo pacchetto non deve ricopiare i campioni già presenti");
        Assert.Equal(firstSize, new FileInfo(r1.Package!).Length);        // the first package is not touched
        foreach (string name in WavNames)
        {
            var wav = WavLoader.Load(Path.Combine(folder, name.Replace('/', Path.DirectorySeparatorChar)), fullResolution: true, mono: false);
            Assert.True(wav.Data.AsSpan().SequenceEqual(b.Read(name.Replace('/', Path.DirectorySeparatorChar), true, false)!.Data), name);
        }
        var extra = WavLoader.Load(Path.Combine(_dir, "src2", "Foo", "Pipes", "extra.wav"), fullResolution: true, mono: false);
        Assert.True(extra.Data.AsSpan().SequenceEqual(b.Read(Path.Combine("Pipes", "extra.wav"), true, false)!.Data), "il campione nuovo è nel pacchetto del secondo");
        // the first one is a source of the second: it cannot be deleted before it
        Assert.Equal([r2.Package!], WholeOrganPack.LightPackagesOf(Cache, r1.Package!));
        Assert.True(File.Exists(WholeOrganPack.Unpack(r2.Package!, Cache)));
    }

    [Fact]
    public async Task AnOrganWithSamplesOfTheSameNameButOtherAudio_DoesNotUseThem()
    {
        string folder = MakeOrgan(Path.Combine(_dir, "src"));
        string first = Path.Combine(_dir, "primo.zip");
        ZipFile.CreateFromDirectory(folder, first, CompressionLevel.Optimal, includeBaseDirectory: true);
        var r1 = await new OrganImporter(Cache, null).ImportAsync([first], null, null, CancellationToken.None);
        Assert.True(r1.Outcome == ImportOutcome.Done, r1.Message);

        // same names, other sounds (another seed makes other bytes of another size is not needed: the date differs)
        string zip = MakeSecondOrganZip(folder, "Altro organo");
        foreach (string f in Directory.GetFiles(Path.Combine(_dir, "src2", "Foo", "Pipes")))
            File.SetLastWriteTimeUtc(f, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.Delete(zip);
        ZipFile.CreateFromDirectory(Path.Combine(_dir, "src2", "Foo"), zip, CompressionLevel.Optimal, includeBaseDirectory: true);

        var r2 = await new OrganImporter(Cache, null).ImportAsync([zip], null, null, CancellationToken.None);
        Assert.True(r2.Outcome == ImportOutcome.Done, r2.Message);
        using var b = WholeOrganPack.TryOpen(r2.Package!)!;
        Assert.Empty(b.SamplesPackages);                                   // dates differ: not the same files, so it keeps its own
    }

    [Fact]
    public async Task CompressedOrganFile_IsReadLikeAPlainOne()
    {
        string folder = MakeOrgan(Path.Combine(_dir, "src"));
        string organ = Path.Combine(folder, "T.organ");
        var text = File.ReadAllBytes(organ);
        using (var gz = new GZipStream(File.Create(organ), CompressionLevel.Optimal)) gz.Write(text);

        var result = await new OrganImporter(Cache, null).ImportAsync([organ], null, null, CancellationToken.None);

        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        AssertPackageMatches(result.Package, folder);
    }

    private static string? SevenZipExe()
    {
        string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe");
        return File.Exists(exe) && SevenZip.Available ? exe : null;
    }

    private static void Run7z(string exe, string args, string workDir)
    {
        var p = Process.Start(new ProcessStartInfo(exe, args) { WorkingDirectory = workDir, RedirectStandardOutput = true, UseShellExecute = false })!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    [Fact]
    public async Task Solid7zInVolumes_IsReadFromTheFirstVolume()
    {
        if (SevenZipExe() is not { } exe) return; // no 7-Zip on this PC
        string src = Path.Combine(_dir, "src");
        string folder = MakeOrgan(src);
        Run7z(exe, "a -t7z -ms=on -v40k \"" + Path.Combine(_dir, "organo.7z") + "\" Foo", src);
        var volumes = Directory.GetFiles(_dir, "organo.7z.*").Order().ToList();
        Assert.True(volumes.Count > 1, "il test vuole più volumi");

        // The user picks every volume: the later ones are left to 7-Zip
        var result = await new OrganImporter(Cache, null).ImportAsync(volumes, null, null, CancellationToken.None);

        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        AssertPackageMatches(result.Package, folder);
    }

    [Theory]
    [InlineData("-ms=on -v40k")]
    [InlineData("-ms=off")]
    public async Task SevenZipArchive_IsImportedBySharpCompressToo(string switches)
    {
        // 20 Nov 2026: Linux and macOS read the archives with SharpCompress; here the same import, with it instead of 7z.dll
        if (SevenZipExe() is not { } exe) return; // no 7-Zip on this PC to make the archive
        string src = Path.Combine(_dir, "src");
        string folder = MakeOrgan(src);
        Run7z(exe, $"a -t7z {switches} \"" + Path.Combine(_dir, "organo.7z") + "\" Foo", src);
        var archives = Directory.GetFiles(_dir, "organo.7z*").Order().ToList();

        ImportSource.ManagedOnly.Value = true;
        var result = await new OrganImporter(Cache, null).ImportAsync(archives, null, null, CancellationToken.None);

        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        AssertPackageMatches(result.Package, folder);
    }

    [Fact]
    public async Task OpeningAnArchive_SaysItIsReadingTheListOfFiles()
    {
        // 11 Nov 2026: a RAR of 4 volumes on the server stayed 2 minutes on «Apro i file scelti…» with nothing moving
        if (SevenZipExe() is not { } exe) return; // no 7-Zip on this PC
        string src = Path.Combine(_dir, "src");
        MakeOrgan(src);
        Run7z(exe, "a -t7z \"" + Path.Combine(_dir, "organo.7z") + "\" Foo", src);
        var steps = new List<ImportProgress>();
        var progress = new SyncProgress(steps.Add);

        var result = await new OrganImporter(Cache, null).ImportAsync([Path.Combine(_dir, "organo.7z")], null, progress, CancellationToken.None);

        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        Assert.Contains(steps, s => s.Step.Contains("leggo l'elenco dei file") && s.Step.Contains("organo.7z"));
    }

    [Fact]
    public void Annulla_StopsTheListingOfAnArchiveAtOnce()
    {
        // 14 Nov 2026, user: «se premo annulla deve annullare subito»: the 8 volumes of Buckeburg on the server went on
        // being listed for minutes after «Annulla», then every other format was tried on them again
        if (SevenZipExe() is not { } exe) return; // no 7-Zip on this PC
        string src = Path.Combine(_dir, "src");
        MakeOrgan(src);
        string archive = Path.Combine(_dir, "organo.7z");
        Run7z(exe, "a -t7z -ms=off \"" + archive + "\" Foo", src);

        using var already = new CancellationTokenSource();
        already.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => ImportSource.Open(archive, null, already.Token));

        // Pressed while the list is being read (a RAR reports every file it lists; a 7z reads its list in one go): 7-Zip is
        // answered E_ABORT at its next report
        using var during = new CancellationTokenSource();
        using var callback = new SevenZip.OpenCallback(archive) { Cancel = during.Token };
        Assert.Equal(0, callback.SetCompleted(IntPtr.Zero, IntPtr.Zero));
        during.Cancel();
        Assert.Equal(unchecked((int)0x80004004), callback.SetCompleted(IntPtr.Zero, IntPtr.Zero));
    }

    [Fact]
    public void TheVolumesOfASplitArchiveAreCounted()
    {
        Directory.CreateDirectory(_dir);
        foreach (string name in new[] { "a.rar", "a.r00", "a.r01", "a.r02", "b.part1.rar", "b.part2.rar", "c.7z.001", "c.7z.002", "c.7z.003", "d.rar" })
            File.WriteAllText(Path.Combine(_dir, name), "");

        Assert.Equal(4, OrganImporter.VolumeCount(Path.Combine(_dir, "a.rar")));
        Assert.Equal(2, OrganImporter.VolumeCount(Path.Combine(_dir, "b.part1.rar")));
        Assert.Equal(3, OrganImporter.VolumeCount(Path.Combine(_dir, "c.7z.001")));
        Assert.Equal(1, OrganImporter.VolumeCount(Path.Combine(_dir, "d.rar")));
    }

    [Fact]
    public void ADiskFullErrorIsRecognisedAndExplained()
    {
        // 11 Nov 2026: C: filled up during Noordbroek and the import stood still for ever
        var full = new IOException("Spazio su disco insufficiente.", unchecked((int)0x80070070));
        Assert.True(OrganImporter.IsDiskFull(full));
        Assert.True(OrganImporter.IsDiskFull(new InvalidOperationException("x", full)));
        Assert.False(OrganImporter.IsDiskFull(new IOException("altro", unchecked((int)0x80070005))));

        string text = OrganImporter.DiskFullMessage(@"C:\Organi\Importazioni\x.ripienoCache-parziale", 10_000_000_000);
        Assert.Contains(OperatingSystem.IsWindows() ? "C: è pieno" : "è pieno", text);   // the disk has a letter on Windows only
        Assert.Contains("6,0 GB", text.Replace('.', ','));
        Assert.Contains("Impostazioni → Cartelle", text);
    }

    /// <summary>Progress reported on the calling thread, not posted (Progress&lt;T&gt; would lose the last ones at the end of a test).</summary>
    private sealed class SyncProgress(Action<ImportProgress> report) : IProgress<ImportProgress>
    {
        private readonly object _lock = new();
        public void Report(ImportProgress value) { lock (_lock) report(value); }
    }

    [Fact]
    public async Task OrganInTwoArchives_IsIncompleteUntilTheSecondComes()
    {
        string src = Path.Combine(_dir, "src");
        string folder = MakeOrgan(src);
        // First archive: the organ and half the pipes; second: the other half
        string first = Path.Combine(_dir, "parte1.zip"), second = Path.Combine(_dir, "parte2.zip");
        using (var z = ZipFile.Open(first, ZipArchiveMode.Create))
        {
            z.CreateEntryFromFile(Path.Combine(folder, "T.organ"), "Foo/T.organ");
            foreach (string w in WavNames.Take(2)) z.CreateEntryFromFile(Path.Combine(folder, w.Replace('/', Path.DirectorySeparatorChar)), "Foo/" + w);
        }
        using (var z = ZipFile.Open(second, ZipArchiveMode.Create))
            foreach (string w in WavNames.Skip(2)) z.CreateEntryFromFile(Path.Combine(folder, w.Replace('/', Path.DirectorySeparatorChar)), "Foo/" + w);

        var importer = new OrganImporter(Cache, null);
        var half = await importer.ImportAsync([first], null, null, CancellationToken.None);
        Assert.Equal(ImportOutcome.Incomplete, half.Outcome);
        Assert.Single(importer.Pending());
        // Not an organ yet: nothing can open it
        Assert.Throws<InvalidDataException>(() => WholeOrganPack.Unpack(half.Package!, Cache));

        var whole = await importer.ImportAsync([second], null, null, CancellationToken.None);
        Assert.True(whole.Outcome == ImportOutcome.Done, whole.Message);
        AssertPackageMatches(whole.Package, folder);
        Assert.Empty(importer.Pending());
    }

    /// <summary>An importer that answers every question with the answer that starts with <paramref name="answer"/>.</summary>
    private OrganImporter Answering(string answer, List<ImportQuestion> asked) => new(Cache, null)
    {
        Ask = q => { asked.Add(q); return q.Answers.ToList().FindIndex(a => a.StartsWith(answer, StringComparison.Ordinal)); },
    };

    [Theory]
    [InlineData("Sostituisci", ImportOutcome.Done, 1)]
    [InlineData("Fanne un'altra", ImportOutcome.Done, 2)]
    [InlineData("Annulla", ImportOutcome.Failed, 1)]
    public async Task TheSameOrganImportedAgain_IsReplacedOnlyWhenTheUserSaysSo(string answer, ImportOutcome outcome, int caches)
    {
        // 7 Dec 2026, user: a cache already there is never replaced in silence
        string folder = MakeOrgan(Path.Combine(_dir, "src"));
        string zip = Path.Combine(_dir, "organo.zip");
        ZipFile.CreateFromDirectory(folder, zip, CompressionLevel.Optimal, includeBaseDirectory: true);
        var first = await new OrganImporter(Cache, null).ImportAsync([zip], null, null, CancellationToken.None);
        Assert.True(first.Outcome == ImportOutcome.Done, first.Message);

        var asked = new List<ImportQuestion>();
        var again = await Answering(answer, asked).ImportAsync([zip], null, null, CancellationToken.None);

        Assert.True(again.Outcome == outcome, again.Message);
        Assert.Single(asked);
        Assert.Equal(caches, Directory.GetFiles(Cache, "*" + WholeOrganPack.Extension).Length);
        AssertPackageMatches(first.Package, folder);
        if (caches == 2)
        {
            Assert.EndsWith("(2)" + WholeOrganPack.Extension, again.Package);
            AssertPackageMatches(again.Package, folder);
        }
    }

    [Theory]
    [InlineData("Completa", ImportOutcome.Done, 0)]
    [InlineData("Scarta", ImportOutcome.Failed, 0)]
    [InlineData("Annulla", ImportOutcome.Failed, 1)]
    public async Task FilesWithoutAnOrgan_GoIntoAHalfMadeCacheOnlyWhenTheUserSaysSo(string answer, ImportOutcome outcome, int pending)
    {
        string folder = MakeOrgan(Path.Combine(_dir, "src"));
        string first = Path.Combine(_dir, "parte1.zip"), second = Path.Combine(_dir, "parte2.zip");
        using (var z = ZipFile.Open(first, ZipArchiveMode.Create))
        {
            z.CreateEntryFromFile(Path.Combine(folder, "T.organ"), "Foo/T.organ");
            foreach (string w in WavNames.Take(2)) z.CreateEntryFromFile(Path.Combine(folder, w.Replace('/', Path.DirectorySeparatorChar)), "Foo/" + w);
        }
        using (var z = ZipFile.Open(second, ZipArchiveMode.Create))
            foreach (string w in WavNames.Skip(2)) z.CreateEntryFromFile(Path.Combine(folder, w.Replace('/', Path.DirectorySeparatorChar)), "Foo/" + w);
        var half = await new OrganImporter(Cache, null).ImportAsync([first], null, null, CancellationToken.None);
        Assert.Equal(ImportOutcome.Incomplete, half.Outcome);

        var asked = new List<ImportQuestion>();
        var importer = Answering(answer, asked);
        var result = await importer.ImportAsync([second], null, null, CancellationToken.None);

        Assert.True(result.Outcome == outcome, result.Message);
        Assert.Single(asked);
        Assert.Equal(pending, importer.Pending().Count);
        if (outcome == ImportOutcome.Done) AssertPackageMatches(result.Package, folder);
    }

    [Fact]
    public async Task AHalfMadeCacheOfTheSameOrgan_StartsAgainWhenTheUserSaysSo()
    {
        string folder = MakeOrgan(Path.Combine(_dir, "src"));
        string first = Path.Combine(_dir, "parte1.zip"), whole = Path.Combine(_dir, "tutto.zip");
        using (var z = ZipFile.Open(first, ZipArchiveMode.Create))
        {
            z.CreateEntryFromFile(Path.Combine(folder, "T.organ"), "Foo/T.organ");
            z.CreateEntryFromFile(Path.Combine(folder, WavNames[0].Replace('/', Path.DirectorySeparatorChar)), "Foo/" + WavNames[0]);
        }
        ZipFile.CreateFromDirectory(folder, whole, CompressionLevel.Optimal, includeBaseDirectory: true);
        var half = await new OrganImporter(Cache, null).ImportAsync([first], null, null, CancellationToken.None);
        Assert.Equal(ImportOutcome.Incomplete, half.Outcome);

        var asked = new List<ImportQuestion>();
        var result = await Answering("Ricomincia", asked).ImportAsync([whole], null, null, CancellationToken.None);

        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        Assert.Contains(asked, q => q.Answers.Contains("Continua"));
        AssertPackageMatches(result.Package, folder);
    }

    [Fact]
    public async Task ArchivesInsideAnArchive_AreImportedOneByOneAndTheirTempFilesDeleted()
    {
        string src = Path.Combine(_dir, "src");
        string folder = MakeOrgan(src);
        // Outer zip: the organ, and two inner zips with two pipes each
        string inner1 = Path.Combine(_dir, "a.zip"), inner2 = Path.Combine(_dir, "b.zip"), outer = Path.Combine(_dir, "fuori.zip");
        using (var z = ZipFile.Open(inner1, ZipArchiveMode.Create))
            foreach (string w in WavNames.Take(2)) z.CreateEntryFromFile(Path.Combine(folder, w.Replace('/', Path.DirectorySeparatorChar)), "Foo/" + w);
        using (var z = ZipFile.Open(inner2, ZipArchiveMode.Create))
            foreach (string w in WavNames.Skip(2)) z.CreateEntryFromFile(Path.Combine(folder, w.Replace('/', Path.DirectorySeparatorChar)), "Foo/" + w);
        using (var z = ZipFile.Open(outer, ZipArchiveMode.Create))
        {
            z.CreateEntryFromFile(Path.Combine(folder, "T.organ"), "Foo/T.organ");
            z.CreateEntryFromFile(inner1, "Foo/a.zip");
            z.CreateEntryFromFile(inner2, "Foo/b.zip");
        }

        var importer = new OrganImporter(Cache, null);
        var result = await importer.ImportAsync([outer], null, null, CancellationToken.None);

        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        AssertPackageMatches(result.Package, folder);
        // No extracted archive is left behind: only the package (11 Nov 2026, user: «solo dentro .ripieno»)
        // (Aperti is where the check above opened the package to play it, not the import)
        var left = Directory.GetFiles(importer.Folder, "*", SearchOption.AllDirectories).Select(Path.GetFullPath)
            .Where(f => !f.Contains("Aperti" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.True(left.SequenceEqual([Path.GetFullPath(result.Package!)]), string.Join(" | ", left));
    }

    [Fact]
    public async Task MissingSamples_AreLookedForInTheNextArchiveOfTheSet()
    {
        string src = Path.Combine(_dir, "src");
        string folder = MakeOrgan(src);
        string sets = Path.Combine(_dir, "set");
        Directory.CreateDirectory(sets);
        string first = Path.Combine(sets, "Organo_1.zip"), second = Path.Combine(sets, "Organo_2.zip");
        using (var z = ZipFile.Open(first, ZipArchiveMode.Create))
        {
            z.CreateEntryFromFile(Path.Combine(folder, "T.organ"), "Foo/T.organ");
            foreach (string w in WavNames.Take(2)) z.CreateEntryFromFile(Path.Combine(folder, w.Replace('/', Path.DirectorySeparatorChar)), "Foo/" + w);
        }
        using (var z = ZipFile.Open(second, ZipArchiveMode.Create))
            foreach (string w in WavNames.Skip(2)) z.CreateEntryFromFile(Path.Combine(folder, w.Replace('/', Path.DirectorySeparatorChar)), "Foo/" + w);

        // The user gives only the first archive: the second is found beside it
        var result = await new OrganImporter(Cache, null).ImportAsync([first], null, null, CancellationToken.None);

        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        AssertPackageMatches(result.Package, folder);
    }

    [Fact]
    public void SampleBackAsWav_KeepsWhatTheConversionReads()
    {
        var bytes = Wav("Pipes/s24.wav", 3);
        var s = WavLoader.Decode(bytes, "s24", fullResolution: true, mono: false);
        var again = WavLoader.Decode(PackageFiles.ToWav(s), "again", fullResolution: true, mono: false);
        Assert.True(s.Data.AsSpan().SequenceEqual(again.Data));
        Assert.True(s.Low.AsSpan().SequenceEqual(again.Low));
        Assert.Equal(s.Loops, again.Loops);

        string file = Path.Combine(_dir, "x.wav");
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(file, PackageFiles.ToWav(s));
        var meta = new WavMetadataReader().ReadMetadata(file)!;
        Assert.Equal(63, meta.MidiUnityNote);
        Assert.Equal(100, meta.Loops[0].LoopStart);
    }

    /// <summary>Stands for Ripieno.Conversion: lists the samples and writes a .organ, reading each WAV as the converter does.</summary>
    private sealed class FakeHauptwerk : IHauptwerkConverter
    {
        public int UnityRead;
        public bool XmlOnDisk, XmlInMemory;
        /// <summary>A sample of Hauptwerk's own organ (package 000002) the organ also uses.</summary>
        public string? OfHauptwerk;

        public IReadOnlyList<string> SampleFiles(string xmlPath) =>
            WavNames.Select(w => Path.Combine("OrganInstallationPackages", "001234", w.Replace('/', Path.DirectorySeparatorChar)))
                .Concat(OfHauptwerk is { } own ? [Path.Combine("OrganInstallationPackages", "000002", own, "060-C.wav")] : []).ToList();

        public Task<string?> ConvertAsync(string xmlPath, string outputOrgan, IProgress<string>? progress, CancellationToken cancel)
        {
            string root = Path.GetDirectoryName(outputOrgan)!;
            // 11 Nov 2026: the working files of an import are in memory, never on disk
            XmlOnDisk |= File.Exists(xmlPath);
            XmlInMemory |= Ripieno.Core.Io.OrganFiles.Exists(xmlPath);
            // The samples are not on disk: OrganFiles serves them from the package
            foreach (string rel in SampleFiles(xmlPath))
                UnityRead += new WavMetadataReader().ReadMetadata(Path.Combine(root, rel))?.MidiUnityNote ?? 0;
            var organ = new GoOrgan { ChurchName = "Organo Hauptwerk", HasPedals = false };
            organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
            var manual = new GoManual { Name = "G" };
            int n = 0;
            foreach (string rel in SampleFiles(xmlPath))
            {
                var rank = new GoRank { Name = "R" + n, NumberOfLogicalPipes = 1 };
                rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = rel });
                organ.Ranks.Add(rank);
                var stop = new GoStop { Name = "S" + n, NumberOfAccessiblePipes = 1 };
                stop.RankRefs.Add(new GoStopRankRef { RankNumber = ++n });
                manual.Stops.Add(stop);
            }
            organ.Manuals.Add(manual);
            new OdfWriter().Write(organ, outputOrgan);
            return Task.FromResult<string?>(null);
        }
    }

    /// <summary>
    /// 27 Dec 2026: two organs in one archive come in together, without a question, also with another organ's half-made cache
    /// around; and nothing is written before <see cref="OrganImporter.BeforeWork"/> lets the work start.
    /// </summary>
    [Fact]
    public async Task ASetOfTwoOrgans_WaitsForItsTurn_AndAnotherHalfMadeCacheChangesNothing()
    {
        string folder = MakeOrgan(_dir);
        File.WriteAllText(Path.Combine(folder, "U.organ"), File.ReadAllText(Path.Combine(folder, "T.organ")).Replace("Organo di prova", "Organo secondo"));
        string zip = Path.Combine(_dir, "due.zip");
        ZipFile.CreateFromDirectory(folder, zip);
        Directory.CreateDirectory(Cache);
        string other = Path.Combine(Cache, "Altro" + OrganImporter.PartialExtension);
        using (WholeOrganPack.Builder.Open(other)) { }
        var turn = new TaskCompletionSource();
        var asked = new TaskCompletionSource();
        var import = new OrganImporter(Cache, null)
        {
            Choose = _ => throw new InvalidOperationException("no question expected"),
            BeforeWork = () => { asked.SetResult(); return turn.Task; },
        }.ImportAsync([zip], null, null, CancellationToken.None);
        Assert.Same(asked.Task, await Task.WhenAny(asked.Task, import));
        Assert.Equal([other], Directory.GetFiles(Cache, "*", SearchOption.AllDirectories));
        turn.SetResult();
        var result = await import;
        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        Assert.Equal(["Organo di prova", "Organo secondo"], result.Organs!.Order());
        Assert.True(result.Whole);
    }

    [Theory]
    [InlineData("Rotha - Divided|Rotha - Doubled-extended|Rotha - Original", "Divided|Doubled-extended|Original")]
    [InlineData("Foo|Foo extended", "|extended")]
    [InlineData("Foo_normal|Foo_ext v2", "normal|ext v2")]
    [InlineData("T|U", "|")]
    [InlineData("Organ1|Organ2", "|")]
    public void OrgansOfOneSet_AreToldApartByTheirVersion(string set, string versions)
    {
        var stems = set.Split('|');
        Assert.Equal(versions.Split('|'), stems.Select(s => OrganImporter.VersionOf(s, stems)));
    }

    /// <summary>The version goes in the cache's name; the same files again replace those caches, with no copy beside them.</summary>
    [Fact]
    public async Task VersionsOfOneOrgan_CarryItInTheName_AlsoImportedAgain()
    {
        string folder = MakeOrgan(_dir);
        File.Move(Path.Combine(folder, "T.organ"), Path.Combine(folder, "Rotha - Original.organ"));
        File.Copy(Path.Combine(folder, "Rotha - Original.organ"), Path.Combine(folder, "Rotha - Extended.organ"));
        string zip = Path.Combine(_dir, "versioni.zip");
        ZipFile.CreateFromDirectory(folder, zip);
        for (int time = 0; time < 2; time++)
        {
            var result = await new OrganImporter(Cache, null).ImportAsync([zip], null, null, CancellationToken.None);
            Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
            Assert.Equal(["Organo di prova – Extended.ripienoCache", "Organo di prova – Original.ripienoCache"],
                Directory.GetFiles(Cache, "*" + WholeOrganPack.Extension).Select(Path.GetFileName).Order());
        }
        using var pack = WholeOrganPack.TryOpen(Path.Combine(Cache, "Organo di prova – Original.ripienoCache"));
        Assert.Equal("Organo di prova", pack!.OrganName);
    }

    /// <summary>
    /// 28 Dec 2026, user: a Hauptwerk organ asks at its import how it is to be tuned, the reason said; the last answer is
    /// the organ as every import made it until now. A GrandOrgue organ, and an import nobody can answer, ask nothing.
    /// </summary>
    [Theory]
    [InlineData("Come registrato", true)]
    [InlineData("Temperamento equabile", false)]
    public async Task AHauptwerkOrganAsksItsTuningOnceBeforeTheWork(string answer, bool recorded)
    {
        Directory.CreateDirectory(_dir);
        string set = Path.Combine(_dir, "set.zip");
        using (var z = ZipFile.Open(set, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(z.CreateEntry("OrganDefinitions/Prova.Organ_Hauptwerk_xml").Open())) w.Write("<Hauptwerk/>");
            for (int n = 0; n < WavNames.Length; n++)
                using (var s = z.CreateEntry("OrganInstallationPackages/001234/" + WavNames[n]).Open()) s.Write(Wav(WavNames[n], n));
        }
        var asked = new List<ImportQuestion>();
        bool working = false, askedBeforeWork = false;
        var importer = new OrganImporter(Cache, new FakeHauptwerk())
        {
            Ask = q => { asked.Add(q); askedBeforeWork = !working; return q.Answers.ToList().FindIndex(a => a.StartsWith(answer, StringComparison.Ordinal)); },
            BeforeWork = () => { working = true; return Task.CompletedTask; },
        };
        var result = await importer.ImportAsync([set], null, null, CancellationToken.None);
        Assert.True(result.Outcome == ImportOutcome.Done, result.Message);
        var tuning = Assert.Single(asked);
        Assert.True(tuning.SameForAll);
        Assert.True(askedBeforeWork);
        Assert.Equal(2, tuning.Answers.Count);
        Assert.Equal(recorded, importer.StartsAsRecorded);

        // nobody to ask: nothing asked, nothing decided
        var silent = new OrganImporter(Path.Combine(_dir, "altra"), new FakeHauptwerk());
        Assert.True((await silent.ImportAsync([set], null, null, CancellationToken.None)).Outcome == ImportOutcome.Done);
        Assert.Null(silent.StartsAsRecorded);
    }

    /// <summary>
    /// 27 Dec 2026, Prudhoe Methodist: the lever noise of Hauptwerk's own organ is in no archive, so it is silent and the organ
    /// plays; a pipe of the same organ is still missed.
    /// </summary>
    [Theory]
    [InlineData("StAnnesMoseley-CustomOrganDesignModule-TremulantActionNoise", ImportOutcome.Done)]
    [InlineData("StAnnesMoseley-RohrFlute8", ImportOutcome.Incomplete)]
    public async Task ANoiseOfHauptwerkItself_DoesNotHoldTheOrgan(string folder, ImportOutcome expected)
    {
        Directory.CreateDirectory(_dir);
        string set = Path.Combine(_dir, "set.zip");
        using (var z = ZipFile.Open(set, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(z.CreateEntry("OrganDefinitions/Prova.Organ_Hauptwerk_xml").Open())) w.Write("<Hauptwerk/>");
            for (int n = 0; n < WavNames.Length; n++)
                using (var s = z.CreateEntry("OrganInstallationPackages/001234/" + WavNames[n]).Open()) s.Write(Wav(WavNames[n], n));
        }
        var result = await new OrganImporter(Cache, new FakeHauptwerk { OfHauptwerk = folder }).ImportAsync([set], null, null, CancellationToken.None);
        Assert.True(result.Outcome == expected, result.Message);
        if (expected != ImportOutcome.Done) return;
        using var pack = WholeOrganPack.TryOpen(result.Package!)!;
        var silent = pack.Read(Path.Combine("OrganInstallationPackages", "000002", folder, "060-C.wav"), true, false)!;
        Assert.NotEmpty(silent.Data);
        Assert.All(silent.Data, v => Assert.Equal(0, v));
    }

    [Fact]
    public async Task HauptwerkInTwoArchives_IsConvertedFromThePackage()
    {
        // Definition package with the XML; installation package with the samples, without the folders in front
        Directory.CreateDirectory(Path.Combine(_dir, "altrove"));
        // (the samples in another folder: beside the definitions they would be found at once)
        string defs = Path.Combine(_dir, "def.zip"), pkg = Path.Combine(_dir, "altrove", "pkg.zip");
        using (var z = ZipFile.Open(defs, ZipArchiveMode.Create))
            using (var w = new StreamWriter(z.CreateEntry("Set/OrganDefinitions/Prova.Organ_Hauptwerk_xml").Open())) w.Write("<Hauptwerk/>");
        var originals = new Dictionary<string, byte[]>();
        using (var z = ZipFile.Open(pkg, ZipArchiveMode.Create))
            for (int n = 0; n < WavNames.Length; n++)
            {
                originals[WavNames[n]] = Wav(WavNames[n], n);
                using var s = z.CreateEntry("001234/" + WavNames[n]).Open();
                s.Write(originals[WavNames[n]]);
            }

        var hw = new FakeHauptwerk();
        var importer = new OrganImporter(Cache, hw);
        var half = await importer.ImportAsync([defs], null, null, CancellationToken.None);
        Assert.Equal(ImportOutcome.Incomplete, half.Outcome);
        Assert.Contains(half.Missing, m => m.Contains("001234"));

        var whole = await importer.ImportAsync([pkg], null, null, CancellationToken.None);
        Assert.True(whole.Outcome == ImportOutcome.Done, whole.Message);
        Assert.Equal(60 + 61 + 62 + 63, hw.UnityRead);
        Assert.False(hw.XmlOnDisk);
        Assert.True(hw.XmlInMemory);
        // Nothing but the package in its folder
        Assert.Equal([Path.GetFullPath(whole.Package!)], Directory.GetFiles(importer.Folder, "*", SearchOption.AllDirectories).Select(Path.GetFullPath));
        using var pack = WholeOrganPack.TryOpen(whole.Package!)!;
        Assert.Equal("Prova.organ", pack.OrganFile);
        Assert.Equal("Organo Hauptwerk", pack.OrganName);
        // The XML is not kept: only the .organ
        Assert.DoesNotContain(pack.Attachments, a => a.EndsWith(".Organ_Hauptwerk_xml", StringComparison.OrdinalIgnoreCase));
        foreach (string w in WavNames)
        {
            var wav = WavLoader.Decode(originals[w], w, fullResolution: true, mono: false);
            var packed = pack.Read(Path.Combine("OrganInstallationPackages", "001234", w.Replace('/', Path.DirectorySeparatorChar)), true, false)!;
            Assert.True(wav.Data.AsSpan().SequenceEqual(packed.Data), w);
        }
    }

    [Fact]
    public async Task PatchWithOnlyDefinitions_ReplacesThePackageKeepingItsSamples()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "altrove"));
        string defs = Path.Combine(_dir, "def.zip"), pkg = Path.Combine(_dir, "altrove", "pkg.zip"), patch = Path.Combine(_dir, "patch.zip");
        using (var z = ZipFile.Open(defs, ZipArchiveMode.Create))
            using (var w = new StreamWriter(z.CreateEntry("Set/OrganDefinitions/Prova.Organ_Hauptwerk_xml").Open())) w.Write("<Hauptwerk/>");
        using (var z = ZipFile.Open(pkg, ZipArchiveMode.Create))
            for (int n = 0; n < WavNames.Length; n++)
            {
                using var s = z.CreateEntry("001234/" + WavNames[n]).Open();
                s.Write(Wav(WavNames[n], n));
            }
        // The patch carries a definition (the new spelling of the extension) and not one sample
        using (var z = ZipFile.Open(patch, ZipArchiveMode.Create))
            using (var w = new StreamWriter(z.CreateEntry("OrganDefinitions/Prova.Organ.Hauptwerk.xml").Open())) w.Write("<Hauptwerk patched='1'/>");

        var hw = new FakeHauptwerk();
        var importer = new OrganImporter(Cache, hw) { Destination = Path.Combine(_dir, "Organi") };
        await importer.ImportAsync([defs], null, null, CancellationToken.None);
        var whole = await importer.ImportAsync([pkg], null, null, CancellationToken.None);
        Assert.True(whole.Outcome == ImportOutcome.Done, whole.Message);

        var patched = await importer.ImportAsync([patch], null, null, CancellationToken.None);
        Assert.True(patched.Outcome == ImportOutcome.Done, patched.Message);
        Assert.Equal(whole.Package, patched.Package);
        Assert.Empty(importer.Pending());
        using var pack = WholeOrganPack.TryOpen(patched.Package!)!;
        Assert.Equal("Prova.organ", pack.OrganFile);
        Assert.Equal(WavNames.Length, pack.Count);
        Assert.Single(Directory.GetFiles(Path.Combine(_dir, "Organi"), "*" + WholeOrganPack.Extension));
    }
}
