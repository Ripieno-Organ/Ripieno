using Ripieno.Core.Synthesis;
using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player.Tests;

/// <summary>
/// A stop's copy written for playing live and for shipping (23 Nov 2026): the faithful writing gives the same numbers
/// back, the reduced one stays within what it promises, and Ripieno loads the stop from it alone.
/// </summary>
public sealed class CompactCopyTests : IDisposable
{
    private const int Rate = 48000;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ripieno-compatto-" + Guid.NewGuid().ToString("N"));

    public CompactCopyTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>A made-up pipe with everything a measured one has: uneven attack, phases that settle, a release that dies away, a breath.</summary>
    private static PipeCopy Pipe(int note, int harmonics = 12)
    {
        var rnd = new Random(note);
        double[] Amp() => Enumerable.Range(0, harmonics).Select(k => 0.3 / ((k + 1) * (k + 1)) * (0.8 + 0.4 * rnd.NextDouble())).ToArray();
        ChannelCopy Side() => new()
        {
            Amp = Amp(),
            Phase = Enumerable.Range(0, harmonics).Select(_ => rnd.NextDouble() * 6 - 3).ToArray(),
            AmpSway = Enumerable.Range(0, harmonics).Select(_ => Enumerable.Range(0, 8).Select(_ => 0.02 * rnd.NextDouble()).ToArray()).ToArray(),
            PhaseSway = Enumerable.Range(0, harmonics).Select(_ => Enumerable.Range(0, 8).Select(_ => 0.05 * rnd.NextDouble()).ToArray()).ToArray(),
            Breath = Enumerable.Range(0, 120).Select(_ => 1e-9 * rnd.NextDouble()).ToArray(),
            AttackAmp = Enumerable.Range(0, harmonics).Select(k => Enumerable.Range(0, CopyLayout.AttackHops)
                .Select(h => (1 - Math.Exp(-h / (10.0 + 3 * k))) * (1 + 0.05 * (rnd.NextDouble() - 0.5))).ToArray()).ToArray(),
            AttackPhase = Enumerable.Range(0, harmonics).Select(k => Enumerable.Range(0, CopyLayout.AttackHops)
                .Select(h => 2 * Math.Exp(-h / 30.0) * Math.Sin(h / 7.0 + k) + 0.01 * (rnd.NextDouble() - 0.5)).ToArray()).ToArray(),
            AttackBreath = Enumerable.Range(0, 20).Select(_ => new double[31]).ToArray(),
            ReleaseAmp = Enumerable.Range(0, harmonics).Select(k => Enumerable.Range(0, 200)
                .Select(h => 0.7 * Math.Exp(-h / (15.0 + k)) * (1 + 0.1 * (rnd.NextDouble() - 0.5))).ToArray()).ToArray(),
            ReleaseBreath = Enumerable.Range(0, 20).Select(_ => new double[31]).ToArray(),
        };
        return new PipeCopy
        {
            Note = note, F0 = 440 * Math.Pow(2, (note - 69) / 12.0), Cents = 1.5, ReleaseWindow = 4096,
            PitchSway = Enumerable.Range(0, 8).Select(_ => 0.01 * rnd.NextDouble()).ToArray(),
            ReleasePitch = Enumerable.Range(0, 200).Select(h => -0.002 * h).ToArray(),
            AmpTogether = Enumerable.Range(0, harmonics).Select(_ => rnd.NextDouble() * 2 - 1).ToArray(),
            PhaseTogether = Enumerable.Range(0, harmonics).Select(_ => rnd.NextDouble() * 2 - 1).ToArray(),
            Channels = [Side(), Side()],
        };
    }

    private static RankCopy Rank(params int[] notes) => new() { Source = "prova", Rate = Rate, Pipes = notes.Select(n => Pipe(n)).ToList() };

