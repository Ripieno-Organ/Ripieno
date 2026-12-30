using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// The page shown while an organ loads, rebuilt on the WPF one (19 Nov 2026, MainWindow.xaml «2. Loading» and
/// MainWindow.LoadingSpecs): a blurred photo of an organ front picked at random, the «Ripieno» knob, the name, what is
/// being read, the bar, the time, the RAM, the files, every loading choice of the organ, «Annulla». Same pieces and sizes.
/// </summary>
internal sealed class LoadingPage
{
    private const int PhotoCount = 21;
    private static int _lastPhoto = -1;

    private readonly TextBlock _step = Look.Muted13(L.T("Lettura del file .organ…"));
    private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 1, Height = 10, MinHeight = 10, Foreground = Look.Brass, Background = Look.PanelHi, BorderThickness = new Thickness(0) };
    private readonly TextBlock _time = new() { FontFamily = Look.Mono, Foreground = Look.Ink, FontSize = 14, Margin = new Thickness(0, 10, 0, 0), TextAlignment = TextAlignment.Center };
    private readonly TextBlock _count = Figures(), _ram = Figures();
    private readonly TextBlock _note = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Look.Ink, FontSize = 14, Margin = new Thickness(0, 0, 0, 18) };
    private readonly TextBlock _about = new() { IsVisible = false, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = Look.Ink, FontSize = 15, Margin = new Thickness(0, 0, 0, 14) };
    private readonly Grid _specs =new() { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
    private readonly Controls.RamBar _ramBar = new() { Margin = new Thickness(0, 14, 0, 0) };
    private readonly TextBlock _title = Look.Muted13(L.T("Caricamento"));
    private readonly Border _specsFrame;
    private bool _cancelled;
    private readonly Stopwatch _clock = new();
    /// <summary>Time already passed when a picture of the page is taken (the videos).</summary>
    internal TimeSpan Already { get; set; }
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly PlayerSettings? _settings;
    private readonly string? _path;
    private bool _specsWithMicrophones;
    private long _promised;
    private int _channels;
    private LoadProgress? _last;
    private long _shownKey = -1;

    public Control View { get; }

    /// <param name="settings">With <paramref name="path"/>: the organ's loading choices are listed under the bar.</param>
    public LoadingPage(string organName, Action cancel, PlayerSettings? settings = null, string? path = null)
    {
        _settings = settings;
        _path = path;
        _title.HorizontalAlignment = HorizontalAlignment.Center;
        var name = new TextBlock { Text = organName, FontFamily = Look.Display, FontSize = 40, Foreground = Look.Ink, Margin = new Thickness(0, 4, 0, 6), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        _step.Margin = new Thickness(0, 0, 0, 18);
        _step.TextAlignment = TextAlignment.Center;
        _step.TextTrimming = TextTrimming.CharacterEllipsis;
        var figures = new DockPanel { Margin = new Thickness(0, 8, 0, 18) };
        DockPanel.SetDock(_ram, Dock.Right);
        figures.Children.Add(_ram);
        figures.Children.Add(_count);
        var specs = _specsFrame = new Border { Background = Look.Brush("#99000000"), CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 10, 14, 6), Margin = new Thickness(0, 0, 0, 22), Child = _specs };
        var cancelButton = Look.Classic(L.T("Annulla"), clicked: cancel);
        cancelButton.HorizontalAlignment = HorizontalAlignment.Center;
        var column = new StackPanel
        {
            Width = 640, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new KnobView { Width = 220, Height = 220, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18) },
                _title, name, _step, _bar, _time, _ramBar, figures, _about, _note, specs, cancelButton,
            },
        };
        var page = new Grid { Background = Look.GroundDeep, ClipToBounds = true };
        page.Classes.Add(PageHost.Unscaled);
        if (Photo() is { } photo)
            page.Children.Add(new Image { Source = photo, Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        page.Children.Add(new Rectangle { Fill = Look.Brush("#80000000") });
        page.Children.Add(column);
        View = page;
        _timer.Tick += (_, _) => ShowTime();
        ShowSpecs();
        if (settings != null && path != null) _ = ShowPromisedAsync(settings, path);
    }

    /// <summary>
    /// The «Cache» row says what the settings page and the card promised for these choices, once known (counted off the
    /// UI thread): one number, not a second progress beside the RAM bar.
    /// </summary>
    private async Task ShowPromisedAsync(PlayerSettings settings, string path)
    {
        var load = settings.LoadFor(path).Copy();
        try
        {
            _promised = (await Task.Run(() => Ripieno.Player.LoadChoices.Promised(path, load))).Bytes;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            AudioLoadLog.AppendError("memoria promessa al caricamento", ex);
            return;
        }
        if (!_cancelled) ShowSpecs();
    }

    /// <summary>
    /// The same page while «Carica nuovo organo» makes an organ's cache, as the WPF program reuses its loading page
    /// (MainWindow.Import.cs): title «Importazione», no loading choices and no RAM bar, the note that the original files
    /// are still the user's. Once «Annulla» is touched its own line stays on screen.
    /// </summary>
    public static LoadingPage ForImport(string organName, Action cancel)
    {
        LoadingPage? page = null;
        page = new LoadingPage(organName, () =>
        {
            page!._cancelled = true;
            page._step.Text = L.T("Annullo l'importazione…");
            cancel();
        });
        page._title.Text = OrganImportFlow.ImportTitle;
        page._step.Text = OrganImportFlow.Opening;
        page._specsFrame.IsVisible = false;
        page._ramBar.IsVisible = false;
        page.Note(OrganImportFlow.OriginalsNote);
        return page;
    }

    /// <summary>A report from the importer: what is being read, the bar, the files (WPF ImportAsync's progress).</summary>
    public void Show(Ripieno.Player.Engine.Loading.Import.ImportProgress p)
    {
        if (_cancelled) return;
        _step.Text = p.Step;
        _bar.Value = p.Fraction;
        _count.Text = p.Detail;
        // What is being done and why, above the originals note; a phase without its own words keeps the last ones
        if (p.About != null)
        {
            _about.Text = p.About;
            _about.IsVisible = p.About.Length > 0;
        }
        ShowTime();
    }

    private static TextBlock Figures() => new() { FontFamily = Look.Mono, Foreground = Look.Muted, FontSize = 13 };

    /// <summary>A photo of an organ front, a different one from the last (the files are already blurred; credits in LoadingPhotos/CREDITS.md).</summary>
    private static Bitmap? Photo()
    {
        int pick = _lastPhoto < 0 ? Random.Shared.Next(PhotoCount) : Random.Shared.Next(PhotoCount - 1);
        if (_lastPhoto >= 0 && pick >= _lastPhoto) pick++;
        _lastPhoto = pick;
        try
        {
            using var stream = AssetLoader.Open(new Uri($"avares://Ripieno/LoadingPhotos/organo{pick + 1:00}.jpg"));
            return new Bitmap(stream);
        }
        catch (Exception ex) when (ex is IOException or FileNotFoundException or ArgumentException)
        {
            AudioLoadLog.AppendError("foto del caricamento", ex);
            return null;
        }
    }

    /// <summary>A line said under the figures (WPF LoadingNote): the RAM short and the tails compressed, the originals still needed.</summary>
    public void Note(string? text)
    {
        _note.Text = text ?? "";
        _note.IsVisible = !string.IsNullOrEmpty(text);
    }

    /// <summary>Every loading choice, one row each (the shared LoadingSpecs); written again once the microphones are known.</summary>
    private void ShowSpecs()
    {
        _specs.Children.Clear();
        _specs.RowDefinitions.Clear();
        if (_settings == null || _path == null) return;
        _specsWithMicrophones = !LoadingSpecs.MicrophonesPending(_settings, _path);
        foreach (var (label, value) in LoadingSpecs.Rows(_settings, _path, _promised, _channels))
        {
            int row = _specs.RowDefinitions.Count;
            _specs.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var name = Look.Muted13(label);
            name.Margin = new Thickness(0, 0, 14, 4);
            var text = new TextBlock { Text = value, FontSize = 13, Foreground = Look.Ink, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            Grid.SetRow(name, row);
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            _specs.Children.Add(name);
            _specs.Children.Add(text);
            // the disk row gets the speed of the load while it reads (ShowTime)
            if (label == LoadingSpecs.DiskLabel) (_disk, _diskText) = (value, text);
        }
        ShowSpeed();
    }

    private string _disk = "";
    private TextBlock? _diskText;

    private void ShowSpeed()
    {
        if (_diskText != null) _diskText.Text = LoadingSpecs.DiskWithSpeed(_disk, _last, _clock.Elapsed, _diskText.Text ?? "");
    }

    /// <summary>The channels the card plays with, once the audio is open: the «Casse» row says stereo or surround.</summary>
    public void Speakers(int channels)
    {
        _channels = channels;
        if (!_cancelled) ShowSpecs();
    }

    public void Start()
    {
        _clock.Restart();
        _timer.Start();
        ShowTime();
    }

    public void Stop()
    {
        _clock.Stop();
        _timer.Stop();
    }

    /// <summary>A report from the loader: the bar follows the bytes read; once all are read the sound is being prepared.</summary>
    public void Show(LoadProgress p)
    {
        _last = p;
        _bar.Value = p.Fraction;
        _step.Text = LoadProgressText.Step(p);
        _count.Text = LoadProgressText.Count(p);
        _ram.Text = LoadProgressText.Ram(p);
        _ramBar.Show(Ripieno.Player.Views.RamFigures.WhileLoading(p));
        if (!_specsWithMicrophones && _settings != null && _path != null && !LoadingSpecs.MicrophonesPending(_settings, _path)) ShowSpecs();
        ShowTime();
    }

    /// <summary>Written again only when a second passes or the estimate changes.</summary>
    private void ShowTime()
    {
        var elapsed = _clock.Elapsed + Already;
        long key = LoadProgressText.TimeKey(elapsed, _last);
        if (key == _shownKey) return;
        _shownKey = key;
        _time.Text = LoadProgressText.Time(elapsed, _last);
        ShowSpeed();
    }

    /// <summary>The «Ripieno» knob of the WPF loading page, drawn by the shared RipienoKnob.</summary>
    private sealed class KnobView : Control
    {
        public override void Render(DrawingContext context)
        {
            double radius = Math.Min(Bounds.Width, Bounds.Height) / 2;
            if (radius < 4) return;
            Ripieno.Player.Controls.RipienoKnob.Draw(context, new Point(Bounds.Width / 2, Bounds.Height / 2), radius, PageHost.PixelsPerUnit(this));
        }
    }
}
