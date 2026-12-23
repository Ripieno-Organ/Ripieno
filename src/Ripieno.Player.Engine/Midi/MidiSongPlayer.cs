namespace Ripieno.Player.Engine.Midi;

/// <summary>What a playing MIDI file drives: the organ, through the session.</summary>
public interface IMidiSongTarget
{
    void Note(int track, int channel, int note, int velocity);
    void Controller(int track, int channel, int controller, int value);
    void Stop(string name, bool on);
    /// <summary>Every key the file pressed goes up (pause, stop, a jump).</summary>
    void ReleaseAll();
}

/// <summary>
/// Plays a <see cref="MidiSong"/> against a clock: <see cref="Pump"/> is called often (every millisecond or
/// so) with the time now and sends what became due. Pause keeps the place, a jump releases the keys and
/// restores the registration the file had reached there; the speed stretches the time.
/// </summary>
public sealed class MidiSongPlayer
{
    private int _next;
    private double _position;      // seconds of the song
    private double _lastClock = double.NaN;
    private double _speed = 1;

    public MidiSong Song { get; }

    /// <summary>
    /// Seconds of silence, in real time, before the notes that follow a phrase-end rest the held notes went over
    /// (<see cref="MidiSong.PlayedEnd"/>): the choir breathes as long at any speed and at any tempo (11 Nov 2026, user: «se
    /// mando più forte non vuol dire che i respiri devono essere più veloci»). Never more than the written rest (then the notes stop where written).
    /// </summary>
    public double HeldBreathSeconds { get; set; } = DefaultHeldBreathSeconds;

    /// <summary>The usual breath at a phrase-end rest, in seconds (about the half beat heard at first, a little longer).</summary>
    public const double DefaultHeldBreathSeconds = 0.4;

    // Notes held over a rest: the index of their played note-off, their written end and where the next notes come (song seconds)
    private readonly List<(int Index, double Written, double Next)> _held = new();
    private int _nextHeld;

    public MidiSongPlayer(MidiSong song)
    {
        Song = song;
        var written = new Dictionary<(int, int, int), double>();
        for (int i = 0; i < song.Events.Count; i++)
        {
            var e = song.Events[i];
            if (e.Kind != MidiSongEventKind.NoteOff) continue;
            if (e.Text == MidiSong.WrittenEnd) written[(e.Track, e.Channel, e.Data1)] = e.Seconds;
            else if (e.Text == MidiSong.PlayedEnd)
                _held.Add((i, written.Remove((e.Track, e.Channel, e.Data1), out double w) ? w : e.Seconds, e.Seconds));
        }
    }
    public bool Playing { get; private set; }
    public double Position => _position;

    /// <summary>The position never goes past this (seconds of the song): events at or after it are not sent. Infinity = no limit.</summary>
    public double Limit { get; set; } = double.PositiveInfinity;
    public bool Finished => _next >= Song.Events.Count;

    /// <summary>Tempo factor, 0.25..2 (0.5 = half speed, for practice).</summary>
    public double Speed { get => _speed; set => _speed = Math.Clamp(value, 0.25, 2); }

    public void Play() => Playing = !Finished;

    public void Pause(IMidiSongTarget target)
    {
        Playing = false;
        _lastClock = double.NaN;
        target.ReleaseAll();
    }

    /// <summary>Goes to <paramref name="seconds"/>: keys up, and the stops as the file left them up to there.</summary>
    public void Seek(double seconds, IMidiSongTarget target)
    {
        target.ReleaseAll();
        _position = Math.Clamp(seconds, 0, Song.DurationSeconds);
        _lastClock = double.NaN;
        _next = 0;
        _nextHeld = _held.FindIndex(h => h.Next >= _position);
        if (_nextHeld < 0) _nextHeld = _held.Count;
        var stops = new Dictionary<string, bool>(StringComparer.Ordinal);
        while (_next < Song.Events.Count && Song.Events[_next].Seconds < _position)
        {
            var e = Song.Events[_next++];
            if (e.Kind == MidiSongEventKind.StopChange) stops[e.Text!] = e.Data1 != 0;
        }
        foreach (var (name, on) in stops) target.Stop(name, on);
    }

    /// <summary>Sends every event due by <paramref name="clockSeconds"/> (any steady clock); returns false once the song is over.</summary>
    public bool Pump(double clockSeconds, IMidiSongTarget target)
    {
        if (!Playing) return !Finished;
        if (!double.IsNaN(_lastClock)) _position += (clockSeconds - _lastClock) * _speed;
        _lastClock = clockSeconds;
        if (_position >= Limit) _position = Limit - 1e-6;
        // The notes held over a rest go up the breath before the next notes, in real time, and before those notes are sent
        while (_nextHeld < _held.Count)
        {
            var (index, writtenEnd, next) = _held[_nextHeld];
            if (_position < next - Math.Min(HeldBreathSeconds * _speed, next - writtenEnd)) break;
            var e = Song.Events[index];
            target.Note(e.Track, e.Channel, e.Data1, 0);
            _nextHeld++;
        }
        while (_next < Song.Events.Count && Song.Events[_next].Seconds <= _position)
        {
            var e = Song.Events[_next++];
            switch (e.Kind)
            {
                case MidiSongEventKind.NoteOn: target.Note(e.Track, e.Channel, e.Data1, e.Data2); break;
                case MidiSongEventKind.NoteOff when e.Text is not (MidiSong.WrittenEnd or MidiSong.PlayedEnd): target.Note(e.Track, e.Channel, e.Data1, 0); break;
                case MidiSongEventKind.Controller: target.Controller(e.Track, e.Channel, e.Data1, e.Data2); break;
                case MidiSongEventKind.StopChange: target.Stop(e.Text!, e.Data1 != 0); break;
            }
        }
        if (Finished) Playing = false;
        return !Finished;
    }
}
