using System.Text;

namespace Ripieno.Player.Engine.Midi;

public enum MidiSongEventKind { NoteOn, NoteOff, Controller, StopChange, Marker, Lyric }

/// <summary>One event of a MIDI file, at its time in seconds (the tempo map already applied).</summary>
/// <param name="Channel">1..16; 0 for a stop change.</param>
/// <param name="Track">Index of the track it comes from (its name is in <see cref="MidiSong.TrackNames"/>).</param>
/// <param name="Text">The drawstop of a <see cref="MidiSongEventKind.StopChange"/>, the text of a <see cref="MidiSongEventKind.Marker"/>,
/// or the syllable of a <see cref="MidiSongEventKind.Lyric"/> (its <paramref name="Data1"/> is the verse, 1-based; 0 = not known).</param>
/// <param name="Tick">Its time in the file's own ticks (<see cref="MidiSong.Division"/> per quarter note), for the score.</param>
public readonly record struct MidiSongEvent(double Seconds, MidiSongEventKind Kind, int Channel, int Data1, int Data2, int Track, string? Text = null, long Tick = 0);

/// <summary>A time signature of the file (meta event 0x58) from <paramref name="Tick"/> on.</summary>
public readonly record struct MidiTimeSignature(long Tick, int Beats, int BeatUnit);

/// <summary>A key signature of the file (meta event 0x59): sharps (positive) or flats (negative), and the mode.</summary>
public readonly record struct MidiKeySignature(long Tick, int Fifths, bool Minor);

/// <summary>
/// A Standard MIDI File (format 0 or 1) read into a list of events in seconds. Besides notes and controllers
/// it keeps the "Stop: name ON/OFF" texts Ripieno writes in its own recordings (MidiFileBuilder), so a
/// recording plays back with its registration.
/// </summary>
public sealed class MidiSong
{
    /// <summary>
    /// Text of a note-off that only marks where the note is written to end: the score ends the note there, the player does
    /// not release it (a later note-off, <see cref="PlayedEnd"/>, does). A canto holds the chord over a phrase-end rest.
    /// </summary>
    public const string WrittenEnd = "fine scritta";

    /// <summary>Text of the note-off that releases a note held past its written end (see <see cref="WrittenEnd"/>).</summary>
    public const string PlayedEnd = "fine suonata";

    /// <summary>
    /// <see cref="MidiSongEvent.Data2"/> of a <see cref="MidiSongEventKind.Lyric"/> whose syllable is held over the next notes
    /// (MusicXML's extender, «_» in the Editor partiture): the score draws its line. 0 = an ordinary syllable.
    /// </summary>
    public const int HeldSyllable = 1;

    public required IReadOnlyList<MidiSongEvent> Events { get; init; }
    public required IReadOnlyList<string> TrackNames { get; init; }

    /// <summary>Ticks per quarter note.</summary>
    public int Division { get; init; } = 480;

    /// <summary>Tempo changes in microseconds per quarter note, by tick; 120 BPM before the first.</summary>
    public IReadOnlyList<(long Tick, int MicrosPerQuarter)> Tempos { get; init; } = [];

    public IReadOnlyList<MidiTimeSignature> TimeSignatures { get; init; } = [];
    public IReadOnlyList<MidiKeySignature> KeySignatures { get; init; } = [];

    /// <summary>
    /// Ticks where the written bars start, when the source knows them (a MusicXML score: a pickup bar is short); empty
    /// for a MIDI file, whose bars follow from the time signatures (<see cref="Liturgy.BarMap"/>).
    /// </summary>
    public IReadOnlyList<long> BarStarts { get; init; } = [];

    /// <summary>The written repeats (MusicXML |: :|), [From, To) in ticks, each played twice by a canto; empty for a MIDI file.</summary>
    public IReadOnlyList<(long From, long To)> Repeats { get; init; } = [];

    /// <summary>
    /// The first endings («1.» over the bars before :|), [From, To) in ticks: played the first time, left out the second
    /// (19 Nov 2026). Each ends where its repeat ends.
    /// </summary>
    public IReadOnlyList<(long From, long To)> FirstEndings { get; init; } = [];

    /// <summary>Where the sections of a canto begin (seconds) and their names (Introduzione, Strofa 1, Ritornello...): written under the score.</summary>
    public IReadOnlyList<(double Seconds, string Label)> Sections { get; set; } = [];

    public double DurationSeconds => Events.Count == 0 ? 0 : Events[^1].Seconds;

