using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Services;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// «Crea composizione» (28 Nov 2026, user's idea): an organ made of stops of the organs already in the library, from their
/// caches, with nothing copied. Step 1: an organ is chosen on the left, its stops touched in the middle go to the new
/// console on the right (a pedal stop only to the pedal, a manual stop to the keyboard chosen), then another organ and so on.
/// Step 2, after the stops are measured: the pitch of A (one of the sources'), the keys a stop lacks (silent or the nearest
/// pipes transposed), couplers, tremulants, swell boxes and reverb. Step 3: the console's look, the «Aspetto» tab itself.
/// The working .organ and so the key of the organ's settings: <see cref="CompositionBuilder.OrganPathOf"/>.
/// </summary>
internal sealed class CompositionPage
{
    private readonly OrganSession _session;
    private readonly Action<string?> _done;
    private readonly IReadOnlyList<(string Cache, string Name)> _caches;
    private readonly Border _frame = new();
    private OrganComposition _c = new() { Name = "" };   // 30 Nov 2026, user: the name is mandatory, never a made-up one
    private string? _editing;   // the composition file opened again («Modifica composizione…»), saved over; null = a new one
    private readonly Dictionary<string, SourceOrgan> _opened = new(StringComparer.OrdinalIgnoreCase);

    private SourceOrgan? _shown;
    private string? _shownCache;
    /// <summary>The division shown in column 3 and receiving the stops touched (0 = the pedal); the last keyboard chosen.</summary>
    private int _target = 1, _lastManual = 1;
    private int _manuals = 2;
    private int _manualKeys = 58, _pedalKeys = 30;

    public Control View => _frame;

    /// <summary>For the pictures of the pages (--scatti): the page on a composition already made, at step 1 with a source shown, or at step 2.</summary>
    /// <param name="shown">The organ shown at step 1, an index of the composition's sources.</param>
    /// <param name="target">The division shown at step 1 (0 = the pedal).</param>
    internal static CompositionPage ForShots(OrganSession session, IReadOnlyList<(string Cache, string Name)> caches, OrganComposition c, BuiltOrgan? built, bool finish, bool look = false, int shown = 0, int target = 1)
    {
        var page = new CompositionPage(session, caches, _ => { }) { _c = c, _built = built };
        page._manuals = Math.Max(1, c.Divisions.Count - 1);
        page._ids = c.Sources.Count;
        if (c.Sources.Count > 0)
        {
            page._shownCache = c.Sources[shown].Cache;
            page._shown = page.OpenSource(c.Sources[shown].Cache, c.Sources[shown].OrganName);
            page.Show(target);
        }
        if (look) page.ShowLook(); else if (finish) page.ShowFinish(); else page.ShowStops();
        return page;
    }

    /// <param name="caches">The caches of the library that can give stops (samples caches, not Fourier ones).</param>
    /// <param name="done">Back to the home page with the composition made (its file), or null when given up.</param>
    public CompositionPage(OrganSession session, IReadOnlyList<(string Cache, string Name)> caches, Action<string?> done, string? existing = null)
    {
        _session = session;
        _caches = caches;
        _done = done;
        if (existing != null)
        {
            // Opened again: everything as it was left, the measures kept (only stops added are measured)
            _editing = existing;
            _c = OrganComposition.Read(existing);
            // renamed now or later, the working organ keeps its folder and so its settings (OrganComposition.WorkName)
            _c.WorkName ??= _c.Name;
            // the reverb is the organ's own once it is made (its settings may have changed it since): shown and kept as it is
            if (session.Settings.OrganAudios.TryGetValue(OrganPath(existing), out var audio))
            {
                _c.Audio.ReverbOn = audio.ReverbOn;
                _c.Audio.ReverbRoom = audio.ReverbRoom;
                _c.Audio.ReverbWetDb = audio.ReverbWetDb;
            }
            _manuals = Math.Max(1, _c.Divisions.Count(d => !d.Pedal));
            if (_c.Divisions.FirstOrDefault(d => d.Pedal) is { } pedal) _pedalKeys = pedal.Keys;
            if (_c.Divisions.FirstOrDefault(d => !d.Pedal) is { } manual) _manualKeys = manual.Keys;
            _ids = _c.LastSource;
            if (_c.Sources.Count > 0)
            {
                _shownCache = _c.Sources[0].Cache;
                try { _shown = OpenSource(_c.Sources[0].Cache, _c.Sources[0].OrganName); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) { _shown = null; _shownCache = null; }
            }
        }
        ShowStops();
    }

    private static readonly string[] ManualNames = ["Grand'Organo", "Positivo", "Recitativo", "Solo"];

