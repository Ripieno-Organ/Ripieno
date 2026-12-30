using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Ripieno.Player;
using Ripieno.Player.Controls;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// The pictures of the library cards, as the WPF program kept them (21 Nov 2026, user: why has Serina no preview?):
///  1. a card with no picture is drawn off screen from the organ's own console (.organ and pictures only, no sample loaded),
///     one card at a time, once per run;
///  2. what is played is kept as the card's "last use" picture, and the organ's own graphics apart as the "original"
///     (drawn off screen when a theme is on); which one the card shows is <see cref="OrganPictureFiles.ShowLastUse"/>.
/// Files and names are <see cref="OrganPictureFiles"/>, the same as the WPF program's.
/// </summary>
public sealed partial class MainWindow
{
    private const int PictureWidth = 640;
    /// <summary>The picture's place in a library card (<see cref="CardView"/>): pictures drawn here take this shape, so the card shows them whole.</summary>
    private const double CardPictureWidth = 300, CardPictureHeight = 130;
    /// <summary>
    /// Where pictures are drawn off screen: a layer of the main window with no size and its children clipped, so nothing shows
    /// (13 Dec 2026, user: a small window appeared while a card picture was drawn).
    /// </summary>
    private readonly Canvas _offscreen = new() { Width = 0, Height = 0, ClipToBounds = true, IsHitTestVisible = false,
        HorizontalAlignment = global::Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = global::Avalonia.Layout.VerticalAlignment.Top };
    private readonly HashSet<string> _picturesTried = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _picturesToDraw = new();
    private bool _drawingPicture;
    private OrganSession? _cardSession;

    /// <summary>Queues every card shown without a picture; they are drawn one after the other.</summary>
    private void DrawMissingCardPictures()
    {
        // a composition is looked at every time: its picture follows the look set in its settings (drawn again when changed)
        foreach (var card in _all.Where(c => File.Exists(c.Path) && (IsComposition(c.Path) && !_picturesToDraw.Contains(c.Path)
                     || !OrganPictureFiles.ForCard(c.Path).Any(File.Exists) && _picturesTried.Add(c.Path))))
            _picturesToDraw.Enqueue(card.Path);
        if (!_drawingPicture && _picturesToDraw.Count > 0) _ = DrawNextCardPictureAsync();
    }

    private async Task DrawNextCardPictureAsync()
    {
        _drawingPicture = true;
        bool any = false;
        try
        {
            while (_picturesToDraw.TryDequeue(out string? path))
                any |= await DrawCardPictureAsync(path);
        }
        finally { _drawingPicture = false; }
        if (any && _host.Child == _home) ShowCards();   // the cards show the new pictures
    }

    private const long SpareForPictures = 1L << 30;
    private bool _pictureRoomSaid;

    /// <summary>Draws the organ's own main console into its card picture; false when there is nothing to draw.</summary>
    private async Task<bool> DrawCardPictureAsync(string cardPath)
    {
        try
        {
            // A picture needs the organ unpacked in the work folder: never down to the last bytes of its disk (28 Dec 2026, clean
            // Ubuntu on a small partition: thirty cards filled it to 0 bytes); the card stays without its picture
            if (Ripieno.Core.Io.Disk.FreeBytes(OrganSession.WorkFolder) is { } free && free < SpareForPictures)
            {
                if (!_pictureRoomSaid) AudioLoadLog.AppendNote("foto degli organi non disegnate", $"sul disco {Ripieno.Core.Io.Disk.NameOf(OrganSession.WorkFolder)} restano {free / 1e6:0} MB");
                _pictureRoomSaid = true;
                return false;
            }
            string original = OrganPictureFiles.PathFor(cardPath, original: true);
            // A composition has no console of its own: its card shows the themed console with its look (30 Nov 2026, user:
            // «una volta creata la composizione nella home non ha anteprima»), drawn from the silent organ
            if (IsComposition(cardPath))
            {
                string unpacked = await Task.Run(() => OrganSession.OrganFileOf(cardPath));
                var odf = await Task.Run(() => new Ripieno.Core.Parsing.Go.OdfReader().Read(unpacked));
                return await Dispatcher.UIThread.InvokeAsync(async () =>
                {
                    var drawing = OrganSession.Drawing(odf, _settings);
                    // the look it is drawn with, kept beside the picture: the same look = nothing to draw
                    string stamp = System.Text.Json.JsonSerializer.Serialize(_settings.ViewFor(unpacked)) + File.GetLastWriteTimeUtc(cardPath).Ticks + "|card-shape";
                    string stampFile = original + ".aspetto";
                    if (File.Exists(original) && File.Exists(stampFile) && File.ReadAllText(stampFile) == stamp) return false;
                    if (!await SaveThemedAsync(drawing, unpacked, original)) return false;
                    // both pictures the same: the card shows the look set, whichever picture the home is told to show
                    File.Copy(original, OrganPictureFiles.PathFor(cardPath), overwrite: true);
                    File.WriteAllText(stampFile, stamp);
                    return true;
                }, DispatcherPriority.Background);
            }
            if (File.Exists(original)) return false;
            string organ = await Task.Run(() => OrganSession.OrganFileOf(cardPath));
            _cardSession ??= _session ?? new OrganSession();
            var session = _cardSession;
            return await Dispatcher.UIThread.InvokeAsync(async () =>
            {
                var view = new GoPanelView(session, 0, organ);
                if (view.Scene is not { } scene) return false;
                if (view.HasConsole(organ)) return await SaveOffscreenAsync(view, scene.Width, scene.Height, original);
                // no console of its own (a Fourier package made from a composition, 22 Dec 2026, user: «una cosa che non ha
                // nulla»): the themed console it opens with, as a composition's card
                var odf = await Task.Run(() => new Ripieno.Core.Parsing.Go.OdfReader().Read(organ));
                return await SaveThemedAsync(OrganSession.Drawing(odf, _settings), organ, original);
            }, DispatcherPriority.Background);
        }
        catch (Exception ex)   // any failure is logged: a card left without picture must say why
        {
            AudioLoadLog.AppendError("foto dell'organo non disegnata " + cardPath, ex);
            return false;   // an incomplete or unreadable package keeps the plain card
        }
    }

