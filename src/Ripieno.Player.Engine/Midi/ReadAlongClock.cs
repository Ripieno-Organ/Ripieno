namespace Ripieno.Player.Engine.Midi;

/// <summary>What the read-along score is doing.</summary>
public enum ReadAlongState { Waiting, Following, Stopped, Finished }

/// <summary>
/// What moves the read-along score (19 Dec 2026, user: «trova un altro sistema per far scorrere la partitura … dà più scelte
/// possibili all'utente»). <see cref="Melody"/>: the highest moving line leads (the first way, 30 Nov). <see cref="AllNotes"/>:
/// every written chord in its order, whatever voice plays it (a piece whose top line is not the organist's). <see cref="Steady"/>:
/// nothing is listened to but the first key, the score runs at its tempo. <see cref="ByHand"/>: it only moves when the
/// organist turns it (<see cref="ReadAlongClock.Seek"/>).
/// </summary>
public enum ReadAlongAdvance { Melody, AllNotes, Steady, ByHand }

/// <summary>
/// The clock of a score shown only to be played by the organist (30 Nov 2026, user: «appena appare sta ferma, appena inizio a
/// suonare scorre»; then «fallo che segua il mio tempo»). Nothing sounds. Every key the organist presses is matched with the
/// next notes of the score: a note that belongs there moves the score to it, and the time between two matched notes gives
/// the organist's tempo, which the score keeps between them. It never runs past the next written note not played yet, so a
/// held corona or a slower phrase makes it wait. Wrong notes move nothing.
/// The melody leads (user, same day: «fallo che comandi il canto»): the highest line of the score - in each chord the note
/// that starts above everything sounding, so where only the accompaniment plays its top note leads - moves the score and
/// gives the tempo. The other voices never do, so a wrong bass is harmless; they only carry it on while the melody holds a
/// long note, never past its next note, and keep it from stopping while they are held.
/// It stands still until a key that belongs to the start of the piece. When the organist stops while the score
/// still has notes (a stanza less, a stop half way), after <see cref="QuietSeconds"/> it stops too; the next key is looked
/// for further on (a skipped stanza is found). Rests of the score are not silence. At the end it waits; a new key that
/// belongs to the start begins again.
/// </summary>
public sealed class ReadAlongClock
{
    /// <summary>Seconds of organ silence, while the score has notes, before the score stops.</summary>
    public const double QuietSeconds = 3;

    /// <summary>Notes starting within this many seconds are one chord.</summary>
    private const double ChordSpread = 0.04;

    /// <summary>Score seconds ahead of where the score is, where a key is looked for while following.</summary>
    private const double AheadFollowing = 1.5;

    /// <summary>Score seconds ahead where the key is looked for after the score stopped.</summary>
    private const double AheadResuming = 40;

    /// <summary>Score seconds before the next chord within which its note an octave away is taken for it.</summary>
    private const double OctaveEarly = 0.5;

    /// <summary>Real seconds within which the other notes of a chord just matched are taken as that chord.</summary>
    private const double ChordPress = 0.25;

    private readonly SongNotes _notes;
    private readonly double[] _onsetTimes;
    private readonly int[][] _onsetPitches;
    private readonly int[] _onsetLead;          // the melody note a chord starts, -1 when the melody holds over it
    private double _leadScore, _leadReal;       // the last melody note matched: where in the score, when played
    private int _next;                          // the first written chord not played yet
    private double _now;                        // real seconds since the clock was made
    private double _anchorScore, _anchorReal;   // the last chord matched: where in the score, when played
    private double _quiet;                      // real seconds without keys while the score had notes
    private double _target;                     // where the score should be now (Position glides to it)
    private ulong _usedLow, _usedHigh;          // the keys pressed for the chord just matched (a key pressed again is a new note)
    private int _guess = -1;                    // a later place a key fitted while the expected note was missed
    private double _guessReal;

    /// <summary>Score seconds ahead where the organist is looked for again after a missed note.</summary>
    private const double CatchAhead = 4;

    /// <summary>Real seconds two keys may be apart to count as one after the other when the organist is looked for again.</summary>
    private const double GuessSeconds = 3;

    /// <summary>What moves the score.</summary>
    public ReadAlongAdvance Advance { get; }

