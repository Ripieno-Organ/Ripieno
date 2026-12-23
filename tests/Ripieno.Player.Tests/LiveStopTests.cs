using System.IO.Compression;
using System.Text.Json;
using Ripieno.Core.Building;
using Ripieno.Core.Synthesis;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// Stops played live from the numbers of a synthetic copy (22 Nov 2026): how the loader recognises them, and how the
/// engine plays them - one voice per key, the key up in the same voice, the sounding states kept for the next note.
/// </summary>
public sealed class LiveStopTests : IDisposable
{
    private const int Rate = 48000;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ripieno-vivo-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>A made-up pipe: three steady harmonics, no measured attack, a release of 0.4 s.</summary>
    private static PipeCopy Copy(int note, int sides = 2)
    {
        double[][] release = Enumerable.Range(0, 3).Select(k => Enumerable.Range(0, 40).Select(h => Math.Exp(-h / (8.0 + k))).ToArray()).ToArray();
        return new PipeCopy
        {
            Note = note,
            F0 = 440 * Math.Pow(2, (note - 69) / 12.0),
            ReleaseWindow = 960,
            Channels = Enumerable.Range(0, sides).Select(_ => new ChannelCopy { Amp = [0.3, 0.1, 0.05], Phase = [0, 0.5, 1], ReleaseAmp = release }).ToList(),
        };
    }

    private static OrganSound OrganOf(params PipeSound[] pipes) => new() { Pipes = pipes, WindchestCount = 1, WindchestTremulants = [[]] };

    private static PipeSound LivePipe(int note) =>
        new() { Attacks = [], MidiKey = note, Live = new SynthTable(LiveTable.Make(Copy(note), note, Rate, SynthesizedSamples.Seed("Principale", note), floorDb: LiveStops.FloorDb)) };

    private static double Rms(float[] stereo)
    {
        double sum = 0;
        foreach (float x in stereo) sum += x * (double)x;
        return Math.Sqrt(sum / stereo.Length);
    }

    [Fact]
    public void Only_a_pipe_file_ending_in_vivo_is_live()
    {
        Assert.True(LiveStops.IsLive(@"Principale 8\036.vivo"));
        Assert.True(LiveStops.IsLive("Principale 8/036.VIVO"));
        Assert.False(LiveStops.IsLive(@"Principale 8\036.wav"));
        Assert.False(LiveStops.IsLive("DUMMY"));
        Assert.Equal(Path.GetFullPath(Path.Combine("copia", LiveStops.CopyFile)), LiveStops.CopyOf(Path.Combine("copia", "Principale 8", "036.vivo")));
        Assert.Equal("Principale", LiveStops.SeedName("Principale 8"));
        Assert.Equal("Voce umana", LiveStops.SeedName("Voce umana"));
    }