    [Fact]
    public void The_memory_of_a_table_is_told_as_the_engine_takes_it()
    {
        var rank = Rank(40, 64);
        string file = Path.Combine(_folder, CompactCopy.FileName);
        CompactCopy.Write(file, rank, CompactOptions.Faithful);
        var read = CompactCopy.Read(file);
        Assert.Equal(0, read.TableBytes(41));
        foreach (int note in new[] { 40, 64 })
        {
            // The table the engine is given: what the loading settings page counts for a live pipe is its size
            int made = LiveTable.Make(read.Pipe(note)!, note, Rate, seed: 1, floorDb: LiveStops.FloorDb).Length;
            Assert.InRange(read.TableBytes(note), made * 0.95, made * 1.05);
        }
    }

    [Fact]
    public void Pipes_packed_one_by_one_make_the_same_file()
    {
        var rank = Rank(48, 60, 72);
        string whole = Path.Combine(_folder, "insieme"), apart = Path.Combine(_folder, "una-a-una");
        CompactCopy.Write(whole, rank, CompactOptions.Faithful);
        CompactCopy.Write(apart, rank.Source, rank.Rate, rank.Pipes.Select(p => CompactCopy.Pack(p, rank.Rate, CompactOptions.Faithful)).ToList());
        Assert.Equal(File.ReadAllBytes(whole), File.ReadAllBytes(apart));
    }

    [Fact]
    public void The_faithful_writing_gives_the_copy_back()
    {
        var rank = Rank(48, 60, 72);
        string file = Path.Combine(_folder, CompactCopy.FileName);
        CompactCopy.Write(file, rank, CompactOptions.Faithful);
        var read = CompactCopy.Read(file);
        Assert.Equal(Rate, read.Rate);
        Assert.Equal([48, 60, 72], read.Notes.Order());
        Assert.Null(read.Pipe(61));
        foreach (var copy in rank.Pipes)
        {
            var made = read.Pipe(copy.Note)!;
            Assert.Equal(copy.ReleaseWindow, made.ReleaseWindow);
            Assert.Equal(copy.F0, made.F0);
            for (int side = 0; side < 2; side++)
            {
                Assert.Equal(copy.Channels[side].Amp.Select(v => (float)v), made.Channels[side].Amp.Select(v => (float)v));
                Assert.Equal(copy.Channels[side].Phase.Select(v => (float)v), made.Channels[side].Phase.Select(v => (float)v));
                Assert.Equal(copy.Channels[side].AttackAmp[0].Length, made.Channels[side].AttackAmp[0].Length);
                Assert.Equal(copy.Channels[side].ReleaseAmp[3].Length, made.Channels[side].ReleaseAmp[3].Length);
                Assert.Empty(made.Channels[side].Breath);   // the live sound has no breath
            }
            Assert.InRange(made.ReleasePitch[100] - copy.ReleasePitch[100], -1e-4, 1e-4);
            Assert.True(CompactCopy.Error(copy, made, Rate).WorstDb < -84,$"errore {CompactCopy.Error(copy, made, Rate).WorstDb:0} dB");
            // And the table made of it is the size of the one made of the copy: nothing the generator reads is missing
            // (a release row may keep a harmonic more or less where the written curve passes the threshold a hop apart)
            int ofCopy = LiveTable.Make(copy, copy.Note, Rate, 7, floorDb: LiveStops.FloorDb).Length;
            Assert.InRange(LiveTable.Make(made, made.Note, Rate, 7, floorDb: LiveStops.FloorDb).Length, ofCopy * 0.99, ofCopy * 1.01);
        }
    }

    [Fact]
    public void The_reduced_writing_is_smaller_and_every_pipe_is_within_its_precision()
    {
        var rank = Rank(48, 49, 50, 51, 52, 53);
        string faithful = Path.Combine(_folder, "fedele"), reduced = Path.Combine(_folder, "ridotto");
        CompactCopy.Write(faithful, rank, CompactOptions.Faithful);
        CompactCopy.Write(reduced, rank, CompactOptions.Reduced);
        Assert.True(new FileInfo(reduced).Length < new FileInfo(faithful).Length / 2, $"{new FileInfo(reduced).Length} contro {new FileInfo(faithful).Length}");
        var read = CompactCopy.Read(reduced);
        // Every pipe its own attack and release (23 Nov 2026: shared ones were the error heard at home): the allowed
        // error times the tolerance, for all of them
        foreach (var copy in rank.Pipes)
        {
            double worst = CompactCopy.Error(copy, read.Pipe(copy.Note)!, Rate).WorstDb;
            Assert.True(worst < -CompactOptions.Reduced.PrecisionDb + 9, $"nota {copy.Note}: errore {worst:0} dB");
        }
    }

