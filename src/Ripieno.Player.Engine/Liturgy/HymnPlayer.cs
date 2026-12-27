using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>What the organist is doing with the hymn.</summary>
public enum HymnPhase { Ready, Intoning, Verse, Breath, Continuing, Cadence, Finished }

/// <summary>
/// A hymn played verse by verse under the organist's hand. The file is played with a <see cref="MidiSongPlayer"/>;
/// at the end of a verse the player goes on to the next one (back to the start when the file holds one verse),
/// leaving a breath between them, until the verses asked for are done. Around the written hymn the organist adds
/// what is asked: an intonation before the first verse, a continuation improvised on the hymn after the last one,
/// a cadence that closes at the next phrase end. All of it runs on the song thread, under the organ lock, like the
/// plain file player; what is improvised is built one phrase ahead, on that thread, never on the audio thread.
/// </summary>
public sealed class HymnPlayer
{
    private readonly IReadOnlyList<double> _starts;
    private readonly MidiSong _song;
    private MidiSongPlayer? _extra;          // the intonation, a phrase of the continuation or the cadence
    private Improviser? _improviser;
    private HymnMaterial? _material;    // the hymn's own notes, for everything the organist adds
    private List<double>? _phraseEnds;       // of the verse being played
    private double _breathUntil = double.NaN;
    private HymnPhase _afterBreath = HymnPhase.Verse;
    private int _verse;                      // 0-based verse being played
    private int _versesWanted;
    private int _versesPlanned;              // the verses asked for when laid out or set on the stand: what a new start goes back to
    private bool _closeRequested, _continueRequested;
    private double _finishAt = double.NaN;       // the last verse plays on until this time (end of the phrase it crossed into)
    private const double MaxFinishSeconds = 12;
    private readonly bool _exact;                // verse boundaries set by the organist (a canto): a verse ends exactly there
    private readonly MidiSong? _intro, _ending;  // the canto's own introduction and coda
    private readonly double? _cantoBreath;   // the breath between rounds chosen in the canto, at the written speed

    public HymnPlayer(MidiSong song, int verses, IReadOnlyList<double>? verseStarts = null)
    {
        _song = song;
        Inner = new MidiSongPlayer(song);
        _starts = verseStarts is { Count: > 0 } s ? s : VerseFinder.Find(song);
        _versesWanted = _versesPlanned = Math.Max(1, verses);
        Key = KeyFinder.Find(song);
        Beat = Harmony.Beat(song);
    }

    /// <summary>
    /// A hymn laid out from a canto: the verses start exactly where the organist said, the intonation is the canto's
    /// introduction (when it has one) and the last verse is followed by its coda instead of an added cadence.
    /// </summary>
    public HymnPlayer(CantoPerformance canto, int verses) : this(canto.Song, verses, canto.VerseStarts)
    {
        _exact = true;
        _intro = canto.Intro;
        _cantoBreath = canto.StanzaBreathSeconds;
        _ending = canto.Ending;
        _joined = canto.Shown;
        _introSeconds = canto.Intro?.DurationSeconds ?? 0;
        _invent = canto.Invent;
        _heldBreath = canto.PhraseBreathSeconds ?? MidiSongPlayer.DefaultHeldBreathSeconds;
        Inner.HeldBreathSeconds = _heldBreath;
        _parts = canto.Parts ?? [];
    }

    private readonly IReadOnlyList<CantoPartStart> _parts = [];   // where the kind of section changes in the song (a canto)
    private int _part = -1;

    /// <summary>
    /// The kind of section of the canto being played (stanza, refrain, interlude…); null outside the stanzas (ready, the
    /// introduction, the coda, what is made up, the end) and for a hymn without a canto.
    /// </summary>
    public CantoSectionKind? PartKind => Phase == HymnPhase.Verse && (uint)_part < (uint)_parts.Count ? _parts[_part].Kind : null;

