using Avalonia.Controls;
using Avalonia.VisualTree;
using Ripieno.Avalonia.Controls;
using Ripieno.Player.Controls;
using Ripieno.Player.Controls.Organ3D;
using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;
using Ripieno.Player.Views;

namespace Ripieno.Avalonia;

/// <summary>
/// The keyboard themes, the themed consoles and the 3D drawn into PNG files (<c>--temi cartella [scelte]</c>): what the
/// WPF tool tools\ThemeShots did, moved into Ripieno on 25 Nov 2026 (user: «trasforma il 3d in avalonia»). The views are
/// drawn in a see-through window away from the main screen, as the page shots. Choices that draw with the 3D model need
/// Ripieno built with it:
/// <code>dotnet run --project src\Ripieno.Avalonia -c Release -- --temi "cartella" --prospettive-pronte</code> (every Windows build has it since 26 Nov 2026)
/// Without an organ only the 3D choices work; the others load one with <c>--organo "file"</c> (no sound).
/// Lines of the run go to the console and to temi.log in the folder; the exit code is 0 when all went well.
/// </summary>
internal static class ThemeShots
{
    private const int W = 1920, H = 1000;

    /// <summary>What draws with the 3D model: only where the 3D library (ripieno_3d) is beside the program.</summary>
    private static readonly string[] Needs3D =
        ["--anteprime-prospettiva", "--prospettiva-ssao", "--materiali", "--tavola", "--vetrina", "--pomelli", "--prospettiva-vero", "--rust3d", "--rust3d-vivo", "--organo-3d", "--organo-3d-vivo", "--console-viva"];

    /// <summary>
    /// How far two shots of the same page are apart (the picture shown while the 3D starts and the 3D itself, 28 Nov 2026):
    /// the share of pixels that differ by more than 24 levels in a colour, and the mean difference.
    /// </summary>
    internal static string SnapDifference(string a, string b)
    {
        using var x = SkiaSharp.SKBitmap.Decode(a);
        using var y = SkiaSharp.SKBitmap.Decode(b);
        if (x == null || y == null || x.Width != y.Width || x.Height != y.Height) return "non confrontabili";
        long far = 0, sum = 0, n = (long)x.Width * x.Height;
        for (int j = 0; j < x.Height; j++)
            for (int i = 0; i < x.Width; i++)
            {
                var p = x.GetPixel(i, j);
                var q = y.GetPixel(i, j);
                int d = Math.Max(Math.Abs(p.Red - q.Red), Math.Max(Math.Abs(p.Green - q.Green), Math.Abs(p.Blue - q.Blue)));
                sum += d;
                if (d > 24) far++;
            }
        return $"{100.0 * far / n:0.00} % dei punti oltre 24 livelli, media {(double)sum / n:0.0}";
    }

    public static async Task<int> Run(string outDir, string[] args)
    {
        Directory.CreateDirectory(outDir);
        using var log = new StreamWriter(Path.Combine(outDir, "temi.log"), append: false) { AutoFlush = true };
        void Say(string line)
        {
            Console.WriteLine(line);
            log.WriteLine(line);
        }
        try { return await RunAsync(outDir, args, Say); }
        catch (Exception ex)
        {
            Say("ERRORE: " + ex);
            return 1;
        }
    }

