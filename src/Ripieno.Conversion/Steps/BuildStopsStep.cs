using Ripieno.Core.Audio;
using Ripieno.Core.Models.Common;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Models.Hw;
using Ripieno.Core.Pitch;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

public class BuildStopsStep : IConversionStep
{
    public string Name => "Build Stops & Ranks";

    private readonly IPitchCalculator _pitchCalc = new PitchCalculator();
    private HwPipeIndex _index = null!;
    private SampleFileCache _files = null!;
    private RankPitchAligner? _pitchAligner; // samples tuned from their audio (AlignRankPitch)

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        var stops = context.HwGraph.GetObjectsByType("Stop")
            .OrderBy(s => s.Id)
            .ToList();

        int totalStops = stops.Count;
        int processed = 0;
        _index = context.Pipes;
        _files = new SampleFileCache(context);
        FindMicrophoneTwins(stops, context);

        if (context.Options.AlignRankPitch)
        {
            progress?.Report("Measuring the pitch of the samples...");
            _pitchAligner = new RankPitchAligner();
            _pitchAligner.MeasureRanks(context, ct);
        }

        progress?.Report("Reading the samples...");
        ReadSamplesAhead(context, ct);

        foreach (var hwStop in stops)
        {
            ct.ThrowIfCancellationRequested();
            processed++;
            progress?.Report($"Processing stop {processed}/{totalStops}: {hwStop.GetString("Name") ?? hwStop.GetString("b") ?? ""}");

            BuildStop(hwStop, context);
        }

        context.LogInfo($"Created {context.GoOrgan.Ranks.Count} Ranks across all Stops");
        if (_pitchAligner != null)
        {
            context.PitchAlignedPipes = _pitchAligner.AlignedPipes;
            context.LogInfo($"{_pitchAligner.AlignedPipes} samples tuned one by one from their audio");
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Reads on every core what building the pipes one by one reads from disk: each sample's
    /// path and, for the first attack of a pipe, its WAV metadata and measured pitch.
    /// </summary>
    private void ReadSamplesAhead(ConversionContext context, CancellationToken ct)
    {
        var ranks = _index.StopRanksByStop.SelectMany(g => g).Select(sr => GetAttr(sr, "RankID", "d")).ToHashSet();
        var pipes = ranks.SelectMany(r => _index.PipesByRank[r]).ToList();
        Parallel.ForEach(pipes, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Environment.ProcessorCount }, hwPipe =>
        {
            var layer = _index.LayersByPipe[hwPipe.Id].OrderBy(l => l.Id).FirstOrDefault();
            if (layer == null) return;
            foreach (var release in _index.ReleasesByLayer[layer.Id])
                if (context.HwGraph.GetObject("Sample", GetAttr(release, "SampleID", "c")) is { } relSample)
                    _files.SamplePath(relSample);
            var samples = _index.AttacksByLayer[layer.Id].OrderBy(a => a.Id)
                .Select(a => context.HwGraph.GetObject("Sample", GetAttr(a, "SampleID", "c"))).ToList();
            foreach (var sample in samples)
                if (sample != null) _files.SamplePath(sample);

            var first = samples.FirstOrDefault();
            string fullPath = first == null ? string.Empty : _files.FullPath(_files.SamplePath(first));
            if (string.IsNullOrEmpty(fullPath)) return;
            _files.Metadata(fullPath);
            if (_pitchAligner != null && GetAttr(first!, "Pitch_SpecificationMethodCode", "d") == (int)PitchSpecificationMethod.FromAttributes)
                _pitchAligner.Prefetch(hwPipe, GetAttr(first!, "Pitch_NormalMIDINoteNumber", "f"),
                    GetAttr(first!, "Pitch_RankBasePitch64ftHarmonicNum", "e", 8), fullPath);
        });
    }

    // ------------------------------------------------------------------ microphone twins (8 Nov 2026)
    // Some sample sets give every microphone its own stops: «A - Dry» ranks on the stops of one division, «B - Diffuse» and
    // «C - Rear» on the stops of another (Kaufmann TruhenOrgel: stops 1-11 and 21-31, switched together by a «mic» stop).
    // Converted one by one that is a second set of stops (here with no home at all). The twin stops are folded into the
    // first one: its rank mapping gets the twin's ranks as more perspectives, and the twin's drawstop works the same stop.

    private readonly Dictionary<int, List<HwObject>> _twins = new();   // first stop -> its twins
    private readonly HashSet<int> _twinIds = new();

    /// <summary>The musical identity of a stop: what each of its tone rows plays, with the microphone prefix of the rank dropped.</summary>
    private string? TwinSignature(HwObject stop, ConversionContext context)
    {
        var rows = new List<string>();
        foreach (var sr in _index.StopRanksByStop[stop.Id].OrderBy(sr => sr.Id))
        {
            if (GetAttr(sr, "ActionTypeCode", "f", 1) != 1 || GetAttr(sr, "ActionEffectCode", "g", 1) != 1) continue;
            var rank = context.HwGraph.GetObject("Rank", GetAttr(sr, "RankID", "d"));
            if (rank == null) continue;
            var (first, count) = RowNotes(stop, sr, context);
            rows.Add($"{first}/{count}/{GetAttr(sr, "MIDINoteNumIncrementFromDivisionToRank", "j", 0)}/{StripPerspective(GetAttrStr(rank, "Name", "b", ""))}");
        }
        // microphones of one rank on the same stop (B and C of the twin, only A on the first) are one row, not two
        return rows.Count == 0 ? null : string.Join("|", rows.Distinct());
    }