    /// <summary>The round being played is the last one asked for.</summary>
    public bool LastRound => _verse + 1 >= _versesWanted;

    /// <summary>
    /// Goes up whenever a section of another kind or a new round begins (and when the hymn starts): who draws the stops of a
    /// part (26 Dec 2026) looks again only then, so «Ancora una strofa» or «Ultima strofa» pressed half way through a
    /// stanza never changes the stops under the choir.
    /// </summary>
    public int PartTurn { get; private set; }

    private int PartNow()
    {
        int now = -1;
        double position = Inner.Position + 1e-3;
        while (now + 1 < _parts.Count && _parts[now + 1].Seconds <= position) now++;
        return now;
    }

    /// <summary>A part or a round begins here: <see cref="PartKind"/> is the new one before <see cref="Changed"/> is raised.</summary>
    private void TurnPart()
    {
        _part = PartNow();
        PartTurn++;
    }

    private readonly bool _invent;   // the canto asks for the made-up intonation (7 Nov 2026: otherwise never made up)
    private readonly double _heldBreath = MidiSongPlayer.DefaultHeldBreathSeconds;   // seconds of breath at a phrase-end rest, in real time

    /// <summary>The made-up intonation is wanted (a canto that asks for it; never by default since 7 Nov 2026).</summary>
    public bool InventIntonation { get => _invent; init => _invent = value; }

    /// <summary>
    /// The hymn starts with something before the first verse: the canto's introduction or first bars, or the made-up
    /// intonation when the canto asks for it. False = «Avvia» only (7 Nov 2026: a file without a canto is not intoned).
    /// </summary>
    public bool HasAttack => _intro != null || _invent;

    /// <summary>True when the hymn follows a canto set up by the organist, not what was guessed from the file.</summary>
    public bool FromCanto => _exact;

    /// <summary>The file player underneath: position, speed, the song.</summary>
    public MidiSongPlayer Inner { get; }

    private double _speed = 1;

    /// <summary>Tempo factor of the whole hymn (0.5..1.5): the file, the intonation, the continuation and the close.</summary>
    public double Speed
    {
        get => _speed;
        set { _speed = Math.Clamp(value, 0.5, 1.5); Inner.Speed = _speed; if (_extra != null) _extra.Speed = _speed; }
    }

    private MidiSongPlayer NewExtra(MidiSong song) => new(song) { Speed = _speed, HeldBreathSeconds = _heldBreath };

    /// <summary>Seconds of silence between two verses (the choir breathes).</summary>
    public double BreathSeconds { get; set; } = 1.2;

    /// <summary>Seed of the continuation (0 = the day of the year).</summary>
    public int Seed { get; set; }

    public MusicalKey Key { get; }
    public double Beat { get; }
    public HymnPhase Phase { get; private set; } = HymnPhase.Ready;

    /// <summary>How many verses the file holds (1 = it is repeated for every verse).</summary>
    public int VersesInFile => _starts.Count;

    /// <summary>Verse being played, 1-based.</summary>
    public int Verse => _verse + 1;

    /// <summary>Verses asked for in all.</summary>
    public int VersesWanted => _versesWanted;

    /// <summary>
    /// Where (seconds in <see cref="Inner"/>) the verses asked for end: a canto is laid out with spare rounds for
    /// «Ancora una strofa», so the song itself runs on far past the planned end (5 Nov 2026, the progress bar stopped at a quarter).
    /// </summary>
    public double PlannedEndSeconds =>
        _versesWanted < _starts.Count ? _starts[_versesWanted] : _song.DurationSeconds;

