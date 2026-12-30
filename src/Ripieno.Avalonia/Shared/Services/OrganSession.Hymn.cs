using System.IO;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Services;

/// <summary>
/// The virtual organist's hymn: a MIDI file played verse by verse (HymnPlayer) on the same thread and with the
/// same target as a plain MIDI file, with the organist's voicing (HymnVoicing). While a hymn is on, the plain
/// file player is set aside: Song shows the hymn's inner player, so the song bar and the score follow it.
/// </summary>
public sealed partial class OrganSession
{
    private HymnPlayer? _hymn;
    private HymnVoicing? _hymnVoicing;
    private string[]? _hymnSavedStops;
    private HymnSound? _hymnSound;   // the sound named in the canto, for an organ without stops memorised
    private int[] _generatedHands = [], _generatedFeet = [];

    /// <summary>The hymn being played or ready to play, or null.</summary>
    public HymnPlayer? Hymn => _hymn;

    /// <summary>
    /// The piece on the stand was started from the organ page's «Suona MIDI…» bar, not from the Liturgia or the Canti page:
    /// it does not light the «Liturgia» button, and opening the Liturgia stops it (8 Nov 2026, user).
    /// </summary>
    public bool HymnFromBar => HymnOrigin == HymnOrigin.Bar;

    /// <summary>Where the piece on the stand was started: the Liturgia page, the Canti page (its editor) or the organ page's bar.</summary>
    public HymnOrigin HymnOrigin { get; private set; } = HymnOrigin.Liturgy;

    /// <summary>
    /// A piece of the Liturgia or the Canti (the stand) is playing or paused half way: it has priority over the organ page's
    /// bar, whose controls stay off until it is stopped from the Liturgia (8 Nov 2026, user).
    /// </summary>
    public bool StandPieceStarted =>
        _hymn is { } h && !HymnFromBar && (h.Playing || (h.Phase == Ripieno.Player.Engine.Liturgy.HymnPhase.Ready && h.Inner.Position > 0.05) || HymnAwaitsAnswer);

    /// <summary>The piece on the stand is «a risposta» (a psalm): at its end it waits to be played again, until «Ferma ora».</summary>
    public bool HymnAnswers { get; private set; }

    /// <summary>«Ferma ora» ended the piece on the stand (not its own end, not a cadence); false again once it is started.</summary>
    public bool HymnStoppedNow { get; private set; }

    /// <summary>
    /// A piece «a risposta» came to its end and waits for the next reading: still open for the whole program (19 Dec 2026:
    /// while it waited the «Liturgia» button was not red, Canti and Prove opened without asking and the bar could take the stand).
    /// </summary>
    public bool HymnAwaitsAnswer => _hymn is { Finished: true } && HymnAnswers && !HymnStoppedNow && !HymnFromBar;

    /// <summary>The stand has a piece of the Liturgia or the Canti (started or not), not one of the bar.</summary>
    public bool StandHasPiece => _hymn != null && !HymnFromBar;

    /// <summary>The file name of the piece the bar loaded, shown on the bar; empty when the bar has none.</summary>
    public string BarPieceName { get; private set; } = "";

    private MidiSongPlayer? _parkedSong;
    private string _parkedName = "";

    /// <summary>The bar's MIDI file, set aside when a piece of the Liturgia or Canti took the player; it can come back.</summary>
    public bool HasParkedSong => _parkedSong != null;

    /// <summary>Puts back the bar's MIDI file that the stand had set aside (only when the stand does not hold a started piece).</summary>
    public bool RestoreParkedSong()
    {
        if (_parkedSong == null || StandPieceStarted) return false;
        StopSong();
        StopHymn();
        _song = _parkedSong;
        BarPieceName = _parkedName;
        _parkedSong = null;
        SongNotes = new SongNotes(_song.Song);
        SongStateChanged?.Invoke();
        return true;
    }

    /// <summary>The bar's piece stops (keys up) and stays loaded: a plain file at its start, a bar canto on the stand, finished.</summary>
    public void SilenceBarPiece()
    {
        if (_hymn != null) { if (HymnFromBar) StopHymnNow(); }
        else if (_song is { Playing: true }) StopSong();
    }

    /// <summary>The words of the hymn, one entry per stanza (from the .txt beside the file), empty when there are none.</summary>
    public IReadOnlyList<string> HymnStanzas { get; private set; } = [];

    /// <summary>The stanza (1-based) sung in each round of the hymn on the stand: the ones left out come last.</summary>
    public IReadOnlyList<int> HymnStanzaOrder { get; private set; } = [];