    public ReadAlongClock(SongNotes notes, double durationSeconds, double speed, ReadAlongAdvance advance = ReadAlongAdvance.Melody)
    {
        Advance = advance;
        _notes = notes;
        Speed = Math.Clamp(speed, 0.25, 2);
        Rate = Speed;
        Duration = Math.Max(0, durationSeconds);
        var times = new List<double>();
        var pitches = new List<int[]>();
        var list = notes.Notes;
        for (int i = 0; i < list.Count;)
        {
            double start = list[i].Start;
            var chord = new List<int>();
            for (; i < list.Count && list[i].Start - start <= ChordSpread; i++) chord.Add(list[i].Pitch);
            times.Add(start);
            pitches.Add(chord.Distinct().ToArray());
        }
        _onsetTimes = times.ToArray();
        _onsetPitches = pitches.ToArray();
        _onsetLead = new int[_onsetTimes.Length];
        for (int j = 0; j < _onsetTimes.Length; j++)
        {
            // The highest note still sounding from before: a chord starting under it does not start the melody
            double t = _onsetTimes[j];
            int held = -1;
            for (int i = notes.FirstVisible(t); i < list.Count && list[i].Start < t - ChordSpread; i++)
                if (list[i].End > t + ChordSpread) held = Math.Max(held, list[i].Pitch);
            int top = _onsetPitches[j].Max();
            _onsetLead[j] = top >= held ? top : -1;
        }
    }

    /// <summary>Where the score is, in written seconds.</summary>
    public double Position { get; private set; }

    /// <summary>The canto's speed (written seconds per real second), where the tempo starts from.</summary>
    public double Speed { get; }

    /// <summary>The organist's tempo now (written seconds per real second).</summary>
    public double Rate { get; private set; }

    public double Duration { get; }
    public ReadAlongState State { get; private set; } = ReadAlongState.Waiting;

    private bool All => Advance == ReadAlongAdvance.AllNotes;

    /// <summary>Chord <paramref name="j"/> is a step of the line that leads (every chord when all the notes lead).</summary>
    private bool LeadStep(int j) => All || _onsetLead[j] >= 0;

    /// <summary><paramref name="pitch"/> is the note that leads chord <paramref name="j"/> (any of its notes when all lead).</summary>
    private bool Leads(int j, int pitch) => All ? Array.IndexOf(_onsetPitches[j], pitch) >= 0 : _onsetLead[j] == pitch;

    private bool Used(int pitch) => (uint)pitch < 128 && ((pitch < 64 ? _usedLow >> pitch : _usedHigh >> (pitch - 64)) & 1) != 0;

    private void Use(int pitch)
    {
        if ((uint)pitch >= 128) return;
        if (pitch < 64) _usedLow |= 1UL << pitch; else _usedHigh |= 1UL << (pitch - 64);
    }