    /// <summary>The themed console <paramref name="organ"/> opens with, drawn in the card's own shape (300 x 130): the card shows it whole, nothing cut.</summary>
    private Task<bool> SaveThemedAsync(OrganSession drawing, string organ, string file)
    {
        var look = Ripieno.Player.Views.ConsoleLook.Of(_settings.ViewFor(organ), Ripieno.Player.Themes.ConsoleTheme.All());
        var console = new ThemedConsole(drawing, look.Drawn, look.Orientation) { ShowKeyboards = look.ShowKeyboards, KeyLook = look.Keys, Pedals = look.Pedals };
        return SaveOffscreenAsync(console, 1600, 1600 * CardPictureHeight / CardPictureWidth, file);
    }

    private static bool IsComposition(string path) => Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(path);

    /// <summary>
    /// Keeps the organ as it is played for its card (WPF CaptureScreenshot): the console on screen as the "last use" picture;
    /// the organ's own graphics as the "original" (the same shot when the console is the organ's own, else drawn off screen once).
    /// </summary>
    private async Task CaptureCardPicturesAsync(OrganSession session, Control played)
    {
        if (session.Loaded?.OrganPath is not { } opened) return;
        string card = OrganSession.PackageOf(opened) ?? opened;
        try
        {
            await Task.Delay(1500);   // the console draws its pictures after its first frame
            if (_console != played || played.Bounds.Width < 50 || played.Bounds.Height < 50) return;
            SaveShot(played, OrganPictureFiles.PathFor(card));
            // a composition has no console of its own: its themed console is its «original» picture too (30 Nov 2026: the
            // empty panel of its .organ, only the swell pedals, was drawn instead); so has any organ with none of its own
            if (played is GoPanelView || Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(card) || !_hasOwn) SaveShot(played, OrganPictureFiles.PathFor(card, original: true));
            else if (!File.Exists(OrganPictureFiles.PathFor(card, original: true)) && session.Organ is { } organ && GoPanelView.CanDraw(organ))
            {
                var own = new GoPanelView(session);
                if (own.Scene is { } scene) await SaveOffscreenAsync(own, scene.Width, scene.Height, OrganPictureFiles.PathFor(card, original: true));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            AudioLoadLog.AppendError("foto dell'organo non salvata", ex);
        }
    }

    /// <summary>A control on screen as a PNG of <see cref="PictureWidth"/> pixels, written whole or not at all.</summary>
    private static void SaveShot(Control view, string file)
    {
        double ratio = view.Bounds.Height / view.Bounds.Width;
        using var picture = new RenderTargetBitmap(new PixelSize(PictureWidth, Math.Max(1, (int)Math.Round(PictureWidth * ratio))));
        Controls.WindowFrameGrabber.Draw(view, picture, new VisualBrush());
        WritePng(picture, file);
    }

    private static void WritePng(RenderTargetBitmap picture, string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp = file + ".tmp";
        picture.Save(temp);
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>
    /// Draws a view that is not on screen at its own size in the hidden layer of the main window (no window of its own: one
    /// flashed on the desktop). The picture takes the card's shape, the view whole in the middle: a picture of another shape
    /// was cut by the card and looked enlarged (13 Dec 2026).
    /// </summary>
    private async Task<bool> SaveOffscreenAsync(Control view, double width, double height, string file)
    {
        if (width < 50 || height < 50) return false;
        var frame = new Border { Width = width, Height = height, Background = Look.Ground, Child = view };
        _offscreen.Children.Add(frame);
        try
        {
            await Task.Delay(900);   // pictures are drawn after the first frame
            using var picture = new RenderTargetBitmap(new PixelSize(PictureWidth, (int)Math.Round(PictureWidth * CardPictureHeight / CardPictureWidth)));
            Controls.WindowFrameGrabber.Draw(frame, picture, new VisualBrush());
            WritePng(picture, file);
            return true;
        }
        finally { _offscreen.Children.Remove(frame); }
    }
}
