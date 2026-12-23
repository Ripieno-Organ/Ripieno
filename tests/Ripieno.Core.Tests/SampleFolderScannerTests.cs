using Ripieno.Core.Building;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// "Organo da cartella di campioni": every folder holding WAV files becomes a rank, the note of each
/// file comes from its name, its smpl chunk or its measured pitch, releases join their attacks.
/// </summary>
public sealed class SampleFolderScannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "rip-scan-" + Guid.NewGuid().ToString("N"));
    private readonly SampleFolderScanner _scanner = new();

    public SampleFolderScannerTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private string Wav(string relative, double sineHz = 0, double seconds = 0.05, int? unity = null, uint fraction = 0) =>
        SampleFolderTestWavs.Write(Path.Combine(_root, relative), sineHz, seconds, unityNote: unity, pitchFraction: fraction);

    private static ScannedRank Rank(SampleFolderScanResult r, string relativeFolder) =>
        Assert.Single(r.Ranks, k => k.RelativeFolder == relativeFolder);

    [Fact]
    public void EveryFolderWithWavsIsARank_NotesFromEachNamingConvention()
    {
        Wav(@"Principale 8'\036-c.wav"); Wav(@"Principale 8'\037-c#.wav");
        Wav(@"Bordone\036.wav"); Wav(@"Bordone\38 D.wav");
        Wav(@"Gruppo\Flauto 4\C2.wav"); Wav(@"Gruppo\Flauto 4\c#2.wav"); Wav(@"Gruppo\Flauto 4\Fis2.wav");
        Wav(@"Voce\pipe036.wav");
        File.WriteAllText(Path.Combine(_root, "leggimi.txt"), "non un campione");

        var result = _scanner.Scan(_root, new SampleFolderScanOptions { DetectPitch = false });

        Assert.Equal(4, result.Ranks.Count);
        var principale = Rank(result, "Principale 8'");
        Assert.Equal("Principale", principale.Name);
        Assert.Equal("8'", principale.FootageText);
        Assert.Equal(new[] { 36, 37 }, principale.Notes.Keys);
        Assert.All(principale.Notes.Values, n => Assert.Equal(SampleNoteSource.FileName, n.Source));

        var bordone = Rank(result, "Bordone");
        Assert.Null(bordone.Footage);
        Assert.Equal(8, bordone.HarmonicNumber);
        Assert.Equal(new[] { 36, 38 }, bordone.Notes.Keys);
        Assert.Equal(new[] { 37 }, bordone.Gaps);
        Assert.Contains(bordone.Warnings, w => w.Contains("Note mancanti"));

        var flauto = Rank(result, @"Gruppo\Flauto 4");
        Assert.Equal(16, flauto.HarmonicNumber);
        Assert.Equal(new[] { 36, 37, 42 }, flauto.Notes.Keys);

        Assert.Equal(new[] { 36 }, Rank(result, "Voce").Notes.Keys);
    }

    [Fact]
    public void Releases_FromReleaseFolderOrMarker_JoinTheAttackOfTheSameNote()
    {
        Wav(@"Ottava 4'\036-c.wav"); Wav(@"Ottava 4'\037-c#.wav"); Wav(@"Ottava 4'\038-d.wav");
        Wav(@"Ottava 4'\rel\036-c.wav");           // same file name in the release folder
        Wav(@"Ottava 4'\Rilascio\037-rel.wav");    // other folder name, marker in the name
        Wav(@"Ottava 4'\038-d-r.wav");             // marker in the attack folder
        Wav(@"Ottava 4'\040-e-rel.wav");           // no attack for it

        var result = _scanner.Scan(_root, new SampleFolderScanOptions { DetectPitch = false });

        var rank = Assert.Single(result.Ranks);
        Assert.Equal("Ottava", rank.Name);
        Assert.Equal(new[] { 36, 37, 38 }, rank.Notes.Keys);
        Assert.EndsWith(Path.Combine("rel", "036-c.wav"), Assert.Single(rank.Notes[36].ReleasePaths));
        Assert.EndsWith(Path.Combine("Rilascio", "037-rel.wav"), Assert.Single(rank.Notes[37].ReleasePaths));
        Assert.EndsWith("038-d-r.wav", Assert.Single(rank.Notes[38].ReleasePaths));
        Assert.Contains(rank.Warnings, w => w.Contains("Rilasci senza attacco") && w.Contains("040-e-rel.wav"));
    }

    [Fact]
    public void AttackAndReleaseSubfolders_MakeOneRankNamedAfterTheParent()
    {
        Wav(@"Cornetto 8'\attack\036.wav"); Wav(@"Cornetto 8'\attack\037.wav");
        Wav(@"Cornetto 8'\release\036.wav"); Wav(@"Cornetto 8'\release\037.wav");

        var result = _scanner.Scan(_root, new SampleFolderScanOptions { DetectPitch = false });

        var rank = Assert.Single(result.Ranks);
        Assert.Equal("Cornetto", rank.Name);
        Assert.Equal("8'", rank.FootageText);
        Assert.All(rank.Notes.Values, n => Assert.Single(n.ReleasePaths));
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void DuplicateNotes_KeepTheFirstFileAndAreReported()
    {
        Wav(@"Dulciana\036-c.wav"); Wav(@"Dulciana\C2.wav");

        var rank = Assert.Single(_scanner.Scan(_root, new SampleFolderScanOptions { DetectPitch = false }).Ranks);

        Assert.EndsWith("036-c.wav", Assert.Single(rank.Notes).Value.AttackPath);
        Assert.Contains(rank.Warnings, w => w.Contains("doppione") && w.Contains("C2.wav"));
    }

    [Fact]
    public void NoNoteInTheName_UsesTheSmplUnityNote_MovedDownByTheFootage()
    {
        Wav(@"Flauto 8'\a.wav", unity: 62); Wav(@"Flauto 8'\b.wav", unity: 64, fraction: 0x80000000u + 0x0A3D70A4u); // 64 + 54 c
        Wav(@"Flautino 4'\a.wav", unity: 74);   // a 4' sample sounding D5 is key D4

        var result = _scanner.Scan(_root, new SampleFolderScanOptions { DetectPitch = false });

        var flauto = Rank(result, "Flauto 8'");
        Assert.Equal(new[] { 62, 65 }, flauto.Notes.Keys);   // 64 + 54 c is 65 - 46 c
        Assert.All(flauto.Notes.Values, n => Assert.Equal(SampleNoteSource.WavUnityNote, n.Source));
        Assert.Equal(-46, flauto.Notes[65].CentsOffset!.Value, 0);
        Assert.Equal(new[] { 62 }, Rank(result, "Flautino 4'").Notes.Keys);
    }

    [Fact]
    public void SameUnityNoteInEveryFile_IsIgnored()
    {
        Wav(@"Viola\x.wav", unity: 60); Wav(@"Viola\y.wav", unity: 60); Wav(@"Viola\z.wav", unity: 60);

        var rank = Assert.Single(_scanner.Scan(_root, new SampleFolderScanOptions { DetectPitch = false }).Ranks);

        Assert.Empty(rank.Notes);
        Assert.Equal(3, rank.PendingFiles.Count);
        Assert.Contains(rank.Warnings, w => w.Contains("stessa nota MIDI"));
    }

    [Theory]
    [InlineData("Viola 8'", 220.0, 57, 0.0)]
    [InlineData("Viola 8'", 226.0, 57, 46.6)]
    [InlineData("Ottavina 4'", 440.0, 57, 0.0)]       // sounds A4, drawn on key A3
    [InlineData("Quinta 2 2-3'", 660.0, 57, 0.0)]     // 3rd harmonic of key A3: a pure mutation is in tune
    public void NoNoteAnywhere_PitchIsMeasured(string folder, double hz, int key, double cents)
    {
        Wav(Path.Combine(folder, "campione.wav"), sineHz: hz, seconds: 1.0);

        var rank = Assert.Single(_scanner.Scan(_root).Ranks);

        var note = Assert.Single(rank.Notes).Value;
        Assert.Equal(key, note.MidiNote);
        Assert.Equal(SampleNoteSource.PitchDetection, note.Source);
        Assert.InRange(note.CentsOffset!.Value, cents - 1.5, cents + 1.5);
        Assert.Empty(rank.PendingFiles);
    }

    [Fact]
    public void PitchDetectionOff_LeavesFilesPending_UntilAskedForTheRank()
    {
        Wav(@"Gamba\senza-nome.wav", sineHz: 220, seconds: 1.0);
        Wav(@"Gamba\rel\senza-nome.wav");

        var rank = Assert.Single(_scanner.Scan(_root, new SampleFolderScanOptions { DetectPitch = false }).Ranks);
        Assert.Empty(rank.Notes);
        Assert.Single(rank.PendingFiles);
        Assert.Contains(rank.Warnings, w => w.Contains("misurare l'intonazione"));

        Assert.Equal(1, _scanner.ResolvePendingByPitch(rank));
        Assert.Equal(new[] { 57 }, rank.Notes.Keys);
        Assert.Single(rank.Notes[57].ReleasePaths);   // paired by file name once the attack had a note
        Assert.DoesNotContain(rank.Warnings, w => w.Contains("misurare l'intonazione"));
    }
}