    /// <summary>Raised (on the playing thread) when the hymn starts, changes verse or phase, pauses or ends.</summary>
    public event Action? HymnChanged;

    /// <summary>Loads a hymn, ready on the stand; it starts with <see cref="PlayHymn"/> or <see cref="IntoneHymn"/>.</summary>
    /// <summary>True when the hymn on the stand is an organ reduction of a band arrangement.</summary>
    public bool HymnReduced { get; private set; }

    /// <summary>Speed of the hymn on the stand (1 = as written); changes at once, also while it plays.</summary>
    public double HymnSpeed
    {
        get => _hymn?.Speed ?? 1;
        set { if (_hymn != null) _hymn.Speed = value; }
    }

    /// <summary>
    /// Loads a hymn, ready on the stand; it starts with <see cref="PlayHymn"/> or <see cref="IntoneHymn"/>. The canto beside
    /// the file sets its sections and order; <paramref name="canto"/> stands in for it (the editor trying a canto not yet saved).
    /// </summary>
    public void LoadHymn(string path, int verses, bool? reduce = null, string[]? savedStops = null, double speed = 1, Canto? canto = null,
                         IReadOnlyCollection<int>? skipStanzas = null, HymnOrigin origin = HymnOrigin.Liturgy, bool answers = false, BuiltHymn? read = null)
    {
        skipStanzas ??= [];
        // A plain file of the bar is set aside, not lost, when the stand takes the player
        if (origin != HymnOrigin.Bar && _hymn == null && _song != null) { _parkedSong = _song; _parkedName = BarPieceName; }
        HymnOrigin = HymnOrigin.Liturgy;
        _hymnSavedStops = savedStops;
        StopSong();
        StopHymn();
        // read ahead off the screen's thread by the Liturgia (ReadHymn), else read here
        var built = read ?? BuildHymn(path, verses, reduce, speed, canto, skipStanzas);
        _songName = Path.GetFileNameWithoutExtension(path);
        var (hymn, song, plan, organPiece, stanzas) = (built.Hymn, built.Song, built.Plan, built.OrganPiece, built.Stanzas);
        HymnReduced = built.Reduced;
        if (plan != null) HymnStanzaOrder = built.Order;
        // The stops memorised in the canto for this organ win: they travel with the file to the organ PC
        if (plan?.RegistrationFor(OrganName) is { } fromCanto) _hymnSavedStops = fromCanto;
        _hymnSound = plan?.Sound;
        ForgetHymnParts(plan);
        // The stops of a part first, then whoever shows the hymn
        hymn.Changed += () => { FollowHymnParts(hymn); HymnChanged?.Invoke(); };
        var organ = Organ;
        if (organ != null)
        {
            bool pedals = Loaded?.Odf.HasPedals == true;
            int first = pedals && organ.Manuals.Count > 1 ? 1 : 0;
            int main = HymnMainManual(organ, pedals);
            if (organPiece)
            {
                // The second manual of a trio: the next one after the main manual, else the one before it
                int second = main + 1 < organ.Manuals.Count ? main + 1 : main - 1 >= first ? main - 1 : -1;
                bool trio = Path.GetFileNameWithoutExtension(path).Contains("trio", StringComparison.OrdinalIgnoreCase);
                _hymnVoicing = HymnVoicing.PlanOrganPiece(song, organ.Manuals.Count, pedals, main, second, plan!.PedalTrack, plan.SecondManualTrack, trio);
            }
            else _hymnVoicing = HymnVoicing.Plan(song, organ.Manuals.Select(m => m.Name).ToList(), pedals, main, plan?.PedalTrack);
            _generatedHands = [_hymnVoicing.MainManual];
            // What Ripieno makes up (intonation, continuation, cadence) uses the feet only when the score does
            _generatedFeet = _hymnVoicing.PedalTrack >= 0 ? [0] : _generatedHands;
        }
        HymnIsOrganPiece = organPiece;
        HymnStanzas = stanzas;
        // Without a canto the music is the same for every stanza: leaving one out only changes the words shown
        if (plan == null) HymnStanzaOrder = RepertoireItem.StanzaOrder(HymnStanzas.Count, Math.Max(verses, 12), skipStanzas);
        _song = hymn.Inner;
        SongNotes = new SongNotes(song);
        _hymn = hymn;
        HymnAnswers = answers;
        HymnStoppedNow = false;
        HymnOrigin = origin;
        if (origin == HymnOrigin.Bar) { BarPieceName = Path.GetFileName(path); _parkedSong = null; }
        HymnChanged?.Invoke();
        SongStateChanged?.Invoke();
    }