    /// <summary>
    /// How long the hymn lasts as planned, in real seconds at the hymn's speed: introduction, the verses asked for (with the
    /// breaths of a file without a canto), the broadening of the last phrase or the coda. 10 Nov 2026, user: the clock said
    /// 9:29 for a canto of two minutes (it counted the spare stanzas laid out for «Ancora una strofa»); how long a canto
    /// lasts must be right, also in the Liturgia and after the speed changes.
    /// </summary>
    public double PlannedSeconds
    {
        get
        {
            double written = _intro?.DurationSeconds ?? 0, breaths = 0;
            if (_exact) written += PlannedEndSeconds;
            else
            {
                for (int v = 0; v < _versesWanted; v++) written += VerseEnd(v % _starts.Count) - _starts[v % _starts.Count];
                breaths = (_versesWanted - 1) * BreathSeconds;
            }
            written += _ending is { } ending ? ending.DurationSeconds * EndingStretch : LastPhraseStretch();
            return written / _speed + breaths;
        }
    }

    /// <summary>
    /// Where the hymn is, in real seconds at its speed, on the same scale as <see cref="PlannedSeconds"/> (never past it).
    /// </summary>
    public double ElapsedSeconds
    {
        get
        {
            var extra = _extra;
            double intro = _intro?.DurationSeconds ?? 0, written, breaths = 0;
            if (Phase == HymnPhase.Intoning) written = extra?.Position ?? 0;
            else if (Phase is HymnPhase.Cadence or HymnPhase.Finished && _ending != null && extra != null && ReferenceEquals(extra.Song, _ending))
                written = intro + PlannedEndSeconds + extra.Position;
            else if (Phase == HymnPhase.Finished) return PlannedSeconds;
            else if (_exact) written = intro + Inner.Position;
            else
            {
                written = intro;
                for (int v = 0; v < _verse; v++) written += VerseEnd(v % _starts.Count) - _starts[v % _starts.Count];
                written += Math.Max(0, Inner.Position - _starts[_verse % _starts.Count]);
                breaths = _verse * BreathSeconds;
            }
            return Math.Min(PlannedSeconds, written / _speed + breaths);
        }
    }

    // The coda eases off over its last 45% down to 55% of the tempo (Ritardando(p, 0.55, 0.45)): its time grows by this factor
    private static readonly double EndingStretch = 0.55 + 0.45 * Stretch(0.45);

    /// <summary>Written time of a stretch played under Ritardando(p, 0, depth), per written second: ∫ dp / (1 - depth·p²).</summary>
    private static double Stretch(double depth) => Math.Log((1 + Math.Sqrt(depth)) / (1 - Math.Sqrt(depth))) / (2 * Math.Sqrt(depth));

    /// <summary>The seconds the last phrase's broadening (<see cref="SlowTowardsTheEnd"/>) adds, at the written speed.</summary>
    private double LastPhraseStretch()
    {
        if (_stretchFor == _versesWanted) return _stretch;
        _stretchFor = _versesWanted;
        return _stretch = ComputeLastPhraseStretch();
    }

    private int _stretchFor = -1;
    private double _stretch;

    /// <summary>
    /// The last phrase of the last verse broadens (<see cref="SlowTowardsTheEnd"/>). False for a rehearsal (19 Dec 2026):
    /// the bars the choir drills are played in time to their end, round after round.
    /// </summary>
    public bool BroadenEnd { get; init; } = true;

    private double ComputeLastPhraseStretch()
    {
        if (!BroadenEnd) return 0;
        int last = Math.Max(0, _versesWanted - 1) % _starts.Count;
        double end = _exact && _versesWanted < _starts.Count ? _starts[_versesWanted] : VerseEnd(last);
        var ends = Harmony.PhraseEnds(_song, _starts[last], end);
        double from = Math.Max(end - Beat * 8, ends.Count >= 2 ? ends[^2] : 0);
        return end > from + 0.5 ? (end - from) * (Stretch(0.4) - 1) : 0;
    }

    public bool Playing => Phase is HymnPhase.Intoning or HymnPhase.Verse or HymnPhase.Breath or HymnPhase.Continuing or HymnPhase.Cadence;
    public bool Breathing => Phase == HymnPhase.Breath;
    public bool Finished => Phase == HymnPhase.Finished;

