using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Services;

/// <summary>
/// A MIDI file played on the loaded organ (a recording of Ripieno, Hauptwerk or any sequencer). Its own
/// thread wakes every millisecond and sends what is due; the keys it presses are its own, so stopping the
/// file never lifts a key the organist is holding.
/// </summary>
public sealed partial class OrganSession
{
    private MidiSongPlayer? _song;
    private Thread? _songThread;
    private volatile bool _songThreadRun;
    private volatile bool _songThreadEnding;   // the thread sent its last event and is on its way out (set under the organ's lock)
    // Keys the file holds down, counted: two voices on one key keep it down until both are up (14 Nov 2026)
    private readonly Dictionary<(int Manual, int Note), int> _songKeys = new();
    // Where each note-on of the file went (manual, key), first in first out per note of the file: its note-off releases
    // exactly those keys, whatever the transposer, the voicing or the hymn's phase say by then (14 Nov 2026, stuck note)
    private readonly Dictionary<(int Track, int Channel, int Note), Queue<(int Manual, int Key)[]>> _songPresses = new();
    // The name of the piece on the player, for the audio log
    private string _songName = "";

    /// <summary>The file loaded for playing, or null.</summary>
    public MidiSongPlayer? Song => _song;

    /// <summary>
    /// The console bar's file («Suona MIDI…», ▶) is playing: the other pages wait until it is stopped or paused
    /// (8 Dec 2026, user: going to Canti cut the music).
    /// </summary>
    public bool BarMusicPlaying => (_hymn == null || HymnFromBar) && _song is { Playing: true };

    /// <summary>What the score shows and where: a canto with its introduction as one score, else the song (see <see cref="Ripieno.Player.Engine.Liturgy.HymnPlayer.Shown"/>).</summary>
    public (MidiSong Song, double Position)? ScoreShown =>
        // A rehearsal shows the choir's score (every staff), not the parts added on tracks of their own (17 Nov 2026)
        _rehearsalShown is { } shown && _hymn is { } h && HymnOrigin == HymnOrigin.Rehearsal ? (shown, h.Inner.Position)
        : _hymn?.Shown ?? (_song is { } s ? (s.Song, s.Position) : null);

    /// <summary>Raised (on the playing thread) when the file starts, pauses, stops or ends.</summary>
    public event Action? SongStateChanged;

    /// <summary>
    /// The file as <see cref="LoadSong"/> plays it, read without touching the player (off the screen's thread, SongBarLogic.Read).
    /// A file written for the organ (a staff for the feet by name) is played as an organ piece: octave copies off and a
    /// pedal written an octave low raised into the pedalboard, as the packaged pieces do (18 Dec 2026, Suzuki's BWV 553
    /// writes the pedal from G 31: below the pedalboard nothing sounded).
    /// </summary>
    public static MidiSong ReadSong(string path)
    {
        var song = MusicXmlSong.LoadAny(path);
        return song.TrackNames.Any(OrganPiece.IsFeetName) ? OrganPiece.Clean(song) : song;
    }

    public void LoadSong(string path, MidiSong? read = null)
    {
        var song = read ?? ReadSong(path);
        StopSong();
        StopHymn();
        _parkedSong = null;
        BarPieceName = Path.GetFileName(path);
        _songName = Path.GetFileNameWithoutExtension(path);
        _songPath = path;
        _song = new MidiSongPlayer(song);
        SongNotes = new SongNotes(_song.Song);
        if (Organ != null && SavedSongStops() is { } saved) DrawSavedStops(saved);
        SongStateChanged?.Invoke();
    }

    // The file of the piece on the bar: the key of its registration on this organ
    private string _songPath = "";

    /// <summary>The stops this piece was last started with on the loaded organ, null when never (<see cref="PlayerSettings.SongRegistrations"/>).</summary>
    private string[]? SavedSongStops() =>
        Settings.SongRegistrations.TryGetValue(OrganKey, out var songs) && songs.TryGetValue(_songPath, out var stops) ? stops : null;