    /// <summary>
    /// The keyboard a hymn is played on: the first manual above the pedal that has a principal 8' (the great), else the
    /// first one; the organist's own choice saved with the stops for this song on this organ wins.
    /// </summary>
    private int HymnMainManual(Engine.Model.OrganController organ, bool pedals, string[]? saved = null)
    {
        int first = pedals && organ.Manuals.Count > 1 ? 1 : 0;
        int main = first;
        for (int m = first; m < organ.Manuals.Count; m++)
            if (HymnRegistration.HasPrincipal8(organ.Manuals[m].Stops.Select(s => Playable(s) ? s.Name : "").ToList())) { main = m; break; }
        if ((saved ?? _hymnSavedStops)?.FirstOrDefault(e => e.StartsWith(MainKey, StringComparison.Ordinal)) is { } chosen)
        {
            int found = organ.Manuals.ToList().FindIndex(m => m.Name == chosen[MainKey.Length..]);
            if (found >= first) main = found;
        }
        return main;
    }

    /// <summary>A hymn read from its file and laid out, not yet on the stand: made by <see cref="ReadHymn"/>, used once by <see cref="LoadHymn"/>.</summary>
    public sealed record BuiltHymn(HymnPlayer Hymn, MidiSong Song, Canto? Plan, bool OrganPiece, bool Reduced, IReadOnlyList<string> Stanzas, IReadOnlyList<int> Order);

    /// <summary>The hymn as <see cref="LoadHymn"/> lays it out (no organ needed): the file, its canto, the stanzas, the speed.</summary>
    /// <param name="writtenOnly">Only the stanzas written in the canto, once each (the read-along score): no spare rounds for «Ancora una strofa».</param>
    private static BuiltHymn BuildHymn(string path, int verses, bool? reduce, double speed, Canto? canto, IReadOnlyCollection<int> skipStanzas, bool writtenOnly = false)
    {
        var song = MusicXmlSong.LoadAny(path);
        var plan = canto ?? Canto.Beside(path);
        bool organPiece = plan?.MusicOnly == true;
        // An organ piece (Bach) is played as written for the organ: no reduction to two hands, the octave copies of the
        // file go (the stops give the octaves). Owner of the rule: CantoRender.ForOrgan («Prove» reads it too)
        (song, bool reduced) = CantoRender.ForOrgan(song, plan, reduce);
        // The canto's own transposition (11 Nov 2026): the organ plays it higher or lower, the written score stays as it is
        if (plan is { Transpose: not 0 } t) song = song.Transposed(Math.Clamp(t.Transpose, -Canto.MaxTranspose, Canto.MaxTranspose));
        // A canto set up by the organist says where the verses are; without one they are found in the file. Every
        // stanza the stepper allows is laid out, so "Ancora una strofa" always finds the next one
        HymnPlayer hymn;
        IReadOnlyList<string> stanzas = [];
        IReadOnlyList<int> order = [];
        if (plan != null)
        {
            // The words of each stanza, to read on the stand; the stanzas left out are played last, for «Ancora una strofa»
            stanzas = CantoRender.StanzaTexts(song, plan);
            // An organ piece is played once: laying it out twelve times made the clock say 62 minutes (7 Nov 2026)
            order = organPiece ? [1] : RepertoireItem.StanzaOrder(stanzas.Count, writtenOnly ? Math.Max(1, stanzas.Count) : Math.Max(verses, 12), skipStanzas);
            var performance = CantoRender.Render(song, plan, order, endInSong: writtenOnly);
            song = performance.Song;
            hymn = new HymnPlayer(performance, verses);
        }
        else hymn = new HymnPlayer(song, verses);
        // The speed saved in the canto wins: it was chosen in the canto editor and travels with the file
        hymn.Speed = plan?.Speed ?? speed;
        if (stanzas.Count == 0) stanzas = ReadStanzas(path);
        return new BuiltHymn(hymn, song, plan, organPiece, reduced, stanzas, order);
    }

    /// <summary>
    /// Everything <see cref="LoadHymn"/> reads from the file, done ahead on any thread (19 Dec 2026, Liturgia review #14: the
    /// canto was read from its folder on the screen's thread, and a slow or silent server froze the page). Throws as LoadHymn does.
    /// </summary>
    public static BuiltHymn ReadHymn(string path, int verses, bool? reduce, double speed, Canto? canto, IReadOnlyCollection<int> skipStanzas) =>
        BuildHymn(path, verses, reduce, speed, canto, skipStanzas);