    private static async Task<int> RunAsync(string outDir, string[] args, Action<string> say)
    {
        if (!Console3DBuild.Included && Needs3D.FirstOrDefault(args.Contains) is { } asked)
        {
            say($"{asked}: serve il 3D, ma la sua libreria (ripieno_3d) non è accanto al programma o non è della versione giusta");
            return 2;
        }

        // --anteprime-prospettiva: the small JPEG pictures of the kits (1-5 manuals, pedalboards) into the folder given,
        // to be copied into src\Ripieno.Avalonia\PerspectiveSnaps. No organ needed.
        if (args.Contains("--anteprime-prospettiva"))
            return await Task.Run(() => PerspectiveSnapsMaker.Make(outDir, say));
        // --misura-copia: what one picture of the live keyboards costs drawn and read back (Avalonia showing it) at real sizes
        if (args.Contains("--misura-copia"))
            return await Task.Run(() =>
            {
                using var rust = Rust3D.Start(out string error);
                if (rust == null) { say("il 3D non parte: " + error); return 1; }
                say("scheda: " + rust.Card);
                var look = ConsoleLook3D.All[0];
                foreach (var (name, model, w, h) in new (string, ConsoleModel3D, int, int)[]
                {
                    ("2 tastiere", new ConsoleModel3D(2, look, null, 36, 96), 1100, 263),
                    ("2 tastiere grandi", new ConsoleModel3D(2, look, null, 36, 96), 1600, 400),
                    ("pedaliera", new ConsoleModel3D(0, look, pedals: PedalSpec3D.Ago()), 1100, 530),
                    ("organo intero", ((Func<ConsoleModel3D>)(() => { var c = new ConsoleModel3D(3, look, pedals: PedalSpec3D.Ago()); WholeOrgan3D.Add(c, 20, 20, look); return c; }))(), 1920, 1000),
                })
                {
                    rust.Load(model);
                    rust.ShowNear(0);
                    var pose = Camera3D.For(model, 0, 15, w / (double)h);
                    say($"{name} {w}x{h}: disegno {rust.Time(pose, w, h, 40, read: false):0.00} ms, disegno + copia {rust.Time(pose, w, h, 40, read: true):0.00} ms");
                }
                return 0;
            });
        if (await Run3D(outDir, args, say) is { } done) return done;

        // --logo ["Cardo;Gelasio;…"]: the mark of the program (the porcelain knob) in each lettering, side by side in one
        // picture, the first one as it was in Georgia (Windows only, for comparison). No organ needed.
        // --registri: every stops' theme as its «Aspetto» card (one stop lettered «Ripieno»), numbered, in one picture, to
        // compare them side by side and find the ones too alike (6 Dec 2026). No organ needed.
        if (args.Contains("--registri"))
        {
            var cards = new global::Avalonia.Controls.Primitives.UniformGrid { Columns = 6, Background = global::Avalonia.Media.Brushes.Black };
            foreach (var (theme, i) in ConsoleTheme.All().Where(t => t.Style != PieceStyle.List).Select((t, i) => (t, i)))
            {
                var card = new DockPanel { Margin = new global::Avalonia.Thickness(6) };
                var name = new TextBlock
                {
                    Text = $"{i + 1}. {theme.Name}", Foreground = global::Avalonia.Media.Brushes.White, FontSize = 15, TextWrapping = global::Avalonia.Media.TextWrapping.Wrap,
                    TextAlignment = global::Avalonia.Media.TextAlignment.Center, Margin = new global::Avalonia.Thickness(0, 4, 0, 0),
                };
                DockPanel.SetDock(name, Dock.Bottom);
                card.Children.Add(name);
                card.Children.Add(new StopSample(theme));
                cards.Children.Add(card);
            }
            await Shots.Shot(cards, W, H, Path.Combine(outDir, "registri.png"));
            say("  registri.png");
            return 0;
        }

        // --pomelli-telefono: the knobs of the Android app (PhoneKnobs), into src\Ripieno.Android\Pomelli. No organ needed.
        if (args.Contains("--pomelli-telefono"))
        {
            PhoneKnobs.Make(outDir, say);
            return 0;
        }

        // --marchio: the mark alone, large on a see-through ground (web site, picture of the YouTube channel)
        if (args.Contains("--marchio"))
        {
            using var mark = new global::Avalonia.Media.Imaging.RenderTargetBitmap(new global::Avalonia.PixelSize(1200, 1200));
            using (var dc = mark.CreateDrawingContext()) RipienoKnob.Draw(dc, new global::Avalonia.Point(540, 520), 480, 1);
            mark.Save(Path.Combine(outDir, "marchio.png"));
            say("  marchio.png");
            return 0;
        }

        int logoAt = Array.IndexOf(args, "--logo");
        if (logoAt >= 0)
        {
            string[] names = logoAt + 1 < args.Length && !args[logoAt + 1].StartsWith("--") ? args[logoAt + 1].Split(';')
                : ["Gelasio", "Cardo", "EB Garamond", "Sorts Mill Goudy", "Crimson Text", "Playfair Display", "IM Fell English", "Cormorant", "Cinzel", "Marcellus"];
            // the upright marks, then the italic ones of the same letterings (those that have an italic among the letterings)
            var italics = RipienoFonts.Letterings.Where(l => l.Italic).Select(l => l.Family).ToHashSet();
            foreach (bool italic in new[] { false, true })
            {
                var style = italic ? global::Avalonia.Media.FontStyle.Italic : global::Avalonia.Media.FontStyle.Normal;
                var marks = new List<(string Caption, global::Avalonia.Media.Typeface Face)>
                    { ("Georgia (prima, solo Windows)", new global::Avalonia.Media.Typeface(new global::Avalonia.Media.FontFamily("Georgia"), style)) };
                foreach (string n in names)
                    if (!italic || italics.Contains(RipienoFonts.Of(n).Family))
                        marks.Add((italic ? n + " corsivo" : n, new global::Avalonia.Media.Typeface(RipienoFonts.Family(n), style)));
                string file = italic ? "logo corsivo.png" : "logo.png";
                await Shots.Shot(new LogoSheet(marks), W, H, Path.Combine(outDir, file));
                say("  " + file);
            }
            return 0;
        }

        int organArg = Array.IndexOf(args, "--organo");
        if (organArg < 0 || organArg + 1 >= args.Length)
        {
            say("Uso: --temi \"<cartella>\" --organo \"<file .organ>\" [--solo-tastiere | --misto | --tema nome | --console-prospettiva | --prospettiva [--sagome]]");
            return 2;
        }
        using var session = new OrganSession(touchUserFiles: false);
        session.Settings.SampleBits = 16;
        session.Settings.LoadStereoAsMono = true;   // lighter: the pictures need the organ's structure, not its sound
        say("Carico " + args[organArg + 1] + " ...");
        await session.LoadAsync(args[organArg + 1], new Progress<Ripieno.Player.Engine.Loading.LoadProgress>(), CancellationToken.None);
        say($"Organo: {session.Organ?.Name} ({session.Organ?.Manuals.Count} tastiere)");

        async Task Save(Control view, string name)
        {
            string safe = string.Concat(name.Select(c => Ripieno.Core.Io.FileNames.Invalid.Contains(c) ? '_' : c));
            await Shots.Shot(view, W, H, Path.Combine(outDir, safe + ".png"));
            say("  " + safe + ".png");
        }
        ThemedConsole Console(ConsoleTheme theme, StopOrientation orientation) => new(session, theme, orientation) { ShowKeyboards = true };

        // --console-viva [--kit n]: the themed console with the keyboards and the pedalboard of a kit «in prospettiva» drawn
        // live by the 3D, in a real window on the screen at the left of the main one (the office's screen 2, agreed with the
        // user), for a few seconds; what Windows shows of it is saved, at rest and with keys down
        if (args.Contains("--console-viva"))
        {
            int kitAt = Array.IndexOf(args, "--kit");
            var kit = KeyboardTheme.Kits[kitAt >= 0 && int.TryParse(args[kitAt + 1], out int k) ? Math.Clamp(k, 0, KeyboardTheme.Kits.Count - 1) : 0];
            int pedalsAt = Array.IndexOf(args, "--pedali");
            var kitPedals = pedalsAt >= 0 && int.TryParse(args[pedalsAt + 1], out int pk) ? PedalboardTheme.Kits.Where(p => p.PerspectivePedals != null).ElementAt(Math.Clamp(pk, 0, PedalboardTheme.Kits.Count(p => p.PerspectivePedals != null) - 1))
                : PedalboardTheme.Kits.First(p => p.Kit == kit.PerspectiveLook);
            var theme = ConsoleTheme.All().First(t => t.Style != PieceStyle.List);
            var themed = new ThemedConsole(session, theme, theme.Orientation) { ShowKeyboards = true, KeyLook = kit, Pedals = kitPedals };
            if (!LiveKeys3D.Wanted(kit)) { say("ERRORE: il 3D dal vivo non è disponibile (libreria mancante)"); return 1; }
            var (page, _) = LiveKeys3D.Over(session, themed, kit, kitPedals, theme);
            var window = new Window { Width = 1400, Height = 800, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Content = page, Title = "Ripieno - prova" };
            var left = window.Screens.All.OrderBy(s => s.Bounds.X).FirstOrDefault(s => !s.IsPrimary && s.Bounds.X < 0);
            // the 3D drawn as a picture of the page (Rust3DView.AsPicture) needs no screen: off the screen, read from Avalonia
            if (left == null && !Rust3DView.AsPicture) { say("ERRORE: non trovo lo schermo a sinistra del principale: non apro niente"); return 1; }
            window.Position = left != null ? new global::Avalonia.PixelPoint(left.Bounds.X + 60, left.Bounds.Y + 40) : new global::Avalonia.PixelPoint(-6000, -6000);
            void Grab(string name)
            {
                if (!Rust3DView.AsPicture) return;
                var bitmap = new global::Avalonia.Media.Imaging.RenderTargetBitmap(new global::Avalonia.PixelSize((int)window.Width, (int)window.Height));
                bitmap.Render(page);
                bitmap.Save(Path.Combine(outDir, name + " (avalonia).png"));
                say("  " + name + " (avalonia).png");
            }
            window.Show();
            await Task.Delay(300);
            Grab("console viva - subito");
            int failed = 0;
            try
            {
                var parts = page.GetVisualDescendants().OfType<LiveKeys3D>().ToList();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (parts.Any(p => p.Shown == 0) && Rust3DView.Failed == null && clock.ElapsedMilliseconds < 15000) await Task.Delay(20);
                say($"  {parts.Count} parti 3D, immagini mostrate: {string.Join(", ", parts.Select(p => p.Shown))} dopo {clock.ElapsedMilliseconds} ms; tastiere in {themed.ManualsArea}, pedaliera in {themed.PedalArea}");
                if (parts.Any(p => p.Shown == 0)) { say("ERRORE: " + (Rust3DView.Failed ?? "una parte non si è disegnata")); failed = 1; }
                await Task.Delay(500);
                nint handle = window.TryGetPlatformHandle()!.Handle;
                if (WindowShot.Of(handle) is { } rest) PictureDiskCache.Save(Path.Combine(outDir, $"console viva - {kit.PerspectiveLook}.png"), rest);
                Grab($"console viva - {kit.PerspectiveLook}");
                say($"  differenza tra la prima immagine e il 3D: {SnapDifference(Path.Combine(outDir, "console viva - subito (avalonia).png"), Path.Combine(outDir, $"console viva - {kit.PerspectiveLook} (avalonia).png"))}");
                foreach (var part in parts)
                    foreach (int midi in new[] { 36, 40, 43, 60, 64, 67 })
                    {
                        part.Model?.Press(0, midi, true);
                        part.Model?.Press(ConsoleModel3D.PedalIndex, midi, true);
                    }
                await Task.Delay(700);
                if (WindowShot.Of(handle) is { } down) PictureDiskCache.Save(Path.Combine(outDir, $"console viva - {kit.PerspectiveLook} - tasti giu.png"), down);
                Grab($"console viva - {kit.PerspectiveLook} - tasti giu");
            }
            finally
            {
                window.Close();
                await Task.Delay(300);
            }
            if (Rust3DView.Failed is { } why) { say("ERRORE: " + why); failed = 1; }
            return failed;
        }

        // --organo-3d-vivo: the «Console» page of the 3D organ with the new renderer in its real window (off the screen):
        // what Windows shows of it before and after «Dall'alto», then with keys pressed; each must change the picture
        if (args.Contains("--organo-3d-vivo"))
        {
            var view = session.Settings.ViewFor(session.Loaded!.OrganPath);
            view.StopsBand3D = true;
            var page = Console3DPage.Create(session, view, ConsoleTheme.All().First(t => t.Style != PieceStyle.List)).View;
            var window = new Window
            {
                Width = W, Height = H, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual,
                Position = new global::Avalonia.PixelPoint(-6000, -6000), Content = page,
            };
            window.Show();
            int failed = 0;
            try
            {
                var organ = page.GetVisualDescendants().OfType<Keyboards3DView>().First();
                var live = page.GetVisualDescendants().OfType<Rust3DView>().FirstOrDefault();
                if (live == null) { say("ERRORE: la pagina non usa il nuovo 3D (libreria mancante)"); return 1; }
                var clock = System.Diagnostics.Stopwatch.StartNew();
                while (live.Shown == 0 && Rust3DView.Failed == null && clock.ElapsedMilliseconds < 15000) await Task.Delay(10);
                if (live.Shown == 0) { say("ERRORE: nessuna immagine: " + (Rust3DView.Failed ?? "tempo scaduto")); return 1; }
                say($"  {Rust3DView.Card}: organo sullo schermo {clock.ElapsedMilliseconds} ms dopo l'apertura della pagina");
                say(live.LetsPointerThrough ? "  mouse e tocco passano alla pagina" : "ERRORE: una finestra del 3D trattiene il mouse");
                if (!live.LetsPointerThrough) failed = 1;
                // the card is measured at the first page (and chooses what to draw): its answer, or the one already known
                for (int i = 0; i < 200 && session.Settings.Own3DCard == null; i++) await Task.Delay(50);
                if (session.Settings.Own3DCard is { } trial)
                {
                    var chosen = trial.Choice();
                    say(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"  prova della scheda: tutto {trial.FullMs:0.0} ms, senza ombre di contatto {trial.NoContactMs:0.0} ms, leggera {trial.LightMs:0.0} ms -> {(chosen.ContactShadows ? "tutto acceso" : chosen.Shadows ? "senza ombre di contatto" : "leggera")}"));
                }
                else { say("ERRORE: la scheda non è stata misurata"); failed = 1; }
                nint handle = window.TryGetPlatformHandle()!.Handle;
                async Task<Shot3D?> Seen(string name)
                {
                    int before = live.Shown;
                    for (int i = 0; i < 100 && live.Shown == before; i++) await Task.Delay(10);
                    await Task.Delay(120);
                    var shot = WindowShot.Of(handle);
                    if (shot != null) PictureDiskCache.Save(Path.Combine(outDir, name + ".png"), shot);
                    return shot;
                }
                await Task.Delay(300);
                var first = WindowShot.Of(handle);
                if (first != null) PictureDiskCache.Save(Path.Combine(outDir, "organo 3D vivo - prima.png"), first);
                organ.Tilt = 80;
                var above = await Seen("organo 3D vivo - dall'alto");
                organ.Tilt = 35;
                await Seen("organo 3D vivo - tasti su");
                var up = WindowShot.Of(handle);
                for (int n = 48; n <= 72; n += 2) organ.Console3D?.Press(0, n, true);
                var down = await Seen("organo 3D vivo - tasti giu");
                static int Differ(Shot3D? a, Shot3D? b)
                {
                    if (a == null || b == null || a.Pixels.Length != b.Pixels.Length) return -1;
                    int n = 0;
                    for (int i = 0; i < a.Pixels.Length; i += 4)
                        if (Math.Abs(a.Pixels[i] - b.Pixels[i]) + Math.Abs(a.Pixels[i + 1] - b.Pixels[i + 1]) + Math.Abs(a.Pixels[i + 2] - b.Pixels[i + 2]) > 24) n++;
                    return n;
                }
                int turned = Differ(first, above), pressed = Differ(up, down);
                say(turned > 5000 ? $"  la vista cambia dopo «Dall'alto» ({turned} pixel)" : $"ERRORE: dopo «Dall'alto» la vista non è cambiata ({turned})");
                say(pressed > 200 ? $"  i tasti premuti si vedono ({pressed} pixel)" : $"ERRORE: i tasti premuti non si vedono ({pressed})");
                if (turned <= 5000 || pressed <= 200) failed = 1;
            }
            finally
            {
                window.Close();
                await Task.Delay(300);
            }
            if (Rust3DView.Failed is { } why) { say("ERRORE: " + why); failed = 1; }
            return failed;
        }

