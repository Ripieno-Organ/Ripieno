using Ripieno.Core.Models.Go;

namespace Ripieno.Player.Engine.Model;

/// <summary>
/// The playing organ: manuals, stops, couplers, switches, tremulants, enclosures and combinations
/// built from a .organ file. Not thread-safe by itself: the player serialises MIDI and UI calls
/// through <see cref="Sync"/>.
/// </summary>
public sealed partial class OrganController
{
    private readonly GoOrgan _odf;
    private readonly NativeConsole _console;
    private readonly Action<int, bool> _tremulantChanged;
    private readonly Action<int, float> _windchestGainChanged;
    private readonly int[] _enclosureValues;
    private readonly OrganRanks _ranks;
    private readonly CombinationMemory _combinations;

    public OrganController(GoOrgan odf, IPipeSink sink, Action<int, bool>? tremulantChanged = null,
        Action<int, float>? windchestGainChanged = null, Action<int, float>? windchestClosedChanged = null)
    {
        _windchestClosedChanged = windchestClosedChanged ?? ((_, _) => { });
        _odf = odf;
        _console = new NativeConsole(sink);
        _tremulantChanged = tremulantChanged ?? ((_, _) => { });
        _windchestGainChanged = windchestGainChanged ?? ((_, _) => { });

        _ranks = new OrganRanks(odf);
        foreach (var r in _ranks.Ranks)
            Ranks.Add(new RankControl(_console, r.Rank.Name, r.Rank.Pipes.Count, r.FirstGlobalPipe));
        TotalPipes = _ranks.TotalPipes;
        WireReferences();

        foreach (var s in odf.Switches)
            Switches.Add(new SwitchControl(s.Name, Drawstop.ParseFunction(s.Function))
            { GcState = s.GcState, StoreInDivisional = s.StoreInDivisional, StoreInGeneral = s.StoreInGeneral, Displayed = s.Displayed });

        for (int t = 0; t < odf.Tremulants.Count; t++)
        {
            var tr = odf.Tremulants[t];
            Tremulants.Add(new TremulantControl(tr.Name, Drawstop.ParseFunction(tr.Function), t, (i, on) => _tremulantChanged(i, on))
            { GcState = tr.GcState, StoreInDivisional = tr.StoreInDivisional, StoreInGeneral = tr.StoreInGeneral, Displayed = tr.Displayed });
        }

        foreach (var m in odf.Manuals)
            Manuals.Add(new ManualControl(_console, m.Name, m.NumberOfLogicalKeys, m.FirstAccessibleKeyLogicalKeyNumber,
                m.FirstAccessibleKeyMIDINoteNumber, m.NumberOfAccessibleKeys));

        for (int mi = 0; mi < odf.Manuals.Count; mi++)
        {
            var m = odf.Manuals[mi];
            var manual = Manuals[mi];
            foreach (var s in m.Stops) manual.Stops.Add(BuildStop(s, manual));
            foreach (var c in m.Couplers) manual.Couplers.Add(BuildCoupler(c, manual));
            foreach (int t in m.TremulantRefs) if (t >= 1 && t <= Tremulants.Count) manual.Tremulants.Add(Tremulants[t - 1]);
            foreach (int s in m.SwitchRefs) if (s >= 1 && s <= Switches.Count) manual.Switches.Add(Switches[s - 1]);
        }
        BuildAddedCouplers();
        _console.Complete();

        WireSwitchRefs(Switches, odf.Switches.Select(s => s.SwitchRefs));
        for (int i = 0; i < odf.Switches.Count; i++)
            foreach (int other in odf.Switches[i].Excludes)
                if (other >= 1 && other <= Switches.Count && other != i + 1) Switches[i].AddExcluded(Switches[other - 1]);
        WireSwitchRefs(Tremulants, odf.Tremulants.Select(t => t.SwitchRefs));
        for (int mi = 0; mi < odf.Manuals.Count; mi++)
        {
            WireSwitchRefs(Manuals[mi].Stops, odf.Manuals[mi].Stops.Select(s => s.SwitchRefs));
            WireSwitchRefs(Manuals[mi].Couplers, odf.Manuals[mi].Couplers.Select(c => c.SwitchRefs));
        }

        ChooseCouplers();

        _enclosureValues = new int[odf.Enclosures.Count];
        Array.Fill(_enclosureValues, 127);
        _combinations = new CombinationMemory(odf, this);
        InitSetter();
    }