    /// <summary>
    /// The piece laid out as it would play on the stand (same canto, stanzas and speed), not playing: its
    /// <see cref="HymnPlayer.PlannedSeconds"/> is how long it lasts, and changing its Speed recalculates it at once.
    /// Null when the file cannot be read. Slow (reads and lays out the file).
    /// </summary>
    public static HymnPlayer? PlanHymn(string path, int verses, bool? reduce, double speed, Canto? canto = null, IReadOnlyCollection<int>? skipStanzas = null)
    {
        try { return BuildHymn(path, verses, reduce, speed, canto, skipStanzas ?? []).Hymn; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException
                                       or ArgumentException or InvalidOperationException or FormatException) { return null; }
    }

    /// <summary>
    /// A canto or a MIDI file laid out to be read while the organist plays it (30 Nov 2026, «Partitura»: nothing sounds):
    /// the score as the stand shows it (introduction and every written stanza once) and the speed saved in the canto.
    /// Slow (reads and lays out the file); throws when the file cannot be read.
    /// </summary>
    public static (MidiSong Score, double Speed) ReadAlongPiece(string path)
    {
        var built = BuildHymn(path, 1, null, 1, null, [], writtenOnly: true);
        return (built.Hymn.Shown?.Song ?? built.Song, built.Hymn.Speed);
    }

    /// <summary>The stand's clock in real seconds at the chosen speed: where the piece is and how long it lasts in all.</summary>
    public (double Elapsed, double Total, double Speed)? SongClock
    {
        get
        {
            if (_hymn is { } h) return (h.ElapsedSeconds, h.PlannedSeconds, h.Speed);
            if (_song is { } s) { double speed = Math.Max(0.01, s.Speed); return (s.Position / speed, s.Song.DurationSeconds / speed, s.Speed); }
            return null;
        }
    }

    /// <summary>The piece on the stand is «Solo musica»: played on the manuals and the pedal as written.</summary>
    public bool HymnIsOrganPiece { get; private set; }

    /// <summary>The stops for the piece on the stand were memorised for this organ (in the canto or the repertoire).</summary>
    public bool HymnHasSavedStops => _hymnSavedStops is { Length: > 0 };

    /// <summary>
    /// What the piece on the stand plays on this organ, for the organist to draw (7 Nov 2026, user: on an organ not set up
    /// tell what to draw on the keyboards and the pedal): «Grand Orgue: le mani · Positif: la mano sinistra · Pédale».
    /// </summary>
    public IReadOnlyList<string> HymnKeyboards
    {
        get
        {
            if (_hymnVoicing is not { } v || Organ is not { } organ) return [];
            string Name(int m) => (uint)m < (uint)organ.Manuals.Count ? organ.Manuals[m].Name : L.F("tastiera {0}", m + 1);
            var list = new List<string> { v.SecondManual >= 0 ? L.F("{0}: la mano destra", Name(v.MainManual)) : L.F("{0}: le mani", Name(v.MainManual)) };
            if (v.SecondManual >= 0) list.Add(L.F("{0}: la mano sinistra", Name(v.SecondManual)));
            if (v.PedalTrack >= 0) list.Add(L.F("{0}: i piedi", Name(0)));
            return list;
        }
    }

    private static IReadOnlyList<string> ReadStanzas(string midiPath)
    {
        try
        {
            return HymnText.FileBeside(midiPath) is { } txt ? HymnText.Stanzas(File.ReadAllText(txt)) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("testo del canto non letto", ex);
            return [];
        }
    }

    /// <summary>
    /// When nothing is drawn on the keyboards the hymn plays on, draws a plain registration (principal 8' and octave 4' on
    /// the hands, a soft bass on the pedal), so the organist never plays mute. Stops the player drew are never touched.
    /// </summary>
    private void DrawHymnStopsIfNone()
    {
        if (_hymnSavedStops is { } saved) { DrawSavedStops(saved); return; }
        if (_hymnVoicing is not { } voicing) return;
        bool pedals = Loaded?.Odf.HasPedals == true;
        if (_hymnSound is { } named) { DrawHymnSound(named); return; }
        Do(organ =>
        {
            var targets = HymnTargets(organ, voicing, pedals);
            if (targets.Any(m => (uint)m < (uint)organ.Manuals.Count && organ.Manuals[m].Stops.Any(s => Playable(s) && s.IsEngaged))) return;
            foreach (int m in targets)
            {
                if ((uint)m >= (uint)organ.Manuals.Count) continue;
                var stops = organ.Manuals[m].Stops;
                var names = stops.Select(s => Playable(s) ? s.Name : "").ToList();
                if (m == 0 && pedals)
                {
                    int i = HymnRegistration.ForPedal(names);
                    if (i >= 0) stops[i].Engage(true);
                }
                else foreach (int i in HymnRegistration.ForManual(names)) stops[i].Engage(true);
            }
        });
    }