        // --organo-3d: the «Console» page of the 3D organ, every 3D look, with the jambs and without
        if (args.Contains("--organo-3d"))
        {
            var view = session.Settings.ViewFor(session.Loaded!.OrganPath);
            var stopsTheme = ConsoleTheme.All().First(t => t.Style != PieceStyle.List);
            foreach (var keys in KeyboardTheme.Looks3D)
            {
                view.Look3DName = keys.Name;
                foreach (bool jambs in new[] { true, false })
                {
                    view.StopsBand3D = jambs;
                    await Save(Console3DPage.Create(session, view, stopsTheme).View, "organo 3D - " + keys.Name + (jambs ? "" : " - senza fianchi"));
                }
            }
            // the two previews of the look page in «Organo 3D» mode
            var (organPreview, keysPreview) = Console3DPage.Previews(session, view);
            await Save(organPreview, "anteprima 3D - organo intero");
            await Save(keysPreview, "anteprima 3D - tastiere e pedaliera");
            // the live view answers its buttons: the page drawn, «Dall'alto» pressed, drawn again (the two pictures must differ)
            view.StopsBand3D = true;
            var page = Console3DPage.Create(session, view, stopsTheme).View;
            string before = Path.Combine(outDir, "organo 3D - prima.png"), after = Path.Combine(outDir, "organo 3D - dopo Dall'alto.png");
            await Shots.Shot(page, W, H, before, () =>
            {
                foreach (var organ in page.GetVisualDescendants().OfType<Keyboards3DView>()) organ.Tilt = 80;
            }, after);
            bool same = File.ReadAllBytes(before).AsSpan().SequenceEqual(File.ReadAllBytes(after));
            // keys pressed with the camera still: they reach the picture through the queue of the drawing thread
            var pressing = Console3DPage.Create(session, view, stopsTheme).View;
            string up = Path.Combine(outDir, "organo 3D - tasti su.png"), down = Path.Combine(outDir, "organo 3D - tasti giu.png");
            await Shots.Shot(pressing, W, H, up, () =>
            {
                foreach (var organ in pressing.GetVisualDescendants().OfType<Keyboards3DView>())
                    for (int n = 48; n <= 72; n += 2) organ.Console3D?.Press(0, n, true);
            }, down);
            bool keysSame = File.ReadAllBytes(up).AsSpan().SequenceEqual(File.ReadAllBytes(down));
            say(keysSame ? "ERRORE: i tasti premuti non si vedono" : "  i tasti premuti si vedono");
            same |= keysSame;
            // the organ turned by hand for 5 seconds while the card is being tried (26 Nov 2026: it froze at home): the interface
            // must keep answering, the longest gap between two steps is told
            session.Settings.Own3DCard = null;
            var turning = Console3DPage.Create(session, view, stopsTheme).View;
            await Shots.WithPage(turning, W, H, async () =>
            {
                var organ = turning.GetVisualDescendants().OfType<Keyboards3DView>().First();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                double worst = 0, last = 0;
                for (int step = 0; step < 300; step++)
                {
                    organ.TurnBy(step % 120 < 60 ? 4 : -4, step % 40 < 20 ? 1 : -1);
                    await Task.Delay(16);
                    double now = clock.Elapsed.TotalMilliseconds;
                    worst = Math.Max(worst, now - last);
                    last = now;
                }
                say($"  organo girato 300 passi in {clock.Elapsed.TotalSeconds:0.0} s, il passo più lungo {worst:0} ms");
            });
            // «Qualità…» opened over the organ
            var quality = Console3DPage.Create(session, view, stopsTheme).View;
            await Shots.Shot(quality, W, H, Path.Combine(outDir, "qualita - prima.png"), () =>
            {
                foreach (var organ in quality.GetVisualDescendants().OfType<Keyboards3DView>()) organ.ShowQuality();
            }, Path.Combine(outDir, "qualita - scelte.png"));
            say(same ? "ERRORE: dopo «Dall'alto» la vista 3D non è cambiata" : "  la vista 3D cambia dopo «Dall'alto»");
            return same ? 1 : 0;
        }
        // --tema "<part of a name>": only the consoles of those themes, upright and across
        int only = Array.IndexOf(args, "--tema");
        if (only >= 0 && only + 1 < args.Length)
        {
            // --accesi: every other stop pulled, to see the pieces on and off side by side
            if (args.Contains("--accesi") && session.Organ is { } organ)
                foreach (var (stop, i) in organ.AllDrawstops.Select((s, i) => (s, i)))
                    if (i % 2 == 0) stop.Engage(true);
            // --caratteri "Cardo;Felipa;…" (or «tutti»): the same consoles with the stops lettered in each lettering of RipienoFonts
            int fontsAt = Array.IndexOf(args, "--caratteri");
            if (fontsAt >= 0 && fontsAt + 1 < args.Length)
            {
                foreach (var theme in ConsoleTheme.All().Where(t => t.Name.Contains(args[only + 1], StringComparison.CurrentCultureIgnoreCase)))
                    foreach (string font in args[fontsAt + 1] == "tutti" ? RipienoFonts.Letterings.Select(l => l.Name) : args[fontsAt + 1].Split(';'))
                    {
                        if (font != "attuale") theme.Font = font;
                        await Save(Console(theme, theme.Orientation), $"caratteri - {theme.Name} - {font}");
                    }
                return 0;
            }
            foreach (var theme in ConsoleTheme.All().Where(t => t.Name.Contains(args[only + 1], StringComparison.CurrentCultureIgnoreCase)))
            {
                await Save(Console(theme, theme.Orientation), "console - " + theme.Name);
                await Save(Console(theme, StopOrientation.Horizontal), "console orizzontale - " + theme.Name);
            }
            return 0;
        }