    /// <summary>
    /// The same song <paramref name="semitones"/> higher (lower when negative): every note-on and note-off moves, the
    /// marked note-offs (<see cref="WrittenEnd"/>, <see cref="PlayedEnd"/>) too, so no note is left hanging; notes pushed
    /// out of 0..127 are dropped with their note-off. Itself when 0.
    /// </summary>
    public MidiSong Transposed(int semitones)
    {
        if (semitones == 0) return this;
        var events = new List<MidiSongEvent>(Events.Count);
        foreach (var e in Events)
        {
            if (e.Kind is MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff)
            {
                int key = e.Data1 + semitones;
                if (key is < 0 or > 127) continue;
                events.Add(e with { Data1 = key });
            }
            else events.Add(e);
        }
        return new MidiSong
        {
            Events = events, TrackNames = TrackNames, Division = Division, Tempos = Tempos, TimeSignatures = TimeSignatures,
            KeySignatures = KeySignatures, BarStarts = BarStarts, Repeats = Repeats, FirstEndings = FirstEndings, Sections = Sections,
        };
    }

    public static MidiSong Load(string path) => Read(File.ReadAllBytes(path));

    public static MidiSong Read(byte[] bytes)
    {
        var r = new Reader(bytes);
        if (r.Tag() != "MThd") throw new InvalidDataException(L.T("Non è un file MIDI."));
        int headerLength = r.Int32();
        int format = r.Int16(), trackCount = r.Int16(), division = r.Int16();
        r.Skip(headerLength - 6);
        if (format > 1) throw new InvalidDataException(L.T("File MIDI di tipo 2 (sequenze separate): non supportato."));
        if ((division & 0x8000) != 0) throw new InvalidDataException(L.T("File MIDI a tempo SMPTE: non supportato."));

        var raw = new List<(long Tick, int Order, MidiSongEvent Event)>();
        var tempos = new List<(long Tick, int MicrosPerQuarter)>();
        var meters = new List<MidiTimeSignature>();
        var keys = new List<MidiKeySignature>();
        var names = new List<string>();
        for (int t = 0; t < trackCount && r.Remaining >= 8; t++)
        {
            string tag = r.Tag();
            int length = r.Int32();
            if (tag != "MTrk") { r.Skip(length); t--; continue; }
            names.Add(ReadTrack(r.Slice(length), t, raw, tempos, meters, keys));
        }
        // Lyrics come as lyric events (0x05) or, in karaoke files and many older ones, as plain text events: the text
        // events count only when there is no lyric event at all, so a file's credits do not end up under the notes
        bool lyricEvents = raw.Any(x => x.Event.Kind == MidiSongEventKind.Lyric && x.Order == 3);
        raw.RemoveAll(x => x.Event.Kind == MidiSongEventKind.Lyric && (lyricEvents ? x.Order != 3 : x.Order != 4));

        // Ticks to seconds through the tempo map (120 BPM until the first tempo event)
        tempos.Sort((a, b) => a.Tick.CompareTo(b.Tick));
        var events = new List<MidiSongEvent>(raw.Count);
        var song = new MidiSong
        {
            Events = events, TrackNames = names, Division = division, Tempos = tempos,
            TimeSignatures = meters.OrderBy(m => m.Tick).ToList(), KeySignatures = keys.OrderBy(k => k.Tick).ToList(),
        };
        foreach (var (tick, _, e) in raw.OrderBy(x => x.Tick).ThenBy(x => x.Order))
            events.Add(e with { Seconds = song.SecondsAt(tick), Tick = tick });
        return song;
    }

    /// <summary>The time in seconds of a point given in ticks (fractions allowed), through the tempo map.</summary>
    public double SecondsAt(double tick)
    {
        double seconds = 0, at = 0;
        int micros = 500_000;
        foreach (var (t, m) in Tempos)
        {
            if (t >= tick) break;
            seconds += (t - at) * micros / 1e6 / Division;
            at = t;
            micros = m;
        }
        return seconds + (tick - at) * micros / 1e6 / Division;
    }

