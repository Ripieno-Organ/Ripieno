using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.ScoreWriter.Engraving;
using Ripieno.ScoreWriter.Model;
using Ripieno.ScoreWriter.Playback;

namespace Ripieno.Avalonia.ScoreWriter;

/// <summary>
/// The organ side of «Scrivi»: its keyboards write the notes (each keyboard its staff), and everything heard - a note
/// written, the score played - sounds on the organ loaded (user, 30 Nov 2026: «quando ascolti quello che suoni usa
/// l'organo che hai caricato»), each staff on the keyboard it belongs to.
/// </summary>
internal sealed partial class ScoreWriterPage
{
    /// <summary>On: the top keyboard writes the right hand, the others the left hand, the pedalboard the pedal staff.</summary>
    private bool _keyboardChoosesStaff = true;

    /// <summary>
    /// Every MIDI message, before the organ plays it (MIDI thread, <see cref="OrganSession.Intercept"/>): true = taken
    /// here and not sounded (a key being taught, a taught rest/group key, a command key); a note is written and sounds.
    /// </summary>
    private bool OnMidi(MidiMessage m)
    {
        double ms = _clock.Elapsed.TotalMilliseconds;
        int manual = _session.ManualOf(m);
        if (TaughtKey(m, ms) || CommandKey(m, manual)) return true;
        if (m.Kind is not (MidiKind.NoteOn or MidiKind.NoteOff)) return false;
        bool down = m.Kind == MidiKind.NoteOn && m.Data2 > 0;
        int midi = m.Data1 + _session.Settings.TransposeSemitones;
        Dispatcher.UIThread.Post(() => Played(midi, down, manual, ms));
        return false;
    }

    /// <summary>A note of the organ played (UI thread): written by the way chosen.</summary>
    private void Played(int midi, bool down, int manual, double ms)
    {
        if (_player.IsPlaying) return;
        if (_timedOn)
        {
            if (PartsMode)
            {
                if (down) _partsEntry!.KeyDown(midi, _session.IsPedal(manual), ms); else _partsEntry!.KeyUp(midi, ms);
            }
            else if (down) _timed.KeyDown(midi, SinglePartStaff() ?? StaffOf(manual), ms);
            else _timed.KeyUp(midi, ms);
            UpdateProgress(force: true);
            return;
        }
        if (!down) { _ed.MidiKeyUp(midi); return; }
        // Outside note input a key only sounds, as in MuseScore with no note selected
        if (!_ed.InputMode && _ed.Selected == null) return;
        _ed.MidiKeyDown(midi, StaffOf(manual));
        if (_commandsOn) _commands.Written(_ed);
    }

    /// <summary>
    /// The staves by what they are for (<see cref="Score.OrganStaves"/>: names, else place among the organ's staves).
    /// </summary>
    private (int Right, int Left, int Pedal, int Voice) Roles() => _ed.Score.OrganStaves();

    /// <summary>
    /// The staff a keyboard writes on, -1 = the cursor's staff: the top manual the right hand (the sung line when the
    /// cursor stands on it), the other manuals the left hand, the pedalboard the pedal.
    /// </summary>
    private int StaffOf(int manual)
    {
        if (!_keyboardChoosesStaff || manual < 0 || _ed.Score.Staves.Count < 2) return -1;
        var (right, left, pedal, voice) = Roles();
        if (_session.IsPedal(manual)) return pedal >= 0 ? pedal : left;
        var manuals = _session.KeyboardsTopDown().Where(k => !_session.IsPedal(k)).ToList();
        // One manual alone: it writes where the cursor is (the organist moves it with PagSu/PagGiù)
        if (manuals.Count < 2) return -1;
        if (manuals[0] != manual) return left;
        // the cursor on a sung staff (the line or a choir voice): the top manual writes there
        int at = _ed.Cursor.Staff;
        return voice >= 0 && at < _ed.Score.Staves.Count && _ed.Score.IsSung(at) ? at : right;
    }

    /// <summary>
    /// The keyboard a staff sounds on while writing and playing back (user, 1 Dec 2026): every voice on Manual I (the main
    /// keyboard, the lowest manual), the pedal staff on the pedalboard (Manual I when the organ has none). How the keyboards
    /// are chosen will be set later.
    /// </summary>
    private int ManualOf(int staff)
    {
        var all = _session.KeyboardsTopDown();
        if (all.Count == 0) return -1;
        int pedalboard = all.FirstOrDefault(_session.IsPedal, -1);
        var manuals = all.Where(k => !_session.IsPedal(k)).ToList();
        if (manuals.Count == 0) return pedalboard;
        var (_, _, pedal, _) = Roles();
        return staff == pedal && pedalboard >= 0 ? pedalboard : manuals[^1];
    }

