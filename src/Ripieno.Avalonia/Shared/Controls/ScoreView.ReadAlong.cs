using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Services;

namespace Ripieno.Player.Controls;

/// <summary>
/// «Da leggere» (30 Nov 2026, user): the score of a canto or a MIDI file shown only for the organist to play it. Nothing
/// sounds; the score stands still until a note of the start is played, then follows the organist's notes and tempo, and
/// stops a little after the organist does (<see cref="ReadAlongClock"/>). While a piece is read, the view shows it instead of what the stand plays.
/// </summary>
public sealed partial class ScoreView
{
    private ReadAlongClock? _readClock;
    private MidiSong? _readSong;
    private SongNotes? _readNotes;
    private ReadAlongState _readShownState;

    /// <summary>
    /// The two ways of the «Partitura», said on the page (30 Nov 2026, user: «devi spiegare come funziona»): a MIDI opened
    /// from the console is played by the organ and scrolls here; a canto opened here is for the organist to play.
    /// </summary>
    public static string HowFromConsole => L.T("MIDI aperto dalla console con «Suona MIDI…»: lo suona l'organo e qui vedi scorrere la musica.");

    /// <inheritdoc cref="HowFromConsole"/>
    public static string HowToRead => L.T("Canto aperto qui con «Apri da leggere…»: serve per suonarlo tu. L'organo non suona, la partitura parte quando attacchi e segue le tue note e il tuo tempo.");

    /// <summary>How the score follows the organist (30 Nov 2026, user: «magari scrivilo»): the melody leads, wrong lower notes are harmless.</summary>
    public static string HowItFollows => L.T("Comanda il canto: la nota più alta che suoni sposta la partitura e ne dà il tempo; un basso o una nota interna sbagliati non la spostano. Su una corona aspetta; se smetti per 3 secondi si ferma e quando riprendi ti ritrova, anche da una strofa più avanti.");

    /// <summary>The name of the piece being read, or null when the view follows the stand.</summary>
    public string? ReadingName { get; private set; }

    /// <summary>What the read-along score is doing; null when no piece is read.</summary>
    public ReadAlongState? ReadingState => _readClock?.State;

    /// <summary>Raised on the UI thread when a piece is opened or closed, or the read-along score starts, stops or ends.</summary>
    public event Action? ReadingChanged;

    /// <summary>Shows <paramref name="score"/> to be read, still until the organist plays.</summary>
    public void ReadAlong(MidiSong score, double speed, string name)
    {
        _readSong = score;
        _readNotes = new SongNotes(score);
        _readSpeed = speed;
        ReadingName = name;
        _readClock = NewClock(score.DurationSeconds);
        _readShownState = _readClock.State;
        _lastPosition = _firstRow = double.NaN;
        _session.TakePageTurns();   // a piston pressed before the piece was opened turns nothing
        ReadingChanged?.Invoke();
    }

    private double _readSpeed = 1;

    /// <summary>What moves the score read (kept in the settings); changing it keeps the piece where it is.</summary>
    public ReadAlongAdvance ReadAdvance
    {
        get => _session.Settings.ReadAdvance;
        set
        {
            if (value == ReadAdvance) return;
            _session.Settings.ReadAdvance = value;
            _session.Settings.Save();
            RemakeClock();
        }
    }

    /// <summary>The clock of the piece read, on the staves the organist plays and with what moves it now.</summary>
    private ReadAlongClock NewClock(double duration)
    {
        var left = LeftOut();
        var notes = _readNotes!;
        if (left.Count > 0 && _readSong is { } song) notes = notes.Only(t => !left.Contains(StaffName(song, t)));
        return new ReadAlongClock(notes, duration, _readSpeed, _session.Settings.ReadAdvance);
    }

    /// <summary>A choice changed: a new clock, the piece where it was.</summary>
    private void RemakeClock()
    {
        if (_readClock is { } old && _readNotes != null)
        {
            _readClock = NewClock(old.Duration);
            if (old.Position > 0) _readClock.Seek(old.Position);
        }
        _lastPosition = double.NaN;
        Changed();
    }

    /// <summary>The written part a track belongs to: «Organo (rigo 2)» is a staff of «Organo»; a track with no name is «Rigo N».</summary>
    private static string StaffName(MidiSong song, int track)
    {
        string name = track < song.TrackNames.Count ? song.TrackNames[track] : "";
        int cut = name.LastIndexOf(" (rigo ", StringComparison.Ordinal);
        if (cut > 0) name = name[..cut];
        return name.Length > 0 ? name : L.F("Rigo {0}", track + 1);
    }

    private IReadOnlyCollection<string> LeftOut() =>
        ReadingName != null && _session.Settings.ReadStavesLeftOut.TryGetValue(ReadingName, out var left) ? left : [];

    /// <summary>
    /// The parts of the piece read, from the top, and whether the organist plays each (19 Dec 2026, user: «fai la scelta di
    /// quali righi suoni»): a part not played is drawn but the score never waits for its notes.
    /// </summary>
    public IReadOnlyList<(string Name, bool Played)> ReadStaves
    {
        get
        {
            if (_readSong is not { } song || _readNotes is not { } notes) return [];
            var left = LeftOut();
            return notes.Notes.Select(n => n.Track).Distinct().Order().Select(t => StaffName(song, t)).Distinct()
                .Select(name => (name, !left.Contains(name))).ToList();
        }
    }