    /// <summary>The keyboards the hymn plays on: the hands' one or two, and the pedal when the score has its staff.</summary>
    private static List<int> HymnTargets(Engine.Model.OrganController organ, HymnVoicing voicing, bool pedals)
    {
        var targets = new List<int> { voicing.MainManual };
        if (voicing.SecondManual >= 0) targets.Add(voicing.SecondManual);
        if (pedals && organ.Manuals.Count > 1 && voicing.PedalTrack >= 0 && !targets.Contains(0)) targets.Add(0);
        return targets;
    }

    /// <summary>
    /// Draws a sound named in the canto (for the whole of it or for a part): it replaces whatever is drawn, like memorised
    /// stops do. Never mute: a sound this organ has no names for falls back to the automatic registration.
    /// </summary>
    private void DrawHymnSound(HymnSound chosen)
    {
        if (_hymnVoicing is not { } voicing) return;
        bool pedals = Loaded?.Odf.HasPedals == true;
        Do(organ =>
        {
            foreach (var manual in organ.Manuals)
                foreach (var s in manual.Stops)
                    if (Playable(s)) s.Engage(false);
            foreach (int m in HymnTargets(organ, voicing, pedals))
            {
                if ((uint)m >= (uint)organ.Manuals.Count) continue;
                var stops = organ.Manuals[m].Stops;
                var names = stops.Select(s => Playable(s) ? s.Name : "").ToList();
                bool feet = m == 0 && pedals;
                var picked = feet ? HymnRegistration.ForPedal(names, chosen) : HymnRegistration.ForManual(names, chosen);
                if (picked.Length == 0) picked = feet ? [HymnRegistration.ForPedal(names)] : HymnRegistration.ForManual(names);
                foreach (int i in picked) if (i >= 0) stops[i].Engage(true);
            }
        });
    }

    /// <summary>The manuals a generated note goes to: track 2 is the feet, anything else the hands.</summary>
    internal int[] GeneratedManuals(int track) => track == 2 ? _generatedFeet : _generatedHands;

    public void PlayHymn()
    {
        var hymn = _hymn;
        if (hymn == null || Organ == null) return;
        // A rehearsal draws its stops its own way (once per canto): also when started from the console's bar
        if (HymnOrigin == HymnOrigin.Rehearsal) { PlayRehearsal(); return; }
        DrawHymnStopsIfNone();
        HymnStoppedNow = false;
        Do(_ => hymn.Play());
        StartSongThread();
        SongStateChanged?.Invoke();
    }

    /// <summary>The intonation first (the first phrase and the choir's note), then the hymn by itself.</summary>
    public void IntoneHymn()
    {
        var hymn = _hymn;
        if (hymn == null || Organ == null) return;
        DrawHymnStopsIfNone();
        HymnStoppedNow = false;
        Do(_ => hymn.Intone());
        StartSongThread();
        SongStateChanged?.Invoke();
    }

    public void PauseHymn()
    {
        var hymn = _hymn;
        if (hymn == null) return;
        Do(_ => hymn.Pause(new SongTarget(this)));
        SongStateChanged?.Invoke();
    }

    // Under the organ's lock like every other hymn command: LastVerse can end the hymn while the playing thread pumps it
    // (it started the next verse, then was set Finished: the thread stopped with the verse's first notes down)
    public void HymnOneMoreVerse() { if (_hymn is { } h) Do(_ => h.OneMoreVerse()); }
    public void HymnSetVerses(int verses) { if (_hymn is { } h) Do(_ => h.SetVersesWanted(verses)); }

    /// <summary>The hymn on the stand has started and not finished (playing or paused half way): a reload would cut it.</summary>
    public bool HymnUnderway => _hymn is { Finished: false } h && (h.Playing || h.ElapsedSeconds > 0.05);

    public void HymnLastVerse() { if (_hymn is { } h) Do(_ => h.LastVerse()); }