    [Fact]
    public void Shapes_can_be_shared_by_neighbours_when_asked()
    {
        var rank = Rank(48, 49, 50, 51, 52, 53);
        string reduced = Path.Combine(_folder, "in-comune");
        CompactCopy.Write(reduced, rank, new CompactOptions(60, 1, 3));
        var read = CompactCopy.Read(reduced);
        // 49 and 52 are the middle pipes of the two groups of three: their own shapes, the neighbours take them
        double worst = CompactCopy.Error(rank.Pipes[1], read.Pipe(49)!, Rate).WorstDb;
        Assert.True(worst < -54, $"errore {worst:0} dB");
        Assert.Equal(read.Pipe(49)!.Channels[0].AttackAmp[2], read.Pipe(48)!.Channels[0].AttackAmp[2]);
        Assert.Equal(read.Pipe(52)!.Channels[1].ReleaseAmp[0], read.Pipe(53)!.Channels[1].ReleaseAmp[0]);
        // The steady sound stays each pipe's own
        Assert.Equal((float)rank.Pipes[0].Channels[0].Amp[1], (float)read.Pipe(48)!.Channels[0].Amp[1]);
        Assert.NotEqual(read.Pipe(49)!.Channels[0].Amp[1], read.Pipe(48)!.Channels[0].Amp[1]);
    }

    [Fact]
    public void Two_pipes_of_one_note_are_both_kept_and_played_each_from_its_own_numbers()
    {
        // A rank that breaks back: the key an octave above sounds note 60 again, from another pipe
        var rank = Rank(59, 60, 61);
        var second = Pipe(60);
        foreach (var ch in second.Channels) ch.Amp = ch.Amp.Select(a => a * 0.5).ToArray();
        rank.Pipes.Add(second);
        Assert.Equal([0, 0, 0, 1], CompactCopy.Again(rank.Pipes));
        string stop = Path.Combine(_folder, "Ottava 4");
        Directory.CreateDirectory(stop);
        string file = Path.Combine(_folder, CompactCopy.FileName);
        CompactCopy.Write(file, rank, CompactOptions.Faithful);
        var read = CompactCopy.Read(file);
        Assert.Equal([59, 60, 61], read.Notes.Order());
        Assert.Equal((float)rank.Pipes[1].Channels[0].Amp[0], (float)read.Pipe(60)!.Channels[0].Amp[0]);
        Assert.Equal((float)second.Channels[0].Amp[0], (float)read.Pipe(60, 1)!.Channels[0].Amp[0]);
        Assert.Null(read.Pipe(60, 2));
        Assert.True(CompactCopy.Error(second, read.Pipe(60, 1)!, Rate).WorstDb < -84);

        Assert.Equal("060-2", CompactCopy.PipeName(60, 1));
        Assert.True(CompactCopy.TryPipeName("060-2", out int note, out int again) && note == 60 && again == 1);
        Assert.True(CompactCopy.TryPipeName("060", out note, out again) && note == 60 && again == 0);
        Assert.False(CompactCopy.TryPipeName("060-rilascio", out _, out _));
        var problems = new List<string>();
        var reader = new LiveStops.Reader();
        Assert.NotNull(reader.Table(Path.Combine(stop, "060-2.vivo"), problems));
        Assert.Empty(problems);
        Assert.Null(reader.Table(Path.Combine(stop, "061-2.vivo"), problems));
    }