    /// <summary>
    /// A piece started from its beginning keeps the stops drawn now for this organ, without asking: opened again on this
    /// organ it starts with them (11 Dec 2026). Changes made while it plays are not kept, the start is what counts.
    /// </summary>
    private void KeepSongStops()
    {
        if (_songPath.Length == 0 || OrganKey.Length == 0) return;
        var drawn = CaptureRegistration();
        if (drawn.Length == 0) return;
        if (!Settings.SongRegistrations.TryGetValue(OrganKey, out var songs))
            Settings.SongRegistrations[OrganKey] = songs = new(StringComparer.OrdinalIgnoreCase);
        if (songs.TryGetValue(_songPath, out var old) && old.SequenceEqual(drawn)) return;
        songs[_songPath] = drawn;
        Settings.Save();
    }

    public void PlaySong()
    {
        if (_hymn != null) { PlayHymn(); return; }
        var song = _song;
        if (song == null || Organ == null) return;
        DrawPlainStopsIfNone();
        if (song.Finished || song.Position <= 0.05) KeepSongStops();
        if (song.Finished) Do(_ => song.Seek(0, new SongTarget(this)));
        song.Play();
        StartSongThread();
        SongStateChanged?.Invoke();
    }

    /// <summary>
    /// A MIDI file on an organ with nothing drawn (8 Nov 2026: a freshly imported organ played the file mute): draws a plain
    /// registration on every keyboard, so the file is heard. Stops the organist drew are never touched.
    /// </summary>
    private void DrawPlainStopsIfNone()
    {
        bool pedals = Loaded?.Odf.HasPedals == true;
        Do(organ =>
        {
            if (organ.Manuals.Any(m => m.Stops.Any(s => Playable(s) && s.IsEngaged))) return;
            for (int m = 0; m < organ.Manuals.Count; m++)
            {
                var stops = organ.Manuals[m].Stops;
                var names = stops.Select(s => Playable(s) ? s.Name : "").ToList();
                if (m == 0 && pedals && organ.Manuals.Count > 1)
                {
                    int i = Ripieno.Player.Engine.Liturgy.HymnRegistration.ForPedal(names);
                    if (i >= 0) stops[i].Engage(true);
                }
                else foreach (int i in Ripieno.Player.Engine.Liturgy.HymnRegistration.ForManual(names)) stops[i].Engage(true);
            }
        });
    }

    private void StartSongThread()
    {
        // The thread of a finished file may still be on its way out: a dead one is replaced
        // …and one that has played its last note is waited for, not taken for a running one: «Ripeti» of a rehearsal
        // starts again milliseconds after the end, and the music never came back (19 Dec 2026)
        if (_songThread is { IsAlive: true } && !_songThreadEnding) return;
        _songThread?.Join(200);
        _songThreadEnding = false;
        _songThreadRun = true;
        _songThread = new Thread(SongLoop) { IsBackground = true, Name = "Ripieno MIDI file", Priority = ThreadPriority.AboveNormal };
        _songThread.Start();
    }

    public void PauseSong()
    {
        if (_hymn != null) { PauseHymn(); return; }
        var song = _song;
        if (song == null) return;
        Do(_ => song.Pause(new SongTarget(this)));
        SongStateChanged?.Invoke();
    }

    /// <summary>Stops and goes back to the start (keys up).</summary>
    public void StopSong()
    {
        var song = _song;
        _songThreadRun = false;
        _songThread?.Join(500);
        _songThread = null;
        if (song == null) return;
        var hymn = _hymn;
        Do(_ => { hymn?.StopNow(new SongTarget(this)); song.Pause(new SongTarget(this)); song.Seek(0, new SongTarget(this)); });
        SongStateChanged?.Invoke();
    }

    public void SeekSong(double seconds)
    {
        var song = _song;
        if (song != null) Do(_ => song.Seek(seconds, new SongTarget(this)));
    }