    /// <summary>
    /// The hymn has only just started: its introduction, or the first <paramref name="seconds"/> (real time) of the first
    /// verse. Then a wrong canto can still be stopped dead; later the assembly is singing and it is closed with a cadence.
    /// </summary>
    public bool JustStarted(double seconds) =>
        Phase == HymnPhase.Intoning || (Phase == HymnPhase.Verse && _verse == 0 && (Inner.Position - _starts[0]) / _speed < seconds);

    /// <summary>True when the notes being sent come from something the organist made up, not from the file.</summary>
    public bool PlayingGenerated => _extra != null && Phase is HymnPhase.Intoning or HymnPhase.Continuing or HymnPhase.Cadence;

    /// <summary>
    /// What the stand's score shows and where (6 Nov 2026, user: during «Prova il canto» the score stood still in the
    /// intro, then the intro looked detached from the stanza): a canto with an introduction is one score, the intro
    /// followed by the stanzas; an intonation made up from the hymn is shown on its own while it plays; null = the song.
    /// </summary>
    public (MidiSong Song, double Position)? Shown
    {
        get
        {
            var extra = _extra;
            if (_joined is { } joined)
            {
                if (Phase == HymnPhase.Intoning && extra != null && ReferenceEquals(extra.Song, _intro)) return (joined, extra.Position);
                if (Phase == HymnPhase.Ready) return (joined, 0);
                return (joined, _introSeconds + Inner.Position);
            }
            return Phase == HymnPhase.Intoning && extra != null ? (extra.Song, extra.Position) : null;
        }
    }

    private readonly MidiSong? _joined;   // the canto's introduction and stanzas as one score (CantoPerformance.Shown)
    private readonly double _introSeconds;

    /// <summary>A cadence was asked for and will come at the next phrase end.</summary>
    public bool ClosePending => _closeRequested;

    /// <summary>The continuation was asked for: after the last verse the organist goes on.</summary>
    public bool ContinuePending => _continueRequested;

    /// <summary>Raised on the playing thread whenever the verse or the phase changes.</summary>
    public event Action? Changed;

    /// <summary>Starts (or resumes) the hymn itself, from the verse it is at.</summary>
    public void Play()
    {
        if (Phase == HymnPhase.Finished) Reset();
        if (Phase == HymnPhase.Ready) { Phase = HymnPhase.Verse; _phraseEnds = null; TurnPart(); }
        Inner.Play();
        Changed?.Invoke();
    }

    /// <summary>Plays the intonation (first phrase, then the chord that gives the note), then the first verse.</summary>
    /// <param name="lead">Played instead of the hymn's own attack (a rehearsal's starting chord, 19 Dec 2026); null = the hymn's own.</param>
    public void Intone(MidiSong? lead = null)
    {
        if (Phase == HymnPhase.Finished) Reset();
        if (Phase != HymnPhase.Ready) return;
        if (lead == null && !HasAttack) { Play(); return; }   // nothing chosen before the verse: straight in
        var intonation = lead ?? _intro ?? Harmony.Intonation(Material);
        if (intonation.Sections.Count == 0) intonation.Sections = [(0, L.T("Introduzione"))];
        _extra = NewExtra(intonation);
        _extra.Play();
        Phase = HymnPhase.Intoning;
        Changed?.Invoke();
    }

    public void Pause(IMidiSongTarget target)
    {
        Inner.Pause(target);
        _extra?.Pause(target);
        _breathUntil = double.NaN;
        _finishAt = double.NaN;
        if (Phase != HymnPhase.Ready && Phase != HymnPhase.Finished) Phase = HymnPhase.Ready;
        Changed?.Invoke();
    }

    /// <summary>One verse more than planned.</summary>
    public void OneMoreVerse()
    {
        _versesWanted++;
        Changed?.Invoke();
    }