    /// <summary>The organist plays part <paramref name="name"/> or not (kept in the settings for this piece); the last part played stays.</summary>
    public void PlayStaff(string name, bool played)
    {
        if (ReadingName is not { } piece) return;
        var staves = ReadStaves;
        if (!played && staves.Count(s => s.Played && s.Name != name) == 0) return;
        var left = staves.Where(s => !s.Played).Select(s => s.Name).Where(n => n != name).ToList();
        if (!played) left.Add(name);
        if (left.Count == 0) _session.Settings.ReadStavesLeftOut.Remove(piece); else _session.Settings.ReadStavesLeftOut[piece] = left;
        _session.Settings.Save();
        RemakeClock();
    }

    /// <summary>What the choice of the staves is for, said where it is offered.</summary>
    public static string HowStaves => L.T("Tocca i righi che NON suoni (il solista, il coro sopra l'organo): restano scritti, ma la partitura non aspetta le loro note e segue solo le tue.");

    /// <summary>How the sheet of the score read is shown (kept in the settings).</summary>
    public ScoreSheet ReadSheet
    {
        get => _session.Settings.ReadSheet;
        set
        {
            if (value == ReadSheet) return;
            _session.Settings.ReadSheet = value;
            _session.Settings.Save();
            _lastPosition = _firstRow = double.NaN;
            Changed();
        }
    }

    /// <summary>The place reached is marked on the score read (kept in the settings).</summary>
    public bool ReadMarker
    {
        get => _session.Settings.ReadMarker;
        set
        {
            if (value == ReadMarker) return;
            _session.Settings.ReadMarker = value;
            _session.Settings.Save();
            _lastPosition = double.NaN;
            Changed();
        }
    }

    /// <summary>The steady pace of the score read, against the written tempo (1 = as written); null when it is not running that way.</summary>
    public double? ReadPace => _readClock is { Advance: ReadAlongAdvance.Steady } clock ? clock.Rate : null;

    /// <summary>The steady pace made a little slower or quicker.</summary>
    public void ChangeReadPace(int direction)
    {
        _readClock?.Pace(direction > 0 ? 1.05 : 1 / 1.05);
        Changed();
    }

    /// <summary>
    /// The steady pace taken from the metronome (19 Dec 2026, user: «tempo preso dal metronomo»): its beats a minute
    /// against the tempo written at the start of the piece. False when the score does not run at a steady pace.
    /// </summary>
    public bool PaceFromMetronome()
    {
        if (_readClock is not { Advance: ReadAlongAdvance.Steady } clock || _readSong is not { } song) return false;
        var m = _session.Settings.Metronome;
        double written = song.Tempos.Count > 0 && song.Tempos[0].MicrosPerQuarter > 0 ? 60e6 / song.Tempos[0].MicrosPerQuarter : 120;
        clock.SetPace(m.Bpm * 4.0 / Math.Max(1, m.BeatUnit) / written);
        Changed();
        return true;
    }

    // The names and the explanations of the choices, said once here and read by the page that offers them (SSOT)

    public static string AdvanceName(ReadAlongAdvance a) => a switch
    {
        ReadAlongAdvance.Melody => L.T("Segue il canto"),
        ReadAlongAdvance.AllNotes => L.T("Segue tutte le note"),
        ReadAlongAdvance.Steady => L.T("A tempo"),
        _ => L.T("A mano"),
    };

    public static string AdvanceHow(ReadAlongAdvance a) => a switch
    {
        ReadAlongAdvance.Melody => HowItFollows,
        ReadAlongAdvance.AllNotes => L.T("Ogni accordo scritto, nel suo ordine, sposta la partitura, qualunque voce lo suoni: per i brani dove la voce più alta non è tua (un solista o il coro sopra l'organo) o dove il canto sta al tenore o al pedale. Va suonato tutto quello che è scritto."),
        ReadAlongAdvance.Steady => L.T("Non ascolta le note: parte al primo tasto e va al tempo del brano, come un metronomo che gira le pagine. Più lento e più svelto con − e +; se smetti per 3 secondi si ferma e riparte al primo tasto."),
        _ => L.T("Non si muove da sola: giri tu, strisciando il dito come sul telefono, con ‹ ›, con le frecce e Pag↑ Pag↓ (anche da un pedale gira-pagine) o con un pistone della console."),
    };

    public static string SheetName(ScoreSheet s) => s switch
    {
        ScoreSheet.Scroll => L.T("Nastro che scorre"),
        ScoreSheet.Pages => L.T("Pagine ferme"),
        ScoreSheet.Halves => L.T("Mezza pagina alla volta"),
        ScoreSheet.Book => L.T("Libro a due pagine"),
        _ => L.T("Righe che salgono"),
    };