        // --rovere: the console of the first theme on each oak ground (25 Nov 2026, woods drawn like the ibfor photos)
        if (args.Contains("--rovere"))
        {
            var first = ConsoleTheme.All().First(t => t.Style != PieceStyle.List);
            foreach (var oak in ConsoleTheme.OakGrounds)
            {
                // the bare tile too, to measure against the photos
                ThemeTextures.OakOf(ConsoleTheme.ParseColor(oak.JambWood, Colors.SaddleBrown), oak.GrainContrast, vertical: true)
                    .Save(Path.Combine(outDir, "piastrella - " + oak.Name + ".png"));
                await Save(Console(first.WithGroundOf(oak), first.Orientation), "rovere - " + oak.Name);
            }
            return 0;
        }

        // --console-prospettiva: the themed console with every kit of keyboards in perspective
        if (args.Contains("--console-prospettiva"))
        {
            var theme = ConsoleTheme.All().First(t => t.Style != PieceStyle.List);
            foreach (var kit in KeyboardTheme.Kits)
            {
                var pedals = PedalboardTheme.Kits.First(p => p.Kit == kit.PerspectiveLook);
                var view = Console(theme, theme.Orientation);
                view.KeyLook = kit;
                view.Pedals = pedals;
                await Save(view, "console prospettiva - " + kit.Name);
            }
            return 0;
        }