    /// <summary>
    /// The count of verses changed on the stand while the hymn is under way (28 Nov 2026, user: the choir is singing, a
    /// change must never cut the canto): never fewer than the verse being played.
    /// </summary>
    public void SetVersesWanted(int verses)
    {
        _versesPlanned = Math.Max(1, verses);
        _versesWanted = Math.Max(_versesPlanned, _verse + 1);
        Changed?.Invoke();
    }

    /// <summary>The verse being played is the last one: the hymn ends with it, on its own cadence.</summary>
    public void LastVerse()
    {
        _versesWanted = Math.Max(1, Math.Min(_versesWanted, _verse + 1));
        if (Phase == HymnPhase.Breath && _afterBreath == HymnPhase.Verse) EndOrContinue();
        Changed?.Invoke();
    }

    /// <summary>After the last verse the organist keeps playing on the hymn's material until told to close.</summary>
    public void Continue()
    {
        _continueRequested = true;
        if (Phase == HymnPhase.Finished) { Reset(); Phase = HymnPhase.Ready; }
        if (Phase == HymnPhase.Ready) StartContinuation();
        Changed?.Invoke();
    }

    /// <summary>Closes with a cadence at the next phrase end (at once while breathing or intoning).</summary>
    public void CloseWithCadence(IMidiSongTarget target)
    {
        _closeRequested = true;
        _continueRequested = false;
        if (Phase is HymnPhase.Breath or HymnPhase.Intoning or HymnPhase.Ready) StartCadence(target, LastSounding(target));
        Changed?.Invoke();
    }

    /// <summary>Keys up now, wherever the hymn is.</summary>
    public void StopNow(IMidiSongTarget target)
    {
        Inner.Pause(target);
        _extra?.Pause(target);
        _extra = null;
        _breathUntil = double.NaN;
        _finishAt = double.NaN;
        _closeRequested = _continueRequested = false;
        Phase = HymnPhase.Finished;
        Changed?.Invoke();
    }

