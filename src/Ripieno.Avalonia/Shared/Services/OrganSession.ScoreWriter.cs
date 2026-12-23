using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Services;

/// <summary>What «Scrivi», the organ score writer, asks of the organ: which keyboard a key came from, and keys to sound.</summary>
public sealed partial class OrganSession
{
    /// <summary>The organ's keyboards from the top one down (pedal last when the organ has one), as index into its manuals.</summary>
    public IReadOnlyList<int> KeyboardsTopDown()
    {
        var organ = Organ;
        if (organ == null) return [];
        bool pedal = Loaded?.Odf.HasPedals == true;
        var manuals = Enumerable.Range(pedal ? 1 : 0, organ.Manuals.Count - (pedal ? 1 : 0)).Reverse().ToList();
        if (pedal && organ.Manuals.Count > 0) manuals.Add(0);
        return manuals;
    }

    /// <summary>
    /// A MIDI message offered to «Scrivi» before the organ plays it (MIDI thread): true = taken, the organ does not sound
    /// it (the command keys at the bottom of the top keyboard, the keys taught for rests and groups).
    /// </summary>
    public Func<MidiMessage, bool>? Intercept
    {
        get => _intercept;
        set { _intercept = value; RouteMidi(); }
    }
    private Func<MidiMessage, bool>? _intercept;

    /// <summary>The lowest key of a keyboard (its MIDI note), -1 when there is none.</summary>
    public int FirstKey(int manual)
    {
        var organ = Organ;
        return organ != null && (uint)manual < (uint)organ.Manuals.Count ? organ.Manuals[manual].FirstAccessibleMidiNote : -1;
    }

    /// <summary>True when manual <paramref name="manual"/> is the organ's pedalboard.</summary>
    public bool IsPedal(int manual) => manual == 0 && Loaded?.Odf.HasPedals == true;

    /// <summary>The name of a keyboard of the organ, "" when there is none.</summary>
    public string KeyboardName(int manual)
    {
        var organ = Organ;
        return organ != null && (uint)manual < (uint)organ.Manuals.Count ? organ.Manuals[manual].Name : "";
    }

    /// <summary>The manual a note message plays on (the same bindings the MIDI router plays by), -1 when none listens.</summary>
    public int ManualOf(MidiMessage m)
    {
        var organ = Organ;
        if (organ == null) return -1;
        var manuals = _manualMidi;
        for (int i = 0; i < manuals.Length && i < organ.Manuals.Count; i++)
            if (manuals[i].Matches(m.Device, m.Channel)) return i;
        return -1;
    }

    /// <summary>
    /// Every keyboard of <paramref name="keyboards"/> with nothing drawn gets a plain registration (principal 8' and octave
    /// 4' on a manual, a soft bass on the pedalboard: <see cref="HymnRegistration"/>), so it is never mute. Stops the organist
    /// drew are never touched. The one owner of «a keyboard that plays must sound» (Scrivi, Prove).
    /// </summary>
    public void DrawPlainStopsWhereNone(IEnumerable<int> keyboards)
    {
        bool pedals = Loaded?.Odf.HasPedals == true;
        var list = keyboards.Distinct().ToArray();
        Do(organ =>
        {
            foreach (int m in list)
            {
                if ((uint)m >= (uint)organ.Manuals.Count) continue;
                var stops = organ.Manuals[m].Stops;
                if (stops.Any(s => Playable(s) && s.IsEngaged)) continue;
                var names = stops.Select(s => Playable(s) ? s.Name : "").ToList();
                if (m == 0 && pedals && organ.Manuals.Count > 1)
                {
                    int i = HymnRegistration.ForPedal(names);
                    if (i >= 0) stops[i].Engage(true);
                }
                else foreach (int i in HymnRegistration.ForManual(names)) stops[i].Engage(true);
            }
        });
    }

    /// <summary>A key of manual <paramref name="manual"/> down or up, as if played (the writer's preview and playback).</summary>
    public void SoundKey(int manual, int midi, bool down)
    {
        var organ = Organ;
        if (organ == null || (uint)manual >= (uint)organ.Manuals.Count || midi is < 0 or > 127) return;
        lock (organ.Sync) organ.Manuals[manual].SetMidiNoteState(midi, down ? 100 : 0);
    }
}
