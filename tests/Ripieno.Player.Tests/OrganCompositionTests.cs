using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Tests;

/// <summary>
/// «Composizioni» (28 Nov 2026): an organ of stops taken from the caches of other organs, with nothing copied. Two made-up
/// organs: A at A = 440 with a principal recorded by two microphones and a pedal stop, B at A = 415 and 10 dB softer, with
/// fewer keys. The composition must read every sample from the two caches, bring B onto A's pitch and level, keep the two
/// microphones as one stop and fill B's missing keys when asked.
/// </summary>
public sealed class OrganCompositionTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-composition-" + Guid.NewGuid().ToString("N"));
    private string Cache => Path.Combine(_dir, "cache");
    private string Work => Path.Combine(_dir, "work");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void A_composition_from_another_PC_finds_its_organs_by_name_and_replaces_nothing()
    {
        Directory.CreateDirectory(Cache);
        string here = Path.Combine(Cache, "Azzio" + WholeOrganPack.Extension), from = Path.Combine(_dir, "scaricata" + OrganComposition.Extension);
        File.WriteAllText(here, "x");
        var c = new OrganComposition { Name = "Demo" };
        c.Sources.Add(new CompositionSource { Id = "F01", OrganName = "Azzio", Cache = @"D:\Altrove\Azzio" + WholeOrganPack.Extension });
        c.Sources.Add(new CompositionSource { Id = "F02", OrganName = "Giubiasco", Cache = @"D:\Altrove\Giubiasco" + WholeOrganPack.Extension });
        c.Write(from);
        string taken = OrganComposition.TakeIn(from, Work, [here], out var missing);
        Assert.Equal(["Giubiasco"], missing);
        Assert.Equal(here, OrganComposition.Read(taken).Sources[0].Cache);
        Assert.Equal(@"D:\Altrove\Azzio" + WholeOrganPack.Extension, OrganComposition.Read(from).Sources[0].Cache);   // the user's file untouched
        Assert.Equal(taken, OrganComposition.TakeIn(from, Work, [here], out _));   // twice: not doubled
        c.PitchHz = 415;
        c.Write(from);
        Assert.NotEqual(taken, OrganComposition.TakeIn(from, Work, [here], out _));   // another of the same name: beside it
        Assert.Equal(440, OrganComposition.Read(taken).PitchHz);
        // Its organ imported later, the same composition chosen where it is: it finds it
        string later = Path.Combine(Cache, "Giubiasco" + WholeOrganPack.Extension);
        File.WriteAllText(later, "x");
        Assert.Equal(taken, OrganComposition.TakeIn(taken, Work, [here, later], out var none));
        Assert.Empty(none);
    }

    private static double Hz(int midi, double a) => a * Math.Pow(2, (midi - 69) / 12.0);

    /// <summary>A pipe as a real one is, with its first harmonics (a pure sine is the hardest case for a pitch measure): 3 s at 48 kHz.</summary>
    private static byte[] Pipe(double hz, double amplitude)
    {
        var s = new double[48000 * 3];
        for (int i = 0; i < s.Length; i++)
        {
            double t = i / 48000.0;
            s[i] = amplitude / 1.8 * (Math.Sin(2 * Math.PI * hz * t) + 0.5 * Math.Sin(4 * Math.PI * hz * t) + 0.3 * Math.Sin(6 * Math.PI * hz * t));
        }
        return TestWav.Build(s, 48000, 16, 1);
    }

    /// <summary>A rank of sines, one file per key, written under <paramref name="folder"/>\<paramref name="sub"/>.</summary>
    private static GoRank Rank(string folder, string sub, string name, int first, int count, double a, double amplitude, int harmonic = 8)
    {
        Directory.CreateDirectory(Path.Combine(folder, sub));
        var rank = new GoRank { Name = name, FirstMidiNoteNumber = first, NumberOfLogicalPipes = count, HarmonicNumber = harmonic };
        for (int i = 0; i < count; i++)
        {
            int midi = first + i;
            string file = Path.Combine(sub, $"{midi:000}.wav");
            File.WriteAllBytes(Path.Combine(folder, file), Pipe(Hz(midi, a) * harmonic / 8.0, amplitude));
            rank.Pipes.Add(new GoPipe { PipeNumber = i + 1, SamplePath = file });
        }
        return rank;
    }

    private static GoStop Stop(string name, params (int Rank, int Count)[] ranks)
    {
        var stop = new GoStop { Name = name, NumberOfAccessiblePipes = ranks.Max(r => r.Count) };
        foreach (var (r, count) in ranks) stop.RankRefs.Add(new GoStopRankRef { RankNumber = r, PipeCount = count });
        return stop;
    }

    /// <summary>Organ A: A = 440, pedal Subbasso (C1-B1), manual Principale 8 on two microphones (C2-B4) and a Flauto.</summary>
    private string OrganA()
    {
        string folder = Path.Combine(_dir, "A");
        var organ = new GoOrgan { ChurchName = "Organo A", HasPedals = true };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "W" });
        organ.Ranks.Add(Rank(folder, "PED", "Subbasso", 24, 12, 440, 0.3, harmonic: 16));
        organ.Ranks.Add(Rank(folder, "DIR", "DIR - Principale 8", 36, 36, 440, 0.4));
        organ.Ranks.Add(Rank(folder, "DIFF", "DIFF - Principale 8", 36, 36, 440, 0.2));
        organ.Ranks.Add(Rank(folder, "FL", "Flauto 8", 36, 36, 440, 0.2));
        var pedal = new GoManual { Name = "Pedale", NumberOfLogicalKeys = 12, NumberOfAccessibleKeys = 12, FirstAccessibleKeyMIDINoteNumber = 36 };
        pedal.Stops.Add(Stop("Subbasso 16", (1, 12)));
        var great = new GoManual { Name = "Hauptwerk", NumberOfLogicalKeys = 36, NumberOfAccessibleKeys = 36, FirstAccessibleKeyMIDINoteNumber = 36 };
        great.Stops.Add(Stop("Principale 8", (2, 36), (3, 36)));
        great.Stops.Add(Stop("Flauto 8", (4, 36)));
        organ.Manuals.Add(pedal);
        organ.Manuals.Add(great);
        return Write(organ, folder, "A");
    }

    /// <summary>Organ B: A = 415, 10 dB softer, a Principale 8 from C2 to F4 only (30 keys).</summary>
    private string OrganB()
    {
        string folder = Path.Combine(_dir, "B");
        var organ = new GoOrgan { ChurchName = "Organo B", HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "W" });
        organ.Ranks.Add(Rank(folder, "P", "Prestant 8", 36, 30, 415, 0.4 / Math.Sqrt(10)));
        var manual = new GoManual { Name = "Manuale", NumberOfLogicalKeys = 30, NumberOfAccessibleKeys = 30, FirstAccessibleKeyMIDINoteNumber = 36 };
        manual.Stops.Add(Stop("Prestant 8", (1, 30)));
        organ.Manuals.Add(manual);
        // A second manual that looks bigger only for its noises, with a soft 2' written as an 8' (Giubiasco, 22 Dec 2026): the
        // level of the organ must still be the Prestant 8's
        organ.Ranks.Add(Rank(folder, "P2", "Principale 2", 36, 30, 415 * 4, 0.01));
        var positive = new GoManual { Name = "Positivo", NumberOfLogicalKeys = 30, NumberOfAccessibleKeys = 30, FirstAccessibleKeyMIDINoteNumber = 36 };
        positive.Stops.Add(Stop("Principale 2", (2, 30)));
        for (int n = 1; n <= 3; n++) positive.Stops.Add(Stop($"Stop attack noise {n}", (2, 30)));
        organ.Manuals.Add(positive);
        return Write(organ, folder, "B");
    }

    private string Write(GoOrgan organ, string folder, string name)
    {
        string path = Path.Combine(folder, name + ".organ");
        new OdfWriter().Write(organ, path);
        // Its cache, made by a load as Ripieno makes it
        var loaded = OrganLoader.Load(path, compression: new SampleCompression(CompressionMode.Off) { CacheFolder = Cache, WholeOrganCache = true });
        Assert.True(loaded.PackWritten!.Result);
        using var pack = WholeOrganPack.Find(Cache, path, organ.ChurchName, out string cache);
        Assert.NotNull(pack);
        return cache;
    }

    private OrganComposition Compose(string a, string b, MissingNotes missing)
    {
        var c = new OrganComposition
        {
            Name = "Prova", Missing = missing,
            Sources = { new() { Id = "F01", Cache = a, OrganName = "Organo A" }, new() { Id = "F02", Cache = b, OrganName = "Organo B" } },
            Divisions =
            {
                new() { Name = "Pedale", Pedal = true, Keys = 12 },
                new() { Name = "Grand'Organo", Keys = 36, SwellBox = false },
                new() { Name = "Positivo", Keys = 36, Tremulant = true, SwellBox = true },
            },
            Stops =
            {
                new() { Source = "F01", SourceManual = 0, SourceStop = 0, SourceName = "Subbasso 16", FromPedal = true, Division = 0, Name = "Subbasso 16" },
                new() { Source = "F01", SourceManual = 1, SourceStop = 0, SourceName = "Principale 8", Division = 1, Name = "Principale 8" },
                new() { Source = "F02", SourceManual = 0, SourceStop = 0, SourceName = "Prestant 8", Division = 2, Name = "Prestant 8" },
            },
            Couplers = { new() { Name = "Unione II-I", On = 1, From = 2 }, new() { Name = "Unione I-Ped", On = 0, From = 1 } },
            Theme = "Classico",
        };
        return c;
    }

    /// <summary>Builds and measures the composition as the page does; returns its file.</summary>
    private (string Path, OrganComposition C, BuiltOrgan Built) MakeComposition(MissingNotes missing)
    {
        string a = OrganA(), b = OrganB();
        var c = Compose(a, b, missing);
        string path = Path.Combine(_dir, "Prova" + OrganComposition.Extension);
        c.Write(path);
        var sources = CompositionBuilder.OpenSources(c, Work);
        var built = CompositionBuilder.Build(c, sources);
        using (var pack = WholeOrganPack.TryOpen(path))
        {
            Assert.NotNull(pack);
            Assert.True(pack!.IsComposition);
            CompositionMeasurer.Measure(c, built, sources, pack);
        }
        c.PitchHz = c.SourceMeasures["F01"].PitchHz;
        c.Write(path);
        return (path, c, built);
    }

    [Fact]
    public void Every_source_is_measured_its_pitch_and_its_level()
    {
        var (_, c, built) = MakeComposition(MissingNotes.Silent);
        Assert.Empty(built.Problems);
        var a = c.SourceMeasures["F01"];
        var b = c.SourceMeasures["F02"];
        Assert.InRange(a.Cents, -2, 2);
        Assert.InRange(b.Cents, 1200 * Math.Log2(415 / 440.0) - 2, 1200 * Math.Log2(415 / 440.0) + 2);
        Assert.Equal("Principale 8", a.Reference);
        Assert.Equal("Prestant 8", b.Reference);
        // 10 dB in the samples, +3 dB for A's two microphones summed (B has one)
        Assert.InRange(a.ReferenceDb - b.ReferenceDb, 12, 14);
        // One microphone of the twin pair is measured, not both
        Assert.DoesNotContain(c.Measures.Keys, k => k.Contains("DIFF", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_composed_organ_loads_from_the_caches_on_one_pitch_and_one_level()
    {
        var (path, c, _) = MakeComposition(MissingNotes.Silent);
        string organ = CompositionBuilder.Unpack(path, Work);
        Assert.Equal(Path.GetFullPath(path), WholeOrganPack.PackageNextTo(organ));
        var loaded = OrganLoader.Load(organ, compression: new SampleCompression(CompressionMode.Off) { CacheFolder = Work });
        Assert.Empty(loaded.Odf.LoadWarnings.Where(w => w.Contains("manca", StringComparison.OrdinalIgnoreCase) || w.Contains("missing", StringComparison.OrdinalIgnoreCase)));
        var odf = new OdfReader().Read(organ);
        Assert.True(odf.HasPedals);
        Assert.Equal(3, odf.Manuals.Count);
        Assert.Equal(["Subbasso 16"], odf.Manuals[0].Stops.Select(s => s.Name));
        Assert.Equal(["Principale 8"], odf.Manuals[1].Stops.Select(s => s.Name));
        Assert.Equal(["Prestant 8"], odf.Manuals[2].Stops.Select(s => s.Name));
        Assert.Single(odf.Tremulants);
        Assert.Single(odf.Enclosures);
        Assert.Equal(2, odf.Manuals.Sum(m => m.Couplers.Count));

        // B brought up to A = 440 (about +101 cents on every pipe) and to A's level (+5 / -5 around their mean)
        var prestant = odf.Ranks.Single(r => r.Name.Contains("Organo B"));
        var principal = odf.Ranks.First(r => r.Name.Contains("Principale 8") && r.Name.Contains("Vicino"));
        foreach (var pipe in prestant.Pipes.Where(p => !p.IsDummy))
            Assert.InRange(prestant.PitchTuning + pipe.PitchTuning, 99, 104);
        Assert.InRange(prestant.Gain - principal.Gain, 12, 14);

        // The two microphones of A's principal are still one stop of two microphones, named as the composition names them
        var groups = PerspectiveFinder.Find(odf, new OrganRanks(odf));
        var group = Assert.Single(groups);
        Assert.Equal(["Vicino", "Medio"], group.Members.Select(m => m.Label));

        // Every sample of the stops is read from the caches: none is missing
        var sound = loaded.Sound;
        Assert.NotNull(sound);
        Assert.Equal(12 + 36 + 36 + 30, loaded.Odf.Ranks.Sum(r => r.Pipes.Count(p => !p.IsDummy)));
    }

    /// <summary>17 Dec 2026: the Fourier cache of a composition: every pipe read from the two sources' caches, at their full tuning.</summary>
    [Fact]
    public void A_stop_recorded_with_its_tremulant_too_is_taken_from_the_straight_ranks()
    {
        GoOrgan Organ()
        {
            var organ = new GoOrgan { ChurchName = "T", HasPedals = false };
            foreach (string name in new[] { "Ottava 4' (close)", "Ottava 4' (close, tremmed)", "Ottava 4' (rear)", "Ottava 4' (rear, tremmed)", "Solo (tremmed)" })
            {
                var rank = new GoRank { Name = name, FirstMidiNoteNumber = 36, NumberOfLogicalPipes = 1 };
                rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = name + ".wav" });
                organ.Ranks.Add(rank);
            }
            var manual = new GoManual { Name = "GO", NumberOfLogicalKeys = 1, NumberOfAccessibleKeys = 1, FirstAccessibleKeyMIDINoteNumber = 36 };
            manual.Stops.Add(Stop("Ottava 4", (1, 1), (2, 1), (3, 1), (4, 1)));
            manual.Stops.Add(Stop("Solo", (5, 1)));
            organ.Manuals.Add(manual);
            return organ;
        }
        var source = SourceOrgan.Of("F01", Organ(), _dir);
        var stops = source.Odf.Manuals[0].Stops;
        Assert.Equal([1, 3], stops[0].RankRefs.Select(r => r.RankNumber));
        Assert.Equal([5], stops[1].RankRefs.Select(r => r.RankNumber));   // nothing else to play: kept
    }

    [Fact]
    public void A_twin_playing_another_recording_of_the_key_is_tuned_on_its_own()
    {
        GoRank Of(string name, float tuning)
        {
            var rank = new GoRank { Name = name, FirstMidiNoteNumber = 60, NumberOfLogicalPipes = 3 };
            for (int i = 0; i < 3; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i + 1, SamplePath = $"{name}{i}", PitchTuning = i == 1 ? tuning : -5 });
            return rank;
        }
        // The close microphone plays the D# two semitones down for the C#; the rear one has the C# itself
        var close = new BuiltRank { Rank = Of("close", -205), Source = "F01" };
        var rear = new BuiltRank { Rank = Of("rear", -5), Source = "F01", Measured = close };
        var built = new BuiltOrgan { Odf = new GoOrgan() };
        built.Ranks.Add(close);
        built.Ranks.Add(rear);
        var c = new OrganComposition { PitchHz = 440, EqualTemperament = true };
        c.SourceMeasures["F01"] = new(0, double.NaN, "");
        double[] keys = [60, 63, 62];
        for (int i = 0; i < 3; i++) c.Measures[$"close{i}"] = new(Hz(0, 440) * Math.Pow(2, (keys[i] + 0.05) / 12.0), -20);
        CompositionBuilder.Align(c, built);
        Assert.Equal(-205, close.Rank.Pipes[1].PitchTuning, 0.5);
        Assert.Equal(-5, rear.Rank.Pipes[1].PitchTuning, 0.5);
    }

    [Fact]
    public void A_composition_becomes_a_Fourier_organ_of_its_own()
    {
        var (path, _, _) = MakeComposition(MissingNotes.Silent);
        var made = FourierCache.Make(path, CacheKind.FourierFaithful, Path.Combine(_dir, "fourier"), null, CancellationToken.None);
        Assert.Equal((12 + 36 + 36 + 30, 0), (made.Live, made.Kept));
        var odf = new OdfReader().Read(made.Organ);
        Assert.Equal("Prova (Fourier fedele)", odf.ChurchName);
        Assert.All(odf.Ranks.SelectMany(r => r.Pipes).Where(p => !p.IsDummy), p => Assert.True(LiveStops.IsLive(p.SamplePath), p.SamplePath));
        // The two microphones are still one stop of two microphones
        Assert.Equal(["Vicino", "Medio"], Assert.Single(PerspectiveFinder.Find(odf, new OrganRanks(odf))).Members.Select(m => m.Label));
    }

    [Fact]
    public void A_source_with_no_reference_level_is_saved_and_read_back()
    {
        var c = new OrganComposition { Name = "Solo pedale" };
        c.SourceMeasures["F01"] = new SourceMeasure(0, double.NaN, "");
        string path = Path.Combine(_dir, "Solo pedale" + OrganComposition.Extension);
        c.Write(path);
        Assert.True(double.IsNaN(OrganComposition.Read(path).SourceMeasures["F01"].ReferenceDb));
    }

    /// <summary>30 Dec 2026, user at the office: the caches there were consoles only, and the composition of their stops could not be made.</summary>
    [Fact]
    public void Stops_whose_recordings_are_not_in_the_cache_are_known()
    {
        var (_, c, _) = MakeComposition(MissingNotes.Silent);
        var whole = SourceOrgan.Open("F01", c.Sources[0].Cache, Work);
        Assert.All(whole.Odf.Manuals.SelectMany(m => m.Stops), s => Assert.True(whole.HasSound(s), s.Name));
        // The same organ as a console only: its .organ in a cache that holds no sample
        string organ = Path.Combine(whole.BaseDir, WholeOrganPack.TryOpen(c.Sources[0].Cache) is { } p ? Name(p) : "");
        string console = Path.Combine(_dir, "Console" + WholeOrganPack.Extension);
        using (var b = WholeOrganPack.Builder.Open(console))
        {
            string key = Path.GetFileName(organ);
            b.AddAttachment(key, File.ReadAllBytes(organ), DateTime.UtcNow.Ticks);
            (b.OrganName, b.OrganFile) = ("Console", key);
            b.Commit();
        }
        var mute = SourceOrgan.Open("F02", console, Work);
        Assert.All(mute.Odf.Manuals.SelectMany(m => m.Stops), s => Assert.False(mute.HasSound(s), s.Name));

        // Every stop on one and the same recording: a console tried with a placeholder
        string folder = Path.Combine(_dir, "Finto");
        var fake = new GoOrgan { ChurchName = "Finto" };
        fake.WindchestGroups.Add(new GoWindchestGroup { Name = "W" });
        fake.Ranks.Add(Rank(folder, "X", "Uno", 36, 1, 440, 0.3));
        fake.Ranks.Add(Rank(folder, "X", "Due", 36, 1, 440, 0.3));
        var keys = new GoManual { Name = "I", NumberOfLogicalKeys = 36, NumberOfAccessibleKeys = 36, FirstAccessibleKeyMIDINoteNumber = 36 };
        keys.Stops.Add(Stop("Uno", (1, 1)));
        keys.Stops.Add(Stop("Due", (2, 1)));
        fake.Manuals.Add(keys);
        var tried = SourceOrgan.Open("F03", Write(fake, folder, "Finto"), Work);
        Assert.All(tried.Odf.Manuals[0].Stops, s => Assert.False(tried.HasSound(s), s.Name));

        // A rank that borrows its pipes sounds when the one it takes them from does
        string lending = Path.Combine(_dir, "Presta");
        var lender = new GoOrgan { ChurchName = "Presta" };
        lender.WindchestGroups.Add(new GoWindchestGroup { Name = "W" });
        lender.Ranks.Add(Rank(lending, "V", "Vero", 36, 2, 440, 0.3));
        lender.Ranks.Add(new GoRank { Name = "Muto", FirstMidiNoteNumber = 36, NumberOfLogicalPipes = 1, HarmonicNumber = 8, Pipes = { new GoPipe { PipeNumber = 1, SamplePath = "DUMMY" } } });
        foreach (string at in new[] { "REF:001:001:001", "REF:001:002:001" })
            lender.Ranks.Add(new GoRank { Name = at, FirstMidiNoteNumber = 36, NumberOfLogicalPipes = 1, HarmonicNumber = 8, Pipes = { new GoPipe { PipeNumber = 1, SamplePath = at } } });
        var one = new GoManual { Name = "I", NumberOfLogicalKeys = 36, NumberOfAccessibleKeys = 36, FirstAccessibleKeyMIDINoteNumber = 36 };
        one.Stops.Add(Stop("Vero", (1, 2)));
        one.Stops.Add(Stop("Muto", (2, 1)));
        one.Stops.Add(Stop("Dal vero", (3, 1)));
        one.Stops.Add(Stop("Dal muto", (4, 1)));
        lender.Manuals.Add(one);
        var lent = SourceOrgan.Open("F04", Write(lender, lending, "Presta"), Work);
        string how = string.Join(", ", lent.Odf.Manuals[0].Stops.Select(s => $"{s.Name}={lent.HasSound(s)}"));
        Assert.Equal("Vero=True, Muto=False, Dal vero=True, Dal muto=False", how);

        static string Name(WholeOrganPack pack) { using (pack) return pack.OrganFile!; }
    }

    [Fact]
    public void The_Fourier_of_a_composition_is_named_after_it_beside_its_first_organ()
    {
        var (path, c, _) = MakeComposition(MissingNotes.Silent);
        string folder = Path.GetDirectoryName(c.Sources[0].Cache)!;
        Assert.Equal(Path.Combine(folder, "Prova (Fourier fedele)" + WholeOrganPack.Extension), FourierCache.PathFor(path, CacheKind.FourierFaithful));
        // Renamed, its file keeps the first name: the phone shows the file's, so that is made from the new one
        c.Name = "Piccolo: telefono";
        c.Write(path);
        string renamed = FourierCache.PathFor(path, CacheKind.FourierFaithful);
        Assert.StartsWith("Piccolo", Path.GetFileName(renamed));
        Assert.DoesNotContain(':', Path.GetFileName(renamed));
        // An organ's own Fourier stays beside its samples
        Assert.Equal(OrganVariants.PathOf(c.Sources[0].Cache, CacheKind.FourierFaithful), FourierCache.PathFor(c.Sources[0].Cache, CacheKind.FourierFaithful));
    }

    [Fact]
    public void A_composition_named_as_an_organ_would_take_the_place_of_its_Fourier()
    {
        var (path, c, _) = MakeComposition(MissingNotes.Silent);
        string elsewhere = Path.Combine(_dir, "altri organi");
        Directory.CreateDirectory(elsewhere);
        Assert.Null(FourierCache.NameTaken(path, [elsewhere]));
        string organ = Path.Combine(elsewhere, "Prova" + WholeOrganPack.Extension);
        File.WriteAllBytes(organ, [1]);
        Assert.Equal(organ, FourierCache.NameTaken(path, [elsewhere]));
        c.Name = Path.GetFileNameWithoutExtension(c.Sources[0].Cache);
        c.Write(path);
        Assert.Equal(c.Sources[0].Cache, FourierCache.NameTaken(path, []));
    }

    [Fact]
    public void Missing_keys_are_silent_or_taken_from_the_nearest_pipe_transposed()
    {
        var (path, c, _) = MakeComposition(MissingNotes.Silent);
        var silent = new OdfReader().Read(CompositionBuilder.Unpack(path, Work));
        var prestant = silent.Ranks.Single(r => r.Name.Contains("Organo B"));
        Assert.Equal(6, prestant.Pipes.Count(p => p.IsDummy));   // keys 31-36 of the Positivo

        c.Missing = MissingNotes.Transposed;
        c.Write(path);
        var filled = new OdfReader().Read(CompositionBuilder.Unpack(path, Work));
        prestant = filled.Ranks.Single(r => r.Name.Contains("Organo B"));
        Assert.DoesNotContain(prestant.Pipes, p => p.IsDummy);
        // Key 31 plays key 30's pipe a semitone up, on top of its alignment
        float last = prestant.Pipes[29].PitchTuning, next = prestant.Pipes[30].PitchTuning;
        Assert.Equal(prestant.Pipes[29].SamplePath, prestant.Pipes[30].SamplePath);
        Assert.InRange(next - last, 99.5, 100.5);
    }

    [Fact]
    public void A_missing_cache_is_said_by_name()
    {
        var (path, c, _) = MakeComposition(MissingNotes.Silent);
        File.Delete(c.Sources[1].Cache);
        var error = Assert.Throws<InvalidDataException>(() => CompositionBuilder.Unpack(path, Work));
        Assert.Contains("Organo B", error.Message);
    }

    [Fact]
    public void Keys_survive_parent_folders_and_drives()
    {
        string key = Path.Combine("..", "OrganInstallationPackages", "000123", "a.wav");
        string composed = WholeOrganPack.CompositionKey("F03", key);
        Assert.DoesNotContain("..", composed);
        Assert.StartsWith("F03" + Path.DirectorySeparatorChar, composed);
        // The loader resolves it under the composed organ's folder without folding anything away
        string baseDir = Path.Combine(_dir, "x");
        Assert.Equal(composed, WholeOrganPack.KeyFor(baseDir, Path.GetFullPath(Path.Combine(baseDir, composed))));
    }

    /// <summary>22 Dec 2026: the card's picture and the column of the chosen organ open a new composition together.</summary>
    [Fact]
    public void A_composition_never_opened_is_written_by_many_at_once()
    {
        var (path, _, _) = MakeComposition(MissingNotes.Silent);
        for (int round = 0; round < 10; round++)
        {
            string work = Path.Combine(Work, "insieme" + round);
            var opened = WholeOrganPackTests.AllAtOnce(8, () => new OdfReader().Read(CompositionBuilder.Unpack(path, work)).Manuals.Count);
            Assert.Single(opened.Distinct());
        }
    }

    /// <summary>19 Dec 2026: the working .organ (the key of the organ's settings) stays where it was when the composition is renamed.</summary>
    [Fact]
    public void A_renamed_composition_keeps_its_working_organ_and_one_name_never_shares_it()
    {
        var (path, c, _) = MakeComposition(MissingNotes.Silent);
        string first = CompositionBuilder.Unpack(path, Work);
        Assert.Equal(first, CompositionBuilder.OrganPathOf(path, c, Work));

        // opened again: the work name is pinned, then the name changes
        c.WorkName ??= c.Name;
        c.Name = "Rinominata: nuova";
        c.Write(path);
        Assert.Equal(first, CompositionBuilder.Unpack(path, Work));
        Assert.Equal("Rinominata: nuova", new OdfReader().Read(first).ChurchName);

        // another composition with the same name, in another file, has its own working organ
        string other = Path.Combine(Path.GetDirectoryName(path)!, "altra" + OrganComposition.Extension);
        Assert.NotEqual(first, CompositionBuilder.OrganPathOf(other, c, Work));
    }
}
