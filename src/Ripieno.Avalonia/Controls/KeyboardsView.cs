using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player.Controls;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// The keyboards of the organ, top manual first, drawn in the chosen keyboard theme by the WPF program's own
/// <see cref="KeyboardPainter"/> (one source, linked). Keys play with the pointer (sliding = glissando) and move when
/// held by MIDI or a coupler; the pedalboard at the bottom, in its own theme, with the knee board above it (expression
/// shoes and toe studs) and, for the themes that have them, thumb pistons in a slip under each manual (the WPF program's
/// own <see cref="ConsoleFurniture"/>). Ported from the WPF KeyboardsView (docs/avalonia-port.md); right click connects a
/// piston, a shoe or a keyboard to MIDI. Where each keyboard goes is <see cref="KeyboardsLayout"/>, shared with the WPF
/// view: flat from above, or the manuals in perspective of a kit touching one another as in the 3D.
/// <para>
/// With <see cref="PickToConnect"/> a tap on a keyboard connects it to MIDI instead of playing; with standalone keyboards
/// (not the loaded organ's: the general settings' console that every organ finds) it raises <see cref="Tapped"/>.
/// </para>
/// <para>
/// Drawn in layers, each recorded by Avalonia on its own (17 Nov 2026): the still one (ground, names, slips, pistons,
/// shoes) and one per keyboard. A key that moves redraws only its own keyboard: Avalonia keeps an object for every
/// drawing command it records, so redrawing everything at every key took 72-94 KB a key, near the 100 KB that makes the
/// collector stop the audio (rule [[redraw-must-not-allocate]]).
/// </para>
/// </summary>
public sealed class KeyboardsView : Control
{
    private readonly OrganSession _session;
    private readonly IReadOnlyList<ManualControl>? _standalone;
    private readonly bool _standaloneHasPedal;
    private readonly KeyboardTheme _theme;
    private readonly PedalboardTheme _pedals;
    private readonly ConsoleFurniture _furniture;
    private readonly Layer _stillLayer;
    private readonly List<Row> _rows = [];
    private readonly Dictionary<ManualControl, Row> _rowOf = [];
    private readonly Action<ManualControl, int> _onKey;
    private ConsoleFurniture.ShoeHit? _dragShoe;
    private (ManualControl Manual, int Note)? _held;
    private int _pending;
    private KeyboardsLayout.Placed? _placed;

    /// <param name="pedals">The pedalboard chosen apart from the keyboards; null = the first one.</param>
    /// <param name="standalone">Keyboards that are not the loaded organ's: pedal first when <paramref name="standaloneHasPedal"/>,
    /// then the manuals from the lowest. No pistons or shoes are drawn.</param>
    public KeyboardsView(OrganSession session, KeyboardTheme theme, PedalboardTheme? pedals = null,
        IReadOnlyList<ManualControl>? standalone = null, bool standaloneHasPedal = false)
    {
        _session = session;
        _standalone = standalone;
        _standaloneHasPedal = standaloneHasPedal;
        _theme = theme;
        _pedals = pedals ?? PedalboardTheme.BuiltIn[0];
        _furniture = new ConsoleFurniture(theme.AsConsoleTheme());
        _stillLayer = new Layer(RenderStill);
        VisualChildren.Add(_stillLayer);
        // One layer per keyboard of the organ loaded now (a view is made for one organ and dropped with it)
        if ((standalone ?? session.Organ?.ConsoleManuals) is { } keyboards)
            foreach (var manual in keyboards)
            {
                var row = new Row(this, manual, new KeyboardPainter(theme) { Pedals = _pedals });
                _rows.Add(row);
                _rowOf[manual] = row;
                VisualChildren.Add(row);
            }
        // Made once: called on the MIDI thread at every key, it must not allocate
        _onKey = (manual, _) =>
        {
            if (_rowOf.TryGetValue(manual, out var row)) Volatile.Write(ref row.Dirty, 1);
            Refresh();
        };
        _redraw = OnChanged;
        ClipToBounds = true;
    }

    /// <summary>Tight margins and labels (small pictures, the settings page): the keyboards fill the space.</summary>
    public bool Compact { get; init; }