    [Fact]
    public void Harmonics_nobody_can_hear_are_neither_written_nor_played()
    {
        var pipe = Pipe(48, harmonics: 40);
        foreach (var ch in pipe.Channels)
            for (int k = 8; k < 40; k++) ch.Amp[k] = 1e-6;   // 110 dB under the first
        // One of them speaks in the attack only (the chiff), on one side: it is heard, and so are all those below it
        pipe.Channels[1].AttackAmp[11] = pipe.Channels[1].AttackAmp[11].Select(v => v * 3000).ToArray();
        Assert.Equal(40, CompactCopy.Under19k(pipe, Rate));
        Assert.Equal(12, CompactCopy.Harmonics(pipe, Rate));

        var whole = Pipe(48, harmonics: 40);
        Assert.Equal(40, CompactCopy.Harmonics(whole, Rate));
        byte[] cut = LiveTable.Make(pipe, 48, Rate, 7, floorDb: LiveStops.FloorDb), full = LiveTable.Make(whole, 48, Rate, 7, floorDb: LiveStops.FloorDb);
        Assert.Equal(12, new Ripieno.Player.Engine.Sound.SynthTable(cut).Harmonics);
        Assert.Equal(40, new Ripieno.Player.Engine.Sound.SynthTable(full).Harmonics);
        // The table checked against the WAV sample by sample keeps them all
        Assert.True(LiveTable.Make(pipe, 48, Rate, 7).Length > cut.Length * 2);
    }

    [Fact]
    public void The_release_rows_of_a_table_keep_only_the_harmonics_still_heard()
    {
        var pipe = Pipe(48, harmonics: 40);
        int[] rows = LiveTable.ReleaseRows(pipe, 40, Rate);
        Assert.Equal(200, rows.Length);
        // Whole while the harmonics land on their curves, then shorter and shorter as the release dies
        Assert.All(rows.Take(3), n => Assert.Equal(40, n));
        Assert.True(rows[^1] < 10, $"{rows[^1]}");
        Assert.True(rows.Sum() < 200 * 40 * 0.7, $"{rows.Sum()}");
        // A harmonic that speaks up in the attack keeps its tail longer: a note let go in the chiff still has it
        var chiff = Pipe(48, harmonics: 40);
        foreach (var ch in chiff.Channels) ch.AttackAmp[30] = ch.AttackAmp[30].Select(v => v * 5).ToArray();
        int[] longer = LiveTable.ReleaseRows(chiff, 40, Rate);
        Assert.True(longer.Sum() > rows.Sum());
        Assert.All(rows.Zip(longer), p => Assert.True(p.Second >= p.First));

        byte[] table = LiveTable.Make(pipe, 48, Rate, 7, floorDb: LiveStops.FloorDb);
        Assert.Equal(40, new Ripieno.Player.Engine.Sound.SynthTable(table).Harmonics);
        // The table checked against the WAV keeps every row whole: 2 sides, 40 harmonics, 4 bytes a number
        byte[] whole = LiveTable.Make(pipe, 48, Rate, 7);
        Assert.True(whole.Length - table.Length >= (200 * 40 - rows.Sum()) * 2 * 4);
    }

    [Fact]
    public void A_curve_that_is_a_straight_line_costs_two_points()
    {
        var rank = Rank(60);
        foreach (var ch in rank.Pipes[0].Channels)
        {
            ch.AttackAmp = ch.AttackAmp.Select(c => c.Select(_ => 1.0).ToArray()).ToArray();
            ch.AttackPhase = ch.AttackPhase.Select(c => new double[c.Length]).ToArray();
            ch.ReleaseAmp = ch.ReleaseAmp.Select(c => c.Select((_, h) => Math.Exp(-h / 20.0)).ToArray()).ToArray();
        }
        string file = Path.Combine(_folder, "liscio");
        CompactCopy.Write(file, rank, CompactOptions.Reduced);
        Assert.True(new FileInfo(file).Length < 3000, $"{new FileInfo(file).Length} byte");
        Assert.True(CompactCopy.Error(rank.Pipes[0], CompactCopy.Read(file).Pipe(60)!, Rate).WorstDb < -54);
    }