    public static string SheetHow(ScoreSheet s) => s switch
    {
        ScoreSheet.Scroll => L.T("Un rigo solo, lungo quanto il brano, che scorre sotto la riga del punto dove sei."),
        ScoreSheet.Pages => L.T("Il foglio sta fermo, con più righe una sotto l'altra; alla fine si gira pagina, una battuta prima come fa un voltapagine."),
        ScoreSheet.Book => L.T("Due pagine affiancate, per gli schermi larghi: suoni quella sotto la riga marrone, e l'altra mostra già la pagina dopo. Passato alla nuova pagina, dopo la prima battuta quella finita lascia il posto alla successiva: nessun foglio che gira."),
        ScoreSheet.Halves => L.T("Il foglio sta fermo; quando suoni la metà di sotto, la metà di sopra mostra già la pagina dopo (sopra la riga marrone): non c'è mai un giro tutto in una volta."),
        _ => L.T("Il foglio sta fermo; finita una riga sale la successiva, così sotto quella che suoni vedi sempre le prossime."),
    };

    /// <summary>How the pages are turned by hand, whatever moves the score.</summary>
    public static string HowToTurn => L.T("Per girare tu: striscia il dito verso sinistra (avanti) o verso destra (indietro), come sul telefono: il foglio segue il dito. Oppure ‹ ›, frecce e Pag↑ Pag↓. Se la partitura segue le note, dopo il giro ti aspetta lì.")
        + "\n" + L.T("Tocca due volte una battuta per ripartire da lì. Un pistone o un pedaletto della console gira pagina: tasto destro su ‹ o › per collegarlo.");

    /// <summary>Back to the top of the piece read, waiting for the first key.</summary>
    public void RestartReading()
    {
        if (_readClock == null) return;
        _readClock.Restart();
        _lastPosition = _firstRow = double.NaN;
        Changed();
    }

    /// <summary>Closes the piece read: the view follows the stand again.</summary>
    public void StopReading()
    {
        _readClock = null;
        _readSong = null;
        _readNotes = null;
        ReadingName = null;
        _lastPosition = double.NaN;
        ReadingChanged?.Invoke();
    }

    /// <summary>A frame while a piece is read: the clock steps on the organist's keys; true when the view must be drawn.</summary>
    private bool AdvanceReading(ReadAlongClock clock, double dt)
    {
        if (_session.TakePageTurns() is not 0 and int turns) TurnPage(Math.Sign(turns));
        clock = _readClock ?? clock;
        clock.Step(dt, Presses(clock));
        if (clock.State != _readShownState) Changed();
        _glide.Set(clock.Position, _readSong);
        int version = _session.StateVersion;
        if (ClimbRows(dt) | FlipStep(dt)) return true;
        if (_glide.Position == _lastPosition && version == _lastVersion) return false;
        _lastPosition = _glide.Position;
        _lastVersion = version;
        return true;
    }

    private void Changed()
    {
        _readShownState = _readClock?.State ?? ReadAlongState.Waiting;
        ReadingChanged?.Invoke();
    }

    private bool[][] _keyWasDown = [];

    /// <summary>
    /// Hands the clock every key gone down since the last frame (as the written note: the transposer taken off) and says
    /// whether some key of a keyboard or the pedal is held. Nothing allocated per frame.
    /// </summary>
    private bool Presses(ReadAlongClock clock)
    {
        var organ = _session.Organ;
        if (organ == null) return false;
        if (_keyWasDown.Length != organ.Manuals.Count) _keyWasDown = organ.Manuals.Select(_ => new bool[128]).ToArray();
        int transpose = _session.Settings.TransposeSemitones;
        bool any = false;
        for (int mi = 0; mi < organ.Manuals.Count; mi++)
        {
            var m = organ.Manuals[mi];
            var was = _keyWasDown[mi];
            for (int k = 0; k < m.AccessibleKeyCount; k++)
            {
                int pitch = m.FirstAccessibleMidiNote + k;
                if ((uint)pitch > 127) continue;
                bool down = m.IsKeyDown(k + m.FirstAccessibleLogicalKey - 1);
                if (down && !was[pitch]) clock.Press(pitch - transpose);
                was[pitch] = down;
                any |= down;
            }
        }
        return any;
    }

    /// <summary>The piece the view shows: the one read, else what the stand plays (null fields = nothing loaded).</summary>
    private (MidiSong? Piece, SongNotes? Notes, (MidiSong Song, double Position)? Shown, (double Elapsed, double Length, double Speed)? Clock) Current()
    {
        if (_readClock is { } clock && _readSong is { } read)
            return (read, _readNotes, (read, clock.Position), (clock.Position / clock.Speed, clock.Duration / clock.Speed, clock.Rate));
        var song = _session.Song;
        if (song == null) return (null, null, null, null);
        return (song.Song, _session.SongNotes, _session.ScoreShown, _session.SongClock ?? (song.Position, song.Song.DurationSeconds, song.Speed));
    }

    /// <summary>The manual a track plays, for the colours: none while reading (the canto keeps its own parts).</summary>
    private int ManualOf(int track, int channel) => _readClock != null ? -1 : _session.SongManualOf(track, channel);
}