    /// <summary>Room kept free at the right of the keys, for what stands beside them (<see cref="KeyboardVolumes"/>).</summary>
    public double RightRoom { get; init; }

    /// <summary>0.3 .. 1: the share of the largest size that fits.</summary>
    public double Scale { get; init; } = 1;

    /// <summary>
    /// A tap on a keyboard or the pedalboard connects it to a MIDI keyboard instead of playing (7 Nov 2026: the settings
    /// show the keyboards in the theme's look, proportioned, and a tap links one).
    /// </summary>
    public bool PickToConnect { get; init; }

    /// <summary>With standalone keyboards and <see cref="PickToConnect"/>: the index in that list of the keyboard tapped.</summary>
    public event Action<int>? Tapped;

    /// <summary>Raised after a keyboard of the organ was tapped and connected (<see cref="PickToConnect"/>).</summary>
    public event Action? Connected;

    private IReadOnlyList<IReadOnlyList<string>>? _sources;

    /// <summary>
    /// What plays each standalone keyboard, written in a framed box beside it (12 Dec 2026, user: «affianco scrive tastiera
    /// o midi»): one list of lines per keyboard, in the order of the keyboards given; an empty list draws no box.
    /// </summary>
    public void ShowSources(IReadOnlyList<IReadOnlyList<string>> sources)
    {
        _sources = sources;
        RedrawFurniture();
    }