    [Fact]
    public void Ripieno_plays_a_live_stop_from_the_compact_file_alone()
    {
        string stop = Path.Combine(_folder, "Principale 8");
        Directory.CreateDirectory(stop);
        CompactCopy.Write(Path.Combine(_folder, CompactCopy.FileName), Rank(60, 62), CompactOptions.Reduced);
        string organ = Path.Combine(_folder, "prova.organ");
        File.WriteAllText(organ, "[Organ]\nChurchName=Prova\n[Rank001]\nPipe001=Principale 8\\060.vivo\n");
        string pipe = Path.Combine(stop, "060.vivo");
        Assert.Equal(CompactCopy.FileName, Path.GetFileName(LiveStops.CopyOf(pipe)));
        Assert.Equal(CompactCopy.FileName, Path.GetFileName(Assert.Single(LiveStops.CopyFiles(organ))));

        var problems = new List<string>();
        var reader = new LiveStops.Reader();
        reader.Prepare([pipe, Path.Combine(stop, "062.vivo")], problems);
        var table = reader.Table(pipe, problems);
        Assert.Empty(problems);
        Assert.NotNull(table);
        Assert.Equal(2, table!.Channels);
        Assert.Equal(Rate, table.Rate);
        Assert.Null(reader.Table(Path.Combine(stop, "064.vivo"), problems));
        Assert.Single(problems);
    }

    [Fact]
    public void The_importer_takes_the_compact_file_even_when_the_organ_is_not_on_disk_yet()
    {
        // 23 Nov 2026: the importer asks with the path of the organ in its stage (a folder that does not exist, the files are
        // still in the source); CopyOf could not see the compact file there and only the JSON name was taken = organ silent
        string stage = Path.Combine(_folder, "stage-" + Guid.NewGuid().ToString("N"));
        string organText = "[Organ]\nChurchName=Prova\n[Rank001]\nPipe001=Principale 8\\060.vivo\nPipe002=Principale 8\\062.vivo\n";
        string staged = Path.Combine(stage, "prova.organ");
        Assert.False(Directory.Exists(stage));
        var stagedFiles = WithOrganText(staged, organText, () => LiveStops.CopyFiles(staged));
        Assert.Contains(stagedFiles, f => Path.GetFileName(f) == CompactCopy.FileName && Path.GetDirectoryName(f) == stage);
        Assert.Contains(stagedFiles, f => Path.GetFileName(f) == LiveStops.CopyFile);
        Assert.Equal(2, stagedFiles.Count);   // one stop: each name once

        // The same organ on disk with its compact file: only the file that is there
        Directory.CreateDirectory(Path.Combine(_folder, "Principale 8"));
        CompactCopy.Write(Path.Combine(_folder, CompactCopy.FileName), Rank(60, 62), CompactOptions.Reduced);
        string organ = Path.Combine(_folder, "prova.organ");
        File.WriteAllText(organ, organText);
        Assert.Equal(Path.Combine(_folder, CompactCopy.FileName), Assert.Single(LiveStops.CopyFiles(organ)));
    }

    /// <summary>The .organ served from a mounted stage in memory (OrganFiles), as the importer does: nothing written on disk.</summary>
    private static T WithOrganText<T>(string organPath, string text, Func<T> read)
    {
        using var mount = Ripieno.Core.Io.OrganFiles.Mount(Path.GetDirectoryName(organPath)!, new OneFile(Path.GetFileName(organPath), System.Text.Encoding.UTF8.GetBytes(text)));
        return read();
    }

    private sealed class OneFile(string name, byte[] bytes) : Ripieno.Core.Io.IVirtualFiles
    {
        public bool Exists(string relative) => string.Equals(relative, name, StringComparison.OrdinalIgnoreCase);
        public Stream? OpenRead(string relative) => Exists(relative) ? new MemoryStream(bytes, writable: false) : null;
    }
}
