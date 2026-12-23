using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Engine.Model;

public sealed partial class OrganController
{
    private Dictionary<Drawstop, string>? _engraved;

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
            foreach (var manual in Manuals)
            {
                var stops = manual.PullableDrawstops.ToList();
                var marks = StopLabel.DivisionMarks(manual.Name, stops.Select(d => d.Name));
                foreach (var d in stops) map.TryAdd(d, StopLabel.WithoutMark(d.Name, marks));
            }
            _engraved = map;
        }
        return _engraved.TryGetValue(stop, out var name) ? name : stop.Name;
    }
}
