using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Controls;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// One step of a guided film. <paramref name="Do"/>: «click» (what = the words of a button, a card, a tile, in Italian: looked
/// for in the film's language; «?words» = those of its hint; «title>words» = the first ones after that title, as they are on the page, scrolled into sight; «|n» = the n-th slider of the page, from the top, «#n» = the n-th button of a volume's shoe), «stop» (what = «keyboard:stop», 0 = pedal), «keys» (what = «keyboard:60 64 67», pressed one
/// after the other), «hold» (what = «keyboard:60 64 67», held down and left so),
/// «point» (what = the words of «click», only shown with the pointer), «right» (the same, pressed with the right button), «go» (what = «x y»: the pointer only moves there), «tap» (the same, and it clicks),
/// «drag» (what = «x y x y…»: pressed at the first point, let go at the last; <paramref name="Lasts"/> = the time of the whole way: the 3D console turned),
/// «note» (what = «bar staff note» of the Editor partiture, from 1; without the note, the empty end of the bar), «field» (what = the label of
/// a box to write in: clicked, what it holds chosen), «type» (what = the text, letter by letter where one is writing),
/// «press» (what = keys of the computer, «G Escape Ctrl+S»), «perform» (what = «from to» in seconds: the film's piece played on
/// the keyboards by an organist, as from a MIDI console), «rest» (nothing; what = words to wait for, if any),
/// «midi» (what = «controller from to»: a shoe or a button of the MIDI console, moved for as long as the step lasts),
/// «play» (the film's piece starts by itself, no file seen being opened), «end» (waits for the piece to end). <paramref name="Lasts"/>: how long the step takes at least, in seconds (its voice);
/// <paramref name="At"/>: not before this second of the piece; <paramref name="After"/>: how long the pointer waits before it moves.
/// </summary>
internal sealed record FilmStep(string Do, string What = "", double Lasts = 0, double? At = null, double After = 0.3);

/// <summary>The steps of a guided film (user, 23 Dec 2026: «parte dalla home, apre un organo con le impostazioni muovendo il mouse»), written by tools/video/make_film.py.</summary>
internal static class FilmGuide
{
    public static List<FilmStep> Read(string file) =>
        JsonSerializer.Deserialize<List<FilmStep>>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
}

/// <summary>
/// The mouse of a guided film: drawn on the frames, and clicking for real in the film's own window, which stands away
/// from the screen, so the mouse of the PC is never touched. The events go in by the door the system uses (ITopLevelImpl.Input),
/// which Avalonia keeps to itself, so it is reached by its name: Windows' own messages of the mouse are not listened to
/// (<see cref="Alone"/>).
/// </summary>
internal sealed class FilmHand(MainWindow window)
{
    private const string Move = "Move", Down = "LeftButtonDown", Up = "LeftButtonUp", RightDown = "RightButtonDown", RightUp = "RightButtonUp";
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Geometry Arrow = Geometry.Parse("M0,0 L0,25 L5.8,19.6 L9.8,28.8 L13.8,27 L9.8,18.2 L17.8,18.2 Z");
    private static readonly Pen Rim = new(Brushes.Black, 1.6);
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _pressedAt = -10;
    private RawInputModifiers _held;

    public Point At { get; private set; } = new(1180, 700);

    /// <summary>The arrow, and a brass ring that opens where it clicks.</summary>
    public void Draw(DrawingContext dc)
    {
        double since = _clock.Elapsed.TotalSeconds - _pressedAt;
        if (since < 0.5)
            dc.DrawEllipse(null, new Pen(new SolidColorBrush(Color.Parse("#FFD98A"), 1 - since / 0.5), 3.5), At, 8 + since * 50, 8 + since * 50);
        // «--mouse-grande»: a halo and a larger arrow, for a film that explains where to press (31 Dec 2026, user: «non si capisce cosa fai»)
        if (Large) dc.DrawEllipse(new SolidColorBrush(Color.Parse("#FFD98A"), 0.28), new Pen(new SolidColorBrush(Color.Parse("#FFD98A"), 0.9), 2.5), At, 34, 34);
        double size = Large ? 2.1 : 1.35;
        using (dc.PushTransform(Matrix.CreateScale(size, size) * Matrix.CreateTranslation(At.X, At.Y)))
            dc.DrawGeometry(Brushes.White, Rim, Arrow);
        if (Large && _clock.Elapsed.TotalSeconds < _consoleUntil) DrawConsole(dc);
    }