        // --prospettiva: every kit with every shape of its pedalboard, at rest and with a chord and a few sharps held
        if (args.Contains("--prospettiva"))
        {
            foreach (var (theme, pedals) in from kit in KeyboardTheme.Kits from shape in PedalboardTheme.Kits.Where(p => p.Kit == kit.PerspectiveLook) select (kit, shape))
            {
                string name = theme.Name + " + " + pedals.Name;
                await Save(new KeyboardsView(session, theme, pedals) { Scale = 1 }, "prospettiva - " + name);
                // 41+42 and 57+58: a natural and the sharp beside it held together (13 Nov 2026, the user: the pair drawn broken)
                int[] held = [36, 38, 41, 42, 43, 48, 52, 55, 57, 58, 61, 66, 70, 96];
                session.Do(o => { foreach (var m in o.Manuals) foreach (int n in held) m.SetMidiNoteState(n, 100); });
                await Save(new KeyboardsView(session, theme, pedals) { Scale = 1 }, "prospettiva premuti - " + name);
                session.Do(o => { foreach (var m in o.Manuals) foreach (int n in held) m.SetMidiNoteState(n, 0); });
            }
            return 0;
        }

        // --speciale: every special set (SpecialSet) as a console with its own stops (else those of the first drawn theme),
        // at rest and with keys held
        if (args.Contains("--speciale"))
        {
            var firstDrawn = ConsoleTheme.All().First(t => t.Style != PieceStyle.List);
            foreach (var set in SpecialSet.All)
            {
                var stopsOf = set.Stops ?? firstDrawn;
                ThemedConsole Whole()
                {
                    var whole = Console(stopsOf.WithGroundOf(set.Ground), stopsOf.Orientation);
                    whole.KeyLook = set.Keys;
                    whole.Pedals = set.Pedals;
                    return whole;
                }
                await Save(Whole(), "speciale - " + set.Name);
                int[] held = [36, 38, 41, 42, 43, 48, 52, 55, 57, 58, 61, 66, 70, 96];
                session.Do(o => { foreach (var m in o.Manuals) foreach (int n in held) m.SetMidiNoteState(n, 100); });
                await Save(Whole(), "speciale premuti - " + set.Name);
                session.Do(o => { foreach (var m in o.Manuals) foreach (int n in held) m.SetMidiNoteState(n, 0); });
                await Save(new KeyboardsView(session, set.Keys, set.Pedals) { Scale = 1 }, "speciale tastiere - " + set.Name);
            }
            return 0;
        }
        // --tastiera "<part of a name>" [--pedaliera "<part of a name>"]: only those keyboards (with that pedalboard), at rest
        // and with a chord and a few sharps and pedals held, to see the keys go down (7 Dec 2026)
        int keysAt = Array.IndexOf(args, "--tastiera");
        if (keysAt >= 0 && keysAt + 1 < args.Length)
        {
            int pedalsAt = Array.IndexOf(args, "--pedaliera");
            var pedals = pedalsAt >= 0 && pedalsAt + 1 < args.Length
                ? PedalboardTheme.BuiltIn.First(p => p.Name.Contains(args[pedalsAt + 1], StringComparison.CurrentCultureIgnoreCase)) : null;
            foreach (var theme in KeyboardTheme.BuiltIn.Where(t => t.Name.Contains(args[keysAt + 1], StringComparison.CurrentCultureIgnoreCase)))
            {
                string name = theme.Name + (pedals != null ? " + " + pedals.Name : "");
                await Save(new KeyboardsView(session, theme, pedals) { Scale = 1 }, "tastiera - " + name);
                int[] held = [36, 38, 41, 42, 43, 48, 52, 55, 57, 58, 61, 66, 70, 96];
                session.Do(o => { foreach (var m in o.Manuals) foreach (int n in held) m.SetMidiNoteState(n, 100); });
                await Save(new KeyboardsView(session, theme, pedals) { Scale = 1 }, "tastiera premuti - " + name);
                session.Do(o => { foreach (var m in o.Manuals) foreach (int n in held) m.SetMidiNoteState(n, 0); });
                var stopsTheme = ConsoleTheme.All().First(t => t.Style != PieceStyle.List);
                var console = Console(stopsTheme, stopsTheme.Orientation);
                console.KeyLook = theme;
                if (pedals != null) console.Pedals = pedals;
                await Save(console, "console - " + name);
            }
            return 0;
        }

        foreach (var theme in KeyboardTheme.BuiltIn)
            await Save(new KeyboardsView(session, theme) { Scale = 1 }, "tastiere - " + theme.Name);
        foreach (var pedals in PedalboardTheme.BuiltIn)
            await Save(new KeyboardsView(session, KeyboardTheme.Named("Bianco e nero"), pedals) { Scale = 1 }, "pedaliera - " + pedals.Name);
        if (args.Contains("--solo-tastiere") && !args.Contains("--misto")) return 0;

        // One mixed look: the stops of a theme on the background of another, keyboards and pedalboard from the pictures
        var stops = ConsoleTheme.All().First(t => t.Name.StartsWith("Cavaill", StringComparison.Ordinal));
        var ground = ConsoleLook.Grounds(ConsoleTheme.All()).First(t => t.Name.StartsWith("Dirksland (targhette", StringComparison.Ordinal));
        var mixed = Console(stops.WithGroundOf(ground), stops.Orientation);
        mixed.KeyLook = KeyboardTheme.Named("Rovere, frontalini rossi e stelle");
        mixed.Pedals = PedalboardTheme.Named("Ciliegio con cornice");
        await Save(mixed, "misto - registri Cavaille, sfondo Dirksland, tastiere rovere, pedaliera ciliegio");
        if (args.Contains("--misto")) return 0;