    private void UpdateOrganStatus()
    {
        if (_session.Organ == null) { _organStatus.Text = L.T("Nessun organo caricato: niente suono e niente tastiere"); return; }
        var names = _ed.Score.Staves.Select((s, i) => (Staff: string.IsNullOrEmpty(s.Name) ? L.F("Rigo {0}", i + 1) : Score.ShownName(s.Name), Manual: ManualOf(i)))
            .Where(x => x.Manual >= 0).Select(x => $"{_session.KeyboardName(x.Manual)} → {x.Staff}");
        _organStatus.Text = _keyboardChoosesStaff ? string.Join(" · ", names) : L.T("Le tastiere scrivono sul rigo del cursore");
    }

    /// <summary>A note written with the mouse or the computer keys: heard on the organ for a moment.</summary>
    private void OnPreview(int[] midis, int staff)
    {
        if (_ed.FromKeyboard || _player.IsPlaying) return;
        int manual = ManualOf(staff);
        if (manual < 0) return;
        _session.DrawPlainStopsWhereNone([manual]);   // nothing drawn on it: a plain registration, never mute
        foreach (int m in midis) _session.SoundKey(manual, m, true);
        var copy = midis.ToArray();
        DispatcherTimer.RunOnce(() => { foreach (int m in copy) _session.SoundKey(manual, m, false); }, TimeSpan.FromMilliseconds(350));
    }

    private void TogglePlay()
    {
        if (_player.IsPlaying) { StopPlaying(); return; }
        PlayFrom(_ed.SelectionMeasure);
    }

    /// <summary>The score heard on the organ from bar <paramref name="measure"/>; false = no organ loaded.</summary>
    /// <param name="silent">Only the bar runs over the score, the organ stays quiet (the stanza dictated while reading along).</param>
    /// <param name="heard">The staves that sound (null = all): the part being dictated, or the organ alone.</param>
    private bool PlayFrom(int measure, bool silent = false, Func<int, bool>? heard = null)
    {
        if (silent) _player.Play(_ed.Score, measure, _ => { });
        else
        {
            if (_session.Organ == null) return false;
            var manuals = Enumerable.Range(0, _ed.Score.Staves.Count).Select(ManualOf).ToArray();
            _session.DrawPlainStopsWhereNone(manuals.Where(k => k >= 0));
            _player.Play(_ed.Score, measure, k =>
            {
                if (k.Staff < manuals.Length && manuals[k.Staff] >= 0 && (heard == null || heard(k.Staff))) _session.SoundKey(manuals[k.Staff], k.Midi, k.On);
            });
        }
        _playheadTimer.Tick -= MovePlayhead;
        _playheadTimer.Tick += MovePlayhead;
        _playheadTimer.Start();
        UpdateChrome();
        return true;
    }

    /// <summary>The score's music stopped from outside (another page opened, the organ unloaded).</summary>
    public void StopMusic() { if (_player.IsPlaying) StopPlaying(); }

    private void StopPlaying()
    {
        _player.Stop();
        EndPlayhead();
        UpdateChrome();
    }

    // ---------- the bar that runs over the page while playing (user, 1 Dec 2026: the sheet stays, the bar moves) ----------

    private readonly DispatcherTimer _playheadTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };

    private void MovePlayhead(object? sender, EventArgs e)
    {
        if (_player.Position is not (int m, double t) || _render is not { } r) return;
        MeasureSlot? first = null;
        double top = double.MaxValue, bottom = double.MinValue;
        foreach (var s in r.Slots)
        {
            if (s.Measure != m) continue;
            if (first == null || s.Staff < first.Staff) first = s;
            top = Math.Min(top, s.StaffTop);
            bottom = Math.Max(bottom, s.StaffTop);
        }
        if (first == null) return;
        double sp = r.Sp, x = XAtTick(first, t, _ed.Score.LengthOf(m));
        var bar = new Rect(x - 0.2 * sp, top - 1.5 * sp, 0.4 * sp, bottom - top + 5.5 * sp);
        _view.Playhead = (first.Page, bar);
        ScrollToShow(first.Page, bar);   // only when the bar leaves the view: a new system or page
    }

    /// <summary>The x of a moment of a bar: between the places of its notes, to the bar's end after the last one.</summary>
    private static double XAtTick(MeasureSlot slot, double tick, int length)
    {
        var segs = slot.Segs;
        if (segs.Count == 0) return slot.X0 + (slot.X1 - slot.X0) * Math.Clamp(tick / Math.Max(1, length), 0, 1);
        int i = segs.Count - 1;
        while (i > 0 && segs[i].Tick > tick) i--;
        double t0 = segs[i].Tick, x0 = segs[i].X;
        double t1 = i + 1 < segs.Count ? segs[i + 1].Tick : length, x1 = i + 1 < segs.Count ? segs[i + 1].X : slot.X1;
        return t1 <= t0 ? x0 : x0 + (x1 - x0) * Math.Clamp((tick - t0) / (t1 - t0), 0, 1);
    }

    private void EndPlayhead()
    {
        _playheadTimer.Stop();
        _view.Playhead = null;
    }
}
