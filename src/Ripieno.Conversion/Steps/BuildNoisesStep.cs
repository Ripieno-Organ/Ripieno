using Ripieno.Core.Audio;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Models.Hw;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

/// <summary>
/// The noises of a Hauptwerk set - blower, drawstop actions, key actions - as GrandOrgue stops,
/// the way OdfEdit converts them (GO_ODF_build_Switch_effects_object, GO_ODF_build_Manual_noise_object):
/// <list type="bullet">
/// <item>blower: a stop with one sustained pipe, always on (DefaultToEngaged, GCState=-1);</item>
/// <item>drawstop action: per stop a one-pipe "effects" stop driven by the stop's own switch
///   (GOStop::IsForEffects: on = attack, off = release), Percussive + HasIndependentRelease, so the
///   pull noise is the attack and the push noise the independent release;</item>
/// <item>key action: per keyboard a stop with one pipe per key (press = attack, release =
///   independent release), always on and untouched by General Cancel.</item>
/// </list>
/// Every noise stop is hidden and carries the comment <c>;RipienoNoise=Kind</c> for the player.
/// Two ways sample sets wire their noises are read: Sonus Paradisi style StopRank rows
/// (ActionTypeCode 21 = stop action with ActionEffectCode 1 sustain / 2 engage / 3 disengage,
/// ActionTypeCode 1 with effect 2/3 = key press/release in DivisionKeyAction stops) and the
/// pallet-switch style (Prague: noise pipes keyed by ControllingPalletSwitchID, fed by
/// SwitchLinkage engage/disengage pulses from the drawknob or key switch).
/// </summary>
public class BuildNoisesStep : IConversionStep
{
    public string Name => "Build Noises";

    private readonly WavMetadataReader _wavReader = new();

    private sealed class NoisePair
    {
        public HwObject? Attack;
        public HwObject? Release;
    }

    private ConversionContext _ctx = null!;
    private Dictionary<int, List<HwObject>> _layersByPipe = new();
    private Dictionary<int, List<HwObject>> _attacksByLayer = new();
    private Dictionary<int, List<HwObject>> _releasesByLayer = new();
    private Dictionary<int, List<HwObject>> _pipesByRank = new();
    private Dictionary<int, List<HwObject>> _linksFrom = new();

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        var o = context.Options;
        if (!o.ConvertBlowerNoise && !o.ConvertStopActionNoise && !o.ConvertKeyboardNoise) return Task.CompletedTask;
        if (context.GoOrgan.Manuals.Count == 0) return Task.CompletedTask;
        _ctx = context;
        Index(context.HwGraph);

        var blowers = new List<NoisePair>();
        var stopNoises = new Dictionary<int, NoisePair>();                 // GO switch -> pull/push noise
        var keyNoises = new Dictionary<int, SortedDictionary<int, NoisePair>>(); // GO manual -> midi -> press/release

        ReadStopRankNoises(context, blowers, stopNoises, keyNoises);
        ReadPalletSwitchNoises(context, blowers, stopNoises, keyNoises);

        int built = 0;
        if (o.ConvertBlowerNoise)
        {
            // The blower (the one named so first), plus a looped room noise named so (Szczecinek's Ambient.wav). Not every
            // always-on candidate: Friesach/Giubiasco list drawstop clicks and BlankLoop placeholders that way, Veendam a
            // tremulant noise (8 Dec 2026). The knock of a tremulant's lever is never one (27 Dec 2026, Prudhoe Methodist: it passed
            // for the blower, and Ripieno did not give the organ its own)
            var always = blowers.Where(b => b.Attack != null && (IsNamedBlower(b.Attack) || !IsNamed(b.Attack, SaysTremulant))).DistinctBy(b => b.Attack!.Id)
                .OrderBy(b => IsNamedBlower(b.Attack) ? 0 : 1).ToList();
            foreach (var b in always) context.LogInfo("Rumore sempre acceso: " + Describe(b.Attack!));
            if (always.Count > 0)
            {
                var first = always[0];
                built += BuildBlower(first, IsNamed(first.Attack, AmbientWords.IsMatch) && !IsNamedBlower(first.Attack) ? "Rumore: ambiente" : "Rumore: elettroventilatore",
                    Copies(first, always)) ? 1 : 0;
                if (IsNamedBlower(first.Attack)
                    && always.Skip(1).FirstOrDefault(b => !SameSound(b, first) && IsNamed(b.Attack, AmbientWords.IsMatch) && IsLoopedSound(b.Attack!)) is { } room)
                    built += BuildBlower(room, "Rumore: ambiente", Copies(room, always)) ? 1 : 0;
            }
        }
        if (o.ConvertStopActionNoise)
            foreach (var (sw, pair) in stopNoises.OrderBy(p => p.Key)) built += BuildStopNoise(sw, pair) ? 1 : 0;
        if (o.ConvertKeyboardNoise)
            foreach (var (manual, keys) in keyNoises.OrderBy(p => p.Key)) built += BuildKeyNoise(manual, keys) ? 1 : 0;