    /// <summary>The working .organ of the composition at <paramref name="compositionPath"/>, the key of its settings.</summary>
    private string OrganPath(string compositionPath) => CompositionBuilder.OrganPathOf(compositionPath, _c, OrganSession.WorkFolder);

    private void MakeDivisions()
    {
        var old = _c.Divisions.ToList();
        _c.Divisions.Clear();
        _c.Divisions.Add(new CompositionDivision { Name = L.T("Pedale"), Pedal = true, Keys = _pedalKeys });
        for (int m = 1; m <= _manuals; m++)
            _c.Divisions.Add(new CompositionDivision { Name = L.T(ManualNames[m - 1]), Keys = _manualKeys,
                Tremulant = m < old.Count && old[m].Tremulant, SwellBox = m < old.Count && old[m].SwellBox });
        if (old.Count > 0) _c.Divisions[0].SwellBox = old[0].SwellBox;
        // Stops of a keyboard taken away go to the last one left; its couplers go with it (they could no longer be seen
        // nor taken away on step 2), and a keyboard added gets the usual ones when the others have them
        foreach (var s in _c.Stops.Where(s => s.Division > _manuals)) s.Division = _manuals;
        _c.Couplers.RemoveAll(k => k.On > _manuals || k.From > _manuals);
        if (_c.Couplers.Count > 0)
            for (int from = Math.Max(1, old.Count); from <= _manuals; from++) AddDefaultCouplers(from);
        _target = Math.Clamp(_target, 0, _manuals);
        _lastManual = Math.Clamp(_lastManual, 1, _manuals);
    }

    // ------------------------------------------------------------------------------------------------ step 1: the stops

    private readonly StackPanel _organs = new() { Spacing = 6 };
    private readonly StackPanel _sourceStops = new() { Spacing = 4 };
    private readonly StackPanel _console = new() { Spacing = 4 };
    private readonly WrapPanel _targets = new();
    private readonly TextBlock _hint = Look.Text("", 13, Look.Muted);   // wrapped: the advice on similar organs is longer than the page
    private TextBox? _name;

