using System.Globalization;
using System.Text.RegularExpressions;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Engine.Loading.Composition;

/// <summary>A source organ as the composition reads it: its .organ (unpacked from its cache) and where its keys start.</summary>
public sealed class SourceOrgan
{
    public required string Id { get; init; }
    public required GoOrgan Odf { get; init; }
    public required string BaseDir { get; init; }
    public required OrganRanks Ranks { get; init; }

    /// <summary>Rank (0-based, as <see cref="OrganRanks"/>) -> the microphone it is in the composition («Vicino», «Lontano»...), for ranks recorded by several.</summary>
    public required IReadOnlyDictionary<int, string> Microphone { get; init; }

    /// <summary>Rank -> the rank of its group that is measured (the closest microphone); the others take its pitch.</summary>
    public required IReadOnlyDictionary<int, int> MeasuredTwin { get; init; }

    /// <summary>Ranks (0-based) none of whose recordings are in the cache: an organ imported as a console only (30 Dec 2026).</summary>
    private HashSet<int> _silent = [];

    /// <summary>Whether the cache has recordings for <paramref name="stop"/>: without, a composition would have a mute stop, and nothing to measure.</summary>
    public bool HasSound(GoStop stop) => Ranks.LinksOf(stop).Any(l => !_silent.Contains(l.RankIndex));

    /// <summary>The .organ of a cache, unpacked into the work folder as every load does.</summary>
    public static SourceOrgan Open(string id, string cache, string workRoot)
    {
        string organ = WholeOrganPack.Unpack(cache, workRoot);
        var odf = new OdfReader().Read(organ);
        var src = Of(id, odf, Path.GetDirectoryName(Path.GetFullPath(organ))!);
        using var pack = WholeOrganPack.TryOpen(cache);
        // (pack null: the package of sounds it reads from is not beside it)
        string KeyIn(GoPipe p) => WholeOrganPack.KeyFor(src.BaseDir, OrganLoader.Resolve(src.BaseDir, p.SamplePath));
        var ranks = src.Ranks.Ranks.Select(r => r.Rank.Pipes).ToList();
        var recorded = ranks.Select(pipes => pipes.Where(p => !p.IsDummy && !p.IsReference).Select(KeyIn).Distinct(StringComparer.OrdinalIgnoreCase).ToList()).ToList();
        // One recording for a whole organ is the placeholder of a console tried without its sounds
        bool placeholder = ranks.Count > 1 && recorded.SelectMany(k => k).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).Count() == 1;
        var sounds = recorded.Select(keys => !placeholder && pack != null && keys.Any(k => CompositionMeasurer.IsPipe(pack, k, out _))).ToList();
        // (a borrowed pipe sounds when the rank it is taken from does)
        src._silent = Enumerable.Range(0, ranks.Count).Where(r => !sounds[r]
            && !ranks[r].Any(p => p.IsReference && src.Ranks.ResolveReference(odf, p.SamplePath) is { } at && sounds[at.Rank])).ToHashSet();
        return src;
    }

    public static SourceOrgan Of(string id, GoOrgan odf, string baseDir)
    {
        DropTremmedTwins(odf);
        var ranks = new OrganRanks(odf);
        var groups = PerspectiveFinder.Find(odf, ranks);
        var order = PerspectiveFinder.ClosestFirst(groups);
        // The microphones of this organ named as the composition names them: by how far they stand, the same words for every source
        var canonical = new Dictionary<string, string>(StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < order.Count; i++)
        {
            int distance = PerspectiveFinder.SaidDistance(order[i]) ?? (i == 0 ? 0 : i == order.Count - 1 ? 2 : 1);
            string word = distance switch { 0 => "Vicino", 1 => "Medio", _ => "Lontano" };
            string name = word;
            for (int n = 2; !used.Add(name); n++) name = word + n.ToString(CultureInfo.InvariantCulture);
            canonical[order[i]] = name;
        }
        var mic = new Dictionary<int, string>();
        var twin = new Dictionary<int, int>();
        foreach (var g in groups)
        {
            var closest = g.Members.OrderBy(m => order.IndexOf(m.Label)).First();
            foreach (var m in g.Members)
            {
                mic.TryAdd(m.RankIndex, canonical.GetValueOrDefault(m.Label, m.Label));
                twin.TryAdd(m.RankIndex, closest.RankIndex);
            }
        }
        return new SourceOrgan { Id = id, Odf = odf, BaseDir = baseDir, Ranks = ranks, Microphone = mic, MeasuredTwin = twin };
    }

    /// <summary>
    /// A stop recorded also with its tremulant on («Ottava 4' (close, tremmed)») is taken from its straight ranks alone:
    /// the composed organ has a tremulant of its own, and with nothing to switch them the two sounded together, a stop
    /// always waving (22 Dec 2026, Alessandria). A stop with tremmed ranks only keeps them.
    /// </summary>
    private static void DropTremmedTwins(GoOrgan odf)
    {
        bool Tremmed(GoStopRankRef r) => r.RankNumber >= 1 && r.RankNumber <= odf.Ranks.Count && TremmedName.IsMatch(odf.Ranks[r.RankNumber - 1].Name ?? "");
        foreach (var stop in odf.Manuals.SelectMany(m => m.Stops))
            if (stop.RankRefs.Any(r => !Tremmed(r))) stop.RankRefs.RemoveAll(Tremmed);
    }

    private static readonly Regex TremmedName = new(@"\btremmed\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The key, in the composed organ, of a file this organ names (relative to its .organ, as in its .organ).</summary>
    public string KeyOf(string odfPath) =>
        WholeOrganPack.CompositionKey(Id, WholeOrganPack.KeyFor(BaseDir, OrganLoader.Resolve(BaseDir, odfPath)));

    /// <summary>MIDI note of the first logical key of a manual.</summary>
    public int FirstMidiOf(int manual)
    {
        var m = Odf.Manuals[manual];
        return m.FirstAccessibleKeyMIDINoteNumber - m.FirstAccessibleKeyLogicalKeyNumber + 1;
    }

    /// <summary>Whether manual <paramref name="manual"/> of this organ is its pedal.</summary>
    public bool IsPedal(int manual) => Odf.HasPedals && manual == 0;
}