    private void SongLoop()
    {
        // Windows wakes a sleeping thread every 15.6 ms unless asked for 1 ms while the file plays
        if (OperatingSystem.IsWindows()) TimeBeginPeriod(1);   // Linux and macOS sleep to the millisecond already
        try
        {
            var clock = Stopwatch.StartNew();
            var target = new SongTarget(this);
            bool wasPlaying = true;
            while (_songThreadRun)
            {
                var song = _song;
                var organ = Organ;
                if (song == null || organ == null) break;
                bool more;
                var hymn = _hymn;
                lock (organ.Sync)
                {
                    more = hymn != null ? hymn.Pump(clock.Elapsed.TotalSeconds, target) : song.Pump(clock.Elapsed.TotalSeconds, target);
                    if (!more) _songThreadEnding = true;
                }
                if (wasPlaying && !song.Playing) SongStateChanged?.Invoke();
                wasPlaying = song.Playing;
                if (!more)
                {
                    // The piece is over: every key it pressed must be up by now. One left down is a stuck note: logged, then let go
                    lock (organ.Sync) target.ReleaseLeftDown("fine del brano");
                    break;
                }
                Thread.Sleep(1);
            }
        }
        catch (Exception ex)
        {
            // Its own thread, no handler above: log it and let the keys go instead of closing the program
            AudioLoadLog.AppendError("file MIDI", ex);
            AudioError = L.F("errore nel file MIDI: {0}", ex.Message);
            try { Do(_ => _song?.Pause(new SongTarget(this))); } catch (Exception) { }
        }
        finally
        {
            if (OperatingSystem.IsWindows()) TimeEndPeriod(1);
            _songThreadEnding = true;
            if (ReferenceEquals(_songThread, Thread.CurrentThread)) _songThread = null;
        }
    }

    /// <summary>The bars of the loaded file for the scrolling score (made once per file), or null.</summary>
    public SongNotes? SongNotes { get; private set; }

    /// <summary>The manual (index into the organ's manuals) a track of the file plays, -1 when none.</summary>
    public int SongManualOf(int track, int channel)
    {
        var organ = Organ;
        // A hymn's score keeps the parts of its file (the singers' line with the words, the organ's staves) instead of
        // grouping notes by keyboard: the voice would land on the organ's right hand and the words at the bottom
        if (organ == null) return -1;
        // An organ piece (Bach's chorales) writes on the pedal staff the track the voicing gives to the feet (6 Dec 2026)
        if (_hymn != null) return HymnIsOrganPiece && Loaded?.Odf.HasPedals == true && _hymnVoicing?.PedalTrack == track ? 0 : -1;
        return SongManual(organ, track, channel);
    }

    /// <summary>
    /// The manual a track or channel plays: a track named like a manual (Ripieno's recordings), else the
    /// manual listening to that channel, else the n-th manual for channel n. A track named for the feet («Organ Pedal»,
    /// «Pedale») plays the pedal whatever its channel: the file's channels need not be the user's console (18 Dec 2026,
    /// Suzuki's Bach writes the pedal on channel 3, the home console sends it on 5).
    /// </summary>
    private int SongManual(OrganController organ, int track, int channel)
    {
        var names = _song?.Song.TrackNames;
        if (names != null && track < names.Count && names[track].Length > 0)
        {
            for (int i = 0; i < organ.Manuals.Count; i++)
                if (string.Equals(organ.Manuals[i].Name, names[track], StringComparison.OrdinalIgnoreCase)) return i;
            if (IsPedal(0) && OrganPiece.IsFeetName(names[track])) return 0;
        }
        var bindings = _manualMidi;
        for (int i = 0; i < bindings.Length && i < organ.Manuals.Count; i++)
            if (bindings[i].Channel == channel) return i;
        // A channel beyond the organ's last keyboard plays on that one: a file for three manuals is heard on a small organ
        return organ.Manuals.Count == 0 ? -1 : Math.Clamp(channel - 1, 0, organ.Manuals.Count - 1);
    }