        foreach (var theme in ConsoleTheme.All().Where(t => t.Style != PieceStyle.List))
            await Save(Console(theme, theme.Orientation), "console - " + theme.Name);
        return 0;
    }

    /// <summary>The choices that draw with the 3D model alone (no organ); null when none of them was asked.</summary>
    private static async Task<int?> Run3D(string outDir, string[] args, Action<string> say)
    {
        void Png(Shot3D shot, string name)
        {
            PictureDiskCache.Save(Path.Combine(outDir, name + ".png"), shot);
            say("  " + name + ".png");
        }
        // the 3D draws on a thread of its own: the window of the shots keeps answering meanwhile
        Task Off(Action work) => Task.Run(work);

        // --prospettiva-ssao: every kit's manual drawn by the 3D with and without the contact shading
        if (args.Contains("--prospettiva-ssao"))
        {
            await Off(() =>
            {
                foreach (var kit in KeyboardTheme.Kits)
                {
                    var look = ConsoleLook3D.All.First(l => l.Name == kit.PerspectiveLook);
                    var console = new ConsoleModel3D(1, look, lowest: 36, highest: 96);
                    foreach (bool ssao in new[] { true, false })
                        Png(Offscreen3D.Render(console, kit.PerspectiveTilt, 2400, 1200, zoom: 0, contact: ssao), $"ssao {(ssao ? "si" : "no")} - {kit.PerspectiveLook}");
                }
            });
            return 0;
        }

        // --materiali: every 3D look close up (wood, bone, ebony, their shine)
        if (args.Contains("--materiali"))
        {
            await Off(() =>
            {
                foreach (var look in ConsoleLook3D.All)
                {
                    void Shot(ConsoleModel3D console, string label, double tilt, double zoom, double yaw) =>
                        Png(Offscreen3D.Render(console, tilt, 1800, 1000, zoom: zoom, yaw: yaw), $"materiali {look.Name} {label}");
                    Shot(new ConsoleModel3D(1, look, lowest: 36, highest: 96), "tastiera", 15, 0, 0);
                    Shot(new ConsoleModel3D(3, look, lowest: 36, highest: 96), "vicino", 32, -0.75, 38);
                    Shot(new ConsoleModel3D(0, look, pedals: PedalSpec3D.Ago()), "pedaliera", 35, 0, 0);
                    var whole = new ConsoleModel3D(2, look, pedals: PedalSpec3D.Ago());
                    WholeOrgan3D.Add(whole, 10, 10, look);
                    Shot(whole, "organo", 12, 1, 0);
                }
            });
            return 0;
        }

        // --rovere-pronti: the oak tiles made ahead as at the start of Ripieno (WoodSurface.PrepareOaks), with the time
        if (args.Contains("--rovere-pronti"))
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            await Off(() => WoodSurface.PrepareOaks().Join());
            say($"tessere di rovere pronte in {clock.Elapsed.TotalSeconds:0.0} s");
            return 0;
        }

        // --rust3d-vivo [--visibile]: the new 3D live in a real window (off the screen unless --visibile): the organ shown,
        // turned all round with the time of each picture, keys pressed; what the window shows is read back from Windows
        if (args.Contains("--rust3d-vivo"))
        {
            var look = ConsoleLook3D.All[0];
            var console = new ConsoleModel3D(3, look, pedals: PedalSpec3D.Ago());
            WholeOrgan3D.Add(console, 20, 20, look);
            bool visible = args.Contains("--visibile");
            var view = new Rust3DView { Console = console, Zoom = 0.4, Tilt = 20 };
            var window = new Window
            {
                Width = 1280, Height = 720, ShowInTaskbar = false, ShowActivated = false, Title = "Ripieno - prova del 3D",
                WindowStartupLocation = WindowStartupLocation.Manual, Position = visible ? new global::Avalonia.PixelPoint(40, 40) : new global::Avalonia.PixelPoint(-4000, -4000),
                Content = view,
            };
            var clock = System.Diagnostics.Stopwatch.StartNew();
            window.Show();
            while (view.Shown == 0 && Rust3DView.Failed == null && clock.ElapsedMilliseconds < 15000) await Task.Delay(10);
            if (view.Shown == 0)
            {
                say("rust3d vivo: nessuna immagine mostrata: " + (Rust3DView.Failed ?? "tempo scaduto"));
                window.Close();
                return 1;
            }
            say($"rust3d vivo: {Rust3DView.Card}; prima immagine sullo schermo dopo {clock.ElapsedMilliseconds} ms dall'apertura della finestra");
            // turned all round: every step waits for its picture to be on screen
            foreach (var (name, quality) in new[] { ("tutto acceso", Quality3D.Full), ("leggera", Quality3D.Light) })
            {
                view.Quality = quality;
                await Task.Delay(700);
                var times = new List<double>();
                for (int step = 1; step <= 120; step++)
                {
                    int before = view.Shown;
                    clock.Restart();
                    view.Yaw = step * 3;
                    while (view.Shown == before && clock.ElapsedMilliseconds < 2000) await Task.Delay(1);
                    times.Add(clock.Elapsed.TotalMilliseconds);
                }
                say($"rust3d vivo: {name}, girando, {view.DebugState}");
                times.Sort();
                await Task.Delay(1000);
                say("rust3d vivo: " + name + ", vista ferma, " + view.DebugState);   // the whole size again, however few points it turned with
                say($"rust3d vivo: {name}, giro completo in 120 passi, per immagine mediana {times[60]:0.0} ms, la più lenta {times[^1]:0.0} ms (con l'attesa dello schermo)");
            }
            view.Yaw = 25;
            foreach (int midi in new[] { 60, 64, 67 }) console.Press(1, midi, true);
            for (int k = 0; k < console.KnobCount; k += 3) console.Pull(k, true);
            await Task.Delay(400);
            int failed = 0;
            if (window.TryGetPlatformHandle()?.Handle is { } handle && WindowShot.Of(handle) is { } shot)
            {
                Png(shot, "rust3d vivo finestra");
                // an organ on screen is neither one flat colour nor black
                var seen = new HashSet<int>();
                for (int i = 0; i < shot.Pixels.Length; i += 4 * 97) seen.Add(shot.Pixels[i] >> 4 | shot.Pixels[i + 1] >> 4 << 4 | shot.Pixels[i + 2] >> 4 << 8);
                say($"rust3d vivo: la finestra mostra {seen.Count} colori diversi: {(seen.Count > 40 ? "ok" : "VUOTA")}");
                if (seen.Count <= 40) failed = 1;
            }
            else say("rust3d vivo: il sistema non ha dato l'immagine della finestra");
            // the window made much wider and lower, as going to full screen: the organ must keep its shape
            int shownBefore = view.Shown;
            window.Width = 1700; window.Height = 500;
            await Task.Delay(700);
            say($"rust3d vivo: dopo il ridimensionamento {view.Shown - shownBefore} immagini nuove, vista {view.Bounds.Width:0}x{view.Bounds.Height:0}, {view.DebugState}");
            if (window.TryGetPlatformHandle()?.Handle is { } wide && WindowShot.Of(wide) is { } wideShot) Png(wideShot, "rust3d vivo finestra larga");
            window.Close();
            await Task.Delay(300);
            say("rust3d vivo: finestra chiusa" + (Rust3DView.Failed is { } why ? ", errore: " + why : " senza errori"));
            return failed | (Rust3DView.Failed != null ? 1 : 0);
        }

        // --rust3d: the whole 3D organ drawn by Ripieno's own renderer (native/ripieno-3d), with the time to hand the organ
        // over and the time of one picture
        if (args.Contains("--rust3d"))
        {
            int failed = 0;
            await Off(() =>
            {
                var look = ConsoleLook3D.All[0];
                var console = new ConsoleModel3D(3, look, pedals: PedalSpec3D.Ago());
                WholeOrgan3D.Add(console, 20, 20, look);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                using var rust = Rust3D.Start(out string error);
                if (rust == null) { say("rust3d: non parte: " + error); failed = 1; return; }
                double started = clock.Elapsed.TotalMilliseconds;
                const int w = 1920, h = 1080;
                var whole = Camera3D.For(console, 0.4, 20, w / (double)h);
                say($"rust3d: {rust.Card}");
                Shot3D first = null!;
                // twice: the first time also pays for what is made once in a run (the wood pictures, the card's programs)
                foreach (string which in new[] { "la prima volta", "le volte dopo" })
                {
                    clock.Restart();
                    rust.Load(console);
                    double loaded = clock.Elapsed.TotalMilliseconds;
                    rust.ShowNear(0.4);
                    first = rust.Render(whole, w, h);
                    say($"rust3d {which}: organo consegnato {loaded:0} ms, prima immagine {clock.Elapsed.TotalMilliseconds - loaded:0} ms");
                }
                say($"rust3d: avvio del motore {started:0} ms; l'organo è fatto di {rust.Triangles:N0} triangoli");
                Png(first, "rust3d organo");
                say($"rust3d organo {w}x{h}: {rust.Time(whole, w, h, 60, read: false):0.00} ms per immagine, {rust.Time(whole, w, h, 30, read: true):0.00} ms letta");
                foreach (var (name, zoom, tilt, yaw) in new[] { ("tastiere", -0.2, 28.0, 0.0), ("vicino di lato", -0.75, 32.0, 38.0), ("intero di lato", 1.0, 12.0, -30.0) })
                {
                    rust.ShowNear(zoom);
                    Png(rust.Render(Camera3D.For(console, zoom, tilt, w / (double)h, yaw), w, h), "rust3d " + name);
                }
                // keys and knobs move by one matrix each
                foreach (int midi in new[] { 60, 64, 67 }) console.Press(1, midi, true);
                console.Press(ConsoleModel3D.PedalIndex, 36, true);
                for (int k = 0; k < console.KnobCount; k += 3) console.Pull(k, true);
                rust.ShowNear(-0.2);
                Png(rust.Render(Camera3D.For(console, -0.2, 28, w / (double)h, 20), w, h), "rust3d tasti e pomelli");
                // each thing that can be switched off, with what it costs
                rust.ShowNear(0.4);
                foreach (var (name, quality) in new (string, Quality3D)[]
                {
                    ("tutto", Quality3D.Full), ("senza ombre di contatto", new Quality3D { ContactShadows = false }), ("senza ombre", new Quality3D { Shadows = false }),
                    ("senza riflessi", new Quality3D { Reflections = false }), ("senza venatura", new Quality3D { WoodRelief = false }), ("leggera", Quality3D.Light),
                })
                {
                    rust.SetQuality(quality);
                    say($"rust3d qualità {name}: {rust.Time(whole, w, h, 60, read: false):0.00} ms per immagine");
                }
                rust.SetQuality(Quality3D.Light);
                rust.ShowNear(-0.2);
                Png(rust.Render(Camera3D.For(console, -0.2, 28, w / (double)h, 20), w, h), "rust3d tasti e pomelli - leggera");
                rust.SetQuality(Quality3D.Full);
                // 27 Nov 2026, user: «un paio di tastiere in vista prospettica usando però il 3d vero, sia pedaliere che tastiere
                // ma messe come sono ora le viste prospettiche»: the same models, tilt and framing the perspective themes are cut from
                foreach (var kit in KeyboardTheme.Kits.Take(2))
                {
                    var kitLook = ConsoleLook3D.All.First(l => l.Name == kit.PerspectiveLook);
                    var manual = new ConsoleModel3D(1, kitLook, lowest: 36, highest: 96);
                    foreach (int midi in new[] { 60, 64, 67, 70 }) manual.Press(0, midi, true);
                    rust.Load(manual);
                    Png(rust.Render(Camera3D.For(manual, 0, kit.PerspectiveTilt, 2.0), 2400, 1200), "rust3d prospettiva tastiera - " + kit.PerspectiveLook);
                }
                foreach (var p in PedalboardTheme.Kits.Take(2))
                {
                    var pedals = new ConsoleModel3D(0, look, pedals: Pedalboard3DTheme.Named(p.PerspectivePedals).Make(36, 67));
                    pedals.Press(ConsoleModel3D.PedalIndex, 36, true);
                    rust.Load(pedals);
                    Png(rust.Render(Camera3D.For(pedals, 0, p.PerspectiveTilt, 2.0), 2400, 1200), "rust3d prospettiva pedaliera - " + p.PerspectivePedals);
                }
                rust.Load(console);
            });
            return failed;
        }

        // --vetrina: the 3D console of the web site's first page (24 Dec 2026, user: no organ of others there; three manuals, the stops
        // in sight, seen a little from the side). The stops are made up, of no real organ
        if (args.Contains("--vetrina"))
        {
            await Off(() =>
            {
                string[] left = ["Principale 8'", "Ottava 4'", "XV", "XIX", "XXII", "XXVI-XXIX", "Flauto 8'", "Flauto 4'", "Nazardo", "Viola 8'", "Voce umana", "Bordone 8'", "Contrabbasso 16'", "Subbasso 16'", "Basso 8'", "Ottava 8'"];
                string[] right = ["Principale 4'", "Decimino", "Cornetto", "Ripieno", "Tromba 8'", "Clarone 4'", "Oboe 8'", "Regale 8'", "Gamba 8'", "Celeste 8'", "Salicionale 8'", "Flauto 2'", "Bombarda 16'", "Fagotto 16'", "Tremolo", "Unione"];
                string[] reeds = ["Tromba 8'", "Clarone 4'", "Oboe 8'", "Regale 8'", "Bombarda 16'", "Fagotto 16'"];
                var look = ConsoleLook3D.BoxwoodAndCherry;
                var console = new ConsoleModel3D(3, look, pedals: PedalSpec3D.Ago());
                WholeOrgan3D.Add(console, left.Length, right.Length, look, [.. left.Concat(right).Select(n => (n, reeds.Contains(n)))]);
                foreach (int k in new[] { 0, 1, 2, 3, 12, 14, 16, 19, 20, 28 }) console.Pull(k, true);
                Png(Offscreen3D.Render(console, 22, 1800, 1160, zoom: -0.2, yaw: -22, pan: new Vector3D(0, 130, 0)), "vetrina");
            });
            return 0;
        }

        // --tavola: the whole organ with one manual and with three, from below, from the front and from above: nothing hangs in the air
        if (args.Contains("--tavola"))
        {
            await Off(() =>
            {
                var look = ConsoleLook3D.All[0];
                foreach (int manuals in new[] { 1, 3 })
                {
                    var console = new ConsoleModel3D(manuals, look, pedals: PedalSpec3D.Straight());
                    WholeOrgan3D.Add(console, 4, 3, look);
                    foreach (var (tilt, zoom, yaw, label) in new[] { (-12.0, -0.5, -30.0, "da sotto"), (15.0, 0.0, 0.0, "fronte"), (20.0, 0.1, 35.0, "tre quarti"), (70.0, 0.0, 0.0, "dall'alto") })
                        Png(Offscreen3D.Render(console, tilt, 1600, 1000, zoom: zoom, yaw: yaw), $"tavola {manuals} {label}");
                }
                // turned to both sides, in a light and a dark wood: no board of the console ends in the air, where its dark
                // end reads as a slit in the wood behind (25 Dec 2026, user: «c'è un buco»)
                foreach (var (wood, label) in new[] { (ConsoleLook3D.EbonyAndOak, "rovere"), (ConsoleLook3D.IvoryAndMahogany, "mogano") })
                    foreach (int manuals in new[] { 1, 2, 5 })
                    {
                        var console = new ConsoleModel3D(manuals, wood, pedals: PedalSpec3D.Straight());
                        WholeOrgan3D.Add(console, 12, 11, wood);
                        foreach (var (tilt, yaw, side) in new[] { (30.0, -45.0, "da sinistra"), (30.0, 45.0, "da destra"), (12.0, -20.0, "poco da sinistra"), (12.0, 0.0, "davanti") })
                            Png(Offscreen3D.Render(console, tilt, 1600, 1000, zoom: 0.05, yaw: yaw), $"fianchi {label} {manuals} {side}");
                    }
            });
            return 0;
        }

        // --pomelli: the 3D organ with many drawknobs a side, in and out, to see that they never touch and stay in the wood
        if (args.Contains("--pomelli"))
        {
            await Off(() =>
            {
                var look = ConsoleLook3D.All[0];
                foreach (int per in new[] { 12, 40 })
                {
                    var console = new ConsoleModel3D(2, look, pedals: PedalSpec3D.Straight());
                    WholeOrgan3D.Add(console, per, per, look);
                    foreach (bool drawn in new[] { false, true })
                    {
                        for (int k = 0; k < console.KnobCount; k += drawn ? 2 : 1) console.Pull(k, drawn);
                        foreach (var (yaw, label) in new[] { (0.0, "fronte"), (55.0, "lato") })
                            Png(Offscreen3D.Render(console, 15, 1600, 1000, zoom: -0.2, yaw: yaw), $"pomelli {per} {(drawn ? "tirati" : "spinti")} {label}");
                    }
                }
            });
            return 0;
        }

        // --prospettiva-vero: the same manual drawn straight by the 3D, with the same keys held (to compare with the pictures)
        if (args.Contains("--prospettiva-vero"))
        {
            await Off(() =>
            {
                var look = ConsoleLook3D.All.First(l => l.Name == "Ebano e osso, rovere chiaro");
                var console = new ConsoleModel3D(1, look, lowest: 36, highest: 96);
                foreach (int n in new[] { 36, 38, 43, 48, 52, 55, 61, 66, 70, 96 }) console.Press(0, n, true);
                Png(Offscreen3D.Render(console, 15, 2400, 1200, zoom: 0), "prospettiva vero 3D");
            });
            return 0;
        }
        return null;
    }
}