    /// <summary>After the last verse the organist goes on improvising on the hymn until the cadence is asked.</summary>
    public void ContinueHymn()
    {
        var hymn = _hymn;
        if (hymn == null || Organ == null) return;
        HymnStoppedNow = false;
        Do(_ => hymn.Continue());
        StartSongThread();
        SongStateChanged?.Invoke();
    }

    /// <summary>Closes with a cadence at the next phrase end.</summary>
    public void CloseHymnWithCadence()
    {
        var hymn = _hymn;
        if (hymn == null) return;
        Do(_ => hymn.CloseWithCadence(new SongTarget(this)));
    }

    /// <summary>Keys up at once; the hymn stays on the stand, from its start. A piece «a risposta» that waits is ended there.</summary>
    public void StopHymnNow()
    {
        var hymn = _hymn;
        if (hymn == null) return;
        HymnStoppedNow = true;
        Do(_ => hymn.StopNow(new SongTarget(this)));
        SongStateChanged?.Invoke();
    }

    /// <summary>Takes the hymn off the stand (keys up).</summary>
    public void StopHymn()
    {
        var hymn = _hymn;
        if (hymn == null) return;
        _songThreadRun = false;
        _songThread?.Join(500);
        _songThread = null;
        Do(_ => hymn.StopNow(new SongTarget(this)));
        _hymn = null;
        ForgetHymnParts(null);
        HymnAnswers = false;
        _hymnVoicing = null;
        HymnStanzas = [];
        HymnStanzaOrder = [];
        if (ReferenceEquals(_song, hymn.Inner)) { _song = null; SongNotes = null; }
        HymnChanged?.Invoke();
        SongStateChanged?.Invoke();
    }

    /// <summary>The organ file this session has loaded: the key of a song's saved registration.</summary>
    public string OrganKey => Loaded?.OrganPath ?? "";

    /// <summary>The organ as a canto names it: its file name without folder and extension, the same on every PC.</summary>
    public string OrganName => Path.GetFileNameWithoutExtension(OrganKey);

    /// <summary>The stops the hymn on the stand draws (memorised in the canto or the repertoire), null = automatic.</summary>
    public string[]? HymnSavedStops => _hymnSavedStops;

    /// <summary>The stops just memorised for the canto on the stand: the ones it draws when it starts again, without laying it out again.</summary>
    public void RememberHymnStops(string[] stops)
    {
        if (_hymn != null) _hymnSavedStops = stops;
    }

    /// <summary>The stops drawn now, as "manual|stop" (noise, effects and read-only switches left out): what "Memorizza registri" keeps.</summary>
    /// <summary>A stop the organist draws: not a noise (also by name: sets that carry them as plain stops), a switch or an effect.</summary>
    private static bool Playable(Engine.Model.StopControl s) => HymnRegistration.Playable(s);

    private const string MainKey = "@tastiera|";

    public string[] CaptureRegistration()
    {
        var list = new List<string>();
        Do(organ =>
        {
            int best = -1, bestCount = 0;
            for (int m = (Loaded?.Odf.HasPedals == true ? 1 : 0); m < organ.Manuals.Count; m++)
            {
                int on = organ.Manuals[m].Stops.Count(s => Playable(s) && s.IsEngaged);
                if (on > bestCount) { best = m; bestCount = on; }
            }
            if (best >= 0) list.Add(MainKey + organ.Manuals[best].Name);
            foreach (var manual in organ.Manuals)
                foreach (var s in manual.Stops)
                    if (Playable(s) && s.IsEngaged) list.Add(manual.Name + "|" + s.Name);
        });
        return list.ToArray();
    }

    /// <summary>Draws exactly the saved stops (every other stop of the manuals is pushed in), the registration the organist chose for this song.</summary>
    private void DrawSavedStops(string[] saved)
    {
        var wanted = new HashSet<string>(saved, StringComparer.Ordinal);
        Do(organ =>
        {
            // Everything else in first, then the chosen ones out: a switch shared by two stops ends up drawn when one of them is wanted
            foreach (var manual in organ.Manuals)
                foreach (var s in manual.Stops)
                    if (Playable(s) && !wanted.Contains(manual.Name + "|" + s.Name)) s.Engage(false);
            foreach (var manual in organ.Manuals)
                foreach (var s in manual.Stops)
                    if (Playable(s) && wanted.Contains(manual.Name + "|" + s.Name)) s.Engage(true);
        });
    }
}

/// <summary>Which page started the piece on the stand (8 Nov 2026): it decides which button lights and who may go where.</summary>
public enum HymnOrigin { Liturgy, Canti, Bar, Rehearsal }