    /// <summary>Sends what is due; false once the hymn is over.</summary>
    public bool Pump(double clockSeconds, IMidiSongTarget target)
    {
        switch (Phase)
        {
            case HymnPhase.Ready:
                return true;
            case HymnPhase.Finished:
                return false;
            case HymnPhase.Breath:
                if (clockSeconds < _breathUntil) return true;
                _breathUntil = double.NaN;
                if (_afterBreath == HymnPhase.Verse) StartVerse(_verse + 1, target);
                else StartContinuation();
                Changed?.Invoke();
                return true;
            case HymnPhase.Intoning:
                if (_extra!.Pump(clockSeconds, target)) return true;
                _extra = null;
                // The intonation leads into the first stanza in time: its last beat of rest is the choir's breath
                // (5 Nov 2026, the user: no gap of seconds before the hymn)
                StartVerse(0, target);
                Changed?.Invoke();
                return true;
            case HymnPhase.Cadence:
                _extra!.Speed = _speed * Ritardando(_extra.Position / Math.Max(0.1, _extra.Song.DurationSeconds), 0.55, 0.45);
                if (_extra!.Pump(clockSeconds, target)) return true;
                _extra = null;
                Phase = HymnPhase.Finished;
                Changed?.Invoke();
                return false;
            case HymnPhase.Continuing:
                if (_extra!.Pump(clockSeconds, target)) return true;
                if (_closeRequested) { StartCadence(target, _improviser!.LastChord); return true; }
                _extra = NewExtra(_improviser!.NextPhrase());
                _extra.Play();
                return true;
        }
        // A verse of the file. The cadence is checked before the pump, so the first note of the next phrase never slips out
        _phraseEnds ??= Harmony.PhraseEnds(_song, _starts[_verse % _starts.Count], VerseEnd(_verse % _starts.Count));
        if (_closeRequested && AtPhraseEnd())
        {
            if (OnlyLastPhraseLeft())
            {
                // The hymn's own last phrase is the best close there is: let it finish, then stop
                _closeRequested = _continueRequested = false;
                _versesWanted = _verse + 1;
                Changed?.Invoke();
            }
            else
            {
                StartCadence(target, LastSounding(target));
                return true;
            }
        }
        SlowTowardsTheEnd();
        // A section of another kind begins: said before its first note is sent, so its stops are drawn in time
        if (_parts.Count > 0 && PartNow() != _part)
        {
            TurnPart();
            Changed?.Invoke();
        }
        int next = _verse + 1;
        // The next verse's first notes must not slip out before the organist turns the page: the file player stops just short of it
        // (with a canto also after the last verse: the stanzas laid out after it are not to be heard)
        Inner.Limit = (next % _starts.Count) != 0 && next < _starts.Count && (next < _versesWanted || _exact) ? _starts[next] : double.PositiveInfinity;
        // ...nor the first notes of the next kind of section before its stops are drawn
        if (_part + 1 < _parts.Count) Inner.Limit = Math.Min(Inner.Limit, _parts[_part + 1].Seconds);
        Inner.Pump(clockSeconds, target);
        bool verseOver = (next % _starts.Count) != 0 && next < _starts.Count ? Inner.Position >= _starts[next] - 1e-3 : Inner.Finished;
        if (!verseOver) return true;
        if (next >= _versesWanted)
        {
            // The verse boundary found in the file can fall inside a phrase (the chord of its last bar is still sounding):
            // the last verse plays on to the end of that phrase, so the hymn never stops in the middle of a note
            if (double.IsNaN(_finishAt) && _exact) _finishAt = next < _starts.Count ? _starts[next] - 1e-3 : _song.DurationSeconds;
            if (double.IsNaN(_finishAt) && next < _starts.Count)
            {
                double from = _starts[next], limit = from + MaxFinishSeconds;
                var ends = Harmony.PhraseEnds(_song, from, limit);
                double end = ends.FirstOrDefault(e => e > Inner.Position + 0.05 && e < limit - 0.01, double.NaN);
                double at = double.IsNaN(end) ? Inner.Position : end;
                _finishAt = WhenSoundingNotesEnd(at, at + 6);
            }
            if (Inner.Position < _finishAt && !Inner.Finished) return true;
            _finishAt = double.NaN;
            Inner.Pause(target);
            if (_continueRequested) { Breathe(clockSeconds, HymnPhase.Continuing); return true; }
            if (_ending != null) { StartEnding(); return true; }
            // The hymn ends as written: a cadence only when the organist asks for it (5 Nov 2026, the user)
            Phase = HymnPhase.Finished;
            Changed?.Invoke();
            return false;
        }
        if (_exact && next < _starts.Count)
        {
            // A canto is laid out as written, its rests included (the upbeat of the Benedetto after the Osanna): the next
            // stanza follows in time, no breath added (4 Nov 2026, the user: "c'è un vuoto e si interrompe")
            _verse = next;
            _phraseEnds = null;
            TurnPart();
            Changed?.Invoke();
            return true;
        }
        Inner.Pause(target);
        Inner.Limit = double.PositiveInfinity;
        // A file that already leaves a silence between its verses needs less breath on top
        Breathe(clockSeconds, HymnPhase.Verse, already: next < _starts.Count ? SilenceBefore(_starts[next]) : 0);
        return true;
    }

    /// <summary>
    /// The time the last note that is already sounding at <paramref name="at"/> is released (never past <paramref name="cap"/>):
    /// a phrase of the melody can end while the chord under it goes on, and the hymn must not cut that chord.
    /// </summary>
    private double WhenSoundingNotesEnd(double at, double cap)
    {
        var started = new Dictionary<(int Channel, int Pitch), double>();
        double last = at;
        foreach (var e in _song.Events)
        {
            if (e.Seconds > cap) break;
            if (e.Kind is not (MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff)) continue;
            var key = (e.Channel, e.Data1);
            if (e.Kind == MidiSongEventKind.NoteOn && e.Data2 > 0) { started.TryAdd(key, e.Seconds); continue; }
            if (started.Remove(key, out double on) && on < at - 0.01 && e.Seconds > last) last = e.Seconds;
        }
        return Math.Min(last, cap);
    }