    public bool Large { get; init; }

    private int _console;
    private bool _button;
    private double _consoleUntil = -1;

    /// <summary>What the real console is doing, shown in the corner: a shoe at <paramref name="value"/> (0..127), or a button pressed.</summary>
    public void Console(int value, bool button) => (_console, _button, _consoleUntil) = (value, button, _clock.Elapsed.TotalSeconds + (button ? 0.9 : 1.6));

    private void DrawConsole(DrawingContext dc)
    {
        using var above = dc.PushTransform(Matrix.CreateTranslation(0, -70));   // clear of the couplers' bar
        var brass = new SolidColorBrush(Color.Parse("#FFD98A"));
        var box = new Rect(50, 836, 500, 164);
        dc.DrawRectangle(new SolidColorBrush(Color.Parse("#F2100D0A")), new Pen(brass, 2.5), box, 14, 14);
        void Say(string text, double x, double y, double size, IBrush ink) => dc.DrawText(new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(Look.Body), size, ink), new Point(x, y));
        if (_button)
        {
            dc.DrawEllipse(brass, new Pen(Brushes.White, 4), new Point(140, 918), 42, 42);
            Say(L.Pick("Pulsante MIDI", "MIDI button"), 222, 872, 32, Brushes.White);
            Say(L.Pick("premuto", "pressed"), 222, 916, 38, brass);
            return;
        }
        // The shoe from the side, on its axle: heel down closed, toe down open
        double open = _console / 127.0;
        dc.DrawLine(new Pen(Brushes.Gray, 5), new Point(80, 972), new Point(200, 972));
        dc.DrawGeometry(Brushes.Gray, null, Geometry.Parse("M140,918 L122,970 L158,970 Z"));
        using (dc.PushTransform(Matrix.CreateRotation((open - 0.5) * 0.9) * Matrix.CreateTranslation(140, 914)))
            dc.DrawRectangle(brass, new Pen(Brushes.Black, 2), new Rect(-66, -11, 132, 20), 9, 9);
        Say(L.Pick("Staffa MIDI", "MIDI shoe"), 222, 854, 32, Brushes.White);
        Say(_console == 0 ? L.Pick("chiusa", "closed") : _console == 127 ? L.Pick("aperta", "open") : $"{open * 100:0} %", 222, 896, 38, brass);
        dc.DrawRectangle(null, new Pen(Brushes.White, 2), new Rect(222, 956, 300, 18), 9, 9);
        if (open > 0.03) dc.DrawRectangle(brass, null, new Rect(225, 959, 294 * open, 12), 6, 6);
    }

    /// <summary>
    /// The arrow in a small window of its own over the film's one, for a film taken from the screen: moving it
    /// never makes the console under it be drawn again, as with the real mouse (25 Dec 2026).
    /// </summary>
    public void Show()
    {
        var arrow = new Shown(this)
        {
            Width = Shown.Side, Height = Shown.Side, WindowDecorations = global::Avalonia.Controls.WindowDecorations.None, CanResize = false, Topmost = true, ShowInTaskbar = false,
            ShowActivated = false, Focusable = false, Background = null, TransparencyLevelHint = [WindowTransparencyLevel.Transparent],
            WindowStartupLocation = WindowStartupLocation.Manual,
        };
        arrow.Follow();
        arrow.Show(window);
        void Next(TimeSpan _)
        {
            arrow.Follow();
            window.RequestAnimationFrame(Next);
        }
        window.RequestAnimationFrame(Next);
    }

    private sealed class Shown(FilmHand hand) : Window
    {
        /// <summary>Room for the ring at its widest, round the tip of the arrow.</summary>
        public const int Side = 80;
        private bool _ring;

        public void Follow()
        {
            var at = new PixelPoint((int)Math.Round(hand.At.X) - Side / 2, (int)Math.Round(hand.At.Y) - Side / 2);
            if (at != Position) Position = at;
            bool ring = hand._clock.Elapsed.TotalSeconds - hand._pressedAt < 0.5;
            if (ring || _ring) InvalidateVisual();
            _ring = ring;
        }

        public override void Render(DrawingContext dc)
        {
            using (dc.PushTransform(Matrix.CreateTranslation(Side / 2 - hand.At.X, Side / 2 - hand.At.Y))) hand.Draw(dc);
        }
    }

    /// <summary>How many messages of the PC's own mouse were kept away from the film.</summary>
    public int Ignored { get; private set; }

    /// <summary>
    /// The mouse of the PC is not heard by the film's window: while the film's one is held down the window has the capture, and
    /// a movement of the real one threw the 3D organ over (25 Dec 2026).
    /// </summary>
    public void Alone()
    {
        if (OperatingSystem.IsWindows()) Win32Properties.AddWndProcHookCallback(window, NoMouse);
    }

    private IntPtr NoMouse(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // WM_MOUSEMOVE..WM_MOUSEHWHEEL, WM_POINTER*, WM_MOUSELEAVE
        if (message is not (>= 0x0200 and <= 0x020E or >= 0x0241 and <= 0x0257 or 0x02A3)) return IntPtr.Zero;
        Ignored++;
        handled = true;
        return IntPtr.Zero;
    }

    private object? _mouse;

    private void Send(string what)
    {
        var input = typeof(InputElement).Assembly;
        Type Raw(string name) => input.GetType("Avalonia.Input." + name, throwOnError: true)!;
        _mouse ??= Activator.CreateInstance(Raw("MouseDevice"), [null]);
        object root = typeof(TopLevel).GetProperty("InputRoot", Any)!.GetValue(window)!;
        object impl = typeof(TopLevel).GetProperty("PlatformImpl", Any)!.GetValue(window)!;
        object e = Activator.CreateInstance(Raw("Raw.RawPointerEventArgs"), _mouse, (ulong)Environment.TickCount64, root,
            Enum.Parse(Raw("Raw.RawPointerEventType"), what), At, _held)!;
        var door = typeof(TopLevel).Assembly.GetType("Avalonia.Platform.ITopLevelImpl", throwOnError: true)!.GetProperty("Input", Any)!;
        ((Delegate)door.GetValue(impl)!).DynamicInvoke(e);
    }

    /// <summary>Goes there as a hand does: slow, fast, slow, the longer the way the longer it takes.</summary>
    public async Task GoTo(Point to)
    {
        var from = At;
        double way = Point.Distance(from, to), lasts = Math.Clamp(0.35 + way / 1500, 0.35, 1.4), start = _clock.Elapsed.TotalSeconds;
        if (way < 1) return;
        var side = new Vector(to.Y - from.Y, from.X - to.X) * 0.06;   // a slight curve, never a ruler's line
        for (double p = 0; p < 1;)
        {
            await Task.Delay(12);
            p = Math.Min(1, (_clock.Elapsed.TotalSeconds - start) / lasts);
            double s = p * p * p * (p * (6 * p - 15) + 10);
            At = from + (to - from) * s + side * Math.Sin(Math.PI * s);
            Send(Move);
        }
    }

    /// <summary>Pressed where it is and drawn along the points without a stop, in so many seconds.</summary>
    public async Task Drag(IReadOnlyList<Point> way, double seconds)
    {
        _pressedAt = _clock.Elapsed.TotalSeconds;
        _held = RawInputModifiers.LeftMouseButton;
        Send(Down);
        double length = way.Zip(way.Skip(1), Point.Distance).Sum(), start = _clock.Elapsed.TotalSeconds;
        for (double p = 0; p < 1;)
        {
            await Task.Delay(12);
            p = Math.Min(1, (_clock.Elapsed.TotalSeconds - start) / seconds);
            double left = length * p * p * (3 - 2 * p);
            int leg = 0;
            for (; leg < way.Count - 2 && left > Point.Distance(way[leg], way[leg + 1]); leg++) left -= Point.Distance(way[leg], way[leg + 1]);
            At = way[leg] + (way[leg + 1] - way[leg]) * Math.Min(1, left / Math.Max(1, Point.Distance(way[leg], way[leg + 1])));
            Send(Move);
        }
        _held = RawInputModifiers.None;
        Send(Up);
    }

    public async Task Press(double holds, bool right = false)
    {
        _pressedAt = _clock.Elapsed.TotalSeconds;
        _held = right ? RawInputModifiers.RightMouseButton : RawInputModifiers.LeftMouseButton;
        Send(right ? RightDown : Down);
        await Task.Delay(TimeSpan.FromSeconds(holds));
        _held = RawInputModifiers.None;
        Send(right ? RightUp : Up);
    }
}