    private static int IndexOf(IReadOnlyList<ManualControl> list, ManualControl manual)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == manual) return i;
        return -1;
    }

    /// <summary>The room at the right of the keys that the widest of those boxes needs (29 Dec 2026: on a small screen they were drawn under the keys, and could not be read).</summary>
    private double SourcesRoom()
    {
        if (_standalone == null || _sources is not { } sources || !sources.Any(s => s.Count > 0)) return 0;
        var typeface = Ripieno.Player.Controls.RipienoFonts.Typeface(_theme.Font);
        return sources.SelectMany(s => s).Max(l => new FormattedText(l, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 13, Look.Ink).Width) + 2 * 8 + 14 + 4;
    }

    /// <summary>The box of <see cref="ShowSources"/>: right of the keys, or left of them when the right side has no room.</summary>
    private static void DrawSource(DrawingContext dc, Size size, Rect keys, IReadOnlyList<string> lines, Typeface typeface)
    {
        var texts = lines.Select(l => new FormattedText(l, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 13, Look.Ink)).ToList();
        double pad = 8, gap = 14, line = texts.Max(t => t.Height);
        double width = texts.Max(t => t.Width) + 2 * pad, height = line * texts.Count + 2 * pad;
        double x = keys.Right + gap;
        if (x + width > size.Width) x = Math.Max(0, keys.Left - gap - width);
        double y = Math.Max(0, keys.Center.Y - height / 2);
        dc.DrawRectangle(Look.Panel, new Pen(Look.Brass, 1.2), new Rect(x, y, width, height), 4, 4);
        for (int k = 0; k < texts.Count; k++) dc.DrawText(texts[k], new Point(x + pad, y + pad + k * line));
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        foreach (var row in _rows) row.Manual.KeyChanged += _onKey;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        foreach (var row in _rows) row.Manual.KeyChanged -= _onKey;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>The layer of a keyboard: what a key of it redraws (the redraw measure renders only this).</summary>
    internal Control LayerOf(ManualControl manual) => _rowOf[manual];

    /// <summary>A layer that only draws; the pointer goes to the view under it.</summary>
    private sealed class Layer : Control
    {
        private readonly Action<DrawingContext> _draw;

        public Layer(Action<DrawingContext> draw)
        {
            _draw = draw;
            IsHitTestVisible = false;
        }

        public override void Render(DrawingContext dc) => _draw(dc);
    }

    /// <summary>One keyboard: its own layer, its own painter (each knows the keys it drew, for the pointer), its place.</summary>
    private sealed class Row(KeyboardsView owner, ManualControl manual, KeyboardPainter painter) : Control
    {
        public readonly ManualControl Manual = manual;
        public readonly KeyboardPainter Painter = painter;
        public Rect Keys;
        public double Unit, CheekBottom;
        public string Inner = "";
        public bool Pedal, Placed, Top;
        /// <summary>In perspective with no slips: the first manual draws the one picture of all (here), the others nothing.</summary>
        public Rect? Snap; public int SnapCount; public bool Silent;
        /// <summary>1 when a key of it moved and it is not drawn again yet.</summary>
        public int Dirty;

        public override void Render(DrawingContext dc) => owner.RenderRow(this, dc);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var all = new Rect(finalSize);
        _stillLayer.Arrange(all);
        foreach (var row in _rows) row.Arrange(all);
        return finalSize;
    }

    /// <summary>Something under every point, so that the pointer reaches the view (the layers do not take it).</summary>
    public override void Render(DrawingContext dc) => dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));

    /// <summary>
    /// The organ changed, on any thread (MIDI, a coupler, the pointer): one redraw on the UI thread for a burst of
    /// changes. Nothing is allocated here: this runs at every key.
    /// </summary>
    public void Refresh()
    {
        if (Interlocked.Exchange(ref _pending, 1) == 1) return;
        Dispatcher.UIThread.Post(_redraw, DispatcherPriority.Render);
    }

    private readonly Action _redraw;   // made once: posting it allocates nothing

    /// <summary>
    /// On the UI thread, before the frame is drawn (a layer cannot be invalidated while Avalonia draws): the keyboards
    /// whose keys moved; everything when more than the keys changed (a stop, a combination, a shoe, the size).
    /// </summary>
    private void OnChanged()
    {
        Volatile.Write(ref _pending, 0);
        bool all = _stillDirty || _still == null || StillKey() != _stillKey;
        if (all) _stillLayer.InvalidateVisual();
        foreach (var row in _rows)
            if (Interlocked.Exchange(ref row.Dirty, 0) == 1 || all) row.InvalidateVisual();
    }

    // Everything but the keys (ground, names, slips, pistons, shoes) does not change with the keys: drawn once and replayed
    // until the size, the organ's state (a stop, a combination: StateVersion) or a shoe changes, or a piston is pressed
    private DrawingGroup? _still;
    private (Size Size, double Dip, int Manuals, int Version, int Enclosures) _stillKey;
    private bool _stillDirty;

    /// <summary>
    /// Makes the still drawing again, with the place of every keyboard, when what it depends on changed. Called by every
    /// layer: whichever Avalonia draws first finds the places ready.
    /// </summary>
    private void EnsureStill()
    {
        var size = Bounds.Size;
        double dip = PageHost.PixelsPerUnit(this);   // the page's scale too: names too small to read are left out
        _furniture.Dip = dip;
        foreach (var row in _rows) row.Painter.Dip = dip;
        var key = StillKey();
        if (_still != null && !_stillDirty && _stillKey == key) return;
        foreach (var row in _rows) row.Placed = false;
        _furniture.Clear();
        var still = new DrawingGroup();
        using (var sdc = still.Open())
        {
            DrawGround(sdc, new Rect(size));
            _placed = null;
            if (_rows.Count > 0 && size.Width >= 50) Layout(sdc, size);
        }
        _still = still;
        _stillKey = key;
        _stillDirty = false;
    }

    /// <summary>The ground behind the keyboards, as the WPF view paints it: the case wood with a dark edge, or a plain shade.</summary>
    private void DrawGround(DrawingContext dc, Rect area)
    {
        Color wood = Paint.ParseColor(_theme.CaseWood, Colors.SaddleBrown);
        if (_theme.Backdrop == KeyboardBackdrop.Console)
        {
            Paint.Image(dc, ThemeTextures.WoodOf(wood, vertical: true), area);
            // Light woods (birch) keep only a faint grain: the dark burr pattern would drown the keys
            if (LightWood(wood)) dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(150, wood.R, wood.G, wood.B)), null, area);
            dc.DrawRectangle(Paint.Radial(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(120, 0, 0, 0), radiusX: 0.8, radiusY: 0.8), null, area);
        }
        else dc.DrawRectangle(Paint.Linear(wood, Paint.ParseColor(_theme.CentreWood, Colors.SaddleBrown), 90), null, area);
    }

    private static bool LightWood(Color wood) => KeyboardPainter.Luminance(wood) > 0.5;

    /// <summary>What the still drawing depends on; computed without allocating.</summary>
    private (Size Size, double Dip, int Manuals, int Version, int Enclosures) StillKey()
    {
        var organ = _session.Organ;
        int count = _rows.Count, enclosures = 0;
        if (organ != null && _standalone == null)
            for (int e = 0; e < organ.EnclosureCount; e++) enclosures = enclosures * 31 + organ.GetEnclosure(e);
        return (Bounds.Size, PageHost.PixelsPerUnit(this), count, _session.StateVersion, enclosures);
    }

    private void RenderStill(DrawingContext dc)
    {
        EnsureStill();
        Paint.Replay(dc, _still!);
    }

    private void RenderRow(Row row, DrawingContext dc)
    {
        EnsureStill();
        row.Painter.Clear();
        if (!row.Placed) return;
        if (row.Silent) return;
        if (row.Snap is { } snap && row.Painter.DrawManualsSnap(dc, snap, row.SnapCount)) return;
        if (row.Pedal) row.Painter.DrawPedalboard(dc, row.Manual, row.Keys);
        else row.Painter.DrawManual(dc, row.Manual, row.Keys, row.Unit, row.CheekBottom, row.Inner, row.Top);
        // A key half way up: one more frame of this keyboard
        if (!row.Painter.Moving) return;
        Volatile.Write(ref row.Dirty, 1);
        Refresh();
    }

    private (KeyboardsLayout.Placed Placed, IReadOnlyList<ManualControl> Manuals)? Place(Size size)
    {
        var organ = _standalone == null ? _session.Organ : null;
        if ((_standalone ?? organ?.ConsoleManuals) is not { } keyboards) return null;
        var (manuals, pedal) = KeyboardsLayout.Rows(keyboards, _standalone != null ? _standaloneHasPedal : organ!.Odf.HasPedals && organ.ConsoleManualIndexes[0] == 0);
        return (KeyboardsLayout.Of(size.WithWidth(Math.Max(50, size.Width - Math.Max(RightRoom, SourcesRoom()))), manuals, pedal, _theme, _pedals, Scale, Compact, furniture: organ != null), manuals);
    }

    /// <summary>Where the keys of each keyboard are drawn in a view of that size.</summary>
    internal IReadOnlyList<(ManualControl Manual, Rect Keys)> PlacesIn(Size size) =>
        size.Width < 50 || Place(size) is not var (placed, _) ? [] : placed.Boards.Select(b => (b.Manual, b.Keys)).ToList();

    /// <summary>
    /// Where each keyboard goes (<see cref="KeyboardsLayout"/>, the WPF view's own), and what does not move with the
    /// keys: the names over the keyboards, the slips of thumb pistons, the knee board with the shoes and toe studs.
    /// </summary>
    private void Layout(DrawingContext dc, Size size)
    {
        var organ = _standalone == null ? _session.Organ : null;
        if (Place(size) is not var (placed, manuals)) return;
        _placed = placed;
        // The names stand on the case wood, not on the slips the theme letters: dark on a dark wood they could not be read (29 Dec 2026)
        Color label = Paint.ParseColor(_theme.LabelColor, Colors.White);
        if (KeyboardPainter.Luminance(label) < 0.5 && !LightWood(Paint.ParseColor(_theme.CaseWood, Colors.SaddleBrown))) label = Color.FromRgb(0xF6, 0xEA, 0xCE);
        var ink = new SolidColorBrush(label).ToImmutable();
        var typeface = Ripieno.Player.Controls.RipienoFonts.Typeface(_theme.Font);
        foreach (var board in placed.Boards)
        {
            if (_rowOf.TryGetValue(board.Manual, out var row))
            {
                row.Keys = board.Keys;
                row.Unit = placed.Unit;
                row.CheekBottom = board.CheekBottom;
                row.Inner = board.Inner;
                row.Top = board.Top;
                row.Pedal = board.Pedal;
                bool first = placed.Snap != null && !board.Pedal && board == placed.Boards.First(b => !b.Pedal);
                row.Snap = first ? placed.Snap : null;
                row.SnapCount = placed.SnapCount;
                row.Silent = placed.Snap != null && !board.Pedal && !first;
                row.Placed = true;
            }
            if (board.Name is { } at)
                dc.DrawText(new FormattedText(board.Manual.Name, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 14, ink), at);
            if (_standalone != null && _sources != null && IndexOf(_standalone, board.Manual) is var i and >= 0 && i < _sources.Count && _sources[i].Count > 0)
                DrawSource(dc, size, board.Keys, _sources[i], typeface);
            // Thumb pistons in a slip under the keys: the manual's divisionals, and on the lowest the generals and GC
            if (board.Slip is { } slip && organ != null)
                _furniture.DrawSlip(dc, slip, Divisionals(organ.Manuals.IndexOf(board.Manual)), board.Manual == manuals[^1] ? Generals() : []);
        }
        if (organ == null || placed.Knee is not { } knee) return;
        // The knee board above the pedalboard: the expression shoes, the toe studs of the pedal divisionals, and the generals
        // too when the manuals have no slips
        var studs = Divisionals(0);
        if (!_theme.SlipPistons) studs.AddRange(Generals());
        var shoes = organ.ExpressionPedals.Select(e => (e, organ.EnclosureName(e), organ.GetEnclosure(e))).ToList();
        _furniture.DrawShoes(dc, knee, shoes, studs, placed.Unit * 0.42);
    }

    /// <summary>The keyboard under the point, its name included (a tap to connect it).</summary>
    private ManualControl? BoardAt(Point p)
    {
        if (_placed is { } placed)
            foreach (var b in placed.Boards)
                if (b.Hit.Contains(p)) return b.Manual;
        return null;
    }

    private List<Piston> Divisionals(int manual)
    {
        var organ = _session.Organ!;
        if (manual >= organ.Odf.Manuals.Count) return [];
        return organ.Odf.Manuals[manual].Divisionals
            .Select((d, k) => new Piston((k + 1).ToString(CultureInfo.InvariantCulture), d.Name, () => _session.Do(o => o.RecallDivisional(manual, k + 1)), manual, k + 1,
                Piston.LastRecalled(() => _session.Organ, manual, k + 1)))
            .ToList();
    }

    /// <summary>General pistons, Set and General Cancel (as in the WPF view).</summary>
    private List<Piston> Generals()
    {
        var list = _session.Organ!.Odf.Generals
            .Select((g, k) => new Piston((k + 1).ToString(CultureInfo.InvariantCulture), g.Name, () => _session.Do(o => o.RecallGeneral(k + 1)), -1, k + 1,
                Piston.LastRecalled(() => _session.Organ, -1, k + 1)))
            .ToList();
        list.Add(new Piston("S", L.T("Set: con Set acceso, un pistone memorizza la registrazione invece di richiamarla"), () => _session.Do(o => o.SetMode = !o.SetMode), -1, -2,
            () => _session.Organ?.SetMode == true));
        list.Add(new Piston("0", L.T("Annulla generale (GC)"), () => _session.Do(o => o.GeneralCancel())));
        return list;
    }

    /// <summary>Draws everything again (a piston pressed or let go, a shoe moved here).</summary>
    private void RedrawFurniture()
    {
        _stillDirty = true;
        _stillLayer.InvalidateVisual();
        foreach (var row in _rows) row.InvalidateVisual();
    }

    // ---------------------------------------------------------------- the pointer plays

    /// <summary>The key under the point, in any keyboard (each painter knows the keys it drew).</summary>
    private (ManualControl Manual, int Note)? KeyAt(Point p)
    {
        foreach (var row in _rows)
            if (row.Placed && row.Painter.KeyAt(p) is { } key) return key;
        return null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var p = e.GetPosition(this);
        if (PickToConnect)
        {
            e.Handled = true;
            if (BoardAt(p) is not { } board) return;
            if (_standalone != null)
            {
                for (int i = 0; i < _standalone.Count; i++)
                    if (_standalone[i] == board) Tapped?.Invoke(i);
            }
            else if (_session.Organ is { } picked)
                _ = ConnectAsync(Ripieno.Player.Views.MidiLearning.ForManual(_session, picked.Manuals.IndexOf(board)));
            return;
        }
        // Right click: connects a piston, a shoe or a keyboard to MIDI, as in the WPF program
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed && _standalone == null && _session.Organ is { } organ)
        {
            var learning = _furniture.PistonAt(p) is { Piston: { Number: >= 0 or -2 } learnPiston } ? Ripieno.Player.Views.MidiLearning.ForPiston(_session, learnPiston.Manual, learnPiston.Number)
                : _furniture.ShoeAt(p) is { } learnShoe ? Ripieno.Player.Views.MidiLearning.ForEnclosure(_session, learnShoe.Enclosure)
                : KeyAt(p) is { } learnKey ? Ripieno.Player.Views.MidiLearning.ForManual(_session, organ.Manuals.IndexOf(learnKey.Manual))
                : null;
            if (learning == null) return;
            _ = Ripieno.Avalonia.Pages.MidiLearnBox.Ask(TopLevel.GetTopLevel(this) as Window, learning);
            e.Handled = true;
            return;
        }
        if (_furniture.PistonAt(p) is { } piston)
        {
            _furniture.Pressed = piston.Piston;
            piston.Piston.Press();
            e.Pointer.Capture(this);
            RedrawFurniture();
            e.Handled = true;
            return;
        }
        if (_furniture.ShoeAt(p) is { } shoe)
        {
            _dragShoe = shoe;
            _session.Do(o => o.SetEnclosure(shoe.Enclosure, ConsoleFurniture.ShoeValue(shoe, p)));
            e.Pointer.Capture(this);
            RedrawFurniture();
            e.Handled = true;
            return;
        }
        if (KeyAt(p) is not { } key) return;
        _held = key;
        _session.Do(_ => key.Manual.SetMidiNoteState(key.Note, 100));
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private async Task ConnectAsync(Ripieno.Player.Views.MidiLearning? learning)
    {
        await Ripieno.Avalonia.Pages.MidiLearnBox.Ask(TopLevel.GetTopLevel(this) as Window, learning);
        Connected?.Invoke();
    }

    // 12 Dec 2026, user: the hand only over what a tap connects (a keyboard and its name), not over the boxes beside them
    private static readonly Cursor HandCursor = new(StandardCursorType.Hand);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (PickToConnect)
        {
            var hand = BoardAt(e.GetPosition(this)) != null ? HandCursor : null;
            if (Cursor != hand) Cursor = hand;
        }
        if (_dragShoe is { } dragged)
        {
            var p = e.GetPosition(this);
            _session.Do(o => o.SetEnclosure(dragged.Enclosure, ConsoleFurniture.ShoeValue(dragged, p)));
            RedrawFurniture();
            return;
        }
        if (_held is not { } held) return;
        if (KeyAt(e.GetPosition(this)) is not { } key || key.Manual != held.Manual || key.Note == held.Note) return;
        _held = key;
        _session.Do(_ =>
        {
            held.Manual.SetMidiNoteState(held.Note, 0);
            key.Manual.SetMidiNoteState(key.Note, 100);
        });
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        LetGo();
        e.Pointer.Capture(null);
    }

    // A touch taken away (another window, the system): the key must not stay down
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => LetGo();

    private void LetGo()
    {
        if (_held is { } held) _session.Do(_ => held.Manual.SetMidiNoteState(held.Note, 0));
        _held = null;
        _dragShoe = null;
        if (_furniture.Pressed == null) return;
        _furniture.Pressed = null;
        RedrawFurniture();
    }

    /// <summary>The wheel over a shoe opens or closes it a step at a time.</summary>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (_furniture.ShoeAt(e.GetPosition(this)) is not { } shoe) return;
        _session.Do(o => o.SetEnclosure(shoe.Enclosure, o.GetEnclosure(shoe.Enclosure) + Math.Sign(e.Delta.Y) * 8));
        RedrawFurniture();
        e.Handled = true;
    }
}