    /// <summary>The division notes a StopRank row maps; what it leaves out is the whole division of ITS stop.</summary>
    private static (int First, int Count) RowNotes(HwObject stop, HwObject sr, ConversionContext context)
    {
        var division = context.HwGraph.GetObject("Division", GetAttr(stop, "DivisionID", "c"));
        int divFirst = division != null ? GetAttr(division, "InpGen_MIDINoteNumberOfFirstInput", "e", 36) : 36;
        int divCount = division != null ? GetAttr(division, "InpGen_NumberOfInputs", "d", 61) : 61;
        return (GetAttr(sr, "MIDINoteNumOfFirstMappedDivisionInputNode", "h", divFirst),
                GetAttr(sr, "NumberOfMappedDivisionInputNodes", "i", divCount));
    }

    private string[] RankPrefixes(HwObject stop, ConversionContext context) =>
        _index.StopRanksByStop[stop.Id]
            .Where(sr => GetAttr(sr, "ActionTypeCode", "f", 1) == 1 && GetAttr(sr, "ActionEffectCode", "g", 1) == 1)
            .Select(sr => context.HwGraph.GetObject("Rank", GetAttr(sr, "RankID", "d")))
            .Where(r => r != null)
            .Select(r => GetAttrStr(r!, "Name", "b", "") is var n && n.IndexOf(" - ", StringComparison.Ordinal) is var d && d >= 0 ? n[..d] : "")
            .ToArray();

    private void FindMicrophoneTwins(List<HwObject> stops, ConversionContext context)
    {
        _twins.Clear();
        _twinIds.Clear();
        var first = new Dictionary<string, HwObject>();
        foreach (var stop in stops)
        {
            if (TwinSignature(stop, context) is not { } signature) continue;
            if (!first.TryGetValue(signature, out var primary)) { first[signature] = stop; continue; }
            // twins only when every microphone label differs: the same label twice is two real stops (Principal 8' on two manuals)
            var own = RankPrefixes(stop, context);
            var taken = RankPrefixes(primary, context).Concat(_twins.GetValueOrDefault(primary.Id)?.SelectMany(t => RankPrefixes(t, context)) ?? []).ToHashSet();
            if (own.Length == 0 || own.Any(p => p.Length == 0 || taken.Contains(p))) continue;
            if (!_twins.TryGetValue(primary.Id, out var list)) _twins[primary.Id] = list = new();
            list.Add(stop);
            _twinIds.Add(stop.Id);
            context.LogInfo($"Stop '{GetAttrStr(stop, "Name", "b", "")}' is another microphone of stop '{GetAttrStr(primary, "Name", "b", "")}': folded into it");
        }
    }

    // Helper to get int with compressed code fallback
    private static int GetAttr(HwObject obj, string fullName, string compressedCode, int defaultVal = 0)
        => obj.GetInt(fullName, obj.GetInt(compressedCode, defaultVal));

    private static string GetAttrStr(HwObject obj, string fullName, string compressedCode, string defaultVal = "")
        => obj.GetString(fullName) ?? obj.GetString(compressedCode) ?? defaultVal;

    private static double GetAttrDbl(HwObject obj, string fullName, string compressedCode, double defaultVal = 0)
    {
        double v = obj.GetDouble(fullName, defaultVal);
        return v != defaultVal ? v : obj.GetDouble(compressedCode, defaultVal);
    }

    private static float GetAttrFlt(HwObject obj, string fullName, string compressedCode, float defaultVal = 0)
    {
        float v = obj.GetFloat(fullName, defaultVal);
        return v != defaultVal ? v : obj.GetFloat(compressedCode, defaultVal);
    }

    private void BuildStop(HwObject hwStop, ConversionContext context)
    {
        // Stop: c=DivisionID, b=Name
        int divisionId = GetAttr(hwStop, "DivisionID", "c");
        string divUid = IdMapper.MakeHwUid("Division", divisionId);
        int manualIndex = context.IdMapper.GetGoIndex(divUid);

        string stopName = GetAttrStr(hwStop, "Name", "b", "Stop");

        // Another microphone of a stop built from the first one (FindMicrophoneTwins)
        if (_twinIds.Contains(hwStop.Id)) return;

        // Hauptwerk "DivisionKeyAction_NN" stops are the key-action noise generators of a division,
        // not registers the player can draw. GO has no equivalent object; skip them.
        if (IsKeyActionNoiseStop(stopName))
        {
            context.LogInfo($"Skipping key action noise stop '{stopName}'");
            return;
        }

        if (manualIndex < 0 || manualIndex >= context.GoOrgan.Manuals.Count)
        {
            // A keyless "NOISES" division (Custom Organ Design Module composites) holds only the blower:
            // the noise step builds it, nothing is lost.
            if (IsNoiseOnlyStop(hwStop, context))
            {
                context.LogInfo($"Stop '{stopName}' only plays noises: converted by the noise step");
                return;
            }
            context.LogWarning($"Stop '{stopName}' references unknown Division {divisionId}");
            return;
        }

        var manual = context.GoOrgan.Manuals[manualIndex];

        // A stop of a lever with several positions: every position becomes a stop, all made when the first one comes
        if (context.Levers.Of(hwStop) is { } lever && !IsNoiseOnlyStop(hwStop, context))
        {
            var here = lever.Stops.Where(s => GetAttr(s, "DivisionID", "c") == divisionId && !IsNoiseOnlyStop(s, context)).ToList();
            if (here.FirstOrDefault()?.Id != hwStop.Id) return;
            foreach (var position in lever.Positions) BuildLeverPosition(lever, position, here, manual, divisionId, context);
            context.LogInfo($"Stops {string.Join(", ", here.Select(s => $"'{GetAttrStr(s, "Name", "b")}'"))}: one lever of {lever.Positions.Count} sounding positions");
            return;
        }

        var segments = SelectRankSegments(hwStop, context);
        if (segments.Count == 0 && IsNoiseOnlyStop(hwStop, context))
        {
            context.LogInfo($"Stop '{stopName}' only plays noises: converted by the noise step");
            return;
        }
        if (segments.Count == 0)
        {
            context.LogWarning($"Stop '{stopName}' has no associated rank");
            return;
        }

        // Stop: d=ControllingSwitchID - link to the switch that controls this stop
        int controllingSwitchId = GetAttr(hwStop, "ControllingSwitchID", "d");

        var goStop = new GoStop
        {
            Name = BuildSwitchesStep.CleanName(stopName),
            Displayed = true,
        };

        // Like OdfEdit: if stop has a controlling switch, use Function=And + SwitchCount=1.
        // The console drawstop is then the Switch (drawn with the Hauptwerk bitmaps);
        // the Stop itself stays hidden.
        if (controllingSwitchId > 0)
        {
            string switchUid = IdMapper.MakeHwUid("Switch", controllingSwitchId);
            int goSwitchIndex = context.IdMapper.GetGoIndex(switchUid);
            if (goSwitchIndex > 0)
            {
                goStop.Function = "And";
                goStop.SwitchCount = 1;
                goStop.SwitchRefs.Add(goSwitchIndex);
                goStop.Displayed = false;
            }
        }
        // The drawstops of the microphone twins work this stop too: any of them draws it
        foreach (var twin in _twins.GetValueOrDefault(hwStop.Id) ?? [])
        {
            int twinSwitch = GetAttr(twin, "ControllingSwitchID", "d");
            int goTwinSwitch = twinSwitch > 0 ? context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Switch", twinSwitch)) : -1;
            if (goTwinSwitch <= 0 || goStop.SwitchRefs.Contains(goTwinSwitch) || goStop.SwitchRefs.Count == 0) continue;
            goStop.SwitchRefs.Add(goTwinSwitch);
            goStop.SwitchCount = goStop.SwitchRefs.Count;
            goStop.Function = "Or";
        }

        NameFromRankWhenNumber(goStop, segments[0].Rank, context);
        AddRanks(goStop, stopName, segments, manual, divisionId, context);
    }