/// <summary>One rank of the composed organ and where it came from.</summary>
public sealed class BuiltRank
{
    public required GoRank Rank { get; init; }
    public required string Source { get; init; }
    /// <summary>The built rank whose pipes were measured for this one (itself for the closest microphone or a rank alone).</summary>
    public BuiltRank? Measured { get; set; }
    /// <summary>The stop is meant to beat against the others (Voce umana, Unda maris...): only moved with its organ, never tuned flat.</summary>
    public bool Celeste { get; init; }
    /// <summary>A noise or a percussion (no pitch to correct).</summary>
    public bool NoPitch { get; init; }
    /// <summary>Built-rank pipe (0-based key) -> the key in the composed organ of its main sample, for the pipes with one.</summary>
    public Dictionary<int, string> Keys { get; } = new();
    public bool Pedal { get; init; }
}

/// <summary>The composed organ before it is written, with what the alignment needs.</summary>
public sealed class BuiltOrgan
{
    public required GoOrgan Odf { get; init; }
    public List<BuiltRank> Ranks { get; } = new();
    /// <summary>What could not be taken, for the user (a stop no longer in its source...).</summary>
    public List<string> Problems { get; } = new();
}

/// <summary>
/// Builds the .organ of a composition: each chosen stop with all its ranks (every microphone), each rank on the keys of
/// its new division, the gains and tunings of its own organ folded into it, its samples read from its cache. Then, from
/// what <see cref="CompositionMeasurer"/> measured: every pipe on one pitch and temperament, every source at one level,
/// and the keys a stop lacks silent or played by its nearest pipe transposed.
/// </summary>
public static class CompositionBuilder
{
    /// <summary>MIDI note of the first key of every division of a composition (C).</summary>
    public const int FirstMidi = 36;