public sealed partial class MainWindow
{
    /// <summary>Carries out the steps; null = all done, else what went wrong. The sound is recorded from the console on.</summary>
    private async Task<string?> PlayGuide(List<FilmStep> steps, FilmHand hand, string piece, string wav, Action<string> moment)
    {
        ToolTip.SetServiceEnabled(this, false);   // a hint would open a window of its own on the user's screen
        var clock = Stopwatch.StartNew();
        bool recording = false;
        for (int n = 0; n < steps.Count; n++)
        {
            var step = steps[n];
            Point? target = null;
            // The place of the step is waited for: a page that opens, the organ being loaded, a box with its files
            var waited = Stopwatch.StartNew();
            while (true)
            {
                if (!recording && _console != null && _session is { Engine: { } engine } ready && _host.Child != _home)
                {
                    ready.Recording.Audio.Start(engine.SampleRate, wav);
                    recording = true;
                    // The film shows an organ being played, not a file (user, 23 Dec 2026): no «Suona MIDI…», title and time of the piece
                    // (unless the film is about that bar: 14)
                    if (steps.All(s => s.What != "Suona MIDI…")) _songBar?.IsVisible = false;
                    moment("console");
                }
                bool soon = step.At is { } second && (_session?.Song?.Position ?? 0) < second;
                if (!soon && step.Do is "end" && _session is { } s && !(s.Hymn is { } h ? h.Playing : s.Song is { Playing: true })) break;
                if (!soon && (step.Do is "type" or "press" or "perform" or "hold" or "midi" || step.Do is "go" or "rest" or "play" && step.What == "")) break;
                if (step.Do is not "end" && TouchChoice.Busy > 0) soon = true;   // a waiting box is up: a click would be lost
                if (!soon && step.Do is not "end" && (target = PlaceOf(step)) != null) break;
                if (waited.Elapsed.TotalSeconds > (step.Do == "end" ? 1800 : step.At != null ? 240 : 90)) return Lost(n, step.What, wav);
                await Task.Delay(30);
            }
            moment("passo " + n);
            double start = clock.Elapsed.TotalSeconds;
            if (step.Do is not ("rest" or "end"))
            {
                await Task.Delay(TimeSpan.FromSeconds(step.After));
                if (step.Do == "play")
                {
                    var read = await Task.Run(() => SongBarLogic.Read(piece));
                    SongBarLogic.Start(_session!, SongBarLogic.Load(_session!, piece, 1, read).Hymn);
                }
                else if (step.Do == "type") await Type(step.What);
                else if (step.Do == "press")
                    foreach (string key in step.What.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        PressKey(key);
                        await Task.Delay(420);
                    }
                else if (step.Do == "midi") await Shoe(hand, step.What, step.Lasts - step.After);
                else if (step.Do == "perform") await Perform(piece, step.What);
                else if (step.Do == "hold")
                    foreach (string note in step.What.Split(':')[1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                        _session!.Organ!.Manuals[int.Parse(step.What.Split(':')[0])].SetMidiNoteState(int.Parse(note), 90);
                else if (step.Do == "keys")
                    foreach (string note in step.What.Split(':')[1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (PlaceOnConsole(int.Parse(step.What.Split(':')[0]), null, int.Parse(note)) is not { } key) return Lost(n, note, wav);
                        await hand.GoTo(key);
                        await hand.Press(0.55);
                    }
                else
                {
                    await hand.GoTo(target!.Value);
                    while (TouchChoice.Busy > 0) await Task.Delay(30);
                    // The page may have moved while the pointer travelled: the place as it is now
                    if (step.Do == "drag") await hand.Drag(Points(step.What), Math.Max(0.5, step.Lasts - (clock.Elapsed.TotalSeconds - start)));
                    else if (step.Do is not ("go" or "point") && PlaceOf(step) is { } now) { await hand.GoTo(now); await Task.Delay(120); await hand.Press(0.12, step.Do == "right"); }
                    if (step.Do == "field") (FocusManager?.GetFocusedElement() as TextBox)?.SelectAll();
                }
            }
            double left = step.Lasts - (clock.Elapsed.TotalSeconds - start);
            if (left > 0) await Task.Delay(TimeSpan.FromSeconds(left));
        }
        return recording ? null : "la console non si è mai aperta";
    }

    /// <summary>Where the keys of the computer go: what has the focus, else the page shown.</summary>
    private Interactive Writing => FocusManager?.GetFocusedElement() as Interactive ?? (ScoreWriterShown ? (Interactive)_overlayHost.Content! : this);

    private async Task Type(string text)
    {
        foreach (char c in text)
        {
            Writing.RaiseEvent(new TextInputEventArgs { RoutedEvent = TextInputEvent, Text = c.ToString() });
            await Task.Delay(170);
        }
    }

    /// <summary>Sent as a MIDI console sends it: each value once, on channel 1 of the first device.</summary>
    private async Task Shoe(FilmHand hand, string what, double seconds)
    {
        int[] way = [.. what.Split(' ').Select(int.Parse)];
        var clock = Stopwatch.StartNew();
        for (int last = -1; ; await Task.Delay(15))
        {
            double p = seconds <= 0 ? 1 : Math.Min(1, clock.Elapsed.TotalSeconds / seconds);
            int value = (int)Math.Round(way[1] + (way[2] - way[1]) * p);
            if (value != last) _session!.Midi.Feed(0, 0xB0 | way[0] << 8 | value << 16);
            last = value;
            hand.Console(value, button: way[1] == way[2]);
            if (p >= 1) return;
        }
    }

    private void PressKey(string what)
    {
        string[] parts = what.Split('+');
        var mods = parts[..^1].Aggregate(KeyModifiers.None, (all, m) => all | (m == "Ctrl" ? KeyModifiers.Control : Enum.Parse<KeyModifiers>(m)));
        Writing.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Enum.Parse<Key>(parts[^1]), KeyModifiers = mods });
        Writing.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyUpEvent, Key = Enum.Parse<Key>(parts[^1]), KeyModifiers = mods });
    }

    /// <summary>The piece as written, played by hand: the lowest staff on the pedal when there are three, the others on the first keyboard.</summary>
    private async Task Perform(string piece, string part)
    {
        double[] span = [.. part.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture))];
        var (song, speed) = await Task.Run(() => OrganSession.ReadAlongPiece(piece));
        var organ = _session!.Organ!;
        var notes = song.Events.Where(e => e.Kind is MidiSongEventKind.NoteOn or MidiSongEventKind.NoteOff).ToList();
        var staves = notes.Select(e => (e.Track, e.Channel)).Distinct().ToList();
        double Middle((int Track, int Channel) s) => notes.Where(e => (e.Track, e.Channel) == s).Average(e => e.Data1);
        var pedal = staves.Count > 2 ? staves.MinBy(Middle) : (-1, -1);
        Console.WriteLine($"suonato a mano: {song.DurationSeconds:0.0} s, righi {string.Join(", ", staves.Select(s => $"{s} media {Middle(s):0}"))}, pedale {pedal}");
        // A key played again is lifted first, as a finger does: written with no gap it would go up and down in one instant, seen by nobody
        int Keyboard(MidiSongEvent e) => (e.Track, e.Channel) == pedal ? 0 : 1;
        var struck = notes.Where(e => e.Kind == MidiSongEventKind.NoteOn).ToLookup(e => (Keyboard(e), e.Data1), e => e.Seconds);
        double When(MidiSongEvent e) => e.Kind == MidiSongEventKind.NoteOff && struck[(Keyboard(e), e.Data1)].Any(on => Math.Abs(on - e.Seconds) < 0.03) ? e.Seconds - 0.06 : e.Seconds;
        var clock = Stopwatch.StartNew();
        foreach (var (e, at) in notes.Select(e => (e, When(e))).Where(x => x.Item2 >= span[0] && x.Item2 < span[1]).OrderBy(x => x.Item2))
        {
            double wait = (at - span[0]) / speed - clock.Elapsed.TotalSeconds;
            if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait));
            organ.Manuals[Keyboard(e)].SetMidiNoteState(e.Data1 + _session.Settings.TransposeSemitones, e.Kind == MidiSongEventKind.NoteOn ? e.Data2 : 0);
        }
        await Task.Delay(400);
        foreach (var manual in organ.Manuals) manual.ReleaseAll();
    }

    /// <summary>What to look for is not there: the page as it was goes beside the film, to see why.</summary>
    private string Lost(int n, string what, string wav)
    {
        string picture = Path.ChangeExtension(wav, ".errore.png");
        using var page = new RenderTargetBitmap(new PixelSize(1920, 1080));
        Controls.WindowFrameGrabber.Draw((Visual)Content!, page, new VisualBrush { Stretch = Stretch.Uniform });
        page.Save(picture);
        return $"passo {n}: «{what}» non trovato, la pagina è in {picture}";
    }

    private static List<Point> Points(string what) => [.. what.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(double.Parse).Chunk(2).Select(p => new Point(p[0], p[1]))];

    private Point? PlaceOf(FilmStep step)
    {
        switch (step.Do)
        {
            case "note":
                int[] at = [.. step.What.Split(' ').Select(x => int.Parse(x) - 1)];
                return (ScoreWriterShown ? _scoreWriter : null)?.PlaceForFilm(at[0], at[1], at.Length > 2 ? at[2] : null, (Visual)Content!);
            case "field":
                return PlaceOfField(L.T(step.What));
            case "go" or "tap" or "drag":
                return Points(step.What)[0];
            case "stop":
                var part = step.What.Split(':', 2);
                return PlaceOnConsole(int.Parse(part[0]), part[1], 0);
            case "keys":
                return PlaceOnConsole(int.Parse(step.What.Split(':')[0]), null, int.Parse(step.What.Split(':')[1].Split(' ')[0]));
            default:
                return PlaceOfWords(L.T(step.What));
        }
    }

    /// <summary>The middle of what says these words (its whole button, if it is in one), the last drawn first: a box stands over the page.</summary>
    private Point? PlaceOfWords(string words)
    {
        if (words[0] is '|' or '#')
            return this.GetVisualDescendants().Where(v => words[0] == '|' ? v is Slider : v is Controls.ShoeMark).Cast<Control>().Where(s => s.IsEffectivelyVisible).Select(s => s.TranslatePoint(new Point(s.Bounds.Width / 2, s.Bounds.Height / 2), (Visual)Content!))
                .OrderBy(p => p?.Y).ElementAtOrDefault(int.Parse(words[1..]) - 1);
        if (words.StartsWith('?'))
            return this.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled && ToolTip.GetTip(b) is string tip && tip.StartsWith(L.T(words[1..]), StringComparison.Ordinal)) is { } hinted
                ? hinted.TranslatePoint(new Point(hinted.Bounds.Width / 2, hinted.Bounds.Height / 2), (Visual)Content!) : null;
        var texts = this.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Bounds.Width > 0 && t.Text is { Length: > 0 }).Reverse().ToList();
        if (words.Split('>') is [var title, var after])
        {
            if (Enumerable.Reverse(texts).SkipWhile(t => t.Text != title).FirstOrDefault(t => t.Text == after) is not { } below) return null;
            below.BringIntoView();
            return below.TranslatePoint(new Point(below.Bounds.Width / 2, below.Bounds.Height / 2), (Visual)Content!);
        }
        var text = texts.FirstOrDefault(t => t.Text == words) ?? texts.FirstOrDefault(t => t.Text!.Contains(words, StringComparison.OrdinalIgnoreCase));
        if (text == null) return null;
        Visual place = text.GetVisualAncestors().OfType<Button>().FirstOrDefault() is { } button ? button : text;
        if (place is Button { IsEffectivelyEnabled: false }) return null;
        return place.TranslatePoint(new Point(place.Bounds.Width / 2, place.Bounds.Height / 2), (Visual)Content!);
    }

    /// <summary>The box to write in on the row of this label.</summary>
    private Point? PlaceOfField(string label) =>
        this.GetVisualDescendants().OfType<TextBlock>().LastOrDefault(t => t.IsEffectivelyVisible && t.Text == label) is { Parent: Grid grid } text
        && grid.Children.OfType<TextBox>().FirstOrDefault(b => Grid.GetRow(b) == Grid.GetRow(text)) is { } box
            ? box.TranslatePoint(new Point(Math.Min(120, box.Bounds.Width / 2), box.Bounds.Height / 2), (Visual)Content!) : null;

    /// <summary>The middle of a stop or of a key on the console shown, found by asking the console what stands under its points.</summary>
    private Point? PlaceOnConsole(int manual, string? stop, int note)
    {
        if (_session?.Organ is not { } organ || _console == null || !_console.IsEffectivelyVisible || _host.Child == _home) return null;
        var view = _console.GetSelfAndVisualDescendants().FirstOrDefault(v => v is GoPanelView or ThemedConsole);
        Func<Point, (Drawstop? Stop, ManualControl? Manual, int Note)> at = view switch { GoPanelView own => own.PlayedAt, ThemedConsole themed => themed.PlayedAt, _ => _ => default };
        var wanted = stop != null ? FilmStop(organ, manual, stop) : null;
        if (view == null || manual >= organ.Manuals.Count || stop != null && wanted == null) return null;
        double left = double.MaxValue, top = double.MaxValue, right = -1, bottom = -1;
        for (double y = 2; y < view.Bounds.Height; y += 4)
            for (double x = 2; x < view.Bounds.Width; x += 3)
            {
                var found = at(new Point(x, y));
                if (wanted != null ? found.Stop != wanted : found.Manual != organ.Manuals[manual] || found.Note != note) continue;
                (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
            }
        // A key is pressed near the player, where the white ones are whole
        return right < 0 ? null : view.TranslatePoint(new Point((left + right) / 2, stop != null ? (top + bottom) / 2 : top + (bottom - top) * 0.8), (Visual)Content!);
    }
}