    /// <summary>One position of a lever as a stop: the button of that position draws it, the pipes are those heard there.</summary>
    private void BuildLeverPosition(HwLever lever, HwLever.Position position, List<HwObject> stops, GoManual manual, int divisionId, ConversionContext context)
    {
        string name = BuildSwitchesStep.PositionName(position);
        int GoSwitchOf(int input) => context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Switch", input));
        var goStop = new GoStop { Name = name, Displayed = false, Function = "And" };
        goStop.SwitchRefs.Add(GoSwitchOf(position.Input));
        foreach (int winner in position.YieldsTo) goStop.SwitchRefs.Add(BuildSwitchesStep.NotOf(context, GoSwitchOf(winner)));
        goStop.SwitchCount = goStop.SwitchRefs.Count;

        var segments = new List<RankSegment>();
        foreach (var stop in stops)
            foreach (var segment in SelectRankSegments(stop, context)) segments.AddRange(HeardPart(segment, position.Pipes));
        // alone, a run keeps the whole mapping of the stop; beside others it keeps to its own pipes, the keys without one are the others'
        if (segments.Select(s => (s.FirstPipe, s.LastPipe)).Distinct().Count() > 1)
            segments = segments.Select(s => KeepToPipes(s)).ToList();
        if (segments.Count == 0) context.LogWarning($"Stop '{name}' has no associated rank");
        else AddRanks(goStop, name, segments, manual, divisionId, context);
    }

    /// <summary>The runs of a segment whose pipes are heard, each with the notes of its first and last pipe.</summary>
    private IEnumerable<RankSegment> HeardPart(RankSegment segment, IReadOnlySet<int> heard)
    {
        int low = segment.FirstDivisionNote + segment.NoteIncrement, high = low + segment.NoteCount - 1;
        var pipes = _index.PipesByRank[segment.Rank.Id].Select(p => (Note: GetAttr(p, "NormalMIDINoteNumber", "d", 60), Heard: heard.Contains(p.Id)))
            .Where(p => p.Note >= low && p.Note <= high).OrderBy(p => p.Note).ToList();
        for (int i = 0; i < pipes.Count; i++)
        {
            if (!pipes[i].Heard) continue;
            int first = i;
            while (i + 1 < pipes.Count && pipes[i + 1].Heard) i++;
            var run = segment with { FirstPipe = pipes[first].Note, LastPipe = pipes[i].Note };
            yield return first == 0 && i == pipes.Count - 1 ? run : KeepToPipes(run);
        }
    }

    private static RankSegment KeepToPipes(RankSegment s) => s with
    {
        FirstDivisionNote = Math.Max(s.FirstDivisionNote, s.FirstPipe - s.NoteIncrement),
        NoteCount = Math.Min(s.FirstDivisionNote + s.NoteCount - 1, s.LastPipe - s.NoteIncrement) - Math.Max(s.FirstDivisionNote, s.FirstPipe - s.NoteIncrement) + 1,
    };