    /// <summary>Called with the organ locked (Pump, Seek, Pause run under organ.Sync).</summary>
    private sealed class SongTarget(OrganSession session) : IMidiSongTarget
    {
        public void Note(int track, int channel, int note, int velocity)
        {
            var organ = session.Organ;
            if (organ == null) return;
            var source = (track, channel, note);
            if (velocity <= 0)
            {
                // The keys this note's note-on pressed, not the ones the mapping would give now
                if (!session._songPresses.TryGetValue(source, out var queue) || queue.Count == 0) return;
                foreach (var (m, k) in queue.Dequeue()) Release(organ, m, k);
                if (queue.Count == 0) session._songPresses.Remove(source);
                return;
            }
            int played = note + session.SongTranspose;
            if (played is < 0 or > 127) return;
            int[] manuals;
            // A hymn: the organist's voicing (voices on one manual, bass on the pedal; generated notes on hands/feet)
            if (session._hymn is { } hymn && session._hymnVoicing is { } voicing)
                manuals = hymn.PlayingGenerated ? session.GeneratedManuals(track) : voicing.ManualsFor(track);
            else
            {
                int manual = session.SongManual(organ, track, channel);
                manuals = manual < 0 ? [] : [manual];
            }
            var pressed = new (int, int)[manuals.Length];
            int n = 0;
            foreach (int m in manuals)
            {
                if ((uint)m >= (uint)organ.Manuals.Count) continue;
                int count = session._songKeys.GetValueOrDefault((m, played));
                session._songKeys[(m, played)] = count + 1;
                if (count == 0) organ.Manuals[m].SetMidiNoteState(played, velocity);
                pressed[n++] = (m, played);
            }
            if (!session._songPresses.TryGetValue(source, out var presses)) session._songPresses[source] = presses = new();
            presses.Enqueue(n == pressed.Length ? pressed : pressed[..n]);
        }

        /// <summary>One press of the file on the key goes; the key goes up when no voice of the file holds it any more.</summary>
        private void Release(Engine.Model.OrganController organ, int manual, int key)
        {
            int count = session._songKeys.GetValueOrDefault((manual, key));
            if (count <= 0) return;
            if (count > 1) { session._songKeys[(manual, key)] = count - 1; return; }
            session._songKeys.Remove((manual, key));
            if (manual < organ.Manuals.Count) organ.Manuals[manual].SetMidiNoteState(key, 0);
        }

        /// <summary>The keys the piece still holds: each one named in the audio log (piece, manual, note), then released.</summary>
        public void ReleaseLeftDown(string when)
        {
            if (session._songKeys.Count > 0)
            {
                var organ = session.Organ;
                string keys = string.Join(", ", session._songKeys.Keys.Select(k =>
                    $"{(organ != null && k.Manual < organ.Manuals.Count ? organ.Manuals[k.Manual].Name : $"tastiera {k.Manual + 1}")} {NoteName(k.Note)}"));
                AudioLoadLog.AppendNote("nota rimasta premuta", $"«{session._songName}» ({when}): {keys}");
            }
            ReleaseAll();
        }

        private static readonly string[] Names = ["Do", "Do#", "Re", "Re#", "Mi", "Fa", "Fa#", "Sol", "Sol#", "La", "La#", "Si"];
        private static string NoteName(int midi) => $"{Names[midi % 12]}{midi / 12 - 1} (MIDI {midi})";

        public void Controller(int track, int channel, int controller, int value)
        {
            var organ = session.Organ;
            if (organ == null) return;
            if (controller is 120 or 123) { ReleaseAll(); return; }
            var enclosures = session._enclosureMidi;
            for (int e = 0; e < enclosures.Length && e < organ.EnclosureCount; e++)
                if (enclosures[e].IsSet && enclosures[e].Controller == controller && (enclosures[e].Channel == 0 || enclosures[e].Channel == channel))
                    organ.SetEnclosure(e, value);
        }

        public void Stop(string name, bool on)
        {
            var organ = session.Organ;
            var stop = organ?.EveryDrawstop.FirstOrDefault(d => !d.IsReadOnly && string.Equals(d.Name, name, StringComparison.Ordinal));
            stop?.Set(on);
        }

        public void ReleaseAll()
        {
            var organ = session.Organ;
            if (organ != null)
                foreach (var (manual, note) in session._songKeys.Keys)
                    if (manual < organ.Manuals.Count) organ.Manuals[manual].SetMidiNoteState(note, 0);
            session._songKeys.Clear();
            session._songPresses.Clear();
        }
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint milliseconds);
}