    private void ShowStops()
    {
        if (_c.Divisions.Count == 0) MakeDivisions();
        // The page is built again (compass changed, back from step 2): its lasting panels leave the old one first
        foreach (Control kept in new Control[] { _organs, _sourceStops, _console, _targets, _hint })
            switch (kept.Parent)
            {
                case Panel p: p.Children.Remove(kept); break;
                case ContentControl cc: cc.Content = null; break;
                case Decorator d: d.Child = null; break;
            }
        _name = Look.ClassicTextBox(320, 38);
        _name.Text = _c.Name;
        _name.PlaceholderText = L.T("Scrivi il nome (obbligatorio)");
        var (named, box) = (_c, _name);   // (told late: by then the page may show another composition, ForShots)
        box.TextChanged += (_, _) => named.Name = box.Text ?? "";

        _organs.Children.Clear();
        foreach (var (cache, name) in _caches)
        {
            var chip = Look.Chip(name, () => _ = ShowSourceAsync(cache, name));
            chip.HorizontalAlignment = HorizontalAlignment.Stretch;
            chip.HorizontalContentAlignment = HorizontalAlignment.Left;
            chip.Margin = new Thickness(0);
            chip.Tag = cache;
            Look.ChipLit(chip, string.Equals(cache, _shownCache, StringComparison.OrdinalIgnoreCase));   // back from step 2: still the one shown
            _organs.Children.Add(chip);
        }
        if (_caches.Count == 0) _organs.Children.Add(Look.Text(L.T("Nessuna cache di organo nella libreria: carica prima qualche organo."), 14, Look.Muted));

        var compass = new WrapPanel();
        compass.Children.Add(Small(L.T("Tastiere")));
        foreach (int k in new[] { 56, 58, 61 }) compass.Children.Add(Toggle($"{k}", _manualKeys == k, () => { _manualKeys = k; MakeDivisions(); ShowStops(); }));
        compass.Children.Add(Small(L.T("Pedaliera")));
        foreach (int k in new[] { 27, 30, 32 }) compass.Children.Add(Toggle($"{k}", _pedalKeys == k, () => { _pedalKeys = k; MakeDivisions(); ShowStops(); }));
        compass.Children.Add(Small(L.T("Manuali")));
        foreach (int n in new[] { 1, 2, 3, 4 }) compass.Children.Add(Toggle($"{n}", _manuals == n, () => { _manuals = n; MakeDivisions(); ShowStops(); }));

        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { Small(L.T("Nome")), Controls.TouchKeyboard.With(_name) } };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(nameRow, Dock.Left);
        top.Children.Add(nameRow);
        compass.Margin = new Thickness(24, 0, 0, 0);
        top.Children.Add(compass);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("260,*,*") };
        grid.Children.Add(Column(L.T("1. Scegli un organo"), _organs, 0));
        grid.Children.Add(Column(L.T("2. Tocca i suoi registri"), _sourceStops, 1));
        var right = new DockPanel();
        var targetsBox = new StackPanel { Children = { Look.Muted13(L.T("Si vede e riceve i registri:")), _targets } };
        DockPanel.SetDock(targetsBox, Dock.Top);
        right.Children.Add(targetsBox);
        right.Children.Add(new ScrollViewer { Content = _console, VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
        grid.Children.Add(Column(L.T("3. La nuova console"), right, 2, scroll: false));

        var body = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        body.Children.Add(top);
        DockPanel.SetDock(_hint, Dock.Bottom);
        body.Children.Add(_hint);
        body.Children.Add(grid);
        var next = Look.Button(L.T("Avanti ›"), primary: true, clicked: () => _ = MeasureAsync());
        var cancel = Look.Button(L.T("Annulla"), clicked: () => _done(null));
        _frame.Child = Look.Page(L.T("Crea composizione"), body, cancel, next);
        DrawConsole();
        if (_shown != null && _shownCache != null) DrawSource(_shownCache);
        else
        {
            _sourceStops.Children.Clear();
            _sourceStops.Children.Add(Look.Text(L.T("Scegli a sinistra l'organo da cui prendere i registri. Nessuna cache viene copiata: la composizione suona dalle cache che hai già."), 14, Look.Muted));
        }
    }

    private static Control Column(string title, Control content, int column, bool scroll = true)
    {
        var head = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Look.Brass, Margin = new Thickness(0, 0, 0, 8) };
        var dock = new DockPanel { Margin = new Thickness(column == 0 ? 0 : 16, 0, 0, 0) };
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(scroll ? new ScrollViewer { Content = content, VerticalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Auto } : content);
        var frame = new Border { Child = dock, Background = Look.Panel, BorderBrush = Look.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Margin = new Thickness(column == 0 ? 0 : 8, 0, 0, 0) };
        Grid.SetColumn(frame, column);
        return frame;
    }

    private static TextBlock Small(string text)
    {
        var t = Look.Muted13(text);
        t.VerticalAlignment = VerticalAlignment.Center;
        t.Margin = new Thickness(8, 0, 6, 0);
        return t;
    }

    private static Button Toggle(string text, bool on, Action clicked)
    {
        var chip = Look.Chip(text, clicked);
        Look.ChipLit(chip, on);
        chip.Margin = new Thickness(0, 0, 6, 6);
        return chip;
    }

    private async Task ShowSourceAsync(string cache, string name)
    {
        foreach (var chip in _organs.Children.OfType<Button>()) Look.ChipLit(chip, Equals(chip.Tag, cache));
        _sourceStops.Children.Clear();
        _sourceStops.Children.Add(Look.Text(L.F("Apro {0}…", name), 14, Look.Muted));
        try
        {
            var src = await Task.Run(() => OpenSource(cache, name));
            _shown = src;
            _shownCache = cache;
            DrawSource(cache);
        }
        catch (Exception ex)   // started from a touch with nobody waiting: any failure is said here, never lost
        {
            AudioLoadLog.AppendError("composizione: organo sorgente non aperto " + cache, ex);
            _sourceStops.Children.Clear();
            _sourceStops.Children.Add(Look.Text(L.T("Non riesco ad aprire questo organo: ") + ex.Message, 14, Look.Danger));
        }
    }

    /// <summary>The source of <paramref name="cache"/>, opened once; it gets its id in the composition when a stop of it is taken.</summary>
    private SourceOrgan OpenSource(string cache, string name)
    {
        lock (_opened)
            if (_opened.TryGetValue(cache, out var known)) return known;
        string id = _c.Sources.FirstOrDefault(s => string.Equals(s.Cache, cache, StringComparison.OrdinalIgnoreCase))?.Id ?? NextId();
        var src = SourceOrgan.Open(id, cache, OrganSession.WorkFolder);
        lock (_opened) _opened[cache] = src;
        return src;
    }

    private int _ids;
    private string NextId() => "F" + Interlocked.Increment(ref _ids).ToString("00", System.Globalization.CultureInfo.InvariantCulture);

    private void DrawSource(string cache)
    {
        var src = _shown!;
        _sourceStops.Children.Clear();
        string organName = _caches.FirstOrDefault(c => string.Equals(c.Cache, cache, StringComparison.OrdinalIgnoreCase)).Name ?? Path.GetFileNameWithoutExtension(cache);
        // Only registers of the console's keyboards (OrganRegisters): no noises, effects or helper manuals
        var registers = Ripieno.Core.Models.Go.OrganRegisters.Of(src.Odf).Where(r => src.Ranks.LinksOf(src.Odf.Manuals[r.Manual].Stops[r.Stop]).Any()).ToList();
        bool Sounds((int Manual, int Stop) r) => src.HasSound(src.Odf.Manuals[r.Manual].Stops[r.Stop]);
        if (registers.Count > 0 && !registers.Any(r => Sounds((r.Manual, r.Stop))))
            _sourceStops.Children.Add(Look.Text(L.T("Di questo organo qui c'è solo la console, senza i suoni: i suoi registri non si possono usare. Importalo di nuovo con le sue registrazioni."), 14, Look.Danger));
        foreach (int m in registers.Select(r => r.Manual).Distinct())
        {
            var manual = src.Odf.Manuals[m];
            bool pedal = src.IsPedal(m);
            _sourceStops.Children.Add(new TextBlock { Text = (pedal ? "🦶 " : "🎹 ") + manual.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, Margin = new Thickness(0, 6, 0, 2) });
            var wrap = new WrapPanel();
            foreach (int s in registers.Where(r => r.Manual == m).Select(r => r.Stop))
            {
                var stop = manual.Stops[s];
                int mi = m, si = s;
                bool taken = _c.Stops.Any(x => x.Source == src.Id && x.SourceManual == mi && x.SourceStop == si);
                var chip = Toggle(stop.Name, taken, () => TakeStop(src, cache, organName, mi, si, pedal));
                // (one taken before stays to be touched, to take it off)
                chip.IsEnabled = taken || Sounds((m, s));
                wrap.Children.Add(chip);
            }
            _sourceStops.Children.Add(wrap);
        }
    }

    private void TakeStop(SourceOrgan src, string cache, string organName, int manual, int stop, bool pedal)
    {
        var existing = _c.Stops.FirstOrDefault(x => x.Source == src.Id && x.SourceManual == manual && x.SourceStop == stop);
        if (existing != null) _c.Stops.Remove(existing);
        else
        {
            if (_c.Source(src.Id) == null) _c.Sources.Add(new CompositionSource { Id = src.Id, Cache = cache, OrganName = organName });
            // A pedal stop only on the pedal; a manual stop on the keyboard chosen (never the pedal). The console column turns
            // to where it went (6 Dec 2026, user: «quando scegliamo registri di pedaliera si seleziona in automatico la pedaliera»)
            int division = pedal ? 0 : _target >= 1 ? _target : _lastManual;
            Show(division);
            _c.Stops.Add(new CompositionStop
            {
                Source = src.Id, SourceManual = manual, SourceStop = stop, SourceName = src.Odf.Manuals[manual].Stops[stop].Name,
                FromPedal = pedal, Division = division, Name = src.Odf.Manuals[manual].Stops[stop].Name,
            });
        }
        // A source with no stop left is no longer one
        _c.Sources.RemoveAll(s => _c.Stops.All(x => x.Source != s.Id));
        DrawSource(cache);
        DrawConsole();
    }

    /// <summary>The division column 3 shows and the keyboard stops go to (the pedal takes only pedal stops).</summary>
    private void Show(int division)
    {
        _target = division;
        if (division >= 1) _lastManual = division;
    }

    /// <summary>
    /// Column 3: one button per division with its count, from the top keyboard to the pedal, and only the stops of the one
    /// chosen (6 Dec 2026, user: «quando è selezionato solo uno si vede solo quello per non fare confusione»).
    /// </summary>
    private void DrawConsole()
    {
        _targets.Children.Clear();
        for (int d = _c.Divisions.Count - 1; d >= 0; d--)
        {
            int di = d, n = _c.Stops.Count(s => s.Division == d);
            _targets.Children.Add(Toggle($"{_c.Divisions[d].Name} ({n})", _target == d, () => { Show(di); DrawConsole(); }));
        }
        _console.Children.Clear();
        {
            int d = _target;
            var div = _c.Divisions[d];
            var stops = _c.Stops.Where(s => s.Division == d).ToList();
            _console.Children.Add(new TextBlock { Text = $"{div.Name} · {div.Keys} {L.T("tasti")}", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = Look.Ink, Margin = new Thickness(0, 8, 0, 2) });
            var wrap = new WrapPanel();
            foreach (var s in stops)
            {
                string from = _c.Source(s.Source)?.OrganName ?? "";
                var chip = Look.Chip(s.Name, () => Remove(s));
                ToolTip.SetTip(chip, L.F("Da {0}. Tocca per toglierlo.", from));
                chip.Margin = new Thickness(0, 0, 6, 6);
                wrap.Children.Add(chip);
            }
            if (stops.Count == 0) wrap.Children.Add(Look.Muted13(L.T("nessun registro")));
            _console.Children.Add(wrap);
        }
        int count = _c.Stops.Count;
        _hint.Text = count == 0 ? L.T("Nessun registro scelto.")
            : (count == 1 ? L.T("1 registro") : L.F("{0} registri", count)) + " "
              + (_c.Sources.Count == 1 ? L.T("da un organo.") : L.F("da {0} organi.", _c.Sources.Count)) + " "
              + L.T("Un registro della pedaliera va solo sulla pedaliera; quelli delle tastiere su qualunque tastiera.")
              + (_c.Sources.Count > 1 ? "\n" + SimilarOrgans : "");
        _hint.Margin = new Thickness(0, 8, 0, 0);
    }

    /// <summary>A stop on the console touched: taken away.</summary>
    private void Remove(CompositionStop s)
    {
        _c.Stops.Remove(s);
        _c.Sources.RemoveAll(x => _c.Stops.All(y => y.Source != x.Id));
        DrawConsole();
        if (_shownCache != null) DrawSource(_shownCache);
    }

    // ------------------------------------------------------------------------------------------- measuring, then step 2

    private BuiltOrgan? _built;

    private async Task MeasureAsync()
    {
        if (_c.Stops.Count == 0) { await TouchChoice.Tell(TopLevel.GetTopLevel(_frame) as Window, L.T("Crea composizione"), L.T("Scegli almeno un registro.")); return; }
        if (string.IsNullOrWhiteSpace(_c.Name))
        {
            await TouchChoice.Tell(TopLevel.GetTopLevel(_frame) as Window, L.T("Crea composizione"), L.T("Scrivi prima il nome della composizione."));
            _name?.Focus();
            return;
        }
        _c.Name = _c.Name.Trim();
        bool stop = false;
        using var cts = new CancellationTokenSource();
        var (measuring, report) = Measuring(() => { stop = true; cts.Cancel(); });
        _frame.Child = measuring;
        string probe = Path.Combine(Path.GetTempPath(), "ripieno-composizione-" + Guid.NewGuid().ToString("N") + OrganComposition.Extension);
        try
        {
            await Task.Run(() =>
            {
                var sources = _c.Sources.ToDictionary(s => s.Id, s => OpenSource(s.Cache, s.OrganName), StringComparer.OrdinalIgnoreCase);
                var mute = _c.Stops.Where(s => sources.TryGetValue(s.Source, out var src) && CompositionBuilder.Locate(src, s) is { } found && !src.HasSound(found)).ToList();
                if (mute.Count > 0)
                    throw new InvalidDataException(L.F("questi registri non hanno suoni su questo PC, toglili o importa di nuovo il loro organo: {0}.",
                        string.Join(", ", mute.Select(s => $"{s.Name} ({_c.Source(s.Source)?.OrganName})"))));
                _built = CompositionBuilder.Build(_c, sources);
                _drawing = null;
                _c.Write(probe);
                using var pack = WholeOrganPack.TryOpen(probe) ?? throw new InvalidDataException(L.T("Una delle cache non si apre."));
                CompositionMeasurer.Measure(_c, _built, sources, pack, new Progress<double>(f => Dispatcher.UIThread.Post(() => report(f))), cts.Token);
            }, cts.Token);
        }
        catch (OperationCanceledException) { ShowStops(); return; }
        catch (Exception ex)   // any failure back to the stops with its reason: never a bar left with an «Annulla» that does nothing
        {
            AudioLoadLog.AppendError("composizione: misura", ex);
            await TouchChoice.Tell(TopLevel.GetTopLevel(_frame) as Window, L.T("Crea composizione"), L.T("Non riesco a misurare i registri: ") + ex.Message);
            ShowStops();
            return;
        }
        finally { try { File.Delete(probe); } catch (IOException) { } }
        if (stop) { ShowStops(); return; }
        // The pitch of A: the one of the source with the most stops, until the user chooses
        var most = _c.Sources.OrderByDescending(s => _c.Stops.Count(x => x.Source == s.Id)).First();
        if (_c.SourceMeasures.TryGetValue(most.Id, out var m)) _c.PitchHz = Math.Round(m.PitchHz, 1);
        if (_c.Couplers.Count == 0) DefaultCouplers();
        ShowFinish();
    }

    /// <summary>The page shown while the stops are measured, and what moves its bar (0-1).</summary>
    internal static (Control View, Action<double> Report) Measuring(Action cancel)
    {
        var bar = new ProgressBar { Minimum = 0, Maximum = 1, Height = 10, Foreground = Look.Brass, Background = Look.PanelHi, Margin = new Thickness(0, 16, 0, 0) };
        var text = Look.Text(L.T("Misuro l'altezza e il livello di ogni canna dei registri scelti, una volta sola…"), 17);
        return (Look.Page(L.T("Crea composizione"), new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { text, bar } },
            Look.Button(L.T("Annulla"), clicked: cancel)), f => bar.Value = f);
    }

    private string CouplerName(int on, int from) => $"{L.T("Unione")} {Ripieno.Player.Engine.Layout.DivisionTitle.Roman(from)}-{(on == 0 ? L.T("Ped") : Ripieno.Player.Engine.Layout.DivisionTitle.Roman(on))}";

    private void DefaultCouplers()
    {
        for (int from = 1; from <= _manuals; from++) AddDefaultCouplers(from);
    }

    /// <summary>The usual couplers of keyboard <paramref name="from"/>: to the pedal, and to the first keyboard when it is another.</summary>
    private void AddDefaultCouplers(int from)
    {
        foreach (int on in from >= 2 ? new[] { 0, 1 } : [0])
            if (!_c.Couplers.Any(k => k.On == on && k.From == from))
                _c.Couplers.Add(new CompositionCoupler { Name = CouplerName(on, from), On = on, From = from });
    }

    /// <summary>
    /// Said when a composition takes from more than one organ (29 Nov 2026, user after NEOCLASSIC + Milano: «diciamo in fase di
    /// creazione composizioni che gli organi devono essere simili se no si sente troppa differenza»): levels and pitch are
    /// aligned, the room, the microphones and the voicing are not.
    /// </summary>
    private static string SimilarOrgans => L.T("Scegli organi simili: stessa epoca e stile, registrati in chiese simili. Ripieno allinea corista e volume, ma non la sala, i microfoni e il carattere delle canne: con organi molto diversi le tastiere suonano come due strumenti.");

    private void ShowFinish()
    {
        var page = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
        var left = new StackPanel { Spacing = 4 };
        var right = new StackPanel { Spacing = 4 };
        if (_c.Sources.Count > 1)
            left.Children.Add(new TextBlock { Text = SimilarOrgans, FontSize = 13, Foreground = Look.Brass, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) });

        // The pitch of A: every source's, measured; the user picks one and every stop is brought to it
        left.Children.Add(Head(L.T("Corista: a quale La allineo tutti i registri")));
        var pitches = new WrapPanel();
        var seen = new HashSet<double>();
        foreach (var s in _c.Sources)
        {
            if (!_c.SourceMeasures.TryGetValue(s.Id, out var m)) continue;
            double hz = Math.Round(m.PitchHz, 1);
            pitches.Children.Add(Toggle($"{s.OrganName}: {L.F("La {0} Hz", hz.ToString("0.0"))}", Math.Abs(_c.PitchHz - hz) < 0.05, () => { _c.PitchHz = hz; ShowFinish(); }));
            seen.Add(hz);
        }
        foreach (double hz in new[] { 440.0, 415.0 }.Where(h => !seen.Contains(h)))
            pitches.Children.Add(Toggle(L.F("La {0} Hz", hz), Math.Abs(_c.PitchHz - hz) < 0.05, () => { _c.PitchHz = hz; ShowFinish(); }));
        left.Children.Add(pitches);
        double far = _c.SourceMeasures.Values.Select(v => Math.Abs(1200 * Math.Log2(_c.PitchHz / v.PitchHz))).DefaultIfEmpty(0).Max();
        if (far > 40) left.Children.Add(Look.Text(L.F("Un organo è a {0:0} cent dal La scelto: lo riaccordo, il suo timbro cambia appena.", far), 13, Look.Brass));
        left.Children.Add(Toggles(
            (L.T("Temperamento equabile per tutti"), _c.EqualTemperament, () => { _c.EqualTemperament = !_c.EqualTemperament; ShowFinish(); }),
            (L.T("Volumi allineati"), _c.AlignLevels, () => { _c.AlignLevels = !_c.AlignLevels; ShowFinish(); })));
        // No «which organ do I align to» any more (12 Dec 2026, user: «il volume della composizione non serve più»): the
        // sources are only brought level with one another, the loudness itself is the general one (same level, all organs)

        // The keys some stops lack
        int lacking = LackingKeys();
        left.Children.Add(Head(L.T("Note mancanti")));
        if (lacking == 0) left.Children.Add(Look.Muted13(L.T("Ogni registro ha tutte le note delle sue tastiere.")));
        else
        {
            left.Children.Add(Look.Muted13(L.F("{0} note mancano a qualche registro (tastiere più lunghe dell'organo da cui viene).", lacking)));
            left.Children.Add(Toggles(
                (L.T("Mute"), _c.Missing == MissingNotes.Silent, () => { _c.Missing = MissingNotes.Silent; ShowFinish(); }),
                (L.T("Prese dalle vicine, trasposte"), _c.Missing == MissingNotes.Transposed, () => { _c.Missing = MissingNotes.Transposed; ShowFinish(); })));
        }

        right.Children.Add(Head(L.T("Livelli misurati")));
        foreach (var s in _c.Sources)
            if (_c.SourceMeasures.TryGetValue(s.Id, out var m))
                right.Children.Add(Look.Muted13($"{s.OrganName}: {L.T("riferimento")} «{m.Reference}», {(double.IsNaN(m.ReferenceDb) ? "-" : m.ReferenceDb.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " dB")}"));

        // Couplers, tremulants, swell boxes
        right.Children.Add(Head(L.T("Unioni")));
        var couplers = new WrapPanel();
        for (int on = 0; on < _c.Divisions.Count; on++)
            for (int from = 1; from < _c.Divisions.Count; from++)
            {
                if (on == from || (on > 0 && from < on)) continue;   // a lower keyboard onto a higher one is rare: left out
                int o = on, f = from;
                bool has = _c.Couplers.Any(k => k.On == o && k.From == f);
                couplers.Children.Add(Toggle(CouplerName(o, f), has, () =>
                {
                    if (_c.Couplers.RemoveAll(k => k.On == o && k.From == f) == 0) _c.Couplers.Add(new CompositionCoupler { Name = CouplerName(o, f), On = o, From = f });
                    ShowFinish();
                }));
            }
        right.Children.Add(couplers);
        right.Children.Add(Head(L.T("Tremolo e cassa espressiva (pedale d'espressione)")));
        foreach (var (div, i) in _c.Divisions.Select((d, i) => (d, i)))
        {
            var row = new WrapPanel();
            row.Children.Add(new TextBlock { Text = div.Name, Width = 130, VerticalAlignment = VerticalAlignment.Center, Foreground = Look.Ink, FontSize = 14 });
            if (i > 0) row.Children.Add(Toggle(L.T("Tremolo"), div.Tremulant, () => { div.Tremulant = !div.Tremulant; ShowFinish(); }));
            row.Children.Add(Toggle(L.T("Cassa espressiva"), div.SwellBox, () => { div.SwellBox = !div.SwellBox; ShowFinish(); }));
            right.Children.Add(row);
        }
        left.Children.Add(Head(L.T("Riverbero")));
        left.Children.Add(Toggles(
            (L.T("Spento"), !_c.Audio.ReverbOn, () => { _c.Audio.ReverbOn = false; ShowFinish(); }),
            (L.T("Chiesa"), _c.Audio.ReverbOn, () => { _c.Audio.ReverbOn = true; ShowFinish(); })));
        left.Children.Add(Look.Text(L.T("Gli altri suoni (stereo simulato, microfoni, volume) si regolano poi in Impostazioni organo, come per ogni organo."), 13, Look.Muted));

        if (_built?.Problems.Count > 0)
            left.Children.Add(Look.Text(string.Join("\n", _built.Problems), 13, Look.Danger));

        var l = new ScrollViewer { Content = left, Margin = new Thickness(0, 0, 16, 0) };
        var r = new ScrollViewer { Content = right };
        Grid.SetColumn(r, 1);
        page.Children.Add(l);
        page.Children.Add(r);
        var back = Look.Button(L.T("‹ Registri"), clicked: ShowStops);
        var make = Look.Button(L.T("Avanti › Aspetto"), primary: true, clicked: ShowLook);
        ToolTip.SetTip(make, L.T("Poi scegli l'aspetto della console: sfondo, registri, tastiere, pedaliera"));
        _frame.Child = Look.Page(_c.Name, page, back, make);
    }

    // ------------------------------------------------------------------------------------- step 3: the console's look

    private OrganView? _lookView;   // the look chosen in step 3, written as the organ's own at «Crea»
    private OrganSession? _drawing;   // the composition drawn for the previews of step 3

    /// <summary>
    /// The console's look in a step of its own (30 Nov 2026, user: «fa che si possa scegliere in un altro passaggio»,
    /// «in ssot con l'altra impostazione»): the very «Aspetto» tab of the organ settings (<see cref="ThemeGalleryPage"/>)
    /// on the look of this composition: a new one starts on the standard look (PlayerSettings.ViewFor), one opened
    /// again on the look it has now.
    /// </summary>
    private void ShowLook()
    {
        if (_lookView == null)
        {
            // the organ's own look when it is made already (its exact settings key, CompositionBuilder.OrganPathOf), as a
            // copy: «Annulla» leaves it as it was, «Salva» puts the copy in its place
            var saved = _editing != null && _session.Settings.OrganViews.TryGetValue(OrganPath(_editing), out var own) ? own : null;
            _lookView = saved != null ? CompositionConsole.StepStart(saved) : _session.Settings.ViewFor(null);
            _lookView.Themed = true;
            if (saved == null && _c.Theme != null) _lookView.ThemeName = _c.Theme;   // a composition made before step 3 existed
        }
        // the previews draw the composition itself, silent, as it will be made (OrganSession.Drawing)
        _drawing ??= _built != null ? OrganSession.Drawing(_built.Odf, _session.Settings) : _session;
        var gallery = new ThemeGalleryPage(_drawing, () => { }, hasOwn: false, view: _lookView);
        var back = Look.Button(L.T("‹ Rifinitura"), clicked: ShowFinish);
        var make = Look.Button(_editing != null ? L.T("Salva composizione") : L.T("Crea composizione"), primary: true, clicked: () => _ = CreateAsync());
        _frame.Child = Look.Page(_c.Name, gallery.Body, back, make);
    }

    private static TextBlock Head(string text) => new() { Text = text, FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = Look.Brass, Margin = new Thickness(0, 14, 0, 4) };

    private static WrapPanel Toggles(params (string Text, bool On, Action Clicked)[] items)
    {
        var wrap = new WrapPanel();
        foreach (var (text, on, clicked) in items) wrap.Children.Add(Toggle(text, on, clicked));
        return wrap;
    }

    /// <summary>Keys of all the stops that no rank of theirs plays.</summary>
    private int LackingKeys()
    {
        if (_built == null) return 0;
        int lacking = 0;
        foreach (var manual in _built.Odf.Manuals)
            foreach (var stop in manual.Stops)
            {
                var ranks = stop.RankRefs.Select(r => _built.Odf.Ranks[r.RankNumber - 1]).ToList();
                for (int k = 0; k < manual.NumberOfAccessibleKeys; k++)
                    if (!ranks.Any(r => k < r.Pipes.Count && !r.Pipes[k].IsDummy)) lacking++;
            }
        return lacking;
    }

    private async Task CreateAsync()
    {
        // 30 Nov 2026, user: «premo crea composizione ma non fa nulla»: every way out says why, and the wait is shown
        var owner = TopLevel.GetTopLevel(_frame) as Window;
        string path = _editing ?? OrganComposition.FreePath(OrganSession.WorkFolder, _c.Name);
        var shown = _frame.Child;
        _frame.Child = Look.Page(_c.Name, Look.Text(L.T("Creo la composizione…"), 20));
        try
        {
            string organ = await Task.Run(() =>
            {
                _c.Write(path);
                if (_editing != null) OrganImportFlow.FourierFollows(_session.Settings, path);
                return CompositionBuilder.Unpack(path, OrganSession.WorkFolder);
            });
            // The look of step 3 becomes the organ's original console (CompositionConsole), a themed look chosen since is
            // kept; the reverb of step 2 too (read from the organ when opened again, so nothing changed in its settings
            // since is put back)
            var settings = _session.Settings;
            if (_lookView != null) settings.OrganViews[organ] = CompositionConsole.AfterStep(settings.OrganViews.GetValueOrDefault(organ), _lookView);
            var audio = settings.AudioFor(organ);
            audio.ReverbOn = _c.Audio.ReverbOn;
            audio.ReverbRoom = _c.Audio.ReverbRoom;
            audio.ReverbWetDb = _c.Audio.ReverbWetDb;
            settings.Save();
            _done(path);
        }
        catch (Exception ex)   // any failure is said and logged: never a button that does nothing
        {
            AudioLoadLog.AppendError("composizione non creata", ex);
            _frame.Child = shown;
            await TouchChoice.Tell(owner,L.T("Crea composizione"), L.T("Non riesco a creare la composizione: ") + ex.Message);
        }
    }
}