    /// <summary>Gives a stop the ranks of its segments and puts it on the manual.</summary>
    private void AddRanks(GoStop goStop, string stopName, List<RankSegment> segments, GoManual manual, int divisionId, ConversionContext context)
    {
        // The keys of the manual the stop covers: the union of what its segments map.
        int manualFirstMidi = manual.FirstAccessibleKeyMIDINoteNumber;
        int firstNote = Math.Max(segments.Min(g => g.FirstDivisionNote), manualFirstMidi);
        int lastNote = Math.Min(segments.Max(g => g.FirstDivisionNote + g.NoteCount - 1),
                                manualFirstMidi + manual.NumberOfLogicalKeys - 1);
        // A bass or treble half of a keyboard sounds only the keys that feed its division
        if (context.DivisionKeyRanges.TryGetValue(divisionId, out var half))
        {
            firstNote = Math.Max(firstNote, half.First);
            lastNote = Math.Min(lastNote, half.Last);
        }
        if (lastNote < firstNote)
        {
            context.LogWarning($"Stop '{stopName}' maps no key of manual '{manual.Name}'");
            return;
        }

        goStop.FirstAccessiblePipeLogicalKeyNumber = Math.Clamp(firstNote - manualFirstMidi + 1, 1, 128);
        goStop.NumberOfAccessiblePipes = Math.Clamp(lastNote - firstNote + 1, 1, 192);

        foreach (var segment in segments)
        {
            // The perspectives of a pipe share one measured pitch (the first recording's): measured each on its
            // own file they differed by a cent or two and beat against each other (29 Oct 2026)
            string? perspectiveKey = segment.PerspectiveCount > 1 ? $"{segment.StopId}/{segment.PerspectiveGroup}" : null;
            var goRank = BuildRank(segment.Rank, null, context, perspectiveKey, segment.FirstPipe, segment.LastPipe);
            if (goRank == null)
            {
                context.LogWarning($"Stop '{stopName}' rank build failed");
                continue;
            }

            // All microphone perspectives sound together: n uncorrelated recordings add up to
            // +10*log10(n) dB, so each one is lowered by that much to keep the stop's loudness
            if (segment.PerspectiveCount > 1)
                goRank.Gain += (float)Math.Round(-10 * Math.Log10(segment.PerspectiveCount), 1);

            // Clip the Hauptwerk mapping to the keys the manual and the rank actually have.
            int segFirstNote = Math.Max(segment.FirstDivisionNote, firstNote);
            int segLastNote = Math.Min(segment.FirstDivisionNote + segment.NoteCount - 1, lastNote);

            // Rescue the pipes beyond ±1800 cents (Hauptwerk plays them: the extension pipes of composite organs) and,
            // when asked, give the keys the rank has no pipe for a sound
            IReadOnlyList<GoRank> twins = Array.Empty<GoRank>();
            var mode = context.Options.MissingNotes;
            if (segLastNote >= segFirstNote)
            {
                var filled = MissingNotesFiller.Complete(goRank,
                    segFirstNote + segment.NoteIncrement, segLastNote + segment.NoteIncrement, mode);
                twins = filled.Twins;
                if (filled.FilledNotes > 0)
                    context.LogInfo($"Stop '{stopName}': {filled.FilledNotes} missing notes of rank '{goRank.Name}' " +
                                    (mode == MissingNotesMode.Transpose ? "transposed from the nearest pipe" : "repeated from the octave"));
                if (filled.MovedPipes > 0)
                    context.LogInfo($"Stop '{stopName}': {filled.MovedPipes} pipes of rank '{goRank.Name}' beyond ±1800 cents " +
                                    $"moved to {twins.Count} rank(s) tuned by whole octaves");
                if (filled.LostPipes > 0)
                    context.LogWarning($"Stop '{stopName}': {filled.LostPipes} pipes of rank '{goRank.Name}' are more than " +
                                       "3600 cents from their sample, left silent (DUMMY)");
            }
            int firstPipeNote = segFirstNote + segment.NoteIncrement;
            if (firstPipeNote < goRank.FirstMidiNoteNumber)
            {
                // The rank starts higher than the mapping asks: drop the missing bottom keys.
                segFirstNote += goRank.FirstMidiNoteNumber - firstPipeNote;
                firstPipeNote = goRank.FirstMidiNoteNumber;
            }
            int firstPipe = firstPipeNote - goRank.FirstMidiNoteNumber + 1;
            int pipeCount = Math.Min(segLastNote - segFirstNote + 1,
                                     goRank.NumberOfLogicalPipes - firstPipe + 1);
            if (pipeCount <= 0)
            {
                context.LogWarning(
                    $"Stop '{stopName}': rank '{goRank.Name}' has no pipe for keys {segFirstNote}..{segLastNote}");
                continue;
            }

            context.GoOrgan.Ranks.Add(goRank);
            goStop.RankRefs.Add(new GoStopRankRef
            {
                RankNumber = context.GoOrgan.Ranks.Count,
                FirstPipeNumber = firstPipe,
                PipeCount = pipeCount,
                FirstAccessibleKeyNumber = segFirstNote - firstNote + 1,
            });

            // Twin ranks sound on the same keys as the pipes they took over
            foreach (var twin in twins)
            {
                int lo = Math.Max(twin.FirstMidiNoteNumber, firstPipeNote);
                int hi = Math.Min(twin.FirstMidiNoteNumber + twin.NumberOfLogicalPipes - 1, firstPipeNote + pipeCount - 1);
                if (hi < lo) continue; // only pipes no key of this stop reaches
                context.GoOrgan.Ranks.Add(twin);
                goStop.RankRefs.Add(new GoStopRankRef
                {
                    RankNumber = context.GoOrgan.Ranks.Count,
                    FirstPipeNumber = lo - twin.FirstMidiNoteNumber + 1,
                    PipeCount = hi - lo + 1,
                    FirstAccessibleKeyNumber = segFirstNote + (lo - firstPipeNote) - firstNote + 1,
                });
            }
        }

        if (goStop.RankRefs.Count == 0)
        {
            context.LogWarning($"Stop '{stopName}' ended up with no playable rank");
            return;
        }

        manual.Stops.Add(goStop);
    }

