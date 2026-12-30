using System.Text;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Controls;
using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;
using Ripieno.Player.Themes;
using Ripieno.Player.Views;
using LayoutRect = Ripieno.Player.Engine.Layout.PixelRect;

namespace Ripieno.Avalonia;

/// <summary>
/// Ripieno.exe --collaudo-console &lt;cartella&gt; &lt;organo.organ | .Organ_Hauptwerk_xml&gt;: the consoles of an organ checked with
/// no samples (11 Dec 2026, user: «importare tutti gli organi, solo la grafica, e provare se le tastiere sono al loro
/// posto, gli stop corretti, tutte le console»). A Hauptwerk organ is converted first as «Importa organo» does, missing
/// samples allowed. Every panel is drawn (its own size and a 1920x1080 screen) and checked: the keyboards inside the panel
/// and apart, every button driving something of the organ, every stop on some panel, the drawing centred, the captions
/// readable on their pictures. «report.txt» in the folder, one line «ESITO ok|FAIL» at the end; exit code 0 = no FAIL.
/// </summary>
internal static class ConsoleCheck
{
    public static async Task<int> Run(string outDir, string input)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        int fails = 0, warns = 0;
        void Fail(string s) { fails++; report.AppendLine("FAIL  " + s); }
        void Warn(string s) { warns++; report.AppendLine("NOTA  " + s); }
        void Info(string s) => report.AppendLine("      " + s);
        try
        {
            string organPath = input;
            Dictionary<string, SortedSet<int>>? setKeys = null;
            if (input.EndsWith(".Organ_Hauptwerk_xml", StringComparison.OrdinalIgnoreCase) || input.EndsWith(".Organ.Hauptwerk.xml", StringComparison.OrdinalIgnoreCase))
            {
                organPath = Path.Combine(Path.GetDirectoryName(input)!, Path.GetFileName(input).Split('.')[0] + ".collaudo.organ");
                string? code = HwAttributeCodeMapFile();
                if (code == null) { Fail("manca HwObjectsAttributesDict.txt"); return Finish(); }
                var result = await new Ripieno.Conversion.Batch.BatchConverter(code).ConvertAsync(
                    new Ripieno.Conversion.Batch.BatchCandidate(input, organPath, false),
                    new Ripieno.Conversion.Batch.BatchSettings { AllPerspectives = true, AllowMissingSamples = true, ConsoleOnly = true });
                if (result.Outcome != Ripieno.Conversion.Batch.BatchOutcome.Converted) { Fail("conversione Hauptwerk: " + result.Message); return Finish(); }
                Info("conversione Hauptwerk: " + result.Message);
                setKeys = HwKeyNotes(input, code);
            }
            var odf = OrganLoader.ReadOdf(organPath);
            Info($"organo: {odf.ChurchName}, {odf.Manuals.Count} tastiere, {odf.Manuals.Sum(m => m.Stops.Count)} registri, {odf.Panels.Count} pannelli nell'ODF");
            if (odf.Manuals.Sum(m => m.Stops.Count) == 0) Fail("l'organo non ha nessun registro");
            foreach (string w in odf.LoadWarnings) Warn("avviso di lettura: " + w);
            var session = OrganSession.Drawing(odf, PlayerSettings.Load());
            var organ = session.Organ!;

            var titles = GoPanelView.PanelTitles(organPath);
            var images = GoImageSource.For(organPath);
            var scenes = GoPanelLayout.Build(Ripieno.Core.Parsing.Go.OdfReader.ParseSections(organPath), images.OdfSize);
            if (scenes.Count == 0 || scenes[0].Items.Count == 0) Warn("nessun pannello disegnabile: si vede la console a tema");
            var onPanels = new HashSet<Drawstop>();
            var manualsDrawn = new HashSet<int>();
            for (int p = 0; p < scenes.Count; p++)
            {
                var scene = scenes[p];
                string tag = $"pannello {p} «{scene.Name}»";
                if (scene.Items.Count == 0) { Info(tag + ": vuoto"); continue; }
                Info($"{tag}: {scene.Width}x{scene.Height}, {scene.Items.Count} elementi");
                CheckScene(scene, tag, organ, images, onPanels, manualsDrawn, Fail, Warn);
                if (setKeys != null) CheckAgainstSet(scene, tag, organ, setKeys, Fail);

                // drawn: at its own size (at most 2400 wide) and on a 1920x1080 screen, where it must sit centred
                string safe = string.Concat($"{p:D2} {scene.Name}".Select(c => Ripieno.Core.Io.FileNames.Invalid.Contains(c) ? '_' : c));
                double k = Math.Min(1, 2400.0 / Math.Max(1, scene.Width));
                await Shots.Shot(new GoPanelView(session, p, organPath), Math.Max(64, (int)(scene.Width * k)), Math.Max(64, (int)(scene.Height * k)),
                    Path.Combine(outDir, safe + ".png"));
                string screen = Path.Combine(outDir, safe + " - schermo 1920.png");
                await Shots.Shot(new GoPanelView(session, p, organPath), 1920, 1080, screen);
                if (Centring(screen) is { } off) Fail($"{tag}: disegno non centrato sullo schermo ({off})");
            }
            // every keyboard of the organ on some panel, every stop clickable on some panel
            if (scenes.Any(s => s.Items.Count > 0))
            {
                for (int mi = 0; mi < organ.Manuals.Count; mi++)
                    if (!manualsDrawn.Any(n => organ.ManualIndexByOdfNumber(n) == mi)) Warn($"tastiera «{organ.Manuals[mi].Name}» non disegnata in nessun pannello");
                foreach (var stop in organ.AllDrawstops.Where(d => !d.IsReadOnly))
                    if (!onPanels.Contains(stop)) Warn($"«{stop.Name}» non ha un bottone in nessun pannello (si comanda solo da MIDI o dalla console a tema)");
            }
            // the themed console the organ shows when its own is not chosen
            var theme = ConsoleTheme.BuiltIn[0];
            await Shots.Shot(new ThemedConsole(session, theme, theme.Orientation) { ShowKeyboards = true }, 1920, 1080, Path.Combine(outDir, "console a tema.png"));
        }
        catch (Exception ex)
        {
            Fail("eccezione: " + ex);
        }
        return Finish();

