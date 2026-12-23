using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Services;

/// <summary>
/// «Prove» (17 Nov 2026): a choir rehearsal on the stand. The music is made by <see cref="ChoirParts.Rehearsal"/> - the
/// chosen bars, the organ or not, the chosen parts on tracks of their own - over the accompaniment of the Liturgia
/// (<see cref="CantoRender.Written"/>, or the whole canto laid out by <see cref="CantoRender.Render"/>), and played by the hymn's own player, so
/// the clock, the speed, pause and the scrolling score work as in the Liturgia. Each part goes to the keyboard the
/// organist chose for it; the organ's notes follow the hymn's voicing.
/// </summary>
public sealed partial class OrganSession
{
    /// <summary>The keyboards an organist can give a part to: the manuals (not the pedal), by index and name.</summary>
    public IReadOnlyList<(int Index, string Name)> RehearsalKeyboards
    {
        get
        {
            if (Organ is not { } organ) return [];
            int first = Loaded?.Odf.HasPedals == true && organ.Manuals.Count > 1 ? 1 : 0;
            return Enumerable.Range(first, organ.Manuals.Count - first).Select(m => (m, organ.Manuals[m].Name)).ToList();
        }
    }

    /// <summary>The keyboard the canto is played on here (where a part goes when nothing else is chosen); -1 without an organ.</summary>
    public int RehearsalMainKeyboard(Canto? canto)
    {
        if (Organ is not { } organ) return -1;
        return HymnMainManual(organ, Loaded?.Odf.HasPedals == true, canto?.RegistrationFor(OrganName) ?? []);
    }

    /// <summary>
    /// Puts a rehearsal on the stand: <paramref name="played"/> is what sounds, <paramref name="shown"/> the score the
    /// choir reads (same bars, every staff); <paramref name="partKeyboards"/> = track of a part -> its manual;
    /// <paramref name="organ"/> = the accompaniment sounds too; <paramref name="wholeCanto"/> = the canto laid out to
    /// its end as in the Liturgia (its last phrase broadens), not an excerpt by bars.
    /// </summary>
    public void LoadRehearsal(MidiSong played, MidiSong shown, string name, Canto? canto, IReadOnlyDictionary<int, int> partKeyboards, double speed, bool organ = true, bool wholeCanto = false)
    {
        // Another canto: its stops are drawn at its first start (the same canto loaded again keeps what the organist drew)
        if (name != _rehearsalName) (_rehearsalName, _rehearsalStopsDrawn) = (name, false);
        if (_hymn == null && _song != null) { _parkedSong = _song; _parkedName = BarPieceName; }
        StopSong();
        StopHymn();
        _hymnSavedStops = canto?.RegistrationFor(OrganName);
        _hymnSound = canto?.Sound;
        _songName = name;
        // One verse from the start: the bars chosen are played through once, nothing guessed or added
        // …and in time to the end: no broadening of a «last phrase» in the middle of the canto
        var hymn = new HymnPlayer(played, 1, [0.0]) { Speed = speed, BroadenEnd = wholeCanto };
        // The breath at a phrase-end rest lasts what the canto says, as in the Liturgia (CantoRender holds the chord over it)
        hymn.Inner.HeldBreathSeconds = canto?.PhraseBreathSeconds ?? MidiSongPlayer.DefaultHeldBreathSeconds;
        hymn.Changed += () => HymnChanged?.Invoke();
        if (Organ is { } instrument)
        {
            bool pedals = Loaded?.Odf.HasPedals == true;
            int main = HymnMainManual(instrument, pedals);
            _hymnVoicing = HymnVoicing.Plan(played, instrument.Manuals.Select(m => m.Name).ToList(), pedals, main, canto?.PedalTrack).WithManuals(partKeyboards);
            // Every keyboard that sounds: the parts' own, and the accompaniment's when it plays
            var sounding = partKeyboards.Values.Distinct().ToList();
            if (organ || sounding.Count == 0) { if (!sounding.Contains(main)) sounding.Add(main); }
            // The starting chord (ChoirParts.Lead) is played where the music will sound
            _generatedHands = sounding.ToArray();
            _generatedFeet = _generatedHands;
            if (organ && _hymnVoicing.PedalTrack >= 0) sounding.Add(0);
            _rehearsalKeyboards = sounding.ToArray();
        }
        HymnIsOrganPiece = false;
        HymnReduced = false;
        HymnStanzas = [];
        HymnStanzaOrder = [];
        _song = hymn.Inner;
        SongNotes = new SongNotes(shown);
        _rehearsalShown = shown;
        _hymn = hymn;
        HymnOrigin = HymnOrigin.Rehearsal;
        HymnChanged?.Invoke();
        SongStateChanged?.Invoke();
    }

    private int[] _rehearsalKeyboards = [];
    private string? _rehearsalName;
    private bool _rehearsalStopsDrawn;
    private MidiSong? _rehearsalShown;

    /// <summary>
    /// Starts the rehearsal, or goes on after a pause. The canto's own stops are drawn only at its first start (19 Dec
    /// 2026: every «Suona» and every round of «Ripeti» pushed in the solo stop the organist had just drawn for a part);
    /// after that only a keyboard that sounds with nothing drawn gets a plain registration (never mute).
    /// <paramref name="lead"/> is played first (<see cref="ChoirParts.Lead"/>); <paramref name="fromSeconds"/> starts
    /// further on (a part switched on or off while the music plays).
    /// </summary>
    public void PlayRehearsal(MidiSong? lead = null, double fromSeconds = 0)
    {
        var hymn = _hymn;
        if (hymn == null || Organ == null || HymnOrigin != HymnOrigin.Rehearsal) return;
        if (!_rehearsalStopsDrawn) { DrawHymnStopsIfNone(); _rehearsalStopsDrawn = true; }
        DrawPlainStopsWhereNone(_rehearsalKeyboards);
        Do(_ =>
        {
            // From the start (never after a pause): the lead first, then the music by itself
            bool fromStart = hymn.Finished || (hymn.Phase == HymnPhase.Ready && hymn.Inner.Position <= 0.05);
            if (lead != null && fromSeconds <= 0 && fromStart) { hymn.Intone(lead); return; }
            hymn.Play();
            if (fromSeconds > 0) hymn.Inner.Seek(fromSeconds, new SongTarget(this));
        });
        StartSongThread();
        SongStateChanged?.Invoke();
    }

    /// <summary>The rehearsal on the stand was paused half way: «Suona» goes on from there.</summary>
    public bool RehearsalPaused => _hymn is { Phase: HymnPhase.Ready } h && HymnOrigin == HymnOrigin.Rehearsal && h.Inner.Position > 0.05;

    /// <summary>Takes a rehearsal off the stand when one is there (leaving the «Prove» page).</summary>
    public void StopRehearsal()
    {
        if (_hymn != null && HymnOrigin == HymnOrigin.Rehearsal) StopHymn();
        (_rehearsalName, _rehearsalStopsDrawn) = (null, false);
    }
}