    /// <summary>Lock that MIDI and UI threads take before touching the organ.</summary>
    public object Sync { get; } = new();

    public string Name => _odf.ChurchName;
    public GoOrgan Odf => _odf;
    public int TotalPipes { get; }
    public List<RankControl> Ranks { get; } = new();
    public List<ManualControl> Manuals { get; } = new();

    /// <summary>Indexes into <see cref="Manuals"/> of the console's keyboards (<see cref="Ripieno.Core.Models.Go.ConsoleKeyboards"/>): helper manuals of the ODF left out.</summary>
    public IReadOnlyList<int> ConsoleManualIndexes => _consoleIndexes ??= Ripieno.Core.Models.Go.ConsoleKeyboards.Of(_odf).Where(i => i < Manuals.Count).ToList();
    private IReadOnlyList<int>? _consoleIndexes;

    /// <summary>The console's keyboards, lowest first: what every drawn console shows (themed, perspective, 3D, the keyboards strip).</summary>
    public IReadOnlyList<ManualControl> ConsoleManuals => _consoleManuals ??= ConsoleManualIndexes.Select(i => Manuals[i]).ToList();
    private IReadOnlyList<ManualControl>? _consoleManuals;

    /// <summary>
    /// Indexes of the manuals whose stops a drawn console shows on its jambs (6 Dec 2026, user, Norrfjärden: «come mai ci
    /// sono tutti questi manuali … negli stop?»): the console's keyboards, and a manual without keys only when it is not a
    /// copy of one of them. Lars Palo's «Full compass» manuals (VI./VII./V. Manual, a second Pedal) carry the same stops
    /// as Hauptwerk, Oberwerk, Rückpositiv and Pedal for another panel; a floating division with stops of its own (played
    /// through couplers) stays.
    /// </summary>
    public IReadOnlyList<int> StopManualIndexes => _stopIndexes ??= FindStopManuals();
    private IReadOnlyList<int>? _stopIndexes;

    private List<int> FindStopManuals()
    {
        var console = ConsoleManualIndexes;
        var names = console.Select(i => Manuals[i].PullableDrawstops.Select(d => d.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase)).ToList();
        bool Copy(int i)
        {
            var own = Manuals[i].PullableDrawstops.Select(d => d.Name.Trim()).ToList();
            return own.Count > 0 && names.Any(set => own.All(set.Contains));
        }
        return Enumerable.Range(0, Manuals.Count).Where(i => console.Contains(i) || !Copy(i)).ToList();
    }
    public List<SwitchControl> Switches { get; } = new();
    public List<TremulantControl> Tremulants { get; } = new();

    /// <summary>Every drawstop the player could see, for a plain list when panels lack bitmaps.</summary>
    public IEnumerable<Drawstop> AllDrawstops =>
        Manuals.SelectMany(m => m.Stops.Cast<Drawstop>().Concat(m.Couplers)).Concat(Tremulants).Concat(Switches);

    /// <summary>Puts every drawstop in its default state; call once the sound engine is ready.</summary>
    public void Start()
    {
        for (int mi = 0; mi < _odf.Manuals.Count; mi++)
        {
            for (int i = 0; i < _odf.Manuals[mi].Stops.Count; i++)
                Manuals[mi].Stops[i].Set(_odf.Manuals[mi].Stops[i].DefaultToEngaged);
            for (int i = 0; i < _odf.Manuals[mi].Couplers.Count; i++)
                Manuals[mi].Couplers[i].Set(_odf.Manuals[mi].Couplers[i].DefaultToEngaged);
        }
        for (int i = 0; i < Switches.Count; i++) Switches[i].Set(_odf.Switches[i].DefaultToEngaged);
        for (int i = 0; i < Tremulants.Count; i++) Tremulants[i].Set(_odf.Tremulants[i].DefaultToEngaged);
        foreach (var d in AllDrawstops) d.Update();
        for (int e = 0; e < _enclosureValues.Length; e++) ApplyEnclosure(e);
    }

    // ------------------------------------------------------------------ enclosures

    /// <summary>Tremulants and switches the organist can pull that belong to no manual.</summary>
    public IEnumerable<Drawstop> SharedDrawstops =>
        Tremulants.Cast<Drawstop>().Concat(Switches)
            .Where(d => !d.IsReadOnly && !Manuals.Any(m => m.Tremulants.Contains(d) || m.Switches.Contains(d)));