    /// <summary>
    /// One StopRank mapping: which rank a run of division keys plays, and with what transposition.
    /// </summary>
    private readonly record struct RankSegment(
        HwObject Rank, int FirstDivisionNote, int NoteCount, int NoteIncrement, int PerspectiveCount = 1, int PerspectiveGroup = 0,
        int StopId = 0, int FirstPipe = int.MinValue, int LastPipe = int.MaxValue);

    /// <summary>
    /// The rank mappings of a Hauptwerk stop, read from its StopRank rows.
    ///
    /// This is the alignment Hauptwerk does on its own and that a converted organ has to
    /// reproduce: a StopRank says that the division input nodes (MIDI note numbers) from
    /// MIDINoteNumOfFirstMappedDivisionInputNode, for NumberOfMappedDivisionInputNodes notes,
    /// play the pipes of RankID shifted by MIDINoteNumIncrementFromDivisionToRank. Without it a
    /// borrowed or transposed stop plays the wrong pipes - an octave out when the increment is
    /// +/-12, and only the first segment of a stop whose bass and treble come from two ranks.
    ///
    /// Composite sample sets list the same musical rank several times in a row, once per
    /// microphone perspective (DIR/DIFF/DIST in the rank name). GrandOrgue plays one perspective,
    /// so consecutive rows sharing both the mapping and the rank name minus its perspective
    /// prefix collapse to their first row - unless ConversionOptions.AllPerspectives asks to keep
    /// them all, each one then marked with the size of its group for the level compensation.
    /// </summary>
    private List<RankSegment> SelectRankSegments(HwObject hwStop, ConversionContext context)
    {
        int divisionId = GetAttr(hwStop, "DivisionID", "c");
        var division = context.HwGraph.GetObject("Division", divisionId);
        int divFirstNote = division != null ? GetAttr(division, "InpGen_MIDINoteNumberOfFirstInput", "e", 36) : 36;
        int divNoteCount = division != null ? GetAttr(division, "InpGen_NumberOfInputs", "d", 61) : 61;

        var segments = new List<RankSegment>();
        var groupOf = new List<int>(); // perspective group of each kept segment
        int group = -1;
        string? previousKey = null;

        // the rows of the stop, then those of its microphone twins (their ranks join the same groups as more perspectives)
        var owned = _index.StopRanksByStop[hwStop.Id].OrderBy(sr => sr.Id).Select(sr => (Owner: hwStop, Row: sr))
            .Concat((_twins.GetValueOrDefault(hwStop.Id) ?? []).SelectMany(t => _index.StopRanksByStop[t.Id].OrderBy(sr => sr.Id).Select(sr => (Owner: t, Row: sr))));
        foreach (var (owner, sr) in owned)
        {
            // Noise rows (stop action 21, key press/release 1+2/3) belong to BuildNoisesStep
            if (GetAttr(sr, "ActionTypeCode", "f", 1) != 1 || GetAttr(sr, "ActionEffectCode", "g", 1) != 1) continue;
            var rank = context.HwGraph.GetObject("Rank", GetAttr(sr, "RankID", "d"));
            if (rank == null) continue;

            var (rowFirst, rowCount) = RowNotes(owner, sr, context);
            int firstNote = rowFirst;
            int noteCount = rowCount;
            int increment = GetAttr(sr, "MIDINoteNumIncrementFromDivisionToRank", "j", 0);
            if (noteCount <= 0) continue;

            string key = $"{firstNote}/{noteCount}/{increment}/" +
                         StripPerspective(GetAttrStr(rank, "Name", "b", ""));
            bool samePerspectiveGroup = key == previousKey;
            previousKey = key;
            if (!samePerspectiveGroup) group++;
            else if (!context.Options.AllPerspectives) continue; // another microphone perspective of the same rank

            segments.Add(new RankSegment(rank, firstNote, noteCount, increment, StopId: hwStop.Id));
            groupOf.Add(group);
        }

        // Tell every perspective how many recordings its group has
        return segments.Select((seg, i) => seg with { PerspectiveCount = groupOf.Count(g => g == groupOf[i]), PerspectiveGroup = groupOf[i] })
            .ToList();
    }

    /// <summary>
    /// Some sets call their stops only by number («1», «21»: Kaufmann TruhenOrgel, 8 Nov 2026) and put the real name on the
    /// rank («A - Dry: Bordone 8 B»): the stop, and the drawstop switch showing the same number, take the rank's name.
    /// </summary>
    private static void NameFromRankWhenNumber(GoStop stop, HwObject rank, ConversionContext context)
    {
        if (!IsBareNumber(stop.Name)) return;
        string fromRank = StripPerspective(GetAttrStr(rank, "Name", "b", "")).Trim();
        if (fromRank.Length == 0 || IsBareNumber(fromRank)) return;
        string number = stop.Name;
        stop.Name = fromRank;
        foreach (int sw in stop.SwitchRefs)
            if (sw > 0 && sw <= context.GoOrgan.Switches.Count && context.GoOrgan.Switches[sw - 1] is { } s
                && (IsBareNumber(s.Name) || s.Name.Trim() == number))
                s.Name = fromRank;
    }

    internal static bool IsBareNumber(string name) => name.Trim() is { Length: > 0 } n && n.All(char.IsAsciiDigit);

    /// <summary>
    /// Drops the "DIR - " / "DIFF - " / "DIST - " microphone prefix of a rank name; and, when the name goes on with a short
    /// label and a colon ("A - Dry: Bordone 8 B", "B - Diffuse: Bordone 8 B", 8 Nov 2026), that label too: it names the microphone as well.
    /// </summary>
    internal static string StripPerspective(string rankName)
    {
        int dash = rankName.IndexOf(" - ", StringComparison.Ordinal);
        if (dash < 0) return rankName;
        string rest = rankName[(dash + 3)..];
        int colon = rest.IndexOf(": ", StringComparison.Ordinal);
        return colon is > 0 and <= 24 ? rest[(colon + 2)..] : rest;
    }

