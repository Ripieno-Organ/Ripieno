using Ripieno.Core.Building;
using Ripieno.Core.Io;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// An organ built from a sample folder must load in GrandOrgue: a PipeNNN for every key (DUMMY for
/// holes), paths relative to the .organ in the root with backslashes and the on-disk spelling,
/// releases as PipeNNNReleaseNNN, a Panel000 drawing every keyboard and drawstop.
/// </summary>
public sealed class SampleFolderOrganBuilderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rip-build-" + Guid.NewGuid().ToString("N"));

    public SampleFolderOrganBuilderTests()
    {
        Directory.CreateDirectory(_root);
        RealPathResolver.ClearCache();
    }

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private void Wav(string relative, double sineHz = 0, double seconds = 0.05) =>
        SampleFolderTestWavs.Write(Path.Combine(_root, relative), sineHz, seconds);

    private SampleFolderScanResult ScanTwoRanks()
    {
        Wav(@"Principale 8'\036-c.wav"); Wav(@"Principale 8'\037-c#.wav"); Wav(@"Principale 8'\039-d#.wav");
        Wav(@"Principale 8'\rel\036-c.wav");
        Wav(@"Bordone 16'\036.wav"); Wav(@"Bordone 16'\037.wav"); Wav(@"Bordone 16'\038.wav");
        return new SampleFolderScanner().Scan(_root, new SampleFolderScanOptions { DetectPitch = false });
    }

    private SampleOrganSpec Spec(SampleFolderScanResult scan)
    {
        var spec = new SampleOrganSpec { RootFolder = _root, OrganName = "Organo di prova" };
        // The pedal is given second on purpose: it must become Manual000
        spec.Manuals.Add(new SampleOrganManualSpec { Name = "Grand'Organo", FirstMidiNote = 36, KeyCount = 61 });
        spec.Manuals.Add(new SampleOrganManualSpec { Name = "Pedale", FirstMidiNote = 36, KeyCount = 32, IsPedal = true });
        spec.Stops.Add(new SampleOrganStopSpec { Rank = scan.Ranks.Single(r => r.Name == "Principale"), ManualIndex = 0 });
        spec.Stops.Add(new SampleOrganStopSpec { Rank = scan.Ranks.Single(r => r.Name == "Bordone"), ManualIndex = 1, Name = "Subbasso" });
        return spec;
    }

    [Fact]
    public void BuiltOrgan_WritesAndReadsBack_WithManualsStopsRanksAndPipes()
    {
        var built = SampleFolderOrganBuilder.Build(Spec(ScanTwoRanks()));
        string path = SampleFolderOrganBuilder.Save(built.Organ, _root, "Prova");

        Assert.Equal(Path.Combine(_root, "Prova.organ"), path);
        var organ = new OdfReader().Read(path);

        Assert.Equal("Organo di prova", organ.ChurchName);
        Assert.True(organ.HasPedals);
        Assert.Equal(new[] { "Pedale", "Grand'Organo" }, organ.Manuals.Select(m => m.Name));
        Assert.Equal(2, organ.WindchestGroups.Count);
        Assert.Equal(32, organ.Manuals[0].NumberOfAccessibleKeys);

        var subbasso = Assert.Single(organ.Manuals[0].Stops);
        Assert.Equal("Subbasso", subbasso.Name);
        var principaleStop = Assert.Single(organ.Manuals[1].Stops);
        Assert.Equal("Principale 8'", principaleStop.Name);
        Assert.Equal(61, principaleStop.NumberOfAccessiblePipes);

        Assert.Equal(2, organ.Ranks.Count);
        var principale = organ.Ranks[principaleStop.RankRefs[0].RankNumber - 1];
        var bordone = organ.Ranks[subbasso.RankRefs[0].RankNumber - 1];
        Assert.Equal(8, principale.HarmonicNumber);
        Assert.Equal(4, bordone.HarmonicNumber);
        Assert.Equal(2, principale.WindchestGroupIndex);
        Assert.Equal(1, bordone.WindchestGroupIndex);
        Assert.Equal(36, principale.FirstMidiNoteNumber);

        // A pipe for every key, DUMMY where there is no sample
        Assert.Equal(61, principale.NumberOfLogicalPipes);
        Assert.Equal(Enumerable.Range(1, 61), principale.Pipes.Select(p => p.PipeNumber));
        Assert.Equal(@"Principale 8'\036-c.wav", principale.Pipes[0].SamplePath);
        Assert.Equal(@"Principale 8'\037-c#.wav", principale.Pipes[1].SamplePath);
        Assert.True(principale.Pipes[2].IsDummy);
        Assert.Equal(@"Principale 8'\039-d#.wav", principale.Pipes[3].SamplePath);
        Assert.All(principale.Pipes.Skip(4), p => Assert.True(p.IsDummy));
        Assert.Equal(32, bordone.Pipes.Count);
        Assert.Equal(@"Bordone 16'\038.wav", bordone.Pipes[2].SamplePath);

        // Release from the rel folder, with LoadRelease=N
        Assert.False(principale.Pipes[0].LoadRelease);
        Assert.Equal(@"Principale 8'\rel\036-c.wav", Assert.Single(principale.Pipes[0].Releases).SamplePath);
        Assert.True(principale.Pipes[1].LoadRelease);

        Assert.Contains(built.Warnings, w => w.Contains("Principale 8'") && w.Contains("58 tasti senza campione"));
    }

    [Fact]
    public void WrittenFile_HasEveryPipeKey_DummyLiteral_AndBackslashPaths()
    {
        var built = SampleFolderOrganBuilder.Build(Spec(ScanTwoRanks()));
        string text = File.ReadAllText(SampleFolderOrganBuilder.Save(built.Organ, _root, "Prova.organ"));
        var sections = OdfReader.ParseSections(Path.Combine(_root, "Prova.organ"));

        foreach (var rank in sections.Where(s => s.Key.StartsWith("Rank", StringComparison.Ordinal)))
        {
            int pipes = rank.Value.GetInt("NumberOfLogicalPipes");
            for (int p = 1; p <= pipes; p++)
                Assert.False(string.IsNullOrEmpty(rank.Value.GetString($"Pipe{p:D3}")), $"{rank.Key} Pipe{p:D3}");
        }
        Assert.Contains("Pipe003=DUMMY", text);
        Assert.Contains(@"Pipe001Release001=Principale 8'\rel\036-c.wav", text);
        Assert.DoesNotContain("/", string.Join("\n", text.Split('\n').Where(l => l.StartsWith("Pipe", StringComparison.Ordinal))));
    }

    [Fact]
    public void Panel000_DrawsEveryKeyboardAndDrawstop_InTheNewFormat()
    {
        var built = SampleFolderOrganBuilder.Build(Spec(ScanTwoRanks()));
        string path = SampleFolderOrganBuilder.Save(built.Organ, _root, "Prova");
        var organ = new OdfReader().Read(path);
        var sections = OdfReader.ParseSections(path);

        var panel = Assert.Single(organ.Panels);
        Assert.Equal(4, sections["Panel000"].GetInt("NumberOfGUIElements", -1));
        var manuals = panel.Elements.Where(e => e.ElementType == PanelElementType.Manual).Select(e => e.ManualIndex).OrderBy(i => i);
        Assert.Equal(new[] { 0, 1 }, manuals);
        var stops = panel.Elements.Where(e => e.ElementType == PanelElementType.Stop).Select(e => (e.ManualIndex, e.ElementIndex)).OrderBy(x => x);
        Assert.Equal(new[] { (0, 1), (1, 1) }, stops);
        Assert.All(panel.Elements, e =>
        {
            Assert.InRange(e.PositionX, 0, panel.ScreenWidth);
            Assert.InRange(e.PositionY, 0, panel.ScreenHeight);
        });
        // Drawn by the elements only: Displayed=Y would make GrandOrgue draw them a second time
        Assert.All(organ.Manuals, m => Assert.False(m.Displayed));
        Assert.All(organ.Manuals.SelectMany(m => m.Stops), s => Assert.False(s.Displayed));
    }

    [Fact]
    public void BorrowNearestSample_FillsHolesTransposed()
    {
        var spec = Spec(ScanTwoRanks());
        spec.BorrowNearestSample = true;
        spec.MaxBorrowSemitones = 2;

        var principale = SampleFolderOrganBuilder.Build(spec).Organ.Ranks.Single(r => r.Name == "Principale 8'");

        Assert.Equal(@"Principale 8'\037-c#.wav", principale.Pipes[2].SamplePath);   // D from C# below
        Assert.Equal(100f, principale.Pipes[2].PitchTuning);
        Assert.Equal(@"Principale 8'\039-d#.wav", principale.Pipes[5].SamplePath);   // F from D# two below
        Assert.Equal(200f, principale.Pipes[5].PitchTuning);
        Assert.True(principale.Pipes[6].IsDummy);                                      // F# is 3 away
    }

    [Fact]
    public void MeasuredPitch_IsCorrectedWithPitchTuning()
    {
        Wav(@"Viola 8'\campione.wav", sineHz: 226, seconds: 1.0);   // A3 46.6 cents sharp
        var scan = new SampleFolderScanner().Scan(_root);
        var spec = new SampleOrganSpec { RootFolder = _root, OrganName = "Viola" };
        spec.Manuals.Add(new SampleOrganManualSpec { Name = "Pedale", FirstMidiNote = 36, KeyCount = 30, IsPedal = true });
        spec.Manuals.Add(new SampleOrganManualSpec { Name = "Manuale", FirstMidiNote = 36, KeyCount = 56 });
        spec.Stops.Add(new SampleOrganStopSpec { Rank = scan.Ranks[0], ManualIndex = 1 });

        var rank = SampleFolderOrganBuilder.Build(spec).Organ.Ranks[0];

        var pipe = rank.Pipes[57 - 36];
        Assert.Equal(@"Viola 8'\campione.wav", pipe.SamplePath);
        Assert.InRange(pipe.PitchTuning, -48f, -45f);
    }

    [Fact]
    public void SamplePaths_TakeTheSpellingOnDisk()
    {
        Wav(@"Tromba 8'\036-C.wav");
        var rank = new ScannedRank { Name = "Tromba", FootageText = "8'", Footage = 8, FolderPath = Path.Combine(_root, "Tromba 8'") };
        rank.Notes[36] = new ScannedNote { MidiNote = 36, AttackPath = Path.Combine(_root, OrganPath.Local(@"TROMBA 8'\036-c.WAV")), Source = SampleNoteSource.FileName };
        var spec = new SampleOrganSpec { RootFolder = _root, OrganName = "Tromba" };
        spec.Manuals.Add(new SampleOrganManualSpec { Name = "Pedale", KeyCount = 30, IsPedal = true });
        spec.Manuals.Add(new SampleOrganManualSpec { Name = "Manuale", KeyCount = 61 });
        spec.Stops.Add(new SampleOrganStopSpec { Rank = rank, ManualIndex = 1 });

        var pipe = SampleFolderOrganBuilder.Build(spec).Organ.Ranks[0].Pipes[0];

        Assert.Equal(@"Tromba 8'\036-C.wav", pipe.SamplePath);
    }

    [Fact]
    public void OrganWithoutPedal_ReadsBackItsManuals()
    {
        var scan = ScanTwoRanks();
        var spec = new SampleOrganSpec { RootFolder = _root, OrganName = "Positivo" };
        spec.Manuals.Add(new SampleOrganManualSpec { Name = "Manuale", KeyCount = 49 });
        spec.Stops.Add(new SampleOrganStopSpec { Rank = scan.Ranks.Single(r => r.Name == "Principale"), ManualIndex = 0 });

        var built = SampleFolderOrganBuilder.Build(spec);
        string path = SampleFolderOrganBuilder.Save(built.Organ, _root, "Positivo");
        var organ = new OdfReader().Read(path);

        // Without a pedal GrandOrgue reads Manual001..NumberOfManuals (GetFirstManualIndex() = 1)
        var sections = OdfReader.ParseSections(path);
        Assert.True(sections.ContainsKey("Manual001"));
        Assert.False(sections.ContainsKey("Manual000"));
        Assert.False(organ.HasPedals);
        var manual = Assert.Single(organ.Manuals);
        Assert.Equal("Manuale", manual.Name);
        Assert.Single(manual.Stops);
    }
}
