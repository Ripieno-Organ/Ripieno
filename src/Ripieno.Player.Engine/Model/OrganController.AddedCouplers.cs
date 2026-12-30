namespace Ripieno.Player.Engine.Model;

/// <summary>
/// One place of the couplers' bar: playing <paramref name="Source"/> also sounds <paramref name="Destination"/>, moved by
/// <paramref name="Shift"/> semitones. The organ's own coupler when it has one the hand can move, else one added by Ripieno.
/// </summary>
/// <param name="Label">«III/II», «I/P 4'»: what sounds / where it is played.</param>
/// <param name="IsOwn">The organ has it: its knob and the bar are the same thing.</param>
public sealed record CouplerChoice(ManualControl Source, ManualControl Destination, int Shift, string Label, CouplerControl Coupler, bool IsOwn)
{
    public bool IsEngaged => Coupler.IsEngaged;

    /// <summary>What a MIDI message or a memory moves for it: the coupler, or the knob (a switch) that works it.</summary>
    public Drawstop Knob => Coupler.IsReadOnly ? Coupler.Hand(true).First().Control : Coupler;

    /// <summary>Draws or pushes it in as the organist does on the console. Under <see cref="OrganController.Sync"/>.</summary>
    public void Set(bool on)
    {
        if (on || !Coupler.IsReadOnly) { Coupler.Engage(on); return; }
        Coupler.Engage(false);
        // A knob that works the same coupler for more than one keyboard (Norrfjarden: «I/P» and «I/P full compass») is no
        // stop's own knob for Engage: nothing but couplers hangs from it, so it goes in
        if (Coupler.IsEngaged) foreach (var knob in OnlyCouplerKnobs(Coupler)) knob.Set(false);
    }

    internal static IEnumerable<Drawstop> OnlyCouplerKnobs(CouplerControl coupler) =>
        coupler.Controlling.Where(d => !d.IsReadOnly && d.Controlled.All(c => c is CouplerControl || Drawstop.GoesWithKnob(c)));
}

/// <summary>
/// The couplers any organ can have (29 Dec 2026, asked on the MPS forum, the user's design: a bar with ALL the couplers, the
/// organ's own too, lit together with their knobs). THE owner of which they are: every keyboard of the console on every
/// other, at 16', 8' and 4', and each on itself at 16' and 4'. The organ's own couplers are the organ's; the missing
/// ones are made here, apart from the ODF's lists, so no console, Tutti or .cmb of GrandOrgue sees them. They are in the
/// memories, and out of use (never sounding) until the bar is on (<see cref="AddedCouplersInUse"/>).
/// </summary>
public sealed partial class OrganController
{
    /// <summary>The pitches of the bar, in semitones: 16', 8', 4'.</summary>
    public static readonly IReadOnlyList<int> CouplerShifts = [-12, 0, 12];

    /// <summary>Their number in the memories starts here: far from the ODF's, so an older Ripieno simply does not know them.</summary>
    internal const int AddedCouplerIndex = 1000;

    /// <summary>An own coupler that serves fewer of the keys than this (a split or a short-octave one) is not the coupler of the keyboard.</summary>
    private const double WholeKeyboard = 0.75;

    private readonly List<CouplerChoice> _couplerChoices = new();
    private readonly List<(CouplerControl Coupler, int Manual, int Index)> _addedCouplers = new();
    private bool _addedInUse;

    /// <summary>Every coupler of the bar: by the keyboard played (pedal first), then by the keyboard that sounds.</summary>
    public IReadOnlyList<CouplerChoice> CouplerChoices => _couplerChoices;

    /// <summary>The couplers Ripieno adds, not in <see cref="AllDrawstops"/>.</summary>
    public IEnumerable<CouplerControl> AddedCouplers => _addedCouplers.Select(a => a.Coupler);

    /// <summary>Every drawstop with the added couplers: what a recording or a memory follows.</summary>
    public IEnumerable<Drawstop> EveryDrawstop => AllDrawstops.Concat(AddedCouplers);

    /// <summary>Manual and number of each added coupler, for the memories.</summary>
    internal IReadOnlyList<(CouplerControl Coupler, int Manual, int Index)> AddedCouplerElements => _addedCouplers;

    /// <summary>The bar is on: the added couplers can be drawn. Off, they are all pushed in and nothing (a memory, a MIDI message) draws them.</summary>
    public bool AddedCouplersInUse
    {
        get => _addedInUse;
        set
        {
            _addedInUse = value;
            foreach (var (c, _, _) in _addedCouplers)
            {
                if (!value) c.ClearAllStates();
                c.OutOfUse = !value;
            }
        }
    }

    public const string PedalNumeral = "P";

    /// <summary>
    /// «P», «I», «II»...: how the bar calls a keyboard of the console. "" for a manual that is not one.
    /// </summary>
    public string KeyboardNumeral(ManualControl manual)
    {
        int at = ConsoleManuals.ToList().IndexOf(manual);
        if (at < 0) return "";
        bool pedal = _odf.HasPedals && ConsoleManualIndexes[0] == 0;
        return pedal && at == 0 ? PedalNumeral : Layout.DivisionTitle.Roman(pedal ? at : at + 1);
    }

    /// <summary>One of the couplers the organ may lack, made while the console is still open; the organ's own takes its place later.</summary>
    private readonly List<(ManualControl Source, ManualControl Destination, int Shift, CouplerControl Coupler)> _possible = new();

    private void BuildAddedCouplers()
    {
        var console = ConsoleManuals;
        foreach (var source in console)
            foreach (var destination in console)
            {
                if (KeyboardNumeral(destination) == PedalNumeral) continue;   // the feet are played by the feet
                foreach (int shift in CouplerShifts)
                {
                    if (source == destination && shift == 0) continue;
                    // A keyboard with no stop of its own plays through couplers of the set: the note must travel on
                    bool speaks = destination.Stops.Any(s => !s.IsNoise);
                    string pitch = shift switch { 0 => "", 12 => " 4'", _ => " 16'" };
                    _possible.Add((source, destination, shift, new CouplerControl(_console,
                        KeyboardNumeral(destination) + "/" + KeyboardNumeral(source) + pitch, DrawstopFunction.Input, source, destination,
                        unisonOff: false, shift, source.FirstLogicalKeyMidiNote, source.LogicalKeyCount, new CoupleFlags(!speaks, false, false, false, false))
                        { OutOfUse = true }));
                }
            }
    }

    /// <summary>With the switches wired: which of the couplers the organ has already.</summary>
    private void ChooseCouplers()
    {
        for (int i = 0; i < _possible.Count; i++)
        {
            var (source, destination, shift, added) = _possible[i];
            var own = source.Couplers.FirstOrDefault(c => IsOwn(c, destination, shift));
            _couplerChoices.Add(new CouplerChoice(source, destination, shift, added.Name, own ?? added, own != null));
            if (own == null) _addedCouplers.Add((added, Manuals.IndexOf(source), AddedCouplerIndex + i));
        }
        _possible.Clear();
    }

    private static bool IsOwn(CouplerControl c, ManualControl destination, int shift) =>
        !c.UnisonOff && c.Kind == CouplerKind.Normal && c.Destination == destination && c.Keyshift == shift && c.KeysServed >= WholeKeyboard
        && (!c.IsReadOnly || (c.Hand(true).Any() && (c.Hand(false).Any() || CouplerChoice.OnlyCouplerKnobs(c).Any())));
}