/// <summary>The mark of the program in several letterings, in a grid with each name under it (ThemeShots --logo).</summary>
internal sealed class LogoSheet(IReadOnlyList<(string Caption, global::Avalonia.Media.Typeface Face)> marks) : Control
{
    public override void Render(global::Avalonia.Media.DrawingContext dc)
    {
        dc.FillRectangle(new global::Avalonia.Media.SolidColorBrush(global::Avalonia.Media.Color.FromRgb(0x1A, 0x14, 0x10)), new global::Avalonia.Rect(Bounds.Size));
        int columns = 4, rows = (marks.Count + columns - 1) / columns;
        double cw = Bounds.Width / columns, ch = Bounds.Height / rows, radius = Math.Min(cw, ch) * 0.36;
        for (int i = 0; i < marks.Count; i++)
        {
            double cx = cw * (i % columns + 0.5), cy = ch * (i / columns) + radius + ch * 0.06;
            RipienoKnob.Draw(dc, new global::Avalonia.Point(cx, cy), radius, 1, marks[i].Face);
            var caption = new global::Avalonia.Media.FormattedText(marks[i].Caption, System.Globalization.CultureInfo.CurrentUICulture,
                global::Avalonia.Media.FlowDirection.LeftToRight, RipienoFonts.Typeface(RipienoFonts.Ui), 20, global::Avalonia.Media.Brushes.White);
            dc.DrawText(caption, new global::Avalonia.Point(cx - caption.Width / 2, cy + radius + ch * 0.03));
        }
    }
}