    /// <summary>Reads one track; returns its name. Note-offs sort before note-ons at the same tick.</summary>
    private static string ReadTrack(Reader r, int track, List<(long, int, MidiSongEvent)> events, List<(long, int)> tempos,
        List<MidiTimeSignature> meters, List<MidiKeySignature> keys)
    {
        string name = "";
        long tick = 0;
        int running = 0;
        while (r.Remaining > 0)
        {
            tick += r.VarLen();
            int status = r.Byte();
            if (status < 0x80)
            {
                if (running == 0) throw new InvalidDataException(L.T("File MIDI non valido (running status senza stato)."));
                r.Back();
                status = running;
            }
            if (status == 0xFF)
            {
                int type = r.Byte();
                var data = r.Bytes(r.VarLen());
                if (type == 0x51 && data.Length == 3) tempos.Add((tick, data[0] << 16 | data[1] << 8 | data[2]));
                else if (type == 0x58 && data.Length >= 2 && data[0] > 0 && data[1] < 7) meters.Add(new MidiTimeSignature(tick, data[0], 1 << data[1]));
                else if (type == 0x59 && data.Length >= 2) keys.Add(new MidiKeySignature(tick, Math.Clamp((int)(sbyte)data[0], -7, 7), data[1] == 1));
                else if (type == 0x03 && name.Length == 0) name = Encoding.Latin1.GetString(data);
                else if (type == 0x01 && StopText(Encoding.Latin1.GetString(data)) is var (stop, on))
                    events.Add((tick, 1, new MidiSongEvent(0, MidiSongEventKind.StopChange, 0, on ? 1 : 0, 0, track, stop)));
                // Order 3 = lyric event, 4 = text event that may be a lyric (sorted out once the whole file is read)
                else if (type == 0x05 && Syllable(data) is { } lyric)
                    events.Add((tick, 3, new MidiSongEvent(0, MidiSongEventKind.Lyric, 0, 0, 0, track, lyric)));
                else if (type == 0x01 && tick > 0 && Syllable(data) is { } text && !text.StartsWith('@'))
                    events.Add((tick, 4, new MidiSongEvent(0, MidiSongEventKind.Lyric, 0, 0, 0, track, text)));
                else if (type == 0x06 && data.Length > 0)
                    events.Add((tick, 1, new MidiSongEvent(0, MidiSongEventKind.Marker, 0, 0, 0, track, Encoding.Latin1.GetString(data))));
                else if (type == 0x2F) break;
                continue;
            }
            if (status is 0xF0 or 0xF7) { r.Skip(r.VarLen()); continue; }
            running = status;
            int channel = (status & 0x0F) + 1, d1 = r.Byte();
            switch (status & 0xF0)
            {
                case 0x80:
                    r.Byte();
                    events.Add((tick, 0, new MidiSongEvent(0, MidiSongEventKind.NoteOff, channel, d1, 0, track)));
                    break;
                case 0x90:
                    int velocity = r.Byte();
                    events.Add(velocity == 0
                        ? (tick, 0, new MidiSongEvent(0, MidiSongEventKind.NoteOff, channel, d1, 0, track))
                        : (tick, 2, new MidiSongEvent(0, MidiSongEventKind.NoteOn, channel, d1, velocity, track)));
                    break;
                case 0xB0:
                    events.Add((tick, 1, new MidiSongEvent(0, MidiSongEventKind.Controller, channel, d1, r.Byte(), track)));
                    break;
                case 0xA0 or 0xE0:
                    r.Byte();
                    break;
                // 0xC0, 0xD0: one data byte, already read
            }
        }
        return name;
    }

    /// <summary>
    /// A syllable as karaoke files write it: '/' and '\' (new line, new verse) and line ends dropped, the leading space
    /// that starts a new word kept; null when nothing is left. Lyrics in UTF-8 are read as such, others as Latin-1.
    /// </summary>
    internal static string? Syllable(byte[] data)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(data); }
        catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(data); }
        text = text.Replace("/", "").Replace("\\", "").Replace("\r", "").Replace("\n", "");
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>"Stop: Principale 8' ON" -> (Principale 8', true).</summary>
    internal static (string Stop, bool On)? StopText(string text)
    {
        if (!text.StartsWith("Stop: ", StringComparison.Ordinal)) return null;
        if (text.EndsWith(" ON", StringComparison.Ordinal)) return (text[6..^3], true);
        if (text.EndsWith(" OFF", StringComparison.Ordinal)) return (text[6..^4], false);
        return null;
    }

    private sealed class Reader(byte[] data, int start = 0, int end = -1)
    {
        private readonly int _end = end < 0 ? data.Length : end;
        private int _pos = start;

        public int Remaining => _end - _pos;
        public int Byte() => _pos < _end ? data[_pos++] : throw new InvalidDataException(L.T("File MIDI troncato."));
        public void Back() => _pos--;
        public void Skip(int n) => _pos = Math.Min(_end, _pos + Math.Max(0, n));
        public string Tag() => Encoding.ASCII.GetString(Bytes(4));
        public int Int32() => Byte() << 24 | Byte() << 16 | Byte() << 8 | Byte();
        public int Int16() => Byte() << 8 | Byte();

        public byte[] Bytes(int n)
        {
            if (n < 0 || n > Remaining) throw new InvalidDataException(L.T("File MIDI troncato."));
            var b = data.AsSpan(_pos, n).ToArray();
            _pos += n;
            return b;
        }

        public int VarLen()
        {
            int value = 0;
            for (int i = 0; i < 4; i++)
            {
                int b = Byte();
                value = value << 7 | (b & 0x7F);
                if (b < 0x80) return value;
            }
            throw new InvalidDataException(L.T("File MIDI non valido (lunghezza variabile)."));
        }

        public Reader Slice(int length)
        {
            int from = _pos;
            Skip(length);
            return new Reader(data, from, _pos);
        }
    }
}