        if (built > 0) context.LogInfo($"Created {built} noise stops (blower, drawstop and key actions)");
        return Task.CompletedTask;
    }

    // ------------------------------------------------------------------ reading Hauptwerk

    private static int A(HwObject o, string name, string code, int def = 0) => HwDisplayResolver.A(o, name, code, def);

    private void Index(HwObjectGraph graph)
    {
        _layersByPipe = Group(graph.GetObjectsByType("Pipe_SoundEngine01_Layer"), l => A(l, "PipeID", "b"));
        _attacksByLayer = Group(graph.GetObjectsByType("Pipe_SoundEngine01_AttackSample"), a => A(a, "LayerID", "b"));
        _releasesByLayer = Group(graph.GetObjectsByType("Pipe_SoundEngine01_ReleaseSample"), r => A(r, "LayerID", "b"));
        _pipesByRank = Group(graph.GetObjectsByType("Pipe_SoundEngine01"), p => A(p, "RankID", "b"));
        _linksFrom = Group(graph.GetObjectsByType("SwitchLinkage"), l => A(l, "SourceSwitchID", "a"));
    }

    private static Dictionary<int, List<HwObject>> Group(IEnumerable<HwObject> objects, Func<HwObject, int> key) =>
        objects.GroupBy(key).ToDictionary(g => g.Key, g => g.OrderBy(x => x.Id).ToList());

    /// <summary>The pipe of a rank sounding at <paramref name="midi"/>; a one-pipe rank answers with its pipe.</summary>
    private HwObject? PipeAt(int rankId, int midi)
    {
        if (!_pipesByRank.TryGetValue(rankId, out var pipes) || pipes.Count == 0) return null;
        if (pipes.Count == 1) return pipes[0];
        return pipes.FirstOrDefault(p => A(p, "NormalMIDINoteNumber", "d", 60) == midi);
    }

    /// <summary>Sonus Paradisi wiring: StopRank rows with an action type/effect.</summary>
    private void ReadStopRankNoises(ConversionContext context, List<NoisePair> blowers,
        Dictionary<int, NoisePair> stopNoises, Dictionary<int, SortedDictionary<int, NoisePair>> keyNoises)
    {
        var graph = context.HwGraph;
        foreach (var sr in graph.GetObjectsByType("StopRank").OrderBy(s => s.Id))
        {
            int type = A(sr, "ActionTypeCode", "f", 1), effect = A(sr, "ActionEffectCode", "g", 1);
            if (type == 1 && effect == 1) continue; // an ordinary rank mapping
            var stop = graph.GetObject("Stop", A(sr, "StopID", "a"));
            if (stop == null) continue;
            int rankId = A(sr, "RankID", "d");
            int first = A(sr, "MIDINoteNumOfFirstMappedDivisionInputNode", "h", 36);
            int count = A(sr, "NumberOfMappedDivisionInputNodes", "i", 1);
            int increment = A(sr, "MIDINoteNumIncrementFromDivisionToRank", "j", 0);

            if (type == 21)
            {
                var pipe = PipeAt(rankId, first + increment);
                if (pipe == null) continue;
                if (effect == 1) { blowers.Add(new NoisePair { Attack = pipe }); continue; }
                int sw = GoSwitchOfStop(stop);
                if (sw <= 0) continue;
                var pair = stopNoises.TryGetValue(sw, out var p) ? p : stopNoises[sw] = new NoisePair();
                Place(pair, pipe, release: effect == 3);
            }
            else if (type == 1 && effect is 2 or 3)
            {
                int manual = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Division", A(stop, "DivisionID", "c")));
                if (manual < 0 || manual >= context.GoOrgan.Manuals.Count) continue;
                for (int n = first; n < first + Math.Max(1, count); n++)
                {
                    var pipe = PipeAt(rankId, n + increment);
                    if (pipe != null) Place(KeyPair(keyNoises, manual, n), pipe, release: effect == 3);
                }
            }
        }
    }

    /// <summary>
    /// Pallet-switch wiring (Prague): pipes of ranks no ordinary stop plays, each started by its own
    /// switch, which a SwitchLinkage pulses when a drawknob or a key moves (engage code 4 = on the
    /// source's engage, 7 = on its disengage). A pipe whose switch is a clickable knob is the blower.
    /// </summary>
    private void ReadPalletSwitchNoises(ConversionContext context, List<NoisePair> blowers,
        Dictionary<int, NoisePair> stopNoises, Dictionary<int, SortedDictionary<int, NoisePair>> keyNoises)
    {
        var graph = context.HwGraph;
        var playedRanks = graph.GetObjectsByType("StopRank")
            .Where(sr => A(sr, "ActionTypeCode", "f", 1) == 1 && A(sr, "ActionEffectCode", "g", 1) == 1)
            .Select(sr => A(sr, "RankID", "d")).ToHashSet();
        var linksTo = graph.GetObjectsByType("SwitchLinkage").GroupBy(l => A(l, "DestSwitchID", "b")).ToDictionary(g => g.Key, g => g.ToList());
        var keyOf = new Dictionary<int, (int Manual, int Midi)>();
        foreach (var k in graph.GetObjectsByType("KeyboardKey"))
        {
            int manual = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Keyboard", A(k, "KeyboardID", "a")));
            if (manual >= 0) keyOf.TryAdd(A(k, "SwitchID", "b"), (manual, A(k, "NormalMIDINoteNumber", "c", 60)));
        }
        foreach (var d in graph.GetObjectsByType("DivisionInput"))
        {
            int manual = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Division", A(d, "DivisionID", "a")));
            if (manual >= 0) keyOf.TryAdd(A(d, "SwitchID", "b"), (manual, A(d, "NormalMIDINoteNumber", "c", 60)));
        }

        foreach (var (rankId, pipes) in _pipesByRank.OrderBy(p => p.Key))
        {
            if (playedRanks.Contains(rankId)) continue;
            foreach (var pipe in pipes)
            {
                int pallet = A(pipe, "ControllingPalletSwitchID", "c");
                if (pallet <= 0) continue;
                if (!linksTo.TryGetValue(pallet, out var links))
                {
                    if (keyOf.TryGetValue(pallet, out var key)) Place(KeyPair(keyNoises, key.Manual, key.Midi), pipe, IsReleaseOnly(pipe));
                    // a clickable knob, or a switch on from the start with no knob playing a looped sound (Szczecinek:
                    // «Blower», «NoiseSwitch»); Friesach has such switches on drawstop clicks and BlankLoop placeholders too
                    else if (graph.GetObject("Switch", pallet) is { } knob
                             && (HwDisplayResolver.B(knob, "Clickable", "i")
                                 || (HwDisplayResolver.B(knob, "DefaultToEngaged", "e") && IsLoopedSound(pipe))))
                        blowers.Add(new NoisePair { Attack = pipe });
                    continue;
                }
                foreach (var link in links)
                {
                    int engage = A(link, "EngageLinkActionCode", "f", 1), disengage = A(link, "DisengageLinkActionCode", "g", 2);
                    bool release = (engage == 7 && disengage == 4) || HwDisplayResolver.S(link, "SourceSwitchLinkIfEngaged", "d") == "N";
                    if (!release && !(engage == 4 && disengage == 7)) continue;
                    int source = A(link, "SourceSwitchID", "a");
                    if (keyOf.TryGetValue(source, out var key))
                        Place(KeyPair(keyNoises, key.Manual, key.Midi), pipe, release);
                    else if (FollowToGoSwitch(source) is var sw and > 0)
                        Place(stopNoises.TryGetValue(sw, out var p) ? p : stopNoises[sw] = new NoisePair(), pipe, release);
                }
            }
        }
    }

    /// <summary>The GrandOrgue switch a Hauptwerk drawknob ends up driving: itself, or one its plain linkages lead to.</summary>
    private int FollowToGoSwitch(int hwSwitch)
    {
        var from = _linksFrom;
        var seen = new HashSet<int>();
        var queue = new Queue<(int Switch, int Depth)>();
        queue.Enqueue((hwSwitch, 0));
        while (queue.Count > 0)
        {
            var (sw, depth) = queue.Dequeue();
            if (!seen.Add(sw)) continue;
            int go = _ctx.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Switch", sw));
            if (go > 0) return go;
            if (depth >= 4 || !from.TryGetValue(sw, out var links)) continue;
            foreach (var l in links)
            {
                int engage = A(l, "EngageLinkActionCode", "f", 1);
                if (engage is 4 or 7) continue; // pulses drive noises, not the stop
                queue.Enqueue((A(l, "DestSwitchID", "b"), depth + 1));
            }
        }
        return 0;
    }

    private int GoSwitchOfStop(HwObject stop) =>
        FollowToGoSwitch(A(stop, "ControllingSwitchID", "d"));

    private static NoisePair KeyPair(Dictionary<int, SortedDictionary<int, NoisePair>> keyNoises, int manual, int midi)
    {
        if (!keyNoises.TryGetValue(manual, out var keys)) keyNoises[manual] = keys = new SortedDictionary<int, NoisePair>();
        if (!keys.TryGetValue(midi, out var pair)) keys[midi] = pair = new NoisePair();
        return pair;
    }

    /// <summary>
    /// OdfEdit's noise kind check: a "press" pipe whose attack is a Blank sample (Piotr Grabowski sets)
    /// carries its sound in the release, so it is the release noise. The first pipe per slot wins.
    /// </summary>
    private void Place(NoisePair pair, HwObject pipe, bool release)
    {
        if (!release && IsReleaseOnly(pipe)) release = true;
        if (release) pair.Release ??= pipe;
        else pair.Attack ??= pipe;
    }

    private bool IsReleaseOnly(HwObject pipe)
    {
        var attack = FirstLayer(pipe) is { } layer && _attacksByLayer.TryGetValue(layer.Id, out var a) ? a.FirstOrDefault() : null;
        var sample = attack != null ? _ctx.HwGraph.GetObject("Sample", A(attack, "SampleID", "c")) : null;
        string file = sample != null ? HwDisplayResolver.S(sample, "SampleFilename", "c") ?? "" : "";
        return file.Contains("Blank", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A pipe whose attack is a real (not «Blank») sample with a loop: a sound that goes on, like a blower or a room.</summary>
    private bool IsLoopedSound(HwObject pipe)
    {
        var attack = FirstLayer(pipe) is { } layer && _attacksByLayer.TryGetValue(layer.Id, out var a) ? a.FirstOrDefault() : null;
        string path = attack != null ? SamplePath(attack) : "";
        if (path.Length == 0 || path.Contains("Blank", StringComparison.OrdinalIgnoreCase)) return false;
        string full = BuildStopsStep.ResolveFullSamplePath(path, _ctx);
        return full.Length > 0 && _wavReader.ReadMetadata(full)?.Loops is { Count: > 0 };
    }

    private static readonly System.Text.RegularExpressions.Regex AmbientWords =
        new("ambien|room|kirche|chiesa|church|raum", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>A pipe whose switch, rank or sample is called a blower: it becomes «Rumore: elettroventilatore» before the others.</summary>
    private bool IsNamedBlower(HwObject? pipe) => IsNamed(pipe, Ripieno.Core.Models.Go.GoNoise.SaysBlower);

    private static bool SaysTremulant(string name) => name.Contains("tremul", StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether the switch, rank or sample file of <paramref name="pipe"/> is named as <paramref name="says"/> recognises.</summary>
    private bool IsNamed(HwObject? pipe, Func<string, bool> says)
    {
        if (pipe == null) return false;
        var g = _ctx.HwGraph;
        var attack = FirstLayer(pipe) is { } layer && _attacksByLayer.TryGetValue(layer.Id, out var a) ? a.FirstOrDefault() : null;
        string?[] names =
        [
            g.GetObject("Switch", A(pipe, "ControllingPalletSwitchID", "c")) is { } s ? HwDisplayResolver.S(s, "Name", "b") : null,
            g.GetObject("Rank", A(pipe, "RankID", "b")) is { } r ? HwDisplayResolver.S(r, "Name", "b") : null,
            attack != null && g.GetObject("Sample", A(attack, "SampleID", "c")) is { } smp ? HwDisplayResolver.S(smp, "SampleFilename", "c") : null,
        ];
        return names.Any(n => n != null && says(n));
    }

    /// <summary>The always-on pipes (this one included) that play the same attack sample as <paramref name="noise"/>.</summary>
    private int Copies(NoisePair noise, IEnumerable<NoisePair> always) => Math.Max(1, always.Count(b => SameSound(b, noise)));

    private bool SameSound(NoisePair a, NoisePair b)
    {
        string first = AttackFile(a.Attack), second = AttackFile(b.Attack);
        return first.Length > 0 && string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    }

    private string AttackFile(HwObject? pipe)
    {
        var attack = FirstLayer(pipe) is { } layer && _attacksByLayer.TryGetValue(layer.Id, out var a) ? a.FirstOrDefault() : null;
        return attack != null ? SamplePath(attack) : "";
    }

    /// <summary>
    /// One always-on noise pipe as Hauptwerk defines it, for the conversion log: what decides its level (layers, the
    /// level of each, the control that scales it, the air flow it sounds at) and where it is wired. 8 Dec 2026: Szczecinek's
    /// blower came out about 6 dB under Hauptwerk's and only the set says why.
    /// </summary>
    private string Describe(HwObject pipe)
    {
        var g = _ctx.HwGraph;
        int pallet = A(pipe, "ControllingPalletSwitchID", "c");
        string switchName = g.GetObject("Switch", pallet) is { } sw ? HwDisplayResolver.S(sw, "Name", "b") ?? "" : "";
        string rankName = g.GetObject("Rank", A(pipe, "RankID", "b")) is { } r ? HwDisplayResolver.S(r, "Name", "b") ?? "" : "";
        var layers = _layersByPipe.GetValueOrDefault(pipe.Id) ?? [];
        var text = new System.Text.StringBuilder(
            $"canna {pipe.Id}, interruttore {pallet} «{switchName}», rango «{rankName}», vento da {A(pipe, "WindSupply_SourceWindCompartmentID", "r")}, {layers.Count} layer");
        foreach (var layer in layers)
        {
            var attacks = _attacksByLayer.GetValueOrDefault(layer.Id) ?? [];
            text.Append(System.FormattableString.Invariant(
                $"; layer {A(layer, "PipeLayerNumber", "c")}: {layer.GetFloat("AmpLvl_LevelAdjustDecibels", layer.GetFloat("h")):0.0} dB, media {layer.GetFloat("AmpLvl_SoundMeanAmpLevelPreScaledForVirtOutPos", layer.GetFloat("g")):0.###}, scala da controllo {Control(A(layer, "AmpLvl_ScalingContinuousControlID", "s"))}, flusso {layer.GetFloat("AmpLvl_PctOfReferenceAirFlowRateAtWhichPipeBeginsToSound", layer.GetFloat("k")):0}-{layer.GetFloat("AmpLvl_PctOfReferenceAirFlowRateAtWhichPipeAtMaxAmplitude", layer.GetFloat("l")):0} %, bilanciamento {layer.GetFloat("AmpLvl_StereoBalanceAdjustPercent", layer.GetFloat("r")):0} %, {attacks.Count} attacchi ({string.Join(", ", attacks.Select(SamplePath))})"));
        }
        return text.ToString();
    }

    /// <summary>A continuous control by id with its name and the value it starts at (0-127), or «nessuno».</summary>
    private string Control(int id) =>
        id <= 0 ? "nessuno"
        : _ctx.HwGraph.GetObject("ContinuousControl", id) is { } c
            ? System.FormattableString.Invariant($"{id} «{HwDisplayResolver.S(c, "Name", "b")}» predefinito {c.GetFloat("DefaultValue", c.GetFloat("f")):0}")
            : $"{id} (non trovato)";

    private HwObject? FirstLayer(HwObject? pipe) =>
        pipe != null && _layersByPipe.TryGetValue(pipe.Id, out var layers) ? layers.FirstOrDefault() : null;

    // ------------------------------------------------------------------ building GrandOrgue

    /// <summary>An always-on noise (blower, ambient room) as a hidden stop of the Blower kind: one switch in Settings for all.</summary>
    /// <param name="copies">
    /// How many always-on pipes of the set play this very sample: Hauptwerk sounds every pipe whose pallet switch is on,
    /// so n pipes of one sample are one sound n times louder (+20·log10 n dB, in phase).
    /// </param>
    private bool BuildBlower(NoisePair blower, string name, int copies = 1)
    {
        var pipe = NoisePipe(1, blower.Attack, releasePipe: null, sustained: true);
        if (pipe.IsDummy) return false;
        if (copies > 1)
        {
            pipe.Gain += (float)Math.Round(20 * Math.Log10(copies), 1);
            _ctx.LogInfo($"{name}: {copies} canne sempre accese suonano lo stesso campione, {pipe.Gain:+0.0;-0.0} dB in tutto");
        }
        var rank = NoiseRank(name, 60, percussive: false, pipe);
        var manual = _ctx.GoOrgan.Manuals[0];
        return AddStop(manual, new GoStop
        {
            Name = name,
            NoiseKind = GoNoiseKind.Blower,
            StoreInGeneral = false,
            StoreInDivisional = false,
            DefaultToEngaged = true,
            GcState = -1,
            Displayed = false,
            NumberOfAccessiblePipes = 1,
        }, rank, 1);
    }

    private bool BuildStopNoise(int goSwitch, NoisePair pair)
    {
        if (pair.Attack == null && pair.Release == null) return false;
        // A one-pipe stop is an "effects" stop in GrandOrgue: it needs a sound when it engages
        var pipe = NoisePipe(1, pair.Attack ?? pair.Release, pair.Attack != null ? pair.Release : null, sustained: false);
        if (pipe.IsDummy) return false;
        string switchName = goSwitch <= _ctx.GoOrgan.Switches.Count ? _ctx.GoOrgan.Switches[goSwitch - 1].Name : $"{goSwitch}";
        var manual = _ctx.GoOrgan.Manuals.FirstOrDefault(m => m.Stops.Any(s => s.SwitchRefs.Contains(goSwitch))) ?? _ctx.GoOrgan.Manuals[0];
        var stop = new GoStop
        {
            Name = $"Rumore registro: {switchName}",
            NoiseKind = GoNoiseKind.StopAction,
            StoreInGeneral = false,
            StoreInDivisional = false,
            Function = "And",
            SwitchCount = 1,
            Displayed = false,
            NumberOfAccessiblePipes = 1,
        };
        stop.SwitchRefs.Add(goSwitch);
        return AddStop(manual, stop, NoiseRank(stop.Name, 60, percussive: true, pipe), 1);
    }

    private bool BuildKeyNoise(int manualIndex, SortedDictionary<int, NoisePair> keys)
    {
        var manual = _ctx.GoOrgan.Manuals[manualIndex];
        int firstMidi = manual.FirstAccessibleKeyMIDINoteNumber;
        int count = Math.Clamp(manual.NumberOfLogicalKeys, 1, 192);
        var pipes = new List<GoPipe>();
        for (int k = 0; k < count; k++)
            pipes.Add(keys.TryGetValue(firstMidi + k, out var pair)
                ? NoisePipe(k + 1, pair.Attack ?? pair.Release, pair.Attack != null ? pair.Release : null, sustained: false)
                : new GoPipe { PipeNumber = k + 1, SamplePath = "DUMMY" });
        if (pipes.All(p => p.IsDummy)) return false;
        string name = $"Rumore tasti: {manual.Name}";
        return AddStop(manual, new GoStop
        {
            Name = name,
            NoiseKind = GoNoiseKind.KeyAction,
            StoreInGeneral = false,
            StoreInDivisional = false,
            DefaultToEngaged = true,
            GcState = -1,
            Displayed = false,
            NumberOfAccessiblePipes = count,
        }, NoiseRank(name, firstMidi, percussive: true, pipes.ToArray()), count);
    }

    private bool AddStop(GoManual manual, GoStop stop, GoRank rank, int pipeCount)
    {
        _ctx.GoOrgan.Ranks.Add(rank);
        stop.RankRefs.Add(new GoStopRankRef { RankNumber = _ctx.GoOrgan.Ranks.Count, PipeCount = pipeCount });
        manual.Stops.Add(stop);
        return true;
    }

    private static GoRank NoiseRank(string name, int firstMidi, bool percussive, params GoPipe[] pipes)
    {
        var rank = new GoRank
        {
            Name = name,
            FirstMidiNoteNumber = firstMidi,
            NumberOfLogicalPipes = pipes.Length,
            WindchestGroupIndex = 1,
            IsPercussive = percussive,
            HasIndependentRelease = percussive,
            AcceptsRetuning = false,
        };
        rank.Pipes.AddRange(pipes);
        return rank;
    }

    /// <summary>
    /// One GrandOrgue pipe from a Hauptwerk attack pipe (its first attack sample) and an optional
    /// release pipe: like OdfEdit, the release pipe's release samples, else its attack samples,
    /// else the attack pipe's own release samples. Gain floored at -5 dB (OdfEdit: some sets
    /// give -18 dB and the noise is lost).
    /// </summary>
    private GoPipe NoisePipe(int number, HwObject? attackPipe, HwObject? releasePipe, bool sustained)
    {
        var pipe = new GoPipe { PipeNumber = number, SamplePath = "DUMMY", AcceptsRetuning = false };
        var layer = FirstLayer(attackPipe);
        if (layer == null) return pipe;
        var attacks = _attacksByLayer.GetValueOrDefault(layer.Id) ?? [];
        string path = attacks.Select(SamplePath).FirstOrDefault(p => p.Length > 0) ?? "";
        if (path.Length == 0) return pipe;
        pipe.SamplePath = path;

        float gain = layer.GetFloat("AmpLvl_LevelAdjustDecibels", layer.GetFloat("h"));
        // Hauptwerk's own level, not OdfEdit's -5 dB floor: Szczecinek's blower and ambient are at -36 dB and at -5 they
        // covered the pipes (8 Dec 2026). GrandOrgue accepts pipe gains down to -120 dB.
        if (gain != 0) pipe.Gain = Math.Max(gain, -120f);

        var releaseLayer = FirstLayer(releasePipe);
        List<HwObject> releases =
            releaseLayer != null && _releasesByLayer.TryGetValue(releaseLayer.Id, out var rr) && rr.Count > 0 ? rr
            : releaseLayer != null && _attacksByLayer.TryGetValue(releaseLayer.Id, out var ra) && ra.Count > 0 ? ra
            : _releasesByLayer.GetValueOrDefault(layer.Id) ?? [];
        foreach (var r in releases)
        {
            string rel = SamplePath(r);
            if (rel.Length > 0) pipe.Releases.Add(new GoPipeRelease { SamplePath = rel, MaxKeyPressTime = -1 });
        }
        if (pipe.Releases.Count > 0) pipe.LoadRelease = false;

        if (sustained)
        {
            string full = BuildStopsStep.ResolveFullSamplePath(pipe.SamplePath, _ctx);
            var meta = full.Length > 0 ? _wavReader.ReadMetadata(full) : null;
            if (meta?.Loops != null)
                foreach (var loop in meta.Loops) pipe.Loops.Add(new GoPipeLoop { LoopStart = loop.LoopStart, LoopEnd = loop.LoopEnd });
        }
        return pipe;
    }

    private string SamplePath(HwObject attackOrRelease)
    {
        var sample = _ctx.HwGraph.GetObject("Sample", A(attackOrRelease, "SampleID", "c"));
        return sample != null ? BuildStopsStep.ResolveSamplePath(sample, _ctx) : "";
    }
}