    /// <summary>1 down to 1-<paramref name="depth"/>: from <paramref name="from"/> (0..1) of the way the tempo eases off, more and more.</summary>
    internal static double Ritardando(double progress, double from, double depth)
    {
        double p = Math.Clamp((progress - from) / (1 - from), 0, 1);
        return 1 - depth * p * p;
    }

    /// <summary>The last phrase of the last verse broadens: the tempo eases off up to 40% towards the final chord.</summary>
    private void SlowTowardsTheEnd()
    {
        // With a coda the hymn goes on at tempo: the coda is what slows down
        bool last = BroadenEnd && _verse + 1 >= _versesWanted && !_continueRequested && _ending == null;
        double factor = 1;
        if (last)
        {
            double end = double.IsNaN(_finishAt) ? VerseEnd(_verse % _starts.Count) : _finishAt;
            double from = Math.Max(end - Beat * 8, _phraseEnds is { Count: >= 2 } ? _phraseEnds[^2] : 0);
            if (end > from + 0.5) factor = Ritardando((Inner.Position - from) / (end - from), 0, 0.4);
        }
        Inner.Speed = _speed * factor;
    }

    /// <summary>Seconds of silence just before <paramref name="at"/>: the time since the last note ended (0 when notes still sound).</summary>
    private double SilenceBefore(double at)
    {
        int sounding = 0;
        double lastOff = 0;
        foreach (var e in _song.Events)
        {
            if (e.Seconds >= at - 1e-3) break;
            if (e.Kind == MidiSongEventKind.NoteOn) sounding++;
            else if (e.Kind == MidiSongEventKind.NoteOff) { sounding = Math.Max(0, sounding - 1); lastOff = e.Seconds; }
        }
        return sounding > 0 ? 0 : Math.Max(0, at - lastOff);
    }

    private void Reset()
    {
        _verse = 0;
        // «Ancora una strofa» and «Ultima strofa» were for the round just played: the next one has the verses planned
        // (19 Dec 2026: «Di nuovo» of a psalm and «Da capo» started with the count changed the time before)
        _versesWanted = _versesPlanned;
        _extra = null;
        _improviser = null;
        _phraseEnds = null;
        _finishAt = double.NaN;
        _closeRequested = _continueRequested = false;
        Inner.Seek(0, NullTarget.Instance);
        Phase = HymnPhase.Ready;
    }

    private HymnMaterial Material => _material ??= MaterialFor(_song, _starts);

    /// <summary>
    /// The first verse's material, or more when the verse is too short to have an incipit and a close of its own: the next
    /// verses are taken in, up to the whole piece. 5 Nov 2026, the user: a canto whose first stanza was one bar gave an
    /// intonation of one bar; whatever the score and the sections, the intonation must make sense on its own.
    /// </summary>
    internal static HymnMaterial MaterialFor(MidiSong song, IReadOnlyList<double> starts)
    {
        double beat = Harmony.Beat(song);
        HymnMaterial? material = null;
        for (int next = 1; next <= starts.Count; next++)
        {
            double end = next < starts.Count ? starts[next] : song.DurationSeconds;
            material = new HymnMaterial(song, starts[0], end);
            if (material.Phrases.Count >= 2 && end - starts[0] >= beat * 8) break;
        }
        return material!;
    }

    /// <summary>True when the position is at the start of the verse's last phrase (or inside it).</summary>
    private bool OnlyLastPhraseLeft() => _phraseEnds is { Count: >= 2 } && Inner.Position >= _phraseEnds[^2] - 0.03 && !Inner.Finished;

