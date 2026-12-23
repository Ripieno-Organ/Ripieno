using Avalonia.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Controls;

/// <summary>
/// «Suona MIDI…» (the WPF program's SongBar): opens a MIDI file, a MusicXML or a canto with the touch picker and plays it
/// on the organ that is loaded, with play/pause, stop, the position and the speed. What it does and shows is
/// <see cref="SongBarLogic"/>, shared with the WPF bar; a piece of the Liturgia or the Canti that has started has priority.
/// </summary>
internal sealed class SongBar : UserControl
{
    // Drawn shapes, not font glyphs: ▶ ❚❚ ■ came out as thin bars or vanished with some fonts (8 Nov 2026)
    private const string PlayShape = "M0,0 L12,7 L0,14 Z", PauseShape = "M0,0 H4 V14 H0 Z M8,0 H12 V14 H8 Z", SquareShape = "M0,0 H12 V12 H0 Z";

    private readonly OrganSession _session;
    private readonly Button _open, _play, _stop;
    private readonly Slider _position = BarSlider.Compact(new Slider { Minimum = 0, Maximum = 1, Width = 150, VerticalAlignment = VerticalAlignment.Center, IsSnapToTickEnabled = false });
    private readonly TextBlock _time = new() { FontFamily = Look.Mono, FontSize = 12, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _speedLabel = new() { Text = SongBarLogic.SpeedLabel, FontSize = 12, Foreground = Look.Ink, VerticalAlignment = VerticalAlignment.Center };
    // «− 100% +» as the Liturgia's and Prove's speed (6 Dec 2026, user: the list 50/100/150 «non è il massimo»); the wheel over it steps too
    private readonly StackPanel _speed = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _speedValue = new() { FontFamily = Look.Mono, FontSize = 12, Width = 46, Foreground = Look.Ink, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
    private double _factor = 1;
    private readonly TextBlock _name = new() { Foreground = Look.Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150 };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Action _onState;
    private bool _updating, _shownPlaying, _locked;
    private long _shownSecond = -1;

    /// <summary>
    /// Asked before the bar loads or starts music of its own: the window's MayOpen with Door.BarMusic (PageDoors owns the
    /// rule; it refuses while a work is open or a piece is on the stand). Null = always free (pictures, tests).
    /// </summary>
    public Func<Task<bool>>? MayPlay { get; set; }

    /// <summary>«Suona MIDI…»: the window lights it red while the bar's music plays, as «Canti» and the others.</summary>
    public Button OpenButton => _open;

    public SongBar(OrganSession session)
    {
        _session = session;
        _open = Look.Classic(SongBarLogic.OpenText, clicked: () => _ = OpenFileAsync());
        // Small (6 Dec 2026, user: «riduci la dimensione di suona midi e le altre icone per far stare tutto in una riga»)
        _open.FontSize = 12;
        _open.Height = 30;
        _open.MinHeight = 0;
        _open.Padding = new Thickness(8, 0);
        _play = IconButton(PlayShape, () =>
        {
            _ = PlayAsync();
        });
        _stop = IconButton(SquareShape, () => { SongBarLogic.Stop(_session); Show(force: true); });
        ToolTip.SetTip(_open, SongBarLogic.OpenTip);
        ToolTip.SetTip(_play, SongBarLogic.PlayTip);
        ToolTip.SetTip(_stop, SongBarLogic.StopTip);
        ToolTip.SetTip(_speed, SongBarLogic.SpeedTip);
        var slower = Look.Classic("−", clicked: () => StepSpeed(-SongBarLogic.SpeedStep));
        var faster = Look.Classic("+", clicked: () => StepSpeed(SongBarLogic.SpeedStep));
        foreach (var b in new[] { slower, faster }) { b.Width = 26; b.Height = 30; b.MinHeight = 0; b.Padding = new Thickness(0); b.FontSize = 14; }
        ToolTip.SetTip(slower, OrganistStand.SlowerTip);
        ToolTip.SetTip(faster, OrganistStand.FasterTip);
        _speedValue.Cursor = new Cursor(StandardCursorType.Hand);
        _speedValue.PointerReleased += (_, _) => StepSpeed(1 - _factor);   // a touch on the number: back to 100%
        _speed.PointerWheelChanged += (_, e) => { StepSpeed(Math.Sign(e.Delta.Y) * SongBarLogic.SpeedStep); e.Handled = true; };
        _speed.Children.Add(slower);
        _speed.Children.Add(_speedValue);
        _speed.Children.Add(faster);
        ShowSpeed();
        _position.ValueChanged += (_, e) => { if (!_updating) SongBarLogic.Seek(_session, e.NewValue); };

        // As the WPF bar (19 Nov 2026): left aligned, 8 apart, inside the registration bar's frame
        var row = new StackPanel { Orientation = Orientation.Horizontal, Children = { _open, _play, _stop, _position, _time, _speedLabel, _speed, _name } };
        foreach (var item in row.Children) item.Margin = new Thickness(0, 0, 5, 0);
        Content = new Border { Padding = new Thickness(0, 0, 4, 0), Child = row, VerticalAlignment = VerticalAlignment.Center };

        // Raised from the thread that plays the file: only posted to the screen's thread
        _onState = () => Dispatcher.UIThread.Post(() => Show(force: true));
        _timer.Tick += (_, _) => Show(force: false);
        AttachedToVisualTree += (_, _) => { _session.SongStateChanged += _onState; _timer.Start(); Show(force: true); };
        DetachedFromVisualTree += (_, _) => { _session.SongStateChanged -= _onState; _timer.Stop(); };
        _time.Width = TimeWidth();
        Show(force: true);
    }

    /// <summary>
    /// The time's width measured on the longest it can say, «00:00 / 00:00» (7 Dec 2026, user: a fixed 78 let «Velocità»
    /// write over «0:23 / 1:30»), with a little air so it never touches the label beside it.
    /// </summary>
    private double TimeWidth()
    {
        var probe = new TextBlock { FontFamily = _time.FontFamily, FontSize = _time.FontSize, Text = "00:00 / 00:00" };
        probe.Measure(Size.Infinity);
        return Math.Ceiling(probe.DesiredSize.Width) + 8;
    }

    private double Speed => _factor;

    private void StepSpeed(double delta)
    {
        _factor = SongBarLogic.Stepped(_factor, delta);
        ShowSpeed();
        SongBarLogic.SetSpeed(_session, _factor);
    }

    private void ShowSpeed() => _speedValue.Text = SongBarLogic.SpeedText(_factor);

    private Window? Owner => TopLevel.GetTopLevel(this) as Window;

    /// <summary>▶: pauses or resumes the bar's own piece freely; anything that would start other music asks <see cref="MayPlay"/> first.</summary>
    private async Task PlayAsync()
    {
        bool ownPiece = _session.Song != null && !_session.StandHasPiece;
        if (!ownPiece && MayPlay != null && !await MayPlay()) return;
        if (!SongBarLogic.PlayOrPause(_session, Speed)) { await OpenFileAsync(asked: true); return; }
        Show(force: true);
    }

    private async Task OpenFileAsync(bool asked = false)
    {
        if (!asked && MayPlay != null && !await MayPlay()) return;
        // 15 Nov 2026, user: the system's dialog scrolled like a tablet can drag a folder into another; a touch picker that only reads
        var s = _session.Settings;
        string? file = await TouchFilePicker.Ask(Owner, SongBarLogic.PickTitle, SongBarLogic.Root(s), SongFolders.StartFor(s, null), SongBarLogic.Kinds, s);
        if (file == null) return;
        s.MidiFolder = System.IO.Path.GetDirectoryName(file);
        s.Save();
        await PlayFileAsync(file);
    }

    /// <summary>Loads a MIDI file (or a canto) and starts it; the organ piece notice first, when its stops were never memorised.</summary>
    public async Task PlayFileAsync(string path)
    {
        try
        {
            // Read and laid out off the screen's thread, «Sto leggendo il brano…» when it lasts (a file on the server)
            SongBarLogic.PieceRead? read = null;
            await TouchChoice.WhileBusy(Owner, WaitTexts.ReadingPiece, _ => read = SongBarLogic.Read(path), () => System.IO.Path.GetFileNameWithoutExtension(path));
            var (loaded, hymn, notice) = SongBarLogic.Load(_session, path, Speed, read);
            if (!loaded) return;   // a piece of the Liturgia/Canti is on: it has priority
            if (notice is { } n) await TouchChoice.Tell(Owner, n.Title, n.Text);
            SongBarLogic.Start(_session, hymn);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or FormatException)
        {
            AudioLoadLog.AppendError("file MIDI non letto", ex);
            await TouchChoice.Tell(Owner, SongBarLogic.NotRead, ex.Message);
        }
        Show(force: true);
    }

    /// <summary>The slider and the time follow the player; the text is rewritten only when the second changes.</summary>
    private void Show(bool force)
    {
        var state = SongBarLogic.Read(_session);
        if (state.Locked != _locked || force)
        {
            _locked = state.Locked;
            foreach (var control in new Control[] { _open, _play, _stop, _position, _speed })
            {
                control.IsEnabled = !state.Locked;
                if (state.Locked) ToolTip.SetTip(control, state.Why);
            }
            if (!state.Locked)
            {
                ToolTip.SetTip(_open, SongBarLogic.OpenTip);
                ToolTip.SetTip(_play, SongBarLogic.PlayTip);
                ToolTip.SetTip(_stop, SongBarLogic.StopTip);
                ToolTip.SetTip(_speed, SongBarLogic.SpeedTip);
                ToolTip.SetTip(_position, null);
            }
        }
        if (_name.Text != state.Name) _name.Text = state.Name;
        if (state.Playing != _shownPlaying || force)
        {
            _shownPlaying = state.Playing;
            _play.Content = Icon(state.Playing ? PauseShape : PlayShape);
        }
        if (state.Fraction is not { } fraction)
        {
            if (force) _time.Text = state.Time;
            return;
        }
        if (!force && state.Second == _shownSecond && !state.Playing) return;
        _updating = true;
        _position.Value = fraction;
        _updating = false;
        if (state.Second != _shownSecond || force)
        {
            _shownSecond = state.Second;
            _time.Text = state.Time;
        }
    }

    private static Control Icon(string data) => new global::Avalonia.Controls.Shapes.Path
    {
        Data = StreamGeometry.Parse(data), Fill = Look.Ink, Stretch = Stretch.Uniform, Height = 8, HorizontalAlignment = HorizontalAlignment.Center,
    };

    private static Button IconButton(string data, Action click)
    {
        var button = Look.Classic(Icon(data), clicked: click);
        button.Width = 30;
        button.Height = 30;
        button.MinHeight = 0;
        button.Padding = new Thickness(0);
        return button;
    }
}