    /// <param name="firstNote">Only the pipes from this note (a lever position that sounds a part of the rank)</param>
    /// <param name="lastNote">Only the pipes up to this note</param>
    private GoRank? BuildRank(HwObject hwRank, HwObject? stopRank, ConversionContext context, string? perspectiveKey = null,
        int firstNote = int.MinValue, int lastNote = int.MaxValue)
    {
        double basePitchHz = context.HwGraph.BasePitchHz;

        // Pipe_SoundEngine01: b=RankID, d=NormalMIDINoteNumber
        var hwPipes = _index.PipesByRank[hwRank.Id]
            .OrderBy(p => GetAttr(p, "NormalMIDINoteNumber", "d"))
            .ToList();

        if (hwPipes.Count == 0)
        {
            context.LogWarning($"Rank '{GetAttrStr(hwRank, "Name", "b")}' has no pipes");
            return null;
        }

        // Like OdfEdit: store pipes by MIDI note, count only real pipes
        var pipesByMidi = new SortedDictionary<int, HwObject>();
        foreach (var hwPipe in hwPipes)
        {
            int midi = GetAttr(hwPipe, "NormalMIDINoteNumber", "d", 60);
            if (midi >= firstNote && midi <= lastNote) pipesByMidi[midi] = hwPipe;
        }

        if (pipesByMidi.Count == 0) return null;

        int firstMidi = pipesByMidi.Keys.First();

        // Pipe: f=Pitch_Tempered_RankBasePitch64ftHarmonicNum
        int rankHarmonic = 8;
        var firstPipe = pipesByMidi.Values.First();
        int pipeHarmonic = GetAttr(firstPipe, "Pitch_Tempered_RankBasePitch64ftHarmonicNum", "f", 8);
        if (pipeHarmonic > 0) rankHarmonic = pipeHarmonic;

        var goRank = new GoRank
        {
            Name = GetAttrStr(hwRank, "Name", "b", "Rank"),
            FirstMidiNoteNumber = firstMidi,
            HarmonicNumber = rankHarmonic,
            WindchestGroupIndex = ResolveWindchestIndex(pipesByMidi.Values, context),
        };

        // One pipe per semitone from the first MIDI note: a note the rank has no pipe for (the C# of a short octave)
        // is a DUMMY pipe. 14 Nov 2026, Azzio: the pipes were packed one after the other like OdfEdit does, so above
        // the missing C# every key played the pipe of the next note, a semitone sharp
        int lastMidi = pipesByMidi.Keys.Last();
        for (int midi = firstMidi; midi <= lastMidi; midi++)
        {
            int pipeNumber = midi - firstMidi + 1;
            goRank.Pipes.Add(pipesByMidi.TryGetValue(midi, out var hwPipe)
                ? BuildPipe(hwPipe, pipeNumber, midi, rankHarmonic, basePitchHz, context, perspectiveKey)
                : new GoPipe { PipeNumber = pipeNumber, SamplePath = "DUMMY" });
        }
        goRank.NumberOfLogicalPipes = goRank.Pipes.Count;


        return goRank;
    }

    private GoPipe BuildPipe(HwObject hwPipe, int pipeNumber, int pipeMidi,
        int rankHarmonic, double basePitchHz, ConversionContext context, string? perspectiveKey = null)
    {
        var goPipe = new GoPipe
        {
            PipeNumber = pipeNumber,
            SamplePath = "DUMMY", // will be resolved below
            LoadRelease = true,
        };

        // Layer: b=PipeID; AttackSample: b=LayerID
        var layers = _index.LayersByPipe[hwPipe.Id]
            .OrderBy(l => l.Id)
            .ToList();

        if (layers.Count == 0)
        {
            context.LogWarning($"Pipe {pipeMidi} has no layers");
            return goPipe;
        }

        var firstLayer = layers[0];
        BuildWindStep.Give(goPipe, hwPipe, firstLayer);

        var attackSamples = _index.AttacksByLayer[firstLayer.Id]
            .OrderBy(a => a.Id)
            .ToList();

        if (attackSamples.Count == 0)
        {
            context.LogWarning($"Pipe {pipeMidi} layer {firstLayer.Id} has no attack samples");
            return goPipe;
        }

        // AttackSample: c=SampleID; Sample: c=SampleFilename, b=InstallationPackageID
        var firstAttack = attackSamples[0];
        int sampleId = GetAttr(firstAttack, "SampleID", "c");
        var sample = context.HwGraph.GetObject("Sample", sampleId);

        string samplePath = string.Empty;
        if (sample != null)
        {
            samplePath = _files.SamplePath(sample);
        }

        goPipe.SamplePath = samplePath;

        // Layer: h=AmpLvl_LevelAdjustDecibels (dB) → GO Gain (dB), clamped to min -5 like OdfEdit
        float pipeGain = GetAttrFlt(firstLayer, "AmpLvl_LevelAdjustDecibels", "h");
        if (pipeGain != 0)
            goPipe.Gain = Math.Max(pipeGain, -5f);

        // ===== CRITICAL: PITCH TUNING CALCULATION =====
        CalculatePipePitch(hwPipe, sample, firstAttack, goPipe, pipeMidi, rankHarmonic, basePitchHz, context, perspectiveKey);

        // ReleaseSample: b=LayerID, c=SampleID, q=ReleaseSelCriteria_LatestKeyReleaseTimeMs
        // Like OdfEdit: use explicit releases with LoadRelease=N
        var releaseSamples = _index.ReleasesByLayer[firstLayer.Id]
            .OrderBy(r => r.Id)
            .ToList();

        if (releaseSamples.Count > 0)
        {
            goPipe.LoadRelease = false; // explicit releases, like OdfEdit

            foreach (var rel in releaseSamples)
            {
                int relSampleId = GetAttr(rel, "SampleID", "c");
                var relSample = context.HwGraph.GetObject("Sample", relSampleId);
                string relPath = relSample != null ? _files.SamplePath(relSample) : "";
                if (!string.IsNullOrEmpty(relPath))
                {
                    goPipe.Releases.Add(new GoPipeRelease
                    {
                        SamplePath = relPath,
                        MaxKeyPressTime = GetAttr(rel, "ReleaseSelCriteria_LatestKeyReleaseTimeMs", "q", -1),
                        // the set's own fade from the held sound into the release (20/45/100 ms in 20 server sets, 18 Dec
                        // 2026): without it the engine used its default one
                        ReleaseCrossfadeLength = (int)Math.Clamp(Math.Round(GetAttrFlt(rel, "ReleaseCrossfadeLengthMs", "n")), 0, 3000),
                    });
                }
            }
        }

        // Additional attack samples (velocity layers)
        for (int i = 1; i < attackSamples.Count; i++)
        {
            var atk = attackSamples[i];
            int atkSampleId = GetAttr(atk, "SampleID", "c");
            var atkSample = context.HwGraph.GetObject("Sample", atkSampleId);
            string atkPath = atkSample != null ? _files.SamplePath(atkSample) : "";
            if (!string.IsNullOrEmpty(atkPath))
            {
                goPipe.Attacks.Add(new GoPipeAttack
                {
                    SamplePath = atkPath,
                    AttackVelocity = GetAttr(atk, "AttackSelCriteria_HighestVelocity", "h"),
                    MaxKeyPressTime = -1,
                });
            }
        }

        // Loop points from sample metadata
        if (sample != null && !string.IsNullOrEmpty(goPipe.SamplePath) && !goPipe.IsDummy)
        {
            TryLoadLoopPoints(goPipe, context);
        }

        return goPipe;
    }