    private double VerseEnd(int verseInFile) => verseInFile + 1 < _starts.Count ? _starts[verseInFile + 1] : _song.DurationSeconds;

    private bool AtPhraseEnd()
    {
        if (_phraseEnds == null) return false;
        double position = Inner.Position;
        foreach (double end in _phraseEnds)
            if (position >= end - 0.03 && position < end + 0.3) return true;
        return Inner.Finished;
    }

    private void Breathe(double clock, HymnPhase then, double already = 0)
    {
        _afterBreath = then;
        // In real time at any speed (11 Nov 2026, user: «se mando più forte non vuol dire che i respiri devono essere più veloci»):
        // the silence the song already leaves is song time, so it counts for less when the hymn goes faster
        double breath = _cantoBreath ?? BreathSeconds;
        already /= Math.Max(0.01, _speed);
        _breathUntil = clock + Math.Max(Math.Min(0.3, breath), breath - already);
        Phase = HymnPhase.Breath;
        Changed?.Invoke();
    }

    private void EndOrContinue()
    {
        _breathUntil = double.NaN;
        _finishAt = double.NaN;
        if (_continueRequested) StartContinuation();
        else { Phase = HymnPhase.Finished; }
    }

    private void StartVerse(int verse, IMidiSongTarget target)
    {
        Inner.Speed = _speed;
        _verse = verse;
        _phraseEnds = null;
        Inner.Seek(_starts[verse % _starts.Count], target);
        Inner.Play();
        Phase = HymnPhase.Verse;
        TurnPart();
    }

    private void StartContinuation()
    {
        _improviser ??= new Improviser(Material, Seed);
        _extra = NewExtra(_improviser.NextPhrase());
        _extra.Play();
        Phase = HymnPhase.Continuing;
        Changed?.Invoke();
    }

    private void StartCadence(IMidiSongTarget target, IReadOnlyList<int> lastChord)
    {
        Inner.Pause(target);
        _extra?.Pause(target);
        _closeRequested = false;
        _extra = NewExtra(Harmony.Closing(Material, lastChord));
        _extra.Play();
        Phase = HymnPhase.Cadence;
        Changed?.Invoke();
    }

    /// <summary>The canto's coda after the last verse, easing off towards its last chord.</summary>
    private void StartEnding()
    {
        _closeRequested = false;
        _extra = NewExtra(_ending!);
        _extra.Play();
        Phase = HymnPhase.Cadence;
        Changed?.Invoke();
    }

    /// <summary>The pitches of the file sounding at the player's position (for the voicing of the cadence).</summary>
    private IReadOnlyList<int> LastSounding(IMidiSongTarget _)
    {
        double at = Inner.Position;
        var sounding = new List<int>();
        var open = new Dictionary<(int, int, int), int>();
        foreach (var e in _song.Events)
        {
            if (e.Seconds > at) break;
            var key = (e.Track, e.Channel, e.Data1);
            if (e.Kind == MidiSongEventKind.NoteOn) open[key] = e.Data1;
            else if (e.Kind == MidiSongEventKind.NoteOff) open.Remove(key);
        }
        sounding.AddRange(open.Values);
        if (sounding.Count == 0)
        {
            // Between notes: the last chord that was struck
            double last = -1;
            foreach (var e in _song.Events)
            {
                if (e.Seconds > at) break;
                if (e.Kind != MidiSongEventKind.NoteOn) continue;
                if (e.Seconds > last + 0.05) { sounding.Clear(); last = e.Seconds; }
                sounding.Add(e.Data1);
            }
        }
        return sounding;
    }

    private sealed class NullTarget : IMidiSongTarget
    {
        public static readonly NullTarget Instance = new();
        public void Note(int track, int channel, int note, int velocity) { }
        public void Controller(int track, int channel, int controller, int value) { }
        public void Stop(string name, bool on) { }
        public void ReleaseAll() { }
    }
}
