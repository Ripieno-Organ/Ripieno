using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Avalonia;
using Ripieno.Avalonia.Pages;
using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// The keyboards screen in 3D (6 Nov 2026, on Avalonia since 25 Nov 2026): the loaded organ's manuals as a terraced
/// console, keys going down while they sound (from MIDI or from here), played with a finger or the mouse, right click to
/// link a manual to a MIDI keyboard. The tilt has three big buttons (from the bench, three quarters, from above) and Ctrl
/// + the mouse wheel for fine steps. The pedalboard sits under the manuals as on a real console. The whole organ is always
/// there: the view starts close on the keys and the pedalboard and zooms out to the whole organ (buttons, mouse wheel).
/// </summary>
public sealed class Keyboards3DView : Grid
{
    private const double ZoomStep = 0.25, WheelStep = 0.08;

    /// <summary>The tilt of the small pictures of the look page: keyboards and pedalboard, the whole organ.</summary>
    private const double PictureTilt = 40, WholePictureTilt = 15;

    /// <summary>More knobs would not fit on two jambs at a size a finger can hit.</summary>
    private const int MaxKnobs = 80;

    /// <summary>The tilt and zoom chosen last, kept for the whole session.</summary>
    private static double _lastTilt = 35, _lastZoom;

    private readonly OrganSession _session;
    private readonly ConsoleLook3D _look;
    private readonly bool _radiating;
    private readonly Pedalboard3DTheme? _pedalboard;
    private readonly bool _wholeOrgan;
    private readonly IConsole3DView _view;
    private readonly DispatcherTimer? _timer;
    private readonly List<(Button Button, double Tilt)> _tilts = [];
    private readonly Button? _wholeButton;
    private readonly StackPanel? _side;
    private readonly Border? _knobName;
    private ManualControl? _pedal;
    private bool[] _pedalDown = [];
    private ConsoleModel3D? _console;
    private OrganController? _builtFor;
    private List<ManualControl> _manuals = [];
    private bool[][] _down = [];
    private (int Manual, int Midi)? _held;
    private List<Drawstop> _knobStops = [];
    private bool[] _knobDrawn = [];
    private Drawstop? _named;
    private bool _knobNameOn;
    private DragState? _drag;

    private Control View => _view.Element;

    /// <summary>The model on screen.</summary>
    internal ConsoleModel3D? Console3D => _console;

