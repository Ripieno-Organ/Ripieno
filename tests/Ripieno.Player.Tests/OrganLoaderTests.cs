using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player.Tests;

public sealed class OrganLoaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "gos-player-" + Guid.NewGuid().ToString("N"));

    public OrganLoaderTests() => Directory.CreateDirectory(Path.Combine(_dir, "samples"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string WriteOrgan(Action<GoOrgan>? tweak = null)
    {
        File.WriteAllBytes(Path.Combine(_dir, "samples", "a.wav"), TestWav.Sine(480, 0.3, loops: [(1000, 9999)], cues: [12000]));
        File.WriteAllBytes(Path.Combine(_dir, "samples", "rel.wav"), TestWav.Sine(480, 0.2));
        File.WriteAllBytes(Path.Combine(_dir, "samples", "broken.wav"), "not a wav"u8.ToArray());

        var organ = new GoOrgan { ChurchName = "Loader test", HasPedals = false, Gain = -6 };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 4, AmplitudeLevel = 50, PitchTuning = 10 };
        var p1 = new GoPipe { PipeNumber = 1, SamplePath = @"samples\a.wav", PitchTuning = 5 };
        p1.Releases.Add(new GoPipeRelease { SamplePath = @"samples\rel.wav", MaxKeyPressTime = 500 });
        rank.Pipes.Add(p1);
        rank.Pipes.Add(new GoPipe { PipeNumber = 2, SamplePath = "DUMMY" });
        rank.Pipes.Add(new GoPipe { PipeNumber = 3, SamplePath = @"samples\missing.wav" });
        rank.Pipes.Add(new GoPipe { PipeNumber = 4, SamplePath = @"samples\broken.wav" });
        organ.Ranks.Add(rank);
        var manual = new GoManual { Name = "Great" };
        var stop = new GoStop { Name = "R 8", NumberOfAccessiblePipes = 4 };
        stop.RankRefs.Add(new GoStopRankRef { RankNumber = 1 });
        manual.Stops.Add(stop);
        organ.Manuals.Add(manual);
        tweak?.Invoke(organ);

        string path = Path.Combine(_dir, "Test.organ");
        new OdfWriter().Write(organ, path);
        return path;
    }

    [Fact]
    public void A_set_with_a_blower_of_its_own_gets_no_synthetic_one()
    {
        // A GrandOrgue organ converted elsewhere: the blower only by its German name, no marker
        var loaded = OrganLoader.Load(WriteOrgan(o => o.Manuals[0].Stops[0].Name = "Motor"), new Progress<LoadProgress>(_ => { }));

        // Ripieno's blower is still added (for the preview in the settings), after the set's 4 pipes
        Assert.True(loaded.Sound.OwnBlower);
        Assert.Equal(4, loaded.Sound.SyntheticBlower);
        Assert.Equal(5 + Engine.Sound.SyntheticStopAction.PipeCount, loaded.Sound.Pipes.Length);
        Assert.Equal(Ripieno.Core.Models.Go.GoNoiseKind.Blower, loaded.Sound.Pipes[0]!.NoiseKind);
    }

    [Fact]
    public void Loads_the_samples_of_a_written_organ_and_reports_what_is_missing()
    {
        var progress = new List<LoadProgress>();
        var loaded = OrganLoader.Load(WriteOrgan(), new Progress<LoadProgress>(progress.Add));

        // The organ's 4 pipes, then Ripieno's own blower: the set has none
        Assert.Equal(5 + Engine.Sound.SyntheticStopAction.PipeCount, loaded.Sound.Pipes.Length);
        Assert.Equal(4, loaded.Sound.SyntheticBlower);
        Assert.False(loaded.Sound.OwnBlower);
        Assert.Equal(Ripieno.Core.Models.Go.GoNoiseKind.Blower, loaded.Sound.Pipes[4]!.NoiseKind);
        Assert.Equal(loaded.Sound.WindchestCount - 1, loaded.Sound.Pipes[4]!.Windchest);
        var pipe = loaded.Sound.Pipes[0]!;
        Assert.Single(pipe.Attacks);
        Assert.Equal(2, pipe.Releases.Length);           // release file + the release after the cue point
        Assert.Contains(pipe.Releases, r => r.Start == 12000);
        Assert.Contains(pipe.Releases, r => r.MaxKeyPressTime == 500);
        Assert.Equal(15f, pipe.PitchCents, 3);           // rank 10 + pipe 5
        Assert.Equal(0.5f * MathF.Pow(10, -6 / 20f), pipe.Gain, 4);
        Assert.Null(loaded.Sound.Pipes[1]);              // DUMMY
        Assert.Null(loaded.Sound.Pipes[2]);              // missing file
        Assert.Null(loaded.Sound.Pipes[3]);              // broken file
        Assert.Single(loaded.MissingFiles);
        Assert.EndsWith("missing.wav", loaded.MissingFiles[0]);
        Assert.Single(loaded.BrokenFiles);
    }

    [Fact]
    public void Perspectives_of_a_pipe_point_at_the_first_recording()
    {
        // Two ranks of one stop reading files of the same names from two folders: the same pipes heard by two microphones
        Directory.CreateDirectory(Path.Combine(_dir, "dir"));
        Directory.CreateDirectory(Path.Combine(_dir, "diff"));
        foreach (string folder in new[] { "dir", "diff" })
            for (int n = 1; n <= 2; n++)
                File.WriteAllBytes(Path.Combine(_dir, folder, $"{n}.wav"), TestWav.Sine(480, 0.1, loops: [(1000, 3999)]));
        var path = WriteOrgan(o =>
        {
            o.Ranks.Clear();
            foreach (string folder in new[] { "DIR", "DIFF" })
            {
                var rank = new GoRank { Name = $"{folder} - P 8", NumberOfLogicalPipes = 2 };
                for (int n = 1; n <= 2; n++) rank.Pipes.Add(new GoPipe { PipeNumber = n, SamplePath = $@"{folder.ToLowerInvariant()}\{n}.wav" });
                o.Ranks.Add(rank);
            }
            var stop = o.Manuals[0].Stops[0];
            stop.NumberOfAccessiblePipes = 2;
            stop.RankRefs.Add(new GoStopRankRef { RankNumber = 2 });
        });

        var loaded = OrganLoader.Load(path, new Progress<LoadProgress>(_ => { }));

        Assert.Equal(4 + 1 + Engine.Sound.SyntheticStopAction.PipeCount, loaded.Sound.Pipes.Length);   // + Ripieno's own blower and drawstop noises
        Assert.Equal(-1, loaded.Sound.Pipes[0]!.PhysicalPipe);
        Assert.Equal(-1, loaded.Sound.Pipes[1]!.PhysicalPipe);
        Assert.Equal(0, loaded.Sound.Pipes[2]!.PhysicalPipe);
        Assert.Equal(1, loaded.Sound.Pipes[3]!.PhysicalPipe);
        // ...and each knows its microphone, for the per-microphone level
        Assert.Equal(["DIR", "DIFF"], loaded.Sound.Microphones);
        Assert.Equal(new[] { 0, 0, 1, 1 }.Concat(Enumerable.Repeat(-1, 1 + Engine.Sound.SyntheticStopAction.PipeCount)), loaded.Sound.Pipes.Select(p => p!.Microphone));   // the blower and the drawstop noises belong to no microphone
    }

    [Fact]
    public void A_wave_tremulant_and_its_windchest_reach_the_sound()
    {
        var path = WriteOrgan(o =>
        {
            o.Tremulants.Add(new GoTremulant { Name = "Trem", TremType = TremulantType.Wave });
            o.WindchestGroups[0].TremulantRefs.Add(1);
        });

        var loaded = OrganLoader.Load(path);

        Assert.True(loaded.Sound.Tremulants[0].IsWave);   // TremulantType=Wave survives write + read
        Assert.Equal([0], loaded.Sound.WindchestTremulants[0]);
    }

    [Fact]
    public void A_release_naming_the_attack_file_starts_at_its_cue_point()
    {
        // Veendam: LoadRelease=N and Release001 = the attack file; from 0 it replayed the whole attack after the key
        var path = WriteOrgan(o =>
        {
            var p1 = o.Ranks[0].Pipes[0];
            p1.LoadRelease = false;
            p1.Releases.Clear();
            p1.Releases.Add(new GoPipeRelease { SamplePath = @"samples\a.wav" });
        });

        var pipe = OrganLoader.Load(path).Sound.Pipes[0]!;

        Assert.Equal(12000, Assert.Single(pipe.Releases).Start);
    }

    [Fact]
    public void Relative_paths_resolve_against_the_organ_folder_with_either_slash()
    {
        string a = OrganLoader.Resolve(_dir, @"samples\a.wav");
        string b = OrganLoader.Resolve(_dir, "samples/a.wav");

        Assert.Equal(Path.Combine(_dir, "samples", "a.wav"), a);
        Assert.Equal(a, b);
    }
}