    /// <summary>
    /// Draws every speaking stop of <paramref name="manual"/> (every manual when null) whose name holds one of
    /// <paramref name="names"/> (all when null): no noises, effects, couplers or tremulants. Stops worked by switches
    /// (Function=And in composite sets) are drawn by their switch, which is what the organist pulls.
    /// </summary>
    public void DrawEveryStop(int? manual = null, IReadOnlyList<string>? names = null)
    {
        bool Wanted(Drawstop d) => !d.IsReadOnly && (names == null || names.Any(n => d.Name.Contains(n, StringComparison.OrdinalIgnoreCase)));
        for (int m = 0; m < Manuals.Count; m++)
        {
            if (manual != null && m != manual) continue;
            foreach (var s in Manuals[m].Stops) if (!s.IsNoise && !s.IsForEffects && Wanted(s)) s.Set(true);
            foreach (var s in Manuals[m].Switches) if (Wanted(s)) s.Set(true);
        }
    }

    public int EnclosureCount => _enclosureValues.Length;
    public string EnclosureName(int index) => _odf.Enclosures[index].Name;
    public int GetEnclosure(int index) => _enclosureValues[index];

    /// <summary>
    /// Enclosures that are real expression pedals. Some sample sets (Forcalquier: 38) use enclosures as per-stop
    /// voicing sliders or as volume controls for blower and tracker noise; those stay on their own panel and are
    /// never drawn as swell shoes.
    /// </summary>
    public IReadOnlyList<int> ExpressionPedals => _expressionPedals ??=
        Enumerable.Range(0, _enclosureValues.Length).Where(e => !IsVolumeControl(_odf.Enclosures[e].Name)).ToArray();
    private int[]? _expressionPedals;

    private static readonly string[] VolumeControlWords = ["voicing", "slider", "volume", "blower", "tracker", "noise", "rumore", "level", "gain"];
    public static bool IsVolumeControl(string name) =>
        VolumeControlWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

    /// <summary>Expression pedal position 0 (closed) .. 127 (open).</summary>
    public void SetEnclosure(int index, int value)
    {
        if ((uint)index >= (uint)_enclosureValues.Length) return;
        value = Math.Clamp(value, 0, 127);
        if (_enclosureValues[index] == value) return;
        _enclosureValues[index] = value;
        ApplyEnclosure(index);
    }

    private void ApplyEnclosure(int enclosure)
    {
        for (int w = 0; w < _odf.WindchestGroups.Count; w++)
            if (_odf.WindchestGroups[w].EnclosureRefs.Contains(enclosure + 1))
            {
                _windchestGainChanged(w, WindchestGain(w));
                _windchestClosedChanged(w, WindchestClosed(w));
            }
    }

    private readonly Action<int, float> _windchestClosedChanged;

    /// <summary>
    /// How far the swell box of a windchest is closed, 0 (open) .. 1 (shut): its most closed expression pedal. Enclosures
    /// that are only volume sliders (<see cref="IsVolumeControl"/>) or that do not attenuate are not boxes.
    /// </summary>
    public float WindchestClosed(int windchest)
    {
        float closed = 0f;
        foreach (int e in _odf.WindchestGroups[windchest].EnclosureRefs)
        {
            if (e < 1 || e > _enclosureValues.Length) continue;
            var enclosure = _odf.Enclosures[e - 1];
            if (enclosure.AmpMinimumLevel >= 100 || IsVolumeControl(enclosure.Name)) continue;
            closed = Math.Max(closed, 1f - _enclosureValues[e - 1] / 127f);
        }
        return closed;
    }

    /// <summary>Product of the enclosures on a windchest (GOEnclosure::GetAttenuation).</summary>
    public float WindchestGain(int windchest)
    {
        float gain = 1f;
        foreach (int e in _odf.WindchestGroups[windchest].EnclosureRefs)
        {
            if (e < 1 || e > _enclosureValues.Length) continue;
            int min = _odf.Enclosures[e - 1].AmpMinimumLevel;
            gain *= (_enclosureValues[e - 1] * (100 - min) + 127 * min) / 12700f;
        }
        return gain;
    }

    // ------------------------------------------------------------------ keys

    /// <summary>Releases every key on every manual.</summary>
    public void ReleaseAllKeys() => _console.Do(NativeConsole.Release, -1);