    [Fact]
    public void An_organ_with_a_live_stop_loads_it_without_files_and_keeps_its_numbers_with_the_cache()
    {
        string stop = Path.Combine(_folder, "Principale 8");
        Directory.CreateDirectory(stop);
        var rank = new RankCopy { Rate = Rate, Pipes = [Copy(60), Copy(62)] };
        using (var gz = new GZipStream(File.Create(Path.Combine(_folder, LiveStops.CopyFile)), CompressionLevel.Fastest))
            JsonSerializer.Serialize(gz, rank);
        var spec = new SampleOrganSpec { RootFolder = _folder, OrganName = "Prova dal vivo" };
        spec.Manuals.Add(new SampleOrganManualSpec { Name = "Grand'Organo", FirstMidiNote = 60, KeyCount = 3 });
        var scanned = new ScannedRank { Name = "Principale", FolderPath = stop };
        foreach (int n in new[] { 60, 62 }) scanned.Notes[n] = new ScannedNote { MidiNote = n, AttackPath = Path.Combine(stop, $"{n:000}.wav"), Source = SampleNoteSource.FileName };
        spec.Stops.Add(new SampleOrganStopSpec { Rank = scanned, ManualIndex = 0 });
        var built = SampleFolderOrganBuilder.Build(spec);
        foreach (var pipe in built.Organ.Ranks[0].Pipes.Where(p => !p.IsDummy)) pipe.SamplePath = Path.ChangeExtension(pipe.SamplePath, LiveStops.Extension);
        string organ = SampleFolderOrganBuilder.Save(built.Organ, _folder, "Prova dal vivo");

        var loaded = OrganLoader.Load(organ);
        Assert.Empty(loaded.MissingFiles);
        Assert.Empty(loaded.Warnings);
        Assert.NotNull(loaded.Sound.Pipes[0]?.Live);
        Assert.Empty(loaded.Sound.Pipes[0]!.Attacks);
        Assert.Null(loaded.Sound.Pipes[1]);   // the key between has no pipe
        Assert.Equal(2, loaded.Sound.Pipes[2]!.Live!.Channels);
        Assert.Equal(Rate, loaded.Sound.Pipes[2]!.Live!.Rate);
        // The numbers travel into the organ's cache like its pictures
        string copy = Assert.Single(LiveStops.CopyFiles(organ));
        Assert.True(File.Exists(copy));
        Assert.Equal(LiveStops.CopyFile, Path.GetFileName(copy));
        Assert.Contains(WholeOrganPack.AttachmentFiles(organ), f => string.Equals(f, copy, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void A_sampled_organ_has_no_live_files()
    {
        string organ = Path.Combine(_folder, "campioni.organ");
        Directory.CreateDirectory(_folder);
        File.WriteAllText(organ, "[Organ]\nChurchName=Prova\n[Rank001]\nPipe001=Principale 8\\036.wav\n");
        Assert.Empty(LiveStops.CopyFiles(organ));
    }

    [Fact]
    public void A_key_is_one_voice_and_its_release_sounds_in_the_same_voice_until_it_ends()
    {
        using var engine = new SoundEngine(Rate) { RandomDetuneCents = 0, MixThreads = 1 };
        engine.SetOrgan(OrganOf(LivePipe(60)));
        var block = new float[2 * 512];
        engine.Render(block);
        Assert.Equal(2, engine.SynthReady(0));   // made at install: one for the note, one for the key struck again while it dies away

        engine.PipeOn(0);
        for (int i = 0; i < 40; i++) engine.Render(block);
        Assert.Equal(1, engine.ActiveVoices);
        Assert.True(Rms(block) > 1e-3, "the pipe sounds while held");
        Assert.Equal(2, engine.SynthReady(0));   // the engine took one: another was handed over, two always wait

        engine.PipeOff(0);
        engine.Render(block);
        engine.Render(block);
        Assert.Equal(1, engine.ActiveVoices);       // no second voice for the release
        Assert.True(Rms(block) > 1e-5, "the release sounds");
        for (int i = 0; i < 200 && engine.ActiveVoices > 0; i++) engine.Render(block);
        Assert.Equal(0, engine.ActiveVoices);       // and ends by itself
        engine.Render(block);
        Assert.True(Rms(block) < 1e-6);

        // Back in the pool once no plan names it, and handed over again after the next note (nothing new made)
        engine.Render(block);
        Assert.Equal(3, engine.SynthReady(0));
        engine.PipeOn(0);
        engine.Render(block);
        Assert.Equal(2, engine.SynthReady(0));
        Assert.Equal(1, engine.ActiveVoices);
    }

    [Fact]
    public void A_key_pressed_again_while_its_release_sounds_starts_a_second_voice_beside_it()
    {
        using var engine = new SoundEngine(Rate) { RandomDetuneCents = 0, MixThreads = 1 };
        engine.SetOrgan(OrganOf(LivePipe(48)));
        var block = new float[2 * 512];
        engine.Render(block);
        engine.PipeOn(0);
        for (int i = 0; i < 10; i++) engine.Render(block);
        engine.PipeOff(0);
        engine.Render(block);
        engine.PipeOn(0);
        engine.Render(block);
        Assert.Equal(2, engine.ActiveVoices);   // the dying one and the new one, each with its own state
        engine.AllNotesOff();
        for (int i = 0; i < 4; i++) engine.Render(block);
        Assert.Equal(4, engine.SynthReady(0));   // both back, beside the two that always wait in the engine's pipe
    }

    [Fact]
    public void Playing_a_synthetic_pipe_allocates_nothing()
    {
        using var engine = new SoundEngine(Rate) { RandomDetuneCents = 0, MixThreads = 1 };
        engine.SetOrgan(OrganOf(LivePipe(36), LivePipe(60), LivePipe(84)));
        var block = new float[2 * 256];
        engine.Render(block);
        // One round first: the second state of each pool, the first collection of anything lazy
        for (int round = 0; round < 2; round++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int p = 0; p < 3; p++) engine.PipeOn(p);
            for (int i = 0; i < 40; i++) engine.Render(block);
            for (int p = 0; p < 3; p++) engine.PipeOff(p);
            for (int i = 0; i < 200; i++) engine.Render(block);
            if (round == 1) Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        }
    }
}
