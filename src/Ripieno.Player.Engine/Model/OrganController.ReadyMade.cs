using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Engine.Model;

/// <summary>What «Registrazioni pronte» did: the generals of the bank it filled, whether it made the crescendo, or why it did nothing.</summary>
public sealed record ReadyMade(IReadOnlyList<int> Generals, bool Crescendo, bool Locked = false, bool NothingRecognised = false)
{
    public bool Anything => Generals.Count > 0 || Crescendo;
}

/// <summary>
/// «Registrazioni pronte» (25 Dec 2026, user: «ok ma sempre attivabile a mano con bottone»): who sits at an organ for the
/// first time finds its memories empty. On the organist's press the empty generals 1-5 of the bank in use get five
/// registrations from the softest to the ripieno, and the crescendo in use, when empty, the same climb stop by stop.
/// The stops are found by name on any organ: <see cref="HymnRegistration"/> is the one owner of that, here it is only
/// asked. Nothing the organist stored is ever touched, and nothing is done by itself.
/// </summary>
public sealed partial class OrganController
{
    /// <summary>The five registrations, softest first: general 1 is the first, general 5 the last.</summary>
    public static IReadOnlyList<HymnSound> ReadyLevels { get; } = [HymnSound.Dolce, HymnSound.Flauti, HymnSound.Principale, HymnSound.PrincipaleOttava, HymnSound.Ripieno];

    /// <summary>The stops of a sound on this organ: on every keyboard of the console, the pedalboard with its own.</summary>
    public IReadOnlyList<StopControl> ReadyStops(HymnSound sound)
    {
        var drawn = new List<StopControl>();
        var console = ConsoleManualIndexes;
        foreach (int m in console)
        {
            var stops = Manuals[m].Stops;
            // a noise of the set, or a stop neither the organist nor a memory can move, has no name here: it is never chosen
            // (a stop that follows the switch of its knob can be moved: 25 Dec 2026, Azzio and Giubiasco)
            var names = stops.Select(s => HymnRegistration.Playable(s) && SetterGenerals.CanDraw(s) ? s.Name : "").ToList();
            bool feet = m == 0 && _odf.HasPedals && console.Count > 1;
            foreach (int i in feet ? HymnRegistration.ForPedal(names, sound) : HymnRegistration.ForManual(names, sound)) drawn.Add(stops[i]);
        }
        return drawn;
    }

    /// <summary>Fills what is empty, as the summary of this part says; refused while the memories are locked.</summary>
    public ReadyMade FillReadyMade()
    {
        if (CombinationsLocked) return new ReadyMade([], false, Locked: true);
        var levels = ReadyLevels.Select(ReadyStops).ToList();
        if (levels.All(l => l.Count == 0)) return new ReadyMade([], false, NothingRecognised: true);

        var filled = new List<int>();
        for (int i = 0; i < levels.Count; i++)
            if (levels[i].Count > 0 && SetterGenerals.FillIfEmpty(i + 1, levels[i])) filled.Add(i + 1);

        // The climb: the softest registration whole, then one more stop at a time in the order of the levels
        var rungs = new List<IReadOnlyCollection<Drawstop>>();
        var soFar = new List<Drawstop>();
        foreach (var level in levels)
            foreach (var stop in level)
            {
                if (soFar.Contains(stop)) continue;
                soFar.Add(stop);
                if (rungs.Count == 0 && level.Any(s => !soFar.Contains(s))) continue;   // the first level goes in as one rung
                rungs.Add(soFar.ToList());
            }
        bool crescendo = Crescendo.FillIfEmpty(rungs);

        var done = new ReadyMade(filled, crescendo);
        if (done.Anything) NotifyMemoryChanged();
        return done;
    }
}