    /// <summary>
    /// From here on a stop that is drawn has the samples of its pipes read from the organ's package at once, ahead of
    /// the keys (<see cref="Loading.DemandSamples.ReadAhead"/>, the owner; nothing to do for samples whole in memory).
    /// Call before <see cref="Start"/>, so the stops drawn at the start are read too.
    /// </summary>
    public void ReadAhead(Sound.OrganSound sound)
    {
        foreach (var stop in Manuals.SelectMany(m => m.Stops))
            stop.StateChanged += _ =>
            {
                if (!stop.IsEngaged) return;
                Loading.DemandSamples.ReadAhead(stop.GlobalPipes.Where(p => (uint)p < (uint)sound.Pipes.Length).Select(p => sound.Pipes[p]).OfType<Sound.PipeSound>()
                    .SelectMany(p => p.Attacks.Select(a => a.Sample).Concat(p.Releases.Select(r => r.Sample))));
            };
    }

    /// <summary>The console outside .NET, for the native code that plays it (<see cref="Midi.MidiRouter"/>).</summary>
    internal NativeConsole Console => _console;

    /// <summary>
    /// The pipes go straight to <paramref name="engine"/>'s keys from here on, without passing through the sink given
    /// at the start (null, or an engine already closed: through the sink again).
    /// </summary>
    public void PlayThrough(Sound.SoundEngine? engine)
    {
        _through?.Leave(_console);
        _through = engine != null && engine.Play(_console) ? engine : null;
    }
    private Sound.SoundEngine? _through;

    /// <summary>
    /// Raises the events of the keys the native MIDI input played (<see cref="ManualControl.KeyChanged"/>): the
    /// console moved them on the driver's thread, this side hears of them here. Under <see cref="Sync"/>.
    /// </summary>
    public void RaiseNativeKeys() => _console.Drain();

    /// <summary>
    /// Global pipes held on now - with the keys released, those of drawn effect stops such as the
    /// blower. A sound engine started after the organ (another sound card) must be sent them again.
    /// </summary>
    public List<int> SoundingPipes() => _console.SoundingPipes();

    // ------------------------------------------------------------------ combinations

    /// <summary>
    /// General Cancel (GODrawstop::Reset): GCState 0 drops every state of the drawstop, crescendo
    /// and Tutti included; GCState 1 draws it; -1 leaves it. The Tutti goes off. Undoable.
    /// </summary>
    public void GeneralCancel()
    {
        Tutti = false;
        _history.Track(() =>
        {
            _history.LastPushed = null;
            foreach (var d in EveryDrawstop)
                if (d.GcState == 0) d.ClearAllStates();
                else if (d.GcState == 1) d.Set(true);
        });
        SetterChanged?.Invoke();
    }

    /// <summary>
    /// GO's Set button: while on, pressing a general or divisional stores the current registration
    /// into it instead of recalling it.
    /// </summary>
    public bool SetMode
    {
        get => _setMode;
        // With the memories locked Set cannot come on: pistons only recall
        set { if (_setMode != value && !(value && CombinationsLocked)) { _setMode = value; SetterChanged?.Invoke(); } }
    }
    private bool _setMode;

    /// <summary>
    /// GO's Full button: a store also takes the drawstops kept out of combinations
    /// (StoreInGeneral/StoreInDivisional=N, logic switches when CombinationsStoreNonDisplayedDrawstops=N).
    /// </summary>
    public bool StoreInvisible
    {
        get => _storeInvisible;
        set { if (_storeInvisible != value) { _storeInvisible = value; SetterChanged?.Invoke(); } }
    }
    private bool _storeInvisible;

    /// <summary>Set or Full changed, for the buttons that show them.</summary>
    public event Action? SetterChanged;

    /// <summary>A general or divisional was overwritten: time to save the snapshot.</summary>
    public event Action? CombinationStored;

    /// <summary>
    /// A general piston (1-based): recalls it, or stores into it in <see cref="SetMode"/>
    /// (GOCombination::Push). Elements it does not hold keep their state.
    /// </summary>
    public void RecallGeneral(int number)
    {
        if (_combinations.General(number) is { } c) Push(c);
    }