    /// <summary>A key went down on <paramref name="pitch"/> (the written MIDI note): the score moves to it when it belongs there.</summary>
    public void Press(int pitch)
    {
        if (Advance == ReadAlongAdvance.ByHand) return;
        if (Advance == ReadAlongAdvance.Steady)
        {
            // Nothing is matched: the first key starts it, a key after a stop carries on from where it stood
            if (State == ReadAlongState.Following) return;
            if (State == ReadAlongState.Finished) Position = _target = 0;
            Run();
            return;
        }
        // The other notes of the chord just matched; the same key again is a new note (19 Dec 2026: a melody note repeated
        // within a quarter of a second was swallowed here and the score waited for it for ever)
        if (State == ReadAlongState.Following && _next > 0 && _now - _anchorReal < ChordPress && !Used(pitch) && Array.IndexOf(_onsetPitches[_next - 1], pitch) >= 0)
        {
            Use(pitch);
            return;
        }
        bool restart = State == ReadAlongState.Finished;
        int from = restart ? 0 : _next;
        // Far ahead only after a stop (a skipped stanza); at the start a key tried for a stop must not jump into the piece
        double near = (restart ? 0 : Math.Max(_target, from < _onsetTimes.Length ? _onsetTimes[from] : Duration)) + AheadFollowing;
        double limit = State == ReadAlongState.Stopped ? near - AheadFollowing + AheadResuming : near;
        int found = -1;
        bool lead = false;
        if (State != ReadAlongState.Following)
        {
            // Resuming on a note of the chord the score stands at, whatever voice it is: the organist carries on from there
            // (24 Dec 2026: the bass pressed a hair before the melody was looked for as a melody note up to 40 s further on)
            if (State == ReadAlongState.Stopped && from < _onsetTimes.Length && Array.IndexOf(_onsetPitches[from], pitch) >= 0)
                (found, lead) = (from, Leads(from, pitch));
            // Starting, or carrying on from somewhere else: the note that leads anywhere within the limit...
            for (int j = from; j < _onsetTimes.Length && _onsetTimes[j] <= limit && found < 0; j++)
                if (Leads(j, pitch)) (found, lead) = (j, true);
            // ...or any note of the chord the score stands at: a piece is attacked with the pedal or an inner voice too, and
            // after a stop under a held chord only the voice that moves can carry on (19 Dec 2026)
            if (found < 0 && from < _onsetTimes.Length)
            {
                if (Array.IndexOf(_onsetPitches[from], pitch) >= 0) found = from;
                else if (State == ReadAlongState.Stopped)
                    for (int j = from + 1; j < _onsetTimes.Length && _onsetTimes[j] <= near && found < 0; j++)
                        if (Array.IndexOf(_onsetPitches[j], pitch) >= 0) found = j;
            }
        }
        else
        {
            int nextLead = from;
            while (nextLead < _onsetTimes.Length && !LeadStep(nextLead)) nextLead++;
            // While following the melody goes note by note (1 Dec 2026, user: «limitiamo l'avanzamento alle note
            // consecutive, quelle del canto soprano devono essere fatte tutte precise»): only its next note moves the score,
            // a later melody note played early (the next bar) moves nothing
            if (nextLead < _onsetTimes.Length && Leads(nextLead, pitch))
                (found, lead) = (nextLead, true);
            // The melody an octave away: only its next note and almost at its time, or a slip would push the score on
            else if (!All && nextLead < _onsetTimes.Length && Math.Abs(_onsetLead[nextLead] - pitch) == 12 && _onsetTimes[nextLead] - _target <= OctaveEarly)
                (found, lead) = (nextLead, true);
            else
            {
                // Another voice moving while the melody holds: the score goes on to it, never past the melody's next note
                for (int j = from; j < nextLead && _onsetTimes[j] <= near && found < 0; j++)
                    if (Array.IndexOf(_onsetPitches[j], pitch) >= 0) found = j;
                if (found < 0) (found, lead) = (Caught(pitch, nextLead), true);
            }
        }
        if (found < 0) return;
        if (restart) Position = _target = 0;
        Matched(found, lead, pitch);
    }

    /// <summary>
    /// The organist looked for again after a note that leads was missed or played wrong (19 Dec 2026, code review: the score
    /// waited at that note for ever while the organist played on, since only that one note could move it). One later note
    /// alone still moves nothing (the rule of 1 Dec); two that lead one after the other, played one after the other, are
    /// the organist carrying on: the score goes to the second. Returns the chord to go to, -1 when there is none yet.
    /// </summary>
    private int Caught(int pitch, int nextLead)
    {
        if (nextLead >= _onsetTimes.Length) return -1;
        bool fresh = _guess >= nextLead && _now - _guessReal <= GuessSeconds;
        double until = Math.Max(_target, _onsetTimes[nextLead]) + CatchAhead;
        int first = -1;
        for (int k = nextLead + 1; k < _onsetTimes.Length && _onsetTimes[k] <= until; k++)
        {
            if (!Leads(k, pitch)) continue;
            if (fresh && k > _guess && StepsBetween(_guess, k) == 0) { _guess = -1; return k; }
            if (first < 0) first = k;
        }
        if (first >= 0) (_guess, _guessReal) = (first, _now);
        return -1;
    }

    /// <summary>How many steps of the line that leads lie between two chords (0 = one follows the other).</summary>
    private int StepsBetween(int a, int b)
    {
        int steps = 0;
        for (int j = a + 1; j < b; j++) if (LeadStep(j)) steps++;
        return steps;
    }

