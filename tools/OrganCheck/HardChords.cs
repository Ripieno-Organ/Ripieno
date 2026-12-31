using Ripieno.Player.Engine.Model;

namespace Ripieno.OrganCheck;

/// <summary>
/// The hard way an organ is played in the checks: nine keys at random on the manual with the most stops and one on the
/// pedalboard, always the same ones from one run to the next. The one owner: `perf` measures them, `corsie` counts them.
/// </summary>
internal sealed class HardChords
{
    private readonly Random _random = new(7);
    private readonly List<int> _held = [];
    private readonly ManualControl _manual;
    private readonly ManualControl? _pedal;
    private int _bass = -1;

    public HardChords(OrganRig rig, OrganController organ)
    {
        bool pedals = rig.Loaded.Odf.HasPedals;
        int main = Enumerable.Range(pedals ? 1 : 0, organ.Manuals.Count - (pedals ? 1 : 0)).DefaultIfEmpty(0)
            .MaxBy(i => organ.Manuals[i].Stops.Count);
        _manual = organ.Manuals[main];
        _pedal = pedals && organ.Manuals.Count > 1 ? organ.Manuals[0] : null;
    }

    /// <summary>Lets go of the chord held and presses the next.</summary>
    public void Next()
    {
        foreach (int k in _held) _manual.SetMidiNoteState(k, 0);
        _held.Clear();
        int low = _manual.FirstAccessibleMidiNote, keys = Math.Max(12, _manual.AccessibleKeyCount);
        while (_held.Count < 9) { int k = low + _random.Next(keys); if (!_held.Contains(k)) _held.Add(k); }
        foreach (int k in _held) _manual.SetMidiNoteState(k, 100);
        if (_pedal == null) return;
        if (_bass >= 0) _pedal.SetMidiNoteState(_bass, 0);
        _bass = _pedal.FirstAccessibleMidiNote + _random.Next(Math.Max(1, _pedal.AccessibleKeyCount));
        _pedal.SetMidiNoteState(_bass, 100);
    }
}