    /// <summary>
    /// A divisional piston: its numbers are local to the manual (GODivisionalCombination).
    /// Recalls it, or stores the manual's drawstops in <see cref="SetMode"/>.
    /// </summary>
    public void RecallDivisional(int manualIndex, int number)
    {
        if (_combinations.Divisional(manualIndex, number) is { } c) Push(c);
    }

    /// <summary>The combinations stored so far (or imported), the setter's memories and the lock, to save between runs.</summary>
    public CombinationSnapshot ExportCombinations()
    {
        var snapshot = _combinations.Export();
        snapshot.Locked = CombinationsLocked;
        return snapshot;
    }

    /// <summary>Puts back saved combinations over the ODF's; protected ones keep the ODF's.</summary>
    public void ImportCombinations(CombinationSnapshot snapshot)
    {
        _combinations.Import(snapshot);
        _locked = snapshot.Locked;
        if (_locked) _setMode = false;
        SetterChanged?.Invoke();
    }

    /// <summary>
    /// ODF manual numbers start at 0 for the pedal when HasPedals=Y, at 1 otherwise;
    /// <see cref="Manuals"/> is 0-based in file order.
    /// </summary>
    public ManualControl? ManualByOdfNumber(int odfNumber)
    {
        int index = _odf.HasPedals ? odfNumber : odfNumber - 1;
        return (uint)index < (uint)Manuals.Count ? Manuals[index] : null;
    }

    public int ManualIndexByOdfNumber(int odfNumber) => _odf.HasPedals ? odfNumber : odfNumber - 1;

    // ------------------------------------------------------------------ building

    private StopControl BuildStop(GoStop s, ManualControl manual)
    {
        var stop = new StopControl(_console, manual, s.Name, Drawstop.ParseFunction(s.Function), s.FirstAccessiblePipeLogicalKeyNumber,
            s.NumberOfAccessiblePipes > 0 ? s.NumberOfAccessiblePipes : 61)
        { GcState = s.GcState, StoreInDivisional = s.StoreInDivisional, StoreInGeneral = s.StoreInGeneral, Displayed = s.Displayed,
          IsNoise = s.NoiseKind != Ripieno.Core.Models.Go.GoNoiseKind.None };
        foreach (var (rank, first, count, firstKey) in _ranks.LinksOf(s))
            stop.AddRank(Ranks[rank], first, count, firstKey);
        return stop;
    }

    private CouplerControl BuildCoupler(GoCoupler c, ManualControl source)
    {
        var flags = new CoupleFlags(c.CoupleToSubsequentUnisonIntermanualCouplers, c.CoupleToSubsequentUpwardIntermanualCouplers,
            c.CoupleToSubsequentDownwardIntermanualCouplers, c.CoupleToSubsequentUpwardIntramanualCouplers,
            c.CoupleToSubsequentDownwardIntramanualCouplers);
        var destination = c.UnisonOff ? null : ManualByOdfNumber(c.DestinationManual);
        return new CouplerControl(_console, c.Name, Drawstop.ParseFunction(c.Function), source, destination, c.UnisonOff,
            c.DestinationKeyshift, c.FirstMIDINoteNumber, c.NumberOfKeys, flags,
            c.IsBass ? CouplerKind.Bass : c.IsMelody ? CouplerKind.Melody : CouplerKind.Normal, c.UnisonOffKeysOnly)
        { GcState = c.GcState, StoreInDivisional = c.StoreInDivisional, StoreInGeneral = c.StoreInGeneral, Displayed = c.Displayed };
    }

    private void WireReferences()
    {
        for (int r = 0; r < _ranks.Ranks.Count; r++)
        {
            var pipes = _ranks.Ranks[r].Rank.Pipes;
            for (int p = 0; p < pipes.Count; p++)
            {
                if (!pipes[p].IsReference) continue;
                if (_ranks.ResolveReference(_odf, pipes[p].SamplePath) is { } target && (target.Rank != r || target.Pipe != p))
                    Ranks[r].ForwardPipe(p, Ranks[target.Rank], target.Pipe);
            }
        }
    }

    private void WireSwitchRefs<T>(List<T> drawstops, IEnumerable<List<int>> refs) where T : Drawstop
    {
        int i = 0;
        foreach (var list in refs)
        {
            var d = drawstops[i++];
            if (!d.IsReadOnly) continue;
            foreach (int s in list)
                if (s >= 1 && s <= Switches.Count) d.AddControlling(Switches[s - 1]);
        }
    }
}
