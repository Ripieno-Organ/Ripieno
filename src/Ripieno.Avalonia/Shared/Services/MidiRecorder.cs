using System.Diagnostics;
using System.IO;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Engine.Recording;

namespace Ripieno.Player.Services;

/// <summary>
/// Records what is played on the organ: every key of every manual as it sounds (played or
/// coupled) and every drawstop change, with the time since the recording started. The events
/// stay in memory (for the score) and go to a .mid file on <see cref="Stop"/>.
/// Hooked on the organ's own events, so it works from MIDI, mouse and combinations alike.
/// </summary>
public sealed class MidiRecorder
{
    private readonly Stopwatch _clock = new();
    private readonly List<NoteEvent> _notes = new();
    private readonly List<StopEvent> _stops = new();
    private readonly Dictionary<(int Manual, int Key), int> _open = new(); // -> index in _notes
    private readonly object _sync = new();
    private OrganController? _organ;
    private readonly List<(ManualControl Manual, Action<ManualControl, int> Handler)> _keyHooks = new();
    private readonly List<(Drawstop Stop, Action<Drawstop> Handler)> _stopHooks = new();

    public bool IsRecording => _clock.IsRunning;
    public double ElapsedSeconds => _clock.Elapsed.TotalSeconds;

    /// <summary>Notes so far, open ones with a negative OffSeconds. A copy: safe to read while recording.</summary>
    public IReadOnlyList<NoteEvent> Notes { get { lock (_sync) return _notes.ToArray(); } }
    public IReadOnlyList<StopEvent> Stops { get { lock (_sync) return _stops.ToArray(); } }
    public int NoteCount { get { lock (_sync) return _notes.Count; } }

    public void Start(OrganController organ)
    {
        Stop();
        lock (_sync)
        {
            _notes.Clear();
            _stops.Clear();
            _open.Clear();
        }
        _organ = organ;
        for (int m = 0; m < organ.Manuals.Count; m++)
        {
            var manual = organ.Manuals[m];
            int index = m;
            Action<ManualControl, int> handler = (mc, key) => OnKey(index, mc, key);
            manual.KeyChanged += handler;
            _keyHooks.Add((manual, handler));
        }
        foreach (var stop in organ.EveryDrawstop)
        {
            Action<Drawstop> handler = d => OnStop(d);
            stop.StateChanged += handler;
            _stopHooks.Add((stop, handler));
        }
        _clock.Restart();
    }

    /// <summary>Unhooks, closes open notes at the current time and returns the elapsed seconds (0 = was not recording).</summary>
    public double Stop()
    {
        if (!_clock.IsRunning) return 0;
        _clock.Stop();
        foreach (var (manual, handler) in _keyHooks) manual.KeyChanged -= handler;
        foreach (var (stop, handler) in _stopHooks) stop.StateChanged -= handler;
        _keyHooks.Clear();
        _stopHooks.Clear();
        _organ = null;
        double end = _clock.Elapsed.TotalSeconds;
        lock (_sync)
        {
            foreach (var index in _open.Values) _notes[index] = _notes[index].Closed(end);
            _open.Clear();
        }
        return end;
    }

    /// <summary>Writes these events (the recorded ones, maybe moved onto the metronome's bars) as a format-1 MIDI file.</summary>
    public static void Save(string path, IReadOnlyList<NoteEvent> notes, IReadOnlyList<StopEvent> stops, double bpm, int beats, int beatUnit,
        string? title, IReadOnlyList<string> manualNames, double endSeconds)
    {
        var builder = new MidiFileBuilder().AddTempoTrack(bpm, beats, beatUnit, title, stops);
        for (int m = 0; m < manualNames.Count; m++)
        {
            int manual = m;
            builder.AddNoteTrack(manualNames[m], Math.Min(16, m + 1), notes.Where(n => n.Manual == manual), endSeconds);
        }
        File.WriteAllBytes(path, builder.Build());
    }

    private void OnKey(int manual, ManualControl mc, int key)
    {
        double now = _clock.Elapsed.TotalSeconds;
        bool down = mc.IsKeyDown(key);
        lock (_sync)
        {
            var id = (manual, key);
            if (down)
            {
                if (_open.ContainsKey(id)) return;
                _open[id] = _notes.Count;
                _notes.Add(new NoteEvent(manual, mc.Name, mc.FirstLogicalKeyMidiNote + key, now, -1));
            }
            else if (_open.Remove(id, out int index))
            {
                _notes[index] = _notes[index].Closed(now);
            }
        }
    }

    private void OnStop(Drawstop d)
    {
        double now = _clock.Elapsed.TotalSeconds;
        lock (_sync) _stops.Add(new StopEvent(d.Name, d.IsEngaged, now));
    }
}