    /// <summary>The score starts running from where it stands (steady pace, or after the organist moved it).</summary>
    private void Run()
    {
        State = ReadAlongState.Following;
        _anchorScore = Position;
        _anchorReal = _now;
        _quiet = 0;
    }

    private void Matched(int chord, bool lead, int pitch)
    {
        _guess = -1;
        _usedLow = _usedHigh = 0;
        Use(pitch);
        double score = _onsetTimes[chord];
        if (State == ReadAlongState.Following)
        {
            double ds = score - _leadScore, dr = _now - _leadReal;
            // The tempo from the time between two melody notes, eased so one early or late note does not throw it
            if (lead && ds > 0.05 && dr > 0.05) Rate += (Math.Clamp(ds / dr, Speed * 0.4, Speed * 2.5) - Rate) * 0.4;
        }
        else
        {
            // Starting, or carrying on after a stop: the score goes to the chord played (further on when a stanza was skipped)
            State = ReadAlongState.Following;
            Position = _target = score;
            lead = true;   // the tempo is measured from here, not from the last note before the pause
        }
        if (lead) (_leadScore, _leadReal) = (score, _now);
        _anchorScore = score;
        _anchorReal = _now;
        _next = chord + 1;
        _quiet = 0;
    }

    /// <summary>One step of <paramref name="dt"/> real seconds, after the keys pressed in it; <paramref name="keyDown"/> = some key is held.</summary>
    public void Step(double dt, bool keyDown)
    {
        dt = Math.Max(0, dt);
        _now += dt;
        if (State != ReadAlongState.Following) return;
        // At the organist's tempo since the last chord, never past the next written chord not played yet (at a steady
        // pace nothing is waited for)
        bool steady = Advance == ReadAlongAdvance.Steady;
        double cap = !steady && _next < _onsetTimes.Length ? _onsetTimes[_next] : Duration;
        _target = Math.Min(cap, _anchorScore + (_now - _anchorReal) * Rate);
        // A glide towards it (a chord played early moves the paper on smoothly, never back)
        Position = Math.Max(Position, Position + (_target - Position) * (1 - Math.Exp(-dt * 12)));
        if (keyDown) _quiet = 0;
        else if (_notes.Sounding(Position) || !steady && _next < _onsetTimes.Length && _target >= cap) _quiet += dt;
        if ((steady || _next >= _onsetTimes.Length) && Position >= Duration - 0.01) { Position = Duration; State = ReadAlongState.Finished; return; }
        if (_quiet >= QuietSeconds)
        {
            State = ReadAlongState.Stopped;
            _quiet = 0;
        }
    }

    /// <summary>Back to the top, waiting for the first key.</summary>
    public void Restart()
    {
        Position = _target = 0;
        _next = 0;
        _quiet = 0;
        _guess = -1;
        Rate = Speed;
        State = ReadAlongState.Waiting;
    }

    /// <summary>
    /// The organist moved the score to <paramref name="seconds"/> (a page turned, 19 Dec 2026): it stands there. Following
    /// the notes it waits for the organist's next key and looks for it from there on; at a steady pace it keeps running
    /// when it was; by hand it only stands.
    /// </summary>
    public void Seek(double seconds)
    {
        Position = _target = Math.Clamp(seconds, 0, Duration);
        _next = 0;
        while (_next < _onsetTimes.Length && _onsetTimes[_next] < Position - ChordSpread) _next++;
        _guess = -1;
        _quiet = 0;
        if (Advance == ReadAlongAdvance.Steady && State == ReadAlongState.Following) Run();
        else State = Position <= 0 && Advance != ReadAlongAdvance.ByHand ? ReadAlongState.Waiting : ReadAlongState.Stopped;
    }

    /// <summary>The steady pace made <paramref name="factor"/> times what it is (within 0.25-2 of the written tempo).</summary>
    public void Pace(double factor) => SetPace(Rate * factor);

    /// <summary>The steady pace set to <paramref name="rate"/> written seconds a second (within 0.25-2).</summary>
    public void SetPace(double rate)
    {
        Rate = Math.Clamp(rate, 0.25, 2);
        _anchorScore = _target;
        _anchorReal = _now;
    }
}