    /// <param name="compact">For the small pictures of the look page: no buttons, nothing to play.</param>
    /// <param name="radiating">The pedalboard chosen apart is a radiating one (AGO): built radiating and concave, else straight.</param>
    /// <param name="pedalboard">The 3D pedalboard chosen (null: <paramref name="radiating"/> decides).</param>
    /// <param name="wholeOrgan">With <paramref name="compact"/>: the picture shows the whole organ (case, façade, a knob for every stop), not only the keyboards.</param>
    public Keyboards3DView(OrganSession session, ConsoleLook3D look, bool compact = false, bool radiating = false, Pedalboard3DTheme? pedalboard = null,
        bool wholeOrgan = false)
    {
        _wholeOrgan = wholeOrgan;
        _session = session;
        _look = look;
        _radiating = radiating;
        _pedalboard = pedalboard;
        // the live organ and the small pictures are both drawn by Ripieno's own renderer (Rust3D, wgpu: every system);
        // HelixToolkit (DirectX 11, Windows only) went on 1 Dec 2026
        _view = compact ? new PictureConsoleView() : new Rust3DView();
        Background = Look.GroundDeep;
        ColumnDefinitions = new ColumnDefinitions("*,Auto");
        Children.Add(View);
        if (!compact)
        {
            _knobName = new Border
            {
                Child = new TextBlock { FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink },
                Background = Look.Panel, BorderBrush = Look.Brass, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 14), IsHitTestVisible = false, IsVisible = false,
            };
            if (_view is Rust3DView)
            {
                // the 3D may be a window of its own (RIPIENO_3D_FINESTRA): nothing of the page shows over it, so the name stands beside it
                SetColumn(_knobName, 1);
                // no wider than the side buttons (MinWidth 120): a wider name made the column, and so the 3D, change size
                // at every knob the pointer crossed; long names wrap (Wrap also breaks a word that alone is too long)
                _knobName.Margin = new Thickness(8, 0, 12, 14);
                _knobName.Width = 120;
                _knobName.Padding = new Thickness(6, 4);
                var name = (TextBlock)_knobName.Child;
                name.TextWrapping = TextWrapping.Wrap;
                name.TextAlignment = TextAlignment.Center;
                name.FontSize = 14;
            }
            Children.Add(_knobName);
            var side = new StackPanel { Margin = new Thickness(8, 12, 12, 12), VerticalAlignment = VerticalAlignment.Top, Spacing = 8 };
            foreach (var (label, tilt) in new[] { (L.T("Davanti"), 8.0), (L.T("Tre quarti"), 35.0), (L.T("Dall'alto"), 80.0) })
            {
                var button = BarToggle.Make(label, false, () => Tilt = tilt);
                button.MinWidth = 120;
                button.MinHeight = 52;
                ToolTip.SetTip(button, L.T("Inclina la vista; con Ctrl e la rotella del mouse a piccoli passi"));
                _tilts.Add((button, tilt));
                side.Children.Add(button);
            }
            // zoom: from the keys and the pedalboard out to the whole organ (console, bench, case and façade)
            var zoom = new UniformGrid { Columns = 2, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var (label, step, tip) in new[] { ("−", ZoomStep, L.T("Allontana: si vede più organo")), ("+", -ZoomStep, L.T("Avvicina alle tastiere e alla pedaliera")) })
            {
                var button = Look.Classic(label, clicked: () => Zoom += step);
                button.MinWidth = 56;
                button.MinHeight = 52;
                button.FontSize = 24;
                button.Margin = new Thickness(0, 0, step > 0 ? 4 : 0, 0);
                ToolTip.SetTip(button, tip + L.T("; anche con la rotella del mouse"));
                zoom.Children.Add(button);
            }
            side.Children.Add(zoom);
            _wholeButton = BarToggle.Make(L.T("Organo intero"), false, () =>
            {
                Recentre();
                Zoom = _view.Zoom >= 0.99 ? 0 : 1;
            });
            _wholeButton.MinWidth = 120;
            _wholeButton.MinHeight = 52;
            ToolTip.SetTip(_wholeButton, L.T("Tutto l'organo: consolle con i registri, panca, cassa e canne di facciata; di nuovo per tornare alle tastiere"));
            side.Children.Add(_wholeButton);
            var straight = Look.Classic(L.T("Diritto"), clicked: Recentre);
            straight.MinWidth = 120;
            straight.MinHeight = 52;
            ToolTip.SetTip(straight, L.T("Rimette l'organo diritto davanti a te e al centro (dopo averlo girato o spostato)"));
            side.Children.Add(straight);
            if (_view is Rust3DView)
            {
                SetLiveQuality();
                TryOwnCard(again: false);
                var quality = Look.Classic(L.T("Qualità…"), clicked: ShowQuality);
                quality.MinWidth = 120;
                quality.MinHeight = 52;
                ToolTip.SetTip(quality, L.T("Riflessi, ombre, venatura e risoluzione dell'organo 3D: spegnili se il PC fatica"));
                side.Children.Add(quality);
            }
            _side = side;
            SetColumn(side, 1);
            Children.Add(side);
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Background, (_, _) => Follow());
            AttachedToVisualTree += (_, _) => _timer.Start();
            DetachedFromVisualTree += (_, _) => _timer.Stop();
            // the 3D view would take the plain events for itself: the screen listens first
            AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
            AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
            AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
            AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
            // a lost pointer lets the held key go, as the drawn keyboards do
            AddHandler(PointerCaptureLostEvent, (_, _) => LetGo(), RoutingStrategies.Direct | RoutingStrategies.Bubble);
        }
        Build();
    }

    public double Tilt
    {
        get => _view.Tilt;
        set
        {
            _view.Tilt = _lastTilt = Math.Clamp(value, 0, 90);
            foreach (var (button, tilt) in _tilts) BarToggle.Set(button, Math.Abs(tilt - _view.Tilt) < 0.5);
        }
    }

    public double Zoom
    {
        get => _view.Zoom;
        set
        {
            _view.Zoom = _lastZoom = Math.Clamp(value, Camera3D.MinZoom, 1);
            if (_wholeButton != null) BarToggle.Set(_wholeButton, _view.Zoom >= 0.99);
            Tilt = _lastTilt;
        }
    }

    /// <summary>The organ square on and in the middle again, after turning or moving it.</summary>
    private void Recentre()
    {
        _view.Yaw = 0;
        _view.Pan = default;
    }

    /// <summary>The organ's manuals, lowest first (the pedal division is not a manual here).</summary>
    private void Build()
    {
        var organ = _session.Organ;
        _builtFor = organ;
        if (organ == null || organ.Manuals.Count == 0)
        {
            _view.Console = _console = null;
            _manuals = [];
            _down = [];
            return;
        }
        // Only the console's keyboards (ConsoleKeyboards): the ODF's helper manuals are not drawn
        var keyboards = organ.ConsoleManuals;
        bool hasPedal = organ.Odf.HasPedals && organ.ConsoleManualIndexes[0] == 0;
        _manuals = keyboards.Skip(hasPedal ? 1 : 0).ToList();
        if (_manuals.Count == 0) _manuals = [keyboards[0]];
        _pedal = hasPedal && keyboards.Count > 1 ? keyboards[0] : null;
        int lowest = _manuals.Min(m => m.FirstAccessibleMidiNote);
        int highest = _manuals.Max(m => m.FirstAccessibleMidiNote + m.AccessibleKeyCount - 1);
        PedalSpec3D? pedals = null;
        if (_pedal != null)
        {
            int first = _pedal.FirstAccessibleMidiNote, last = first + _pedal.AccessibleKeyCount - 1;
            pedals = _pedalboard != null ? _pedalboard.Make(first, last) : _radiating ? PedalSpec3D.Ago(first, last) : PedalSpec3D.Straight(first, last);
        }
        int count = _manuals.Count;
        if (_view is PictureConsoleView picture)
        {
            // a still picture: the model is built only when no picture of it was made before
            string pedalKey = _pedal == null ? "-" : $"{_pedalboard?.Name ?? (_radiating ? "ago" : "dritta")}{_pedal.FirstAccessibleMidiNote}+{_pedal.AccessibleKeyCount}";
            var stops = _wholeOrgan ? ThemedConsole.Drawable(organ).Take(MaxKnobs).Select(s => (Name: organ.EngravedName(s), Reed: StopPainter.IsReed(s.Name))).ToList() : null;
            string wholeKey = stops == null ? "" : "|intero|" + string.Join(",", stops.Select(s => s.Name)).GetHashCode().ToString("x") + stops.Count;
            picture.Show($"{_look.Name}|{count}|{lowest}-{highest}|{pedalKey}{wholeKey}", () =>
            {
                var model = new ConsoleModel3D(count, _look, null, lowest, highest, pedals);
                if (stops != null)
                {
                    int knobs = Math.Max(2, stops.Count);
                    WholeOrgan3D.Add(model, (knobs + 1) / 2, knobs / 2, _look, stops);
                }
                return model;
            });
            _console = null;
            _view.Zoom = 0;
            _view.Tilt = _wholeOrgan ? WholePictureTilt : PictureTilt;
            return;
        }
        _console = new ConsoleModel3D(count, _look, null, lowest, highest, pedals) { Animated = true };
        // one drawknob for every stop, coupler, tremulant the organist can draw, in the order of the themed console
        _knobStops = ThemedConsole.Drawable(organ).Take(MaxKnobs).ToList();
        int knobs = Math.Max(2, _knobStops.Count);
        WholeOrgan3D.Add(_console, (knobs + 1) / 2, knobs / 2, _look, _knobStops.Select(s => (Name: _session.Organ?.EngravedName(s) ?? s.Name, Reed: StopPainter.IsReed(s.Name))).ToList());
        _knobDrawn = new bool[_knobStops.Count];
        for (int i = 0; i < _knobStops.Count; i++) _console.Pull(i, _knobDrawn[i] = _knobStops[i].IsEngaged);
        _view.Console = _console;
        Zoom = _lastZoom;
        _down = _manuals.Select(m => new bool[m.AccessibleKeyCount]).ToArray();
        _pedalDown = _pedal != null ? new bool[_pedal.AccessibleKeyCount] : [];
    }

    /// <summary>Keys follow what sounds; only keys that changed move (nothing allocated while playing).</summary>
    internal void Follow()
    {
        if (!ReferenceEquals(_session.Organ, _builtFor)) Build();
        if (_console == null) return;
        for (int m = 0; m < _manuals.Count; m++)
        {
            var manual = _manuals[m];
            var down = _down[m];
            for (int k = 0; k < down.Length; k++)
            {
                bool now = manual.IsKeyDown(k + manual.FirstAccessibleLogicalKey - 1);
                if (now == down[k]) continue;
                down[k] = now;
                _console.Press(m, manual.FirstAccessibleMidiNote + k, now);
            }
        }
        // the drawknobs follow the stops (pistons, MIDI, the stops band beside): only those that changed move
        for (int i = 0; i < _knobStops.Count; i++)
        {
            bool drawn = _knobStops[i].IsEngaged;
            if (drawn == _knobDrawn[i]) continue;
            _knobDrawn[i] = drawn;
            _console.Pull(i, drawn);
        }
        if (_pedal != null)
            for (int k = 0; k < _pedalDown.Length; k++)
            {
                bool now = _pedal.IsKeyDown(k + _pedal.FirstAccessibleLogicalKey - 1);
                if (now == _pedalDown[k]) continue;
                _pedalDown[k] = now;
                _console.Press(ConsoleModel3D.PedalIndex, _pedal.FirstAccessibleMidiNote + k, now);
            }
        // the keys on their way go on; while some move this is called more often
        var tick = TimeSpan.FromMilliseconds(_console.Step() ? ConsoleModel3D.StepMs : 40);
        if (_timer != null && _timer.Interval != tick) _timer.Interval = tick;
    }

    private Drawstop? Stop(int? knob) => knob is int i && i < _knobStops.Count ? _knobStops[i] : null;

    /// <summary>The name of the stop under the finger, written at the bottom of the view (the porcelain faces are too small to read).</summary>
    private void ShowName(Drawstop? stop)
    {
        if (_knobName == null || ReferenceEquals(stop, _named) && (stop == null || _knobNameOn == stop.IsEngaged)) return;
        _named = stop;
        _knobNameOn = stop?.IsEngaged == true;
        _knobName.IsVisible = stop != null;
        if (stop != null) ((TextBlock)_knobName.Child!).Text = StopLabel.Parse(_session.Organ?.EngravedName(stop) ?? stop.Name).Text(false, broken: false) + (stop.IsEngaged ? L.T("  ·  inserito") : "");
        Cursor = stop != null ? new Cursor(StandardCursorType.Hand) : null;
    }

    /// <summary>The camera buttons of the side column, kept while it shows the quality switches.</summary>
    private List<Control>? _mainSide;

    /// <summary>The live view told what to draw: the saved choice (shadows, contact shading, reflections, wood relief).</summary>
    private void SetLiveQuality()
    {
        if (_view is Rust3DView own) own.Quality = _session.Settings.Console3DQuality;
    }

    /// <summary>
    /// The new 3D measures the card once (again when the card changed, or on request) and chooses for the user what to
    /// draw: everything, or without the contact shading, or the organ alone; «Qualità…» changes it afterwards.
    /// </summary>
    private void TryOwnCard(bool again)
    {
        if (_view is not Rust3DView own) return;
        var settings = _session.Settings;
        own.TryCard(again ? null : settings.Own3DCard?.Card, trial => Dispatcher.UIThread.Post(() =>
        {
            settings.Own3DCard = trial;
            settings.Console3DQuality = trial.Choice();
            settings.Save();
            var chosen = settings.Console3DQuality;
            Services.AudioLoadLog.AppendNote("organo 3D", string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"prova della scheda {trial.Card}: tutto {trial.FullMs:0.0} ms, senza ombre di contatto {trial.NoContactMs:0.0} ms, leggera {trial.LightMs:0.0} ms per immagine -> {(chosen.ContactShadows ? "tutto acceso" : chosen.Shadows ? "senza ombre di contatto" : "leggera")}"));
            SetLiveQuality();
            if (_mainSide != null) ShowQuality();
        }));
    }

    /// <summary>
    /// The side column turned into the quality switches of the live 3D (26 Nov 2026), in place of the camera buttons so
    /// that nothing needs scrolling; «‹ Indietro» brings the camera buttons back. Every change is saved for the PC at once.
    /// </summary>
    internal void ShowQuality()
    {
        if (_side == null || _view is not Rust3DView) return;
        _mainSide ??= _side.Children.ToList();
        var main = _mainSide;
        var settings = _session.Settings;
        var switches = new List<(Button Button, Func<Quality3D, bool> Get)>();
        void Apply(Quality3D q)
        {
            settings.Console3DQuality = q;
            settings.Save();
            SetLiveQuality();
            foreach (var (button, get) in switches) BarToggle.Set(button, get(q));
        }
        Button Sized(Button b)
        {
            b.MinWidth = 120;
            b.MinHeight = 52;
            return b;
        }
        _side.Children.Clear();
        var back = Sized(Look.Classic(L.T("‹ Indietro"), clicked: () =>
        {
            _side.Children.Clear();
            foreach (var child in main) _side.Children.Add(child);
            _mainSide = null;
        }));
        _side.Children.Add(back);
        var presets = new UniformGrid { Columns = 2 };
        foreach (var (label, make, tip) in new (string, Func<Quality3D>, string)[]
                 {
                     (L.T("Massima"), () => Quality3D.Full, L.T("Tutto acceso, come le anteprime")),
                     (L.T("Leggera"), () => Quality3D.Light, L.T("Tutto spento: per un PC che fatica")),
                 })
        {
            var preset = Sized(Look.Classic(label, clicked: () => Apply(make())));
            preset.MinWidth = 58;
            preset.Margin = new Thickness(0, 0, 4, 0);
            ToolTip.SetTip(preset, tip);
            presets.Children.Add(preset);
        }
        _side.Children.Add(presets);
        var shown = settings.Console3DQuality;
        foreach (var (label, tip, get, set) in new (string, string, Func<Quality3D, bool>, Action<Quality3D, bool>)[]
                 {
                     (L.T("Riflessi"), L.T("Le finestre della chiesa che si specchiano nella vernice, nell'ebano e nell'osso"), q => q.Reflections, (q, v) => q.Reflections = v),
                     (L.T("Ombre"), L.T("Le ombre gettate dalla luce principale (le più pesanti da disegnare)"), q => q.Shadows, (q, v) => q.Shadows = v),
                     (L.T("Ombre di contatto"), L.T("Lo scuro negli angoli e tra i tasti"), q => q.ContactShadows, (q, v) => q.ContactShadows = v),
                     (L.T("Venatura in rilievo"), L.T("Pori e fibre del legno che prendono la luce"), q => q.WoodRelief, (q, v) => q.WoodRelief = v),
                 })
        {
            var button = Sized(BarToggle.Make(label, get(shown), () =>
            {
                var q = settings.Console3DQuality.Copy();
                set(q, !get(q));
                Apply(q);
            }));
            ToolTip.SetTip(button, tip);
            switches.Add((button, get));
            _side.Children.Add(button);
        }
        // its own trial of the card, which chooses again what to draw
        var trial = settings.Own3DCard;
        var retry = Sized(Look.Classic(L.T("Rifai la prova"), clicked: () => TryOwnCard(again: true)));
        ToolTip.SetTip(retry, trial == null ? L.T("Prova quanto è veloce la scheda grafica con l'organo 3D")
            : string.Format(L.T("Ultima prova: {0}, {1} ms per immagine a qualità piena; la rifà"), trial.Card, trial.FullMs.ToString("0", System.Globalization.CultureInfo.CurrentCulture)));
        _side.Children.Add(retry);
    }

    /// <summary>An on/off button of the host at the bottom of the side column (the console's «Registri ai lati»).</summary>
    public Button? AddToggle(string text, string tip, bool on, Action<bool> changed)
    {
        if (_side == null) return null;
        bool state = on;
        Button? button = null;
        button = BarToggle.Make(text, on, () =>
        {
            state = !state;
            BarToggle.Set(button!, state);
            changed(state);
        });
        button.MinWidth = 120;
        button.MinHeight = 52;
        button.Margin = new Thickness(0, 8, 0, 0);
        ToolTip.SetTip(button, tip);
        _side.Children.Add(button);
        return button;
    }

    private ManualControl? ManualOf(int index) =>
        index == ConsoleModel3D.PedalIndex ? _pedal : index >= 0 && index < _manuals.Count ? _manuals[index] : null;

    private void Sound((int Manual, int Midi) key, bool on)
    {
        if (ManualOf(key.Manual) is not { } manual) return;
        _session.Do(_ => manual.SetMidiNoteState(key.Midi, on ? 100 : 0));
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        var at = e.GetPosition(View);
        if (!Over(at))
        {
            // a capture left over from a drag whose release never came would keep every button of the column deaf
            if (_drag == null && _held == null && ReferenceEquals(e.Pointer.Captured, this)) e.Pointer.Capture(null);
            return;
        }
        var properties = e.GetCurrentPoint(View).Properties;
        // the right button (or the wheel held down) moves the organ across; a right click on a manual without moving links it to MIDI
        if (properties.IsRightButtonPressed || properties.IsMiddleButtonPressed)
        {
            StartDrag(e, at, DragKind.Move, right: properties.IsRightButtonPressed);
            e.Handled = true;
            return;
        }
        if (Stop(_view.KnobAt(at)) is { } stop)
        {
            // a touch on a drawknob draws or pushes its stop, as a hand on a real console
            _session.Do(_ => stop.Toggle());
            Follow();
            ShowName(stop);
            e.Handled = true;
            return;
        }
        if (_view.KeyAt(at) is not { } key)
        {
            // off the keys and the knobs: dragging turns the organ (user: «devo poter ruotare a piacere su e giù»)
            StartDrag(e, at, DragKind.Turn, right: false);
            e.Handled = true;
            return;
        }
        if (_held is { } stale) Sound(stale, false);   // a key whose release was lost goes before the new one
        _held = key;
        Sound(key, true);
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        var at = e.GetPosition(View);
        if (_drag is { } drag)
        {
            Drag(drag, at);
            e.Handled = true;
            return;
        }
        if (_held == null && _knobStops.Count > 0 && Over(at)) ShowName(Stop(_view.KnobAt(at)));
        if (_held is not { } held) return;
        if (_view.KeyAt(at) is not { } key || key.Manual != held.Manual || key.Midi == held.Midi) return;
        Sound(held, false);
        Sound(key, true);
        _held = key;
    }

    /// <summary>The held key sounds no more (pointer released or lost).</summary>
    private void LetGo()
    {
        if (_held is { } held) Sound(held, false);
        _held = null;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        LetGo();
        var drag = _drag;
        _drag = null;
        // only a capture of this screen is given back: taking it from a button of the column before its release made it
        // lose the press, and the button never clicked (26 Nov 2026)
        if (ReferenceEquals(e.Pointer.Captured, this)) e.Pointer.Capture(null);
        // a right click that did not move: the manual under it is linked to a MIDI keyboard
        if (drag is { Right: true, Moved: false } && _view.KeyAt(drag.From) is { } key && _session.Organ is { } organ && ManualOf(key.Manual) is { } manual)
        {
            _ = MidiLearnBox.Ask(TopLevel.GetTopLevel(this) as Window, Ripieno.Player.Views.MidiLearning.ForManual(_session, organ.Manuals.IndexOf(manual)));
            e.Handled = true;
        }
    }

    /// <summary>
    /// The wheel zooms towards the point under the mouse (user: «ingrandire così tanto da vedere i registri dell'organo»),
    /// from the whole organ down to a few keys or a jamb of drawknobs; with Ctrl it tilts.
    /// </summary>
    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        var at = e.GetPosition(View);
        if (!Over(at)) return;
        if ((e.KeyModifiers & KeyModifiers.Control) != 0) Tilt += Math.Sign(e.Delta.Y) * 5;
        else ZoomTowards(at, Math.Sign(e.Delta.Y));
        e.Handled = true;
    }

    /// <summary>One step of the wheel: closer (+1) towards the model point under <paramref name="at"/>, or further (-1).</summary>
    internal void ZoomTowards(global::Avalonia.Point at, int closer)
    {
        if (_console == null || closer == 0) return;
        var target = _view.PointAt(at);
        var before = Camera3D.Centre(_console, _view.Zoom, _view.Pan);
        Zoom -= closer * WheelStep;
        if (closer > 0 && target is { } p)
            // a quarter of the way to the point at each step: the point drifts to the middle while the eye comes near
            _view.Pan += (p - before) * 0.25;
        else if (closer < 0 && _view.Zoom > 0)
            // going out, the view finds its way back to the middle
            _view.Pan *= 0.75;
    }

    private enum DragKind { Turn, Move }

    private sealed class DragState(global::Avalonia.Point from, DragKind kind, bool right)
    {
        public global::Avalonia.Point From { get; } = from;
        public global::Avalonia.Point Last { get; set; } = from;
        public DragKind Kind { get; } = kind;
        public bool Right { get; } = right;
        public bool Moved { get; set; }
    }

    private bool Over(global::Avalonia.Point at) => at.X >= 0 && at.Y >= 0 && at.X <= View.Bounds.Width && at.Y <= View.Bounds.Height;

    private void StartDrag(PointerPressedEventArgs e, global::Avalonia.Point at, DragKind kind, bool right)
    {
        _drag = new DragState(at, kind, right);
        e.Pointer.Capture(this);
    }

    /// <summary>Turning: across = round the organ, up and down = the tilt. Moving: the organ follows the finger.</summary>
    /// <summary>The organ turned as a drag of <paramref name="dx"/>, <paramref name="dy"/> pixels does (the checks of --temi).</summary>
    internal void TurnBy(double dx, double dy)
    {
        _view.Yaw -= dx * 0.3;
        Tilt += dy * 0.3;
    }

    private void Drag(DragState drag, global::Avalonia.Point at)
    {
        double dx = at.X - drag.Last.X, dy = at.Y - drag.Last.Y;
        if (!drag.Moved && Math.Abs(at.X - drag.From.X) + Math.Abs(at.Y - drag.From.Y) < 4) return;   // a click, not yet a drag
        drag.Moved = true;
        drag.Last = at;
        if (drag.Kind == DragKind.Turn)
        {
            _view.Yaw -= dx * 0.3;
            Tilt += dy * 0.3;
            return;
        }
        if (_console == null || View.Bounds.Width <= 0) return;
        // millimetres per pixel at the framed box, then along the screen's right and up
        var box = Camera3D.Framed(_console, _view.Zoom);
        double mm = box.SizeX * 1.1 / View.Bounds.Width;
        double yaw = _view.Yaw * Math.PI / 180, tilt = _view.Tilt * Math.PI / 180;
        var right = new Vector3D(Math.Cos(yaw), 0, -Math.Sin(yaw));
        var up = new Vector3D(-Math.Sin(yaw) * Math.Sin(tilt), Math.Cos(tilt), -Math.Cos(yaw) * Math.Sin(tilt));
        _view.Pan += -right * dx * mm + up * dy * mm;
    }
}