    private void CalculatePipePitch(HwObject hwPipe, HwObject? sample, HwObject firstAttack,
        GoPipe goPipe, int pipeMidi, int rankHarmonic, double basePitchHz, ConversionContext context, string? perspectiveKey = null)
    {
        // Pipe: m=Pitch_OriginalOrgan_PitchHz, f=Pitch_Tempered_RankBasePitch64ftHarmonicNum
        // Sample: d=Pitch_SpecificationMethodCode, f=Pitch_NormalMIDINoteNumber, g=Pitch_ExactSamplePitch
        int specMethodCode = 0;
        int sampleMidiNote = 0;
        int sampleHarmonic = 8;
        double samplePitchHz = 0;
        double pipePitchHz = GetAttrDbl(hwPipe, "Pitch_OriginalOrgan_PitchHz", "m");
        int pipeHarmonic = GetAttr(hwPipe, "Pitch_Tempered_RankBasePitch64ftHarmonicNum", "f", rankHarmonic);
        double midiPitchFraction = 0;

        if (sample != null)
        {
            // Sample: e=Pitch_RankBasePitch64ftHarmonicNum
            specMethodCode = GetAttr(sample, "Pitch_SpecificationMethodCode", "d");
            sampleMidiNote = GetAttr(sample, "Pitch_NormalMIDINoteNumber", "f");
            sampleHarmonic = GetAttr(sample, "Pitch_RankBasePitch64ftHarmonicNum", "e", 8);
            samplePitchHz = GetAttrDbl(sample, "Pitch_ExactSamplePitch", "g");
        }

        var specMethod = (PitchSpecificationMethod)specMethodCode;

        // WAV metadata when Hauptwerk says so, or when it says nothing (compacted files omit the
        // code). Methods 3 and 4 carry the pitch in the XML and Hauptwerk ignores the file then.
        if (specMethod == PitchSpecificationMethod.FromSampleMetadata
            || (specMethod == PitchSpecificationMethod.None && context.Options.PitchFromSampleMetadata))
        {
            string fullPath = _files.FullPath(goPipe.SamplePath);
            if (!string.IsNullOrEmpty(fullPath))
            {
                var wavMeta = _files.Metadata(fullPath);
                if (wavMeta != null && wavMeta.MidiUnityNote > 0)
                {
                    sampleMidiNote = wavMeta.MidiUnityNote;
                    midiPitchFraction = wavMeta.MidiPitchFraction;
                    sampleHarmonic = 8; // the file states the sounding pitch
                    specMethod = PitchSpecificationMethod.FromSampleMetadata;
                }
            }
        }

        // Try reading MIDI note from filename if enabled
        if (context.Options.PitchFromSampleFilename && sampleMidiNote == 0)
        {
            string fileName = Path.GetFileNameWithoutExtension(goPipe.SamplePath);
            if (fileName.Length >= 3 && int.TryParse(fileName[..3], out int filenameMidi)
                && filenameMidi >= 1 && filenameMidi <= 128)
            {
                sampleMidiNote = filenameMidi;
                if (specMethod == PitchSpecificationMethod.None)
                    specMethod = PitchSpecificationMethod.FromAttributes;
            }
        }

        // Calculate pitch tuning
        var pitchContext = new PipePitchContext
        {
            PipeMidiNote = pipeMidi,
            SpecMethod = specMethod,
            SampleMidiNote = sampleMidiNote,
            SamplePitchHz = samplePitchHz,
            PipePitchHz = pipePitchHz,
            HarmonicNumber = pipeHarmonic,
            SampleHarmonicNumber = sampleHarmonic,
            // Pipe: e=Pitch_Tempered_BaseTuningSchemeCode, g=Pitch_Tempered_BaseTuningDeviation
            TuningScheme = GetAttr(hwPipe, "Pitch_Tempered_BaseTuningSchemeCode", "e"),
            TuningDeviation = GetAttrDbl(hwPipe, "Pitch_Tempered_BaseTuningDeviation", "g"),
            OrganBasePitchHz = basePitchHz,
            MidiPitchFraction = midiPitchFraction,
            MeasuredSampleOffsetCents = specMethod == PitchSpecificationMethod.FromAttributes && _pitchAligner != null
                ? _pitchAligner.PipeOffset(hwPipe, sampleMidiNote, sampleHarmonic, _files.FullPath(goPipe.SamplePath),
                    perspectiveKey == null ? null : $"{perspectiveKey}/{pipeMidi}")
                : 0,
        };

        var result = _pitchCalc.CalculatePipePitchTuning(pitchContext);

        if (!result.IsValid)
        {
            // Typically the extension pipes of a rank re-using a sample many octaves away: MissingNotesFiller
            // moves them to a twin rank that carries the whole octaves (beyond 3600 cents they become DUMMY there)
            goPipe.PitchTuning = (float)result.PitchTuningCents;
            return;
        }

        if (result.PitchTuningCents != 0)
            goPipe.PitchTuning = (float)result.PitchTuningCents;

        if (result.PipeHarmonicNumber != 0 && result.PipeHarmonicNumber != rankHarmonic)
            goPipe.HarmonicNumber = result.PipeHarmonicNumber;
    }

