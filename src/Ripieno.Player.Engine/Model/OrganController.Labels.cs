using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Engine.Model;

public sealed partial class OrganController
{
    private Dictionary<Drawstop, string>? _engraved;

    /// <summary>The language the stops are named in: the titles of the divisions are written in it.</summary>
    public OrganLanguage StopLanguage => _stopLanguage ??= DivisionTitle.DetectLanguage(Manuals.SelectMany(m => m.PullableDrawstops).Select(d => d.Name));
    private OrganLanguage? _stopLanguage;

    /// <summary>The title the consoles and the couplers' bar write for a keyboard.</summary>
    public string TitleOf(ManualControl manual)
    {
        int i = Manuals.IndexOf(manual);
        return DivisionTitle.For(manual.Name, StopLanguage, _odf.HasPedals ? i : i + 1);   // 1 = first manual above the pedal
    }

    /// <summary>
    /// A stop's name as the consoles write it: without the division mark its division's stops carry in front
    /// («Ped Subbass 16'» -> «Subbass 16'» under the plate «Pedal», <see cref="StopLabel.DivisionMarks"/>). The one place
    /// the themed console, the 3D knobs and its name strip read it from; worked out once per organ.
    /// </summary>
    public string EngravedName(Drawstop stop)
    {
        if (_engraved == null)
        {
            var map = new Dictionary<Drawstop, string>();
            var shortNames = new Dictionary<ManualControl, string>();
            foreach (var manual in Manuals)
            {
                var stops = manual.PullableDrawstops.ToList();
                var marks = StopLabel.DivisionMarks(manual.Name, stops.Select(d => d.Name));
                foreach (var d in stops) map.TryAdd(d, StopLabel.WithoutMark(d.Name, marks));
                // The division as its own stops call it («RP»), else its whole name
                shortNames[manual] = marks.Count == 1 ? marks.First().TrimEnd('.') : manual.Name.Trim();
            }
            // Couplers whose name says nothing or is the same on several knobs (28 Dec 2026, NEOCLASSIC: six knobs «Key_act»,
            // the name of the Hauptwerk key action) are named by what they join: «RP/P»
            var knobs = Manuals.SelectMany(m => m.PullableDrawstops).Concat(SharedDrawstops).Distinct().ToList();
            var joined = knobs.Select(k => (Knob: k, Coupler: CouplerOf(k))).Where(k => k.Coupler != null).ToList();
            var repeated = joined.GroupBy(k => k.Knob.Name.Trim(), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (knob, coupler) in joined)
            {
                string own = knob.Name.Trim();
                if (!repeated.Contains(own) && !NamelessCoupler.Contains(new string(own.Where(char.IsLetter).ToArray()))) continue;
                string shift = coupler!.Keyshift switch { 0 => "", 12 => " 4'", -12 => " 16'", var s => " " + s.ToString("+0;-0", System.Globalization.CultureInfo.InvariantCulture) };
                map[knob] = shortNames.GetValueOrDefault(coupler.Destination!, coupler.Destination!.Name.Trim()) + "/"
                    + shortNames.GetValueOrDefault(coupler.Source, coupler.Source.Name.Trim()) + shift;
            }
            _engraved = map;
        }
        return _engraved.TryGetValue(stop, out var name) ? name : stop.Name;
    }

    /// <summary>What converters call a coupler they have no name for (letters only).</summary>
    private static readonly HashSet<string> NamelessCoupler = new(StringComparer.OrdinalIgnoreCase) { "", "KEYACT", "KEYACTION", "Coupler" };

    /// <summary>The coupler between two manuals a knob works: itself, or the only thing the switch drives.</summary>
    private static CouplerControl? CouplerOf(Drawstop knob)
    {
        var coupler = knob as CouplerControl ?? (knob is SwitchControl && knob.Controlled.Count > 0 && knob.Controlled.All(d => d is CouplerControl)
            && knob.Controlled.Cast<CouplerControl>().Select(c => (c.Source, c.Destination, c.Keyshift)).Distinct().Count() == 1
                ? (CouplerControl)knob.Controlled[0] : null);
        return coupler is { UnisonOff: false, IsIntermanual: true, Destination: not null } ? coupler : null;
    }
}