        int Finish()
        {
            report.AppendLine($"ESITO {(fails == 0 ? "ok" : "FAIL")}  ({fails} FAIL, {warns} note)");
            File.WriteAllText(Path.Combine(outDir, "report.txt"), report.ToString(), new UTF8Encoding(false));
            Console.WriteLine(report.ToString());
            return fails == 0 ? 0 : 1;
        }
    }

    private static string? HwAttributeCodeMapFile() => Ripieno.Core.Parsing.Hw.HwAttributeCodeMap.FindFile();

    private static void CheckScene(GoPanelScene scene, string tag, OrganController organ, GoImageSource images,
        HashSet<Drawstop> onPanels, HashSet<int> manualsDrawn, Action<string> fail, Action<string> warn)
    {
        int slack = Math.Max(2, Math.Max(scene.Width, scene.Height) / 100);   // a few pixels past the edge are cut the same in GrandOrgue
        bool Outside(LayoutRect r) => r.X < -slack || r.Y < -slack || r.X + r.Width > scene.Width + slack || r.Y + r.Height > scene.Height + slack;
        var manuals = scene.Items.OfType<GoManualItem>().ToList();
        foreach (var m in manuals)
        {
            manualsDrawn.Add(m.OdfManual);
            string name = organ.ManualByOdfNumber(m.OdfManual)?.Name ?? $"ODF {m.OdfManual}";
            if (organ.ManualByOdfNumber(m.OdfManual) == null) fail($"{tag}: tastiera ODF {m.OdfManual} disegnata ma l'organo non la ha");
            if (m.Keys.Count == 0) fail($"{tag}: tastiera «{name}» senza tasti");
            if (Outside(m.Rect)) fail($"{tag}: tastiera «{name}» fuori dal pannello ({Show(m.Rect)} su {scene.Width}x{scene.Height})");
            CheckKeyNotes(m, organ.ManualByOdfNumber(m.OdfManual), $"{tag}: tastiera «{name}»", fail);
        }
        for (int i = 0; i < manuals.Count; i++)
            for (int j = i + 1; j < manuals.Count; j++)
            {
                double shared = Overlap(manuals[i].Rect, manuals[j].Rect);
                // the same place twice: the original shows one keyboard for both (a floating or coupled manual)
                if (manuals[i].Rect == manuals[j].Rect) warn($"{tag}: tastiere ODF {manuals[i].OdfManual} e {manuals[j].OdfManual} disegnate nello stesso posto (come nell'originale)");
                else if (shared > 0.15) fail($"{tag}: tastiere ODF {manuals[i].OdfManual} e {manuals[j].OdfManual} sovrapposte ({shared:P0})");
            }

        // every picture the panel names must be there (a Hauptwerk organ whose pictures are in another package...)
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in scene.Items)
            switch (item)
            {
                case GoImageItem i: named.Add(i.Image); break;
                case GoLabelItem { Image: { } li }: named.Add(li); break;
                case GoButtonItem b: named.Add(b.ImageOn); named.Add(b.ImageOff); break;
                case GoManualItem m: foreach (var key in m.Keys) { named.Add(key.ImageOn); named.Add(key.ImageOff); } break;
                case GoEnclosureItem e: foreach (string bmp in e.Bitmaps) named.Add(bmp); break;
            }
        var lost = named.Where(n => !string.IsNullOrWhiteSpace(n) && images.Load(n) == null).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        // Hauptwerk's own pictures (package 000001) are on the PC only where Hauptwerk is: told, not a fault of the organ
        int standard = lost.RemoveAll(n => n.Contains("\\000001\\HauptwerkStandardImages\\", StringComparison.OrdinalIgnoreCase));
        if (standard > 0) warn($"{tag}: {standard} immagini standard di Hauptwerk non presenti su questo PC");
        if (lost.Count > 0) fail($"{tag}: {lost.Count} immagini su {named.Count} non trovate, es. {string.Join(", ", lost.Take(3))}");

        var buttons = scene.Items.OfType<GoButtonItem>().ToList();
        int lowInk = 0;
        var fixedInk = new List<string>();
        foreach (var b in buttons)
        {
            string label = b.Text?.Text is { Length: > 0 } t ? t.Replace('\n', ' ') : $"{b.Control.Kind} {b.Control.Manual}/{b.Control.Index}";
            if (Outside(b.Rect)) fail($"{tag}: bottone «{label}» fuori dal pannello ({Show(b.Rect)})");
            if (b.Control.Kind is GoControlKind.Stop or GoControlKind.Coupler or GoControlKind.Tremulant or GoControlKind.Switch or GoControlKind.DivisionalCoupler)
            {
                var stop = OriginalStopOrder.Resolve(organ, b.Control);
                if (stop == null) fail($"{tag}: bottone «{label}» non comanda niente ({b.Control.Kind} {b.Control.Manual}/{b.Control.Index})");
                else
                {
                    onPanels.Add(stop);
                    // a caption naming another stop: the button pulls something else than it says
                    if (b.Text?.Text is { Length: > 2 } said && !SameName(said, stop.Name))
                        warn($"{tag}: bottone con scritta «{said.Replace('\n', ' ')}» comanda «{stop.Name}»");
                }
            }
            if (b.Text is { } text && !string.IsNullOrWhiteSpace(text.Text))
            {
                var ink = GoPanelView.InkOf(text, images.Load(b.ImageOff, b.MaskOff), b.Rect, b.TileOffsetX, b.TileOffsetY);
                if (ink.Changed) fixedInk.Add($"{text.Text.Replace('\n', ' ')} ({ink.OdfContrast:0.0}->{ink.InkContrast:0.0})");
                if (ink.InkContrast > 0 && ink.InkContrast < GoPanelView.BlackEnough) lowInk++;
            }
        }
        if (fixedInk.Count > 0) warn($"{tag}: {fixedInk.Count} scritte poco leggibili sul loro bottone, ora in nero/bianco: {string.Join("; ", fixedInk.Take(8))}");
        if (lowInk > 0) fail($"{tag}: {lowInk} scritte restano poco leggibili");
        foreach (var l in scene.Items.OfType<GoLabelItem>())
            if (l.Text is { } text && !string.IsNullOrWhiteSpace(text.Text) && l.Image != null)
            {
                var ink = GoPanelView.InkOf(text, images.Load(l.Image, l.Mask), l.Rect, l.TileOffsetX, l.TileOffsetY);
                if (ink.Changed) warn($"{tag}: etichetta «{text.Text.Replace('\n', ' ')}» poco leggibile, disegnata in nero/bianco");
            }

        // two buttons under one click: the lower one never gets it (a computed one there is a picture, it wants no click)
        for (int i = 0; i < buttons.Count; i++)
            for (int j = i + 1; j < buttons.Count; j++)
                if (buttons[i].Control != buttons[j].Control && OriginalStopOrder.Resolve(organ, buttons[i].Control) is not { IsReadOnly: true }
                    && Overlap(buttons[i].MouseRect, buttons[j].MouseRect) > 0.5)
                    fail($"{tag}: bottoni sovrapposti «{What(buttons[i])}» e «{What(buttons[j])}» ({Show(buttons[i].MouseRect)} / {Show(buttons[j].MouseRect)})");
        string What(GoButtonItem b) => OriginalStopOrder.Resolve(organ, b.Control)?.Name ?? b.Text?.Text ?? b.Control.ToString();

        // every button pulled once: some picture of the panel must change, or the organist sees a frozen stop (17 Dec 2026,
        // Azzio's Sesquialtera lever sounded but never moved), and it must go back in
        var drawnStops = buttons.Select(b => (Button: b, Stop: OriginalStopOrder.Resolve(organ, b.Control))).Where(b => b.Stop != null).ToList();
        List<bool> States() => drawnStops.Select(b => b.Stop!.IsEngaged).ToList();
        foreach (var stop in drawnStops.Select(b => b.Stop!).Where(s => !s.IsReadOnly).Distinct().ToList())
        {
            var before = States();
            bool was = stop.IsEngaged;
            stop.Toggle();
            var after = States();
            bool seen = drawnStops.Where((b, i) => before[i] != after[i]
                && !(string.Equals(b.Button.ImageOn, b.Button.ImageOff, StringComparison.OrdinalIgnoreCase) && b.Button.MaskOn == b.Button.MaskOff)).Any();
            if (stop.IsEngaged == was) fail($"{tag}: «{stop.Name}» non si lascia tirare");
            else if (!seen) fail($"{tag}: «{stop.Name}» si tira ma sulla console non si muove niente");
            stop.Toggle();
            if (stop.IsEngaged != was) fail($"{tag}: «{stop.Name}» non torna com'era");
        }

        // the drawing fills its panel: what is drawn (not the wood) must not sit in a corner of an empty panel
        var drawn = scene.Items.Where(i => i is not GoWoodItem && i.Rect.IsValid && !(i is GoImageItem im && im.Rect.Width >= scene.Width * 0.9 && im.Rect.Height >= scene.Height * 0.9)).Select(i => i.Rect).ToList();
        if (drawn.Count > 0)
        {
            int left = drawn.Min(r => r.X), right = drawn.Max(r => r.X + r.Width), top = drawn.Min(r => r.Y), bottom = drawn.Max(r => r.Y + r.Height);
            int marginL = left, marginR = scene.Width - right;
            if (Math.Abs(marginL - marginR) > scene.Width * 0.12 && Math.Max(marginL, marginR) > scene.Width * 0.15)
                warn($"{tag}: il contenuto non è centrato nel pannello (margine sinistro {marginL}, destro {marginR} su {scene.Width})");
            if (scene.Height - bottom > scene.Height * 0.35 || top > scene.Height * 0.35)
                warn($"{tag}: molto spazio vuoto sopra/sotto (contenuto da {top} a {bottom} su {scene.Height})");
        }
    }

    /// <summary>The notes of the keys of every keyboard of a Hauptwerk set (KeyboardKey rows), by its name and by its short name.</summary>
    private static Dictionary<string, SortedSet<int>> HwKeyNotes(string xml, string codeFile)
    {
        var graph = new Ripieno.Core.Parsing.Hw.HwXmlReader(Ripieno.Core.Parsing.Hw.HwAttributeCodeMap.LoadFromFile(codeFile)).Parse(xml);
        var byId = new Dictionary<int, SortedSet<int>>();
        foreach (var k in graph.GetObjectsByType("KeyboardKey"))
        {
            // a compacted file leaves out the values equal to Hauptwerk's default: the note 60 (Buckeburg)
            int id = k.GetInt("KeyboardID", k.GetInt("a")), note = k.GetInt("NormalMIDINoteNumber", k.GetInt("c", 60));
            if (!byId.TryGetValue(id, out var set)) byId[id] = set = new SortedSet<int>();
            set.Add(note);
        }
        var result = new Dictionary<string, SortedSet<int>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kb in graph.GetObjectsByType("Keyboard"))
        {
            if (!byId.TryGetValue(kb.GetInt("KeyboardID", kb.GetInt("a", kb.Id)), out var notes)) continue; // keys generated: consecutive by definition
            foreach (string? name in new[] { kb.GetString("Name") ?? kb.GetString("b"), kb.GetString("ShortName") ?? kb.GetString("c") })
                if (!string.IsNullOrWhiteSpace(name)) result.TryAdd(name.Trim(), notes);
        }
        return result;
    }

    /// <summary>A Hauptwerk set lists the note of every key: a drawn key for a note the set has not means the drawing slipped.</summary>
    private static void CheckAgainstSet(GoPanelScene scene, string tag, OrganController organ, Dictionary<string, SortedSet<int>> setKeys, Action<string> fail)
    {
        foreach (var m in scene.Items.OfType<GoManualItem>())
        {
            string? name = organ.ManualByOdfNumber(m.OdfManual)?.Name?.Trim();
            if (name == null || !setKeys.TryGetValue(name, out var notes)) continue;
            var foreign = m.Keys.Where(k => !notes.Contains(k.MidiNote)).Select(k => NoteName(k.MidiNote)).ToList();
            if (foreign.Count > 0)
                fail($"{tag}: tastiera «{name}»: {foreign.Count} tasti disegnati per note che il set non ha (il set: {notes.Count} tasti {NoteName(notes.Min)}-{NoteName(notes.Max)}), es. {string.Join(", ", foreign.Take(3))}");
        }
    }

    private static readonly string[] NoteNames = { "Do", "Do#", "Re", "Re#", "Mi", "Fa", "Fa#", "Sol", "Sol#", "La", "La#", "Si" };
    private static string NoteName(int midi) => $"{NoteNames[((midi % 12) + 12) % 12]}{midi / 12 - 1} ({midi})";
    private static bool IsSharpNote(int midi) => (((midi % 12) + 12) % 12) is 1 or 3 or 6 or 8 or 10;

    /// <summary>
    /// Every drawn key goes down for the note it shows (18 Dec 2026: Azzio's first octave has no C#, the converter numbered
    /// the drawn keys one after the other and every key from D up lit its right-hand neighbour, Z = C lit the C#): no note
    /// twice, no key for a note the keyboard does not have, and a key drawn short (a sharp) plays a sharp, a long one a natural.
    /// </summary>
    private static void CheckKeyNotes(GoManualItem m, ManualControl? manual, string tag, Action<string> fail)
    {
        if (m.Keys.Count == 0) return;
        var twice = m.Keys.GroupBy(k => k.MidiNote).Where(g => g.Count() > 1).Select(g => NoteName(g.Key)).ToList();
        if (twice.Count > 0) fail($"{tag}: {twice.Count} note con due tasti disegnati, es. {string.Join(", ", twice.Take(3))}");
        if (manual != null)
        {
            int first = manual.FirstAccessibleMidiNote, last = first + manual.AccessibleKeyCount - 1;
            var dead = m.Keys.Where(k => k.MidiNote < first || k.MidiNote > last).Select(k => NoteName(k.MidiNote)).ToList();
            if (dead.Count > 0) fail($"{tag}: {dead.Count} tasti disegnati per note che la tastiera non ha ({NoteName(first)}-{NoteName(last)}), es. {string.Join(", ", dead.Take(3))}");
        }
        // shape against note: only on a manual (pedal sharps are often as long as the naturals, Buckeburg) whose keys come in
        // two lengths; the two end keys have pictures of their own and are left out (a slip moves every key after it anyway)
        if (m.OdfManual == 0 || m.Keys.Count < 4) return;
        int tall = m.Keys.Max(k => k.Rect.Height);
        var shortKeys = m.Keys.Select(k => k.Rect.Height < tall * 0.85).ToList();
        int shorts = shortKeys.Count(s => s);
        if (shorts == 0 || shorts == m.Keys.Count) return;
        // a key under a third of the others is an invisible stand-in (Noordbroek's top keys: 1-pixel pictures over the background)
        var wrong = m.Keys.Select((k, i) => (Key: k, Index: i)).Where(x => x.Index > 0 && x.Index < m.Keys.Count - 1 && x.Key.Rect.Height >= tall / 3
                && shortKeys[x.Index] != IsSharpNote(x.Key.MidiNote) && !IsShortOctaveKey(x.Index, shortKeys[x.Index], x.Key.MidiNote))
            .Select(x => $"tasto {x.Index + 1} disegnato {(shortKeys[x.Index] ? "diesis" : "naturale")} suona {NoteName(x.Key.MidiNote)}").ToList();
        if (wrong.Count > 0) fail($"{tag}: {wrong.Count} tasti su {m.Keys.Count} suonano una nota diversa da quella disegnata, es. {string.Join("; ", wrong.Take(3))}");
    }

    /// <summary>
    /// The short octave of old organs (28 Dec 2026: Kdousov and Norrfjärden were called faulty for it): in the first octave
    /// the keys that look like F sharp and G sharp play D and E, as the builder made them. Only there, only those two notes.
    /// </summary>
    internal static bool IsShortOctaveKey(int index, bool drawnSharp, int midiNote) =>
        index < 12 && drawnSharp && ((midiNote % 12) + 12) % 12 is 2 or 4;

    private static bool SameName(string caption, string name)
    {
        static string Key(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        string a = Key(caption), b = Key(name);
        return a.Length == 0 || b.Length == 0 || a.Contains(b) || b.Contains(a) || Common(a, b) >= Math.Min(a.Length, b.Length) * 0.6;
    }

    private static int Common(string a, string b)
    {
        int best = 0;
        for (int i = 0; i < a.Length; i++)
            for (int j = 0; j < b.Length; j++)
            {
                int n = 0;
                while (i + n < a.Length && j + n < b.Length && a[i + n] == b[j + n]) n++;
                best = Math.Max(best, n);
            }
        return best;
    }

    private static double Overlap(LayoutRect a, LayoutRect b)
    {
        int w = Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X);
        int h = Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y);
        if (w <= 0 || h <= 0) return 0;
        double smaller = Math.Min((double)a.Width * a.Height, (double)b.Width * b.Height);
        return smaller <= 0 ? 0 : w * (double)h / smaller;
    }

    private static string Show(LayoutRect r) => $"{r.X},{r.Y} {r.Width}x{r.Height}";

    /// <summary>On the screen shot: the margins left and right of what is drawn must match (null = centred).</summary>
    private static string? Centring(string png)
    {
        using var bmp = new Bitmap(png);
        int w = bmp.PixelSize.Width, h = bmp.PixelSize.Height;
        var px = new byte[w * h * 4];
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(px, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { bmp.CopyPixels(new global::Avalonia.PixelRect(0, 0, w, h), handle.AddrOfPinnedObject(), px.Length, w * 4); }
        finally { handle.Free(); }
        // GoPanelView's surround (#1A1410) round the panel; anything else is the panel, a black one too
        bool Ground(int x, int y) { int i = (y * w + x) * 4; return Math.Abs(px[i + 2] - 0x1A) + Math.Abs(px[i + 1] - 0x14) + Math.Abs(px[i] - 0x10) < 6; }
        int left = w, right = -1, top = h, bottom = -1;
        for (int y = 0; y < h; y += 2)
            for (int x = 0; x < w; x += 2)
                if (!Ground(x, y)) { left = Math.Min(left, x); right = Math.Max(right, x); top = Math.Min(top, y); bottom = Math.Max(bottom, y); }
        if (right < 0) return "pannello vuoto";
        int ml = left, mr = w - 1 - right, mt = top, mb = h - 1 - bottom;
        if (Math.Abs(ml - mr) > w * 0.03 + 4) return $"margini sinistro {ml} e destro {mr} px";
        if (Math.Abs(mt - mb) > h * 0.03 + 4 && Math.Min(mt, mb) > 4) return $"margini sopra {mt} e sotto {mb} px";
        return null;
    }
}