    private static readonly Regex CelesteWords = new(@"voce\s*umana|unda\s*maris|c(o)?eleste?|c(o)?elestis|bifara|fiffaro|piffaro|schwebung|suavial|vox\s*angelica",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex NoPitchWords = new(@"timbal|timpan|campan|glock|tambur|uccell|usignol|nightingale|vogel|zimbelstern|cymbelstern|tremol|vento|motore|blower|noise|rumor|wind\b|motor|trommel|drum|bells?\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsCeleste(string name) => CelesteWords.IsMatch(name);
    public static bool HasNoPitch(string name) => NoPitchWords.IsMatch(name);

    /// <summary>The composed organ with no alignment: what the measurer reads the keys of.</summary>
    public static BuiltOrgan Build(OrganComposition c, IReadOnlyDictionary<string, SourceOrgan> sources)
    {
        var odf = new GoOrgan
        {
            ChurchName = c.Name, OrganBuilder = "Ripieno", OrganBuildDate = DateTime.Now.Year.ToString(CultureInfo.InvariantCulture),
            HasPedals = c.HasPedal,
            OrganComments = L.T("Composizione di Ripieno con registri di:") + " " + string.Join(", ", c.Sources.Select(s => s.OrganName)),
        };
        var built = new BuiltOrgan { Odf = odf };
        for (int d = 0; d < c.Divisions.Count; d++)
        {
            var div = c.Divisions[d];
            var manual = new GoManual
            {
                Name = div.Name, NumberOfLogicalKeys = div.Keys, NumberOfAccessibleKeys = div.Keys, FirstAccessibleKeyMIDINoteNumber = FirstMidi,
                FirstAccessibleKeyLogicalKeyNumber = 1, MIDIInputNumber = d + (c.HasPedal ? 0 : 1), Displayed = false,
            };
            odf.Manuals.Add(manual);
            var chest = new GoWindchestGroup { Name = div.Name };
            odf.WindchestGroups.Add(chest);
            if (div.SwellBox)
            {
                odf.Enclosures.Add(new GoEnclosure { Name = L.T("Espressione") + " " + div.Name, AmpMinimumLevel = 25, MIDIInputNumber = odf.Enclosures.Count + 1 });
                chest.EnclosureRefs.Add(odf.Enclosures.Count);
            }
            if (div.Tremulant)
            {
                odf.Tremulants.Add(new GoTremulant { Name = L.T("Tremolo") + " " + div.Name, Period = 190, AmpModDepth = 14, StartRate = 6, StopRate = 6, Displayed = false });
                chest.TremulantRefs.Add(odf.Tremulants.Count);
                manual.TremulantRefs.Add(odf.Tremulants.Count);
            }
        }
        foreach (var stop in c.Stops)
        {
            if (stop.Division < 0 || stop.Division >= c.Divisions.Count) continue;
            if (!sources.TryGetValue(stop.Source, out var src)) { built.Problems.Add(L.F("{0}: manca il suo organo", stop.Name)); continue; }
            var srcStop = Locate(src, stop);
            if (srcStop == null) { built.Problems.Add(L.F("{0}: il registro non c'è più nel suo organo", stop.Name)); continue; }
            AddStop(c, built, src, srcStop, stop);
        }
        foreach (var k in c.Couplers)
        {
            if (k.On < 0 || k.On >= odf.Manuals.Count || k.From < 0 || k.From >= odf.Manuals.Count || k.On == k.From) continue;
            var on = odf.Manuals[k.On];
            on.Couplers.Add(new GoCoupler
            {
                Name = k.Name, DestinationManual = k.From, FirstMIDINoteNumber = FirstMidi, NumberOfKeys = on.NumberOfAccessibleKeys,
                CoupleToSubsequentUnisonIntermanualCouplers = false,
            });
        }
        return built;
    }

    /// <summary>The source stop, at its place or, when the source's .organ changed, by its name in the same manual.</summary>
    public static GoStop? Locate(SourceOrgan src, CompositionStop stop)
    {
        if (stop.SourceManual < 0 || stop.SourceManual >= src.Odf.Manuals.Count) return null;
        var stops = src.Odf.Manuals[stop.SourceManual].Stops;
        if (stop.SourceStop >= 0 && stop.SourceStop < stops.Count && (stop.SourceName.Length == 0 || stops[stop.SourceStop].Name == stop.SourceName))
            return stops[stop.SourceStop];
        return stops.FirstOrDefault(s => s.Name == stop.SourceName);
    }

    private static void AddStop(OrganComposition c, BuiltOrgan built, SourceOrgan src, GoStop srcStop, CompositionStop stop)
    {
        var odf = built.Odf;
        var div = c.Divisions[stop.Division];
        int keys = div.Keys;
        int srcFirst = src.FirstMidiOf(stop.SourceManual);
        string tag = c.Source(src.Id)?.OrganName ?? src.Id;
        bool celeste = IsCeleste(srcStop.Name) || IsCeleste(stop.Name);
        bool noPitch = HasNoPitch(srcStop.Name) || HasNoPitch(stop.Name);
        var goStop = new GoStop { Name = stop.Name, NumberOfAccessiblePipes = keys, Displayed = false };
        var made = new List<(BuiltRank Rank, int SourceRank)>();
        foreach (var link in src.Ranks.LinksOf(srcStop))
        {
            var eff = src.Ranks.Ranks[link.RankIndex];
            var from = eff.Rank;
            var rank = new GoRank
            {
                Name = RankName(stop.Name, from.Name, src.Microphone.GetValueOrDefault(link.RankIndex), tag),
                NumberOfLogicalPipes = keys, WindchestGroupIndex = stop.Division + 1,
                HarmonicNumber = from.HarmonicNumber, IsPercussive = from.IsPercussive, HasIndependentRelease = from.HasIndependentRelease,
                AcceptsRetuning = from.AcceptsRetuning, MinVelocityVolume = from.MinVelocityVolume, MaxVelocityVolume = from.MaxVelocityVolume,
                TrackerDelay = from.TrackerDelay,
            };
            FoldOrgan(src, from, rank);
            // Key k of the division (1-based) plays the pipe that key of the source manual played: same MIDI note
            int firstKey = srcFirst + link.FirstAccessibleKeyNumber - 1 - FirstMidi + 1;   // division key of the link's first pipe
            rank.FirstMidiNoteNumber = eff.FirstMidiNote + link.FirstPipeNumber - 1 - (firstKey - 1);
            var builtRank = new BuiltRank
            {
                Rank = rank, Source = src.Id, Celeste = celeste, NoPitch = noPitch || from.IsPercussive, Pedal = div.Pedal,
            };
            for (int k = 1; k <= keys; k++)
            {
                int i = k - firstKey;                     // 0-based pipe of the link
                GoPipe? pipe = null;
                if (i >= 0 && i < link.PipeCount)
                {
                    int p = link.FirstPipeNumber - 1 + i;  // 0-based pipe of the source rank
                    if (p >= 0 && p < from.Pipes.Count) pipe = CopyPipe(src, from.Pipes[p]);
                }
                pipe ??= new GoPipe { SamplePath = "DUMMY" };
                pipe.PipeNumber = k;
                rank.Pipes.Add(pipe);
                if (!pipe.IsDummy) builtRank.Keys[k - 1] = pipe.SamplePath;
            }
            if (builtRank.Keys.Count == 0) continue;
            odf.Ranks.Add(rank);
            built.Ranks.Add(builtRank);
            made.Add((builtRank, link.RankIndex));
            goStop.RankRefs.Add(new GoStopRankRef { RankNumber = odf.Ranks.Count, FirstPipeNumber = 1, PipeCount = keys, FirstAccessibleKeyNumber = 1 });
        }
        if (made.Count == 0) { built.Problems.Add(L.F("{0}: nessuna canna sui tasti della nuova tastiera", stop.Name)); return; }
        // Each microphone's rank takes the pitch measured on the closest microphone of its group (they are the same pipes)
        foreach (var (rank, sourceRank) in made)
        {
            int twin = src.MeasuredTwin.TryGetValue(sourceRank, out int t) ? t : sourceRank;
            rank.Measured = made.FirstOrDefault(m => m.SourceRank == twin).Rank ?? rank;
        }
        odf.Manuals[stop.Division].Stops.Add(goStop);
    }

    /// <summary>«Principale 8 Vicino [Serina]»: a microphone's word alone tells the twins apart, the stop and its organ are shared.</summary>
    private static string RankName(string stop, string rank, string? microphone, string organ) =>
        microphone != null ? $"{stop} {microphone} [{organ}]" : $"{rank} [{organ}]";

    /// <summary>The level and tuning the rank had from its windchest and its organ go into the rank: here it sits on another windchest.</summary>
    private static void FoldOrgan(SourceOrgan src, GoRank from, GoRank rank)
    {
        var o = src.Odf;
        var chest = from.WindchestGroupIndex >= 1 && from.WindchestGroupIndex <= o.WindchestGroups.Count ? o.WindchestGroups[from.WindchestGroupIndex - 1] : null;
        static double Db(float amplitude) => amplitude > 0 ? 20 * Math.Log10(amplitude / 100.0) : -60;
        double gain = from.Gain + Db(from.AmplitudeLevel) + o.Gain + Db(o.AmplitudeLevel) + (chest == null ? 0 : chest.Gain + Db(chest.AmplitudeLevel));
        rank.AmplitudeLevel = 100;
        rank.Gain = (float)Math.Round(gain, 2);
        rank.PitchTuning = from.PitchTuning + o.PitchTuning + (chest?.PitchTuning ?? 0);
        rank.PitchCorrection = from.PitchCorrection + o.PitchCorrection + (chest?.PitchCorrection ?? 0);
    }

    /// <summary>A pipe of the source with its files named as the composed organ names them; a REF: pipe becomes the pipe it points to.</summary>
    private static GoPipe CopyPipe(SourceOrgan src, GoPipe pipe)
    {
        var from = pipe;
        if (pipe.IsReference)
        {
            if (src.Ranks.ResolveReference(src.Odf, pipe.SamplePath) is not { } at) return new GoPipe { SamplePath = "DUMMY" };
            from = src.Ranks.Ranks[at.Rank].Rank.Pipes[at.Pipe];
            if (from.IsReference || from.IsDummy) return new GoPipe { SamplePath = "DUMMY" };
        }
        var copy = from.Clone();
        if (copy.IsDummy) { copy.SamplePath = "DUMMY"; return copy; }
        copy.SamplePath = src.KeyOf(from.SamplePath);
        foreach (var a in copy.Attacks) if (!string.IsNullOrEmpty(a.SamplePath)) a.SamplePath = src.KeyOf(a.SamplePath);
        foreach (var r in copy.Releases) if (!string.IsNullOrEmpty(r.SamplePath)) r.SamplePath = src.KeyOf(r.SamplePath);
        return copy;
    }

    /// <summary>The A = 440 equal-tempered pitch a pipe of a built rank should sound (its key and its harmonic number).</summary>
    public static double ExpectedHz(GoRank rank, int pipeIndex)
    {
        var pipe = rank.Pipes[pipeIndex];
        int h = pipe.HarmonicNumber > 0 ? pipe.HarmonicNumber : rank.HarmonicNumber;
        int midi = rank.FirstMidiNoteNumber + pipeIndex;
        return 440 * Math.Pow(2, (midi - 69) / 12.0) * Math.Max(1, h) / 8.0;
    }

    /// <summary>Cents the pipe sounds from A = 440 equal temperament with the tunings it has; null when its sample has no pitch measured.</summary>
    public static double? SoundingCents(OrganComposition c, GoRank rank, int pipeIndex)
    {
        var pipe = rank.Pipes[pipeIndex];
        if (pipe.IsDummy || !c.Measures.TryGetValue(pipe.SamplePath, out var m) || m.Hz <= 0) return null;
        return 1200 * Math.Log2(m.Hz / ExpectedHz(rank, pipeIndex)) + rank.PitchTuning + rank.PitchCorrection + pipe.PitchTuning + pipe.PitchCorrection;
    }

    /// <summary>A pipe further than this from the median of its rank is a measure gone wrong (a partial, a noise): it takes the median.</summary>
    private const double PipeOutlierCents = 50;

    /// <summary>A pipe closer than this to its rank's median is left as it is: the difference is the measure's own error, not the pipe's.</summary>
    private const double PipeNoiseCents = 3;

    /// <summary>A rank whose median is further than this from its organ's pitch has a footage the .organ does not say: it is only moved with its organ.</summary>
    private const double RankOutlierCents = 60;

    /// <summary>
    /// Pitch and level from the measures: every pipe on equal temperament at <see cref="OrganComposition.PitchHz"/> (celestes,
    /// noises and ranks of unknown footage only moved with their organ), every source's reference at one level.
    /// </summary>
    /// <summary>Harmonic numbers of the footages an organ has (64' to 1'), with the mutations: what a rank can really sound.</summary>
    private static readonly int[] Footages = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 12, 14, 16, 18, 20, 24, 28, 32, 36, 40, 48, 64, 80, 96, 128];

    /// <summary>
    /// What a rank really sounds: many .organ files write every rank as 8' (old-style stops, no HarmonicNumber), so a 2 2/3'
    /// measures a fifth «sharp». The median of its pipes, the footage nearest to it and what is left once that footage is
    /// taken away (the rank's true offset from A = 440). Null when nothing of it was measured.
    /// </summary>
    public static (double Median, int Harmonic, double Residual)? RankFootage(OrganComposition c, BuiltRank r)
    {
        var known = Enumerable.Range(0, r.Rank.Pipes.Count).Select(i => SoundingCents(c, r.Rank, i)).OfType<double>().Order().ToList();
        if (known.Count == 0) return null;
        double median = known[known.Count / 2];
        int h = Math.Max(1, r.Rank.HarmonicNumber);
        int best = Footages.MinBy(k => Math.Abs(median - 1200 * Math.Log2(k / (double)h)));
        return (median, best, median - 1200 * Math.Log2(best / (double)h));
    }

    public static void Align(OrganComposition c, BuiltOrgan built)
    {
        double target = 1200 * Math.Log2(c.PitchHz / 440.0);
        // The deviation of each pipe from the rank's median, measured once on the closest microphone and given to its twins;
        // Footage = the cents of its true footage against the one its .organ says (0 when they agree)
        var ownDeviation = new Dictionary<BuiltRank, (double Median, double Footage, double?[] Pipes)>();
        foreach (var r in built.Ranks.Where(r => r.Measured == r || r.Measured == null))
        {
            if (RankFootage(c, r) is not { } f) continue;
            double median = f.Median;
            var cents = Enumerable.Range(0, r.Rank.Pipes.Count).Select(i => SoundingCents(c, r.Rank, i)).ToArray();
            ownDeviation[r] = (median, median - f.Residual, cents.Select(x => x is double v && Math.Abs(v - median) <= PipeOutlierCents ? v - median : (double?)null).ToArray());
        }
        double refLevel = c.SourceMeasures.Values.Where(s => !double.IsNaN(s.ReferenceDb)).Select(s => s.ReferenceDb).DefaultIfEmpty(0).Average();
        // The tunings as built, before any is changed: a twin compares its own with its measured rank's
        var tuned = built.Ranks.ToDictionary(r => r, r => (Rank: r.Rank.PitchTuning + r.Rank.PitchCorrection,
            Pipes: r.Rank.Pipes.Select(p => p.IsDummy ? (double?)null : p.PitchTuning + p.PitchCorrection).ToArray()));
        foreach (var r in built.Ranks)
        {
            var sm = c.SourceMeasures.GetValueOrDefault(r.Source);
            double sourceCents = sm?.Cents ?? 0;
            if (c.AlignLevels && sm != null && !double.IsNaN(sm.ReferenceDb))
                r.Rank.Gain = (float)Math.Round(r.Rank.Gain + refLevel - sm.ReferenceDb, 2);
            if (sm == null) continue;
            var measured = r.Measured ?? r;
            if (!ownDeviation.TryGetValue(measured, out var dev))
            {
                // Nothing measured: the whole rank moves with its organ
                Shift(r.Rank, target - sourceCents);
                continue;
            }
            // The rank's median sounding pitch in this rank's own tunings (a twin may have its own rank tuning)
            var own = tuned[r];
            var theirs = tuned[measured];
            // Measured against its true footage: a 2 2/3' written as 8' is not a fifth out of tune
            double rankMedian = dev.Median - dev.Footage + own.Rank - theirs.Rank;
            bool onlyMove = r.Celeste || r.NoPitch || !c.EqualTemperament || Math.Abs(dev.Median - dev.Footage - sourceCents) > RankOutlierCents;
            if (onlyMove) { Shift(r.Rank, target - sourceCents); continue; }
            for (int i = 0; i < r.Rank.Pipes.Count; i++)
            {
                var pipe = r.Rank.Pipes[i];
                if (pipe.IsDummy) continue;
                double deviation = i < dev.Pipes.Length && dev.Pipes[i] is double d && Math.Abs(d) >= PipeNoiseCents ? d : 0;
                // Pipe tunings of the twin may differ from the measured rank's: only their own extra counts
                double ownExtra = own.Pipes[i] is double mine && i < theirs.Pipes.Length && theirs.Pipes[i] is double other ? mine - other : 0;
                // Semitones apart, the two play different recordings, each tuned onto the same key: nothing to correct
                if (Math.Abs(ownExtra) > PipeOutlierCents) ownExtra = 0;
                double delta = target - (rankMedian + deviation + ownExtra);
                pipe.PitchTuning = (float)Math.Round(pipe.PitchTuning + delta, 1);
            }
        }
    }

    private static void Shift(GoRank rank, double cents)
    {
        if (Math.Abs(cents) < 0.05) return;
        rank.PitchTuning = (float)Math.Round(rank.PitchTuning + cents, 1);
    }

    /// <summary>Farthest a missing key is played from: an octave by semitones, beyond that the same note an octave or two away.</summary>
    private const int MaxSemitones = 12;

    /// <summary>
    /// The keys a stop lacks played by its nearest pipe transposed onto them (user's choice «vicine trasposte»): every rank
    /// of the stop gives the pipe it has at that key, so the microphones and the ranks of a mixture stay together.
    /// </summary>
    public static int FillMissing(BuiltOrgan built)
    {
        int filled = 0;
        foreach (var manual in built.Odf.Manuals)
            foreach (var stop in manual.Stops)
            {
                var ranks = stop.RankRefs.Select(r => built.Odf.Ranks[r.RankNumber - 1]).ToList();
                int keys = manual.NumberOfAccessibleKeys;
                var covered = Enumerable.Range(0, keys).Where(k => ranks.Any(r => k < r.Pipes.Count && !r.Pipes[k].IsDummy)).ToHashSet();
                if (covered.Count == 0) continue;
                for (int k = 0; k < keys; k++)
                {
                    if (covered.Contains(k)) continue;
                    int near = covered.MinBy(c => (Math.Abs(c - k), c))!;
                    int from = near;
                    if (Math.Abs(near - k) > MaxSemitones)
                    {
                        // The same note an octave (or two) away, from the end of the stop's keys
                        var same = covered.Where(c => (c - k) % 12 == 0 && Math.Abs(c - k) <= 24).OrderBy(c => Math.Abs(c - k)).ToList();
                        if (same.Count == 0) continue;
                        from = same[0];
                    }
                    foreach (var r in ranks)
                    {
                        if (from >= r.Pipes.Count || r.Pipes[from].IsDummy || k >= r.Pipes.Count) continue;
                        var copy = r.Pipes[from].Clone();
                        copy.PipeNumber = k + 1;
                        copy.PitchTuning = (float)Math.Round(copy.PitchTuning + 100 * (k - from), 1);
                        r.Pipes[k] = copy;
                    }
                    filled++;
                }
            }
        return filled;
    }

    /// <summary>
    /// The working .organ of a composition, ready to load: written in the work folder with the marker that sends the loader to
    /// the composition for the samples. Written again only when the composition or one of its caches changed.
    /// One at a time, as <see cref="WholeOrganPack.Unpack"/>; a gate of its own, so that a long composition does not hold
    /// the organs opened meanwhile (always taken before the other, never after).
    /// </summary>
    public static string Unpack(string compositionPath, string workRoot)
    {
        lock (UnpackGate) return UnpackLocked(compositionPath, workRoot);
    }

    private static readonly object UnpackGate = new();

    /// <summary>Raised when the .organ comes out different from the same composition, so the working ones are written again (2: tremmed ranks, twins' tuning).</summary>
    private const string BuilderVersion = "2";

    private static string UnpackLocked(string compositionPath, string workRoot)
    {
        compositionPath = Path.GetFullPath(compositionPath);
        var c = OrganComposition.Read(compositionPath);
        var missing = c.Sources.Where(s => !File.Exists(s.Cache)).Select(s => $"{s.OrganName} ({s.Cache})").ToList();
        if (missing.Count > 0)
            throw new InvalidDataException(L.T("Mancano le cache di questi organi, da cui la composizione prende i registri:") + " " + string.Join("; ", missing));
        string organ = OrganPathOf(compositionPath, c, workRoot);
        string folder = Path.GetDirectoryName(organ)!;
        string marker = Path.Combine(folder, WholeOrganPack.MarkerName);
        string stamp = compositionPath + "|" + string.Join(",", new[] { compositionPath }.Concat(c.Sources.Select(s => s.Cache))
            .Select(f => File.GetLastWriteTimeUtc(f).Ticks.ToString(CultureInfo.InvariantCulture))) + ",v" + BuilderVersion;
        if (File.Exists(organ) && File.Exists(marker) && File.ReadAllText(marker) == stamp) return organ;
        var sources = OpenSources(c, workRoot);
        var built = Build(c, sources);
        Align(c, built);
        if (c.Missing == MissingNotes.Transposed) FillMissing(built);
        Directory.CreateDirectory(folder);
        new OdfWriter().Write(built.Odf, organ);
        File.WriteAllText(marker, stamp);
        foreach (var p in built.Problems) EngineLog.Report("composizione " + c.Name + ": " + p, new InvalidDataException(p));
        return organ;
    }

    /// <summary>
    /// Where <see cref="Unpack"/> writes the working .organ of a composition: the one owner of that path, which is also the
    /// key of the organ's settings (look, sound). Made from <see cref="OrganComposition.WorkName"/> (else the name) and the
    /// composition's own path, so two compositions of one name never share it.
    /// </summary>
    public static string OrganPathOf(string compositionPath, OrganComposition c, string workRoot)
    {
        compositionPath = Path.GetFullPath(compositionPath);
        string name = SafeName(c.WorkName ?? c.Name);
        return Path.Combine(workRoot, "Aperti", "Composizione " + name + " " + ShortCode(compositionPath), name + ".organ");
    }

    /// <summary>Whether <paramref name="organPath"/> is the working .organ of a composition (the inverse of <see cref="OrganPathOf"/>).</summary>
    public static bool IsWorkOrgan(string? organPath, string workRoot)
    {
        if (organPath == null) return false;
        try
        {
            string? folder = Path.GetDirectoryName(Path.GetFullPath(organPath));
            return folder != null && Path.GetFileName(folder).StartsWith("Composizione ", StringComparison.Ordinal)
                && string.Equals(Path.GetDirectoryName(folder), Path.Combine(Path.GetFullPath(workRoot), "Aperti"), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    /// <summary>The source organs of a composition, each unpacked from its cache.</summary>
    public static Dictionary<string, SourceOrgan> OpenSources(OrganComposition c, string workRoot) =>
        c.Sources.ToDictionary(s => s.Id, s => SourceOrgan.Open(s.Id, s.Cache, workRoot), StringComparer.OrdinalIgnoreCase);

    private static string SafeName(string name)
    {
        string safe = string.Concat(name.Select(ch => Ripieno.Core.Io.FileNames.Invalid.Contains(ch) ? '_' : ch)).Trim();
        return safe.Length == 0 ? "Composizione" : safe;
    }

    private static string ShortCode(string text) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text.ToLowerInvariant())), 0, 4);
}