    private void TryLoadLoopPoints(GoPipe goPipe, ConversionContext context)
    {
        string fullPath = _files.FullPath(goPipe.SamplePath);
        if (string.IsNullOrEmpty(fullPath)) return;

        var wavMeta = _files.Metadata(fullPath);
        if (wavMeta?.Loops != null)
        {
            foreach (var loop in wavMeta.Loops)
            {
                goPipe.Loops.Add(new GoPipeLoop
                {
                    LoopStart = loop.LoopStart,
                    LoopEnd = loop.LoopEnd,
                });
            }
        }
    }

    /// <summary>ODF path of a HW Sample: ..\OrganInstallationPackages\NNNNNN\file (relative to the .organ).</summary>
    internal static string ResolveSamplePath(HwObject sample, ConversionContext context)
    {
        string file = GetAttrStr(sample, "SampleFilename", "c");
        if (string.IsNullOrEmpty(file)) return string.Empty;
        int installPkgId = GetAttr(sample, "InstallationPackageID", "b");
        return context.Paths.Resolve(installPkgId, file);
    }

    /// <summary>Absolute on-disk path of an ODF sample path (for WAV metadata), or empty if not found.</summary>
    internal static string ResolveFullSamplePath(string samplePath, ConversionContext context)
    {
        if (string.IsNullOrEmpty(samplePath) || samplePath == "DUMMY") return string.Empty;

        if (Path.IsPathRooted(samplePath))
            return Ripieno.Core.Io.OrganFiles.Exists(samplePath) ? samplePath : string.Empty;

        // ODF paths are relative to the folder of the generated .organ file
        string? baseDir = !string.IsNullOrEmpty(context.Options.OutputPath)
            ? Path.GetDirectoryName(Path.GetFullPath(context.Options.OutputPath))
            : Path.GetDirectoryName(context.Options.HwOdfPath);
        if (string.IsNullOrEmpty(baseDir)) return string.Empty;

        string combined = Path.GetFullPath(Path.Combine(baseDir, Ripieno.Core.Io.OrganPath.Local(samplePath)));
        return Ripieno.Core.Io.OrganFiles.Exists(combined) ? combined : string.Empty;
    }

    private Dictionary<int, int>? _pipeEnclosure; // HW PipeID -> HW EnclosureID

    /// <summary>
    /// Windchest of a rank: the one bound to the enclosure that contains its pipes
    /// (EnclosurePipe rows), otherwise the open-air windchest (1).
    /// </summary>
    private int ResolveWindchestIndex(IEnumerable<HwObject> hwPipes, ConversionContext context)
    {
        _pipeEnclosure ??= context.HwGraph.GetObjectsByType("EnclosurePipe")
            .GroupBy(ep => GetAttr(ep, "PipeID", "b"))
            .Where(g => g.Key > 0)
            .ToDictionary(g => g.Key, g => GetAttr(g.First(), "EnclosureID", "a"));

        foreach (var pipe in hwPipes)
        {
            if (_pipeEnclosure.TryGetValue(pipe.Id, out int encId) && encId > 0)
            {
                int goEnc = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Enclosure", encId));
                if (goEnc > 0 && goEnc <= context.GoOrgan.Enclosures.Count)
                    return BuildWindchestsStep.WindchestForEnclosure(goEnc);
            }
        }
        return 1;
    }

    /// <summary>A stop whose StopRank rows are all noise actions (e.g. Sonus Paradisi "Stop: Noises: Blower").</summary>
    private bool IsNoiseOnlyStop(HwObject hwStop, ConversionContext context)
    {
        var rows = _index.StopRanksByStop[hwStop.Id].ToList();
        return rows.Count > 0 && rows.All(sr => GetAttr(sr, "ActionTypeCode", "f", 1) != 1 || GetAttr(sr, "ActionEffectCode", "g", 1) != 1);
    }

    /// <summary>Hauptwerk key-action noise pseudo-stops ("DivisionKeyAction_01").</summary>
    public static bool IsKeyActionNoiseStop(string name) =>
        name.StartsWith("DivisionKeyAction", StringComparison.OrdinalIgnoreCase);
}
