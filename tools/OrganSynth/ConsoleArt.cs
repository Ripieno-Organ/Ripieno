using System.IO;
using System.Runtime.InteropServices;
using Ripieno.Core.Models.Go;
using SkiaSharp;
using SkiaSharp.HarfBuzz;
using static Ripieno.OrganSynth.ItalianOrgan;
using Color = SkiaSharp.SKColor;

namespace Ripieno.OrganSynth;

/// <summary>
/// The console of the Organo Ripieno, drawn here and not taken from anybody: a walnut case with a façade of tin pipes in a
/// cusp, a gilded name board, porcelain-faced drawknobs on the two jambs (names in Palatino, the ripieno in Roman numerals,
/// colours by family as on Italian consoles), bone and ebony manuals, an oak pedalboard, a swell shoe.
/// Everything is a PNG beside the .organ, used by a normal GrandOrgue Panel000.
/// Drawn with SkiaSharp (was WPF until 1 Dec 2026) so the tool builds and runs on Linux and macOS too; the small Dc/Brush/Pen/Text
/// types at the end keep the WPF way of drawing (brushes relative to the shape's bounds, text placed by its top-left corner).
/// </summary>
internal static class ConsoleArt
{
    // 2.29:1, the shape of the window of the player (1920 x 830 under its bars): the picture fills it with no black bands at the sides
    // (22 Nov 2026, user: «ci sono ancora le barre nere laterali»). Only the ratio matters, the panel is scaled to the window.
    public const int W = 2560, H = 1120;
    // The knobs get most of the screen (they must be read at a glance); keys and pedals are kept small
    private static int Knob = 158, Cell = 172, Cols = 4;   // fitted to the stops of the organ in Draw
    private const int Heading = 58;
    private const int NatW = 19, NatH = 80, SharpW = 11, SharpH = 46, Notch = 6;
    // The pedalboard is as wide as a manual (user: «la pedaliera è più grande della tastiera, deve essere uguale»): 36 units of PedW
    private const int PedW = 17, PedNatH = 120, PedSharpH = 76;
    private const int ManualX0 = (W - 32 * NatW) / 2;
    private const int PedalY = H - 36 - PedNatH;                       // the bed ends 16 px above the bottom
    private const int ManualGap = 118;
    private const int Manual1Y = PedalY - 52 - 14 - NatH - 8;          // room for the PEDALE label between manual and pedalboard
    private static readonly int[] ManualY = [0, Manual1Y, Manual1Y - ManualGap, Manual1Y - 2 * ManualGap]; // by GrandOrgue manual number: I lowest, III highest
    private const int TopBar = 22, JambTop = 30, JambX = 40;
    private const int ShoeW = 60, ShoeH = 100;
    private const string Img = "Immagini";

    // Palatino Linotype on Windows; its metric clones elsewhere (URW P052 / TeX Gyre Pagella on Linux, Palatino on macOS)
    private static readonly string[] SerifFamilies = ["Palatino Linotype", "Palatino", "P052", "URW Palladio L", "TeX Gyre Pagella", "Book Antiqua"];

    public static GoPanel Build(GoOrgan organ, string folder)
    {
        try { return Draw(organ, folder); }
        catch (Exception e) { throw new InvalidOperationException("Disegno della console non riuscito", e); }
    }

    private static GoPanel Draw(GoOrgan organ, string folder)
    {
        string dir = Path.Combine(folder, Img);
        Directory.CreateDirectory(dir);
        var panel = new GoPanel { Name = OrganName, HasPedals = true, ScreenWidth = W, ScreenHeight = H, DrawstopCols = 2, DrawstopRows = 1 };

        // Where every knob goes. The number of columns and the side of the couplers are chosen so that the knobs come out as large as the
        // screen allows (21 Nov 2026, user: «ingrandendo il più possibile i registri»)
        var ped = Knobs(organ, 0); var pos = Knobs(organ, 1); var grand = Knobs(organ, 2); var expr = Knobs(organ, 3);
        // the couplers and the tremulant are the third group of the left jamb, knobs as big as the stops' (user, 22 Nov 2026:
        // «le unioni in basso a sinistra, di ugual dimensioni degli altri»): the middle keeps only desk, manuals and pedalboard
        var centre = CouplerKnobs(organ);
        centre.Add(new KnobSpec(PanelElementType.Tremulant, 0, 1, "Tremolo", "", Kind.Accessorio, "Tremolo"));
        const int middleMin = 800;   // the manuals with their cheeks, the pedalboard and the swell shoe beside it
        int avail = H - (JambTop + 12) - 22, jambMax = (W - middleMin) / 2 - JambX - 30;
        int bestCols = 4, bestCell = 0;
        foreach (int cols in new[] { 4, 5, 6, 7 })
        {
            int Rows(params List<KnobSpec>[] g) => g.Sum(k => (k.Count + cols - 1) / cols);
            int cell = Math.Min(jambMax / cols, Math.Min((avail - 3 * (Heading + 4)) / Math.Max(1, Rows(ped, pos, centre)), (avail - 2 * (Heading + 4)) / Math.Max(1, Rows(grand, expr))));
            if (cell >= bestCell) { bestCell = cell; bestCols = cols; }   // a tie goes to more columns: the knobs spread to the sides
        }
        Cols = bestCols; Cell = bestCell; Knob = bestCell - 14;
        var leftGroups = new List<(string Title, List<KnobSpec> Knobs)> { ("PEDALE", ped), ("POSITIVO", pos), ("UNIONI  ·  TREMOLO", centre) };
        var rightGroups = new List<(string Title, List<KnobSpec> Knobs)> { ("GRAND'ORGANO", grand), ("ESPRESSIVO", expr) };
        var headings = new List<(string Text, double X, double Y)>();
        var placed = new List<(KnobSpec Spec, int X, int Y)>();
        void Jamb(List<(string Title, List<KnobSpec> Knobs)> groups, int x0, int y0)
        {
            int y = y0;
            foreach (var (title, knobs) in groups)
            {
                headings.Add((title, x0 + Cols * Cell / 2.0, y + Heading / 2.0));
                y += Heading;
                for (int i = 0; i < knobs.Count; i++)
                {
                    int row = i / Cols, col = i % Cols;
                    // a short last row is centred
                    int inRow = Math.Min(Cols, knobs.Count - row * Cols);
                    int x = x0 + (Cols - inRow) * Cell / 2 + col * Cell + (Cell - Knob) / 2;
                    placed.Add((knobs[i], x, y + row * Cell + (Cell - Knob) / 2));
                }
                y += (knobs.Count + Cols - 1) / Cols * Cell + 4;
            }
        }
        int jambW = Cols * Cell;
        Jamb(leftGroups, JambX, JambTop + 12);
        Jamb(rightGroups, W - JambX - jambW, JambTop + 12);
        Console.WriteLine($"  console {W}x{H}: {Cols} colonne, pomelli {Knob} px");

        // Background
        string background = Path.Combine(dir, "Console.png");
        Save(background, W, H, dc => Background(dc, headings, jambW));
        panel.Images.Add(new GoPanelImage { ImagePath = Rel(background), PositionX = 0, PositionY = 0, Width = W, Height = H });

        // Knobs
        foreach (var (spec, x, y) in placed)
        {
            string baseName = Path.Combine(dir, "Registri", Safe(spec.File));
            Directory.CreateDirectory(Path.GetDirectoryName(baseName)!);
            Save(baseName + "-off.png", Knob, Knob, dc => DrawKnob(dc, spec, pulled: false));
            Save(baseName + "-on.png", Knob, Knob, dc => DrawKnob(dc, spec, pulled: true));
            var el = new GoPanelElement
            {
                ElementType = spec.Type, ManualIndex = spec.Manual, ElementIndex = spec.Index,
                PositionX = x, PositionY = y, Width = Knob, Height = Knob,
                ImageOn = Rel(baseName + "-on.png"), ImageOff = Rel(baseName + "-off.png"), LabelText = "",
                MouseRectLeft = 6, MouseRectTop = 6, MouseRectWidth = Knob - 12, MouseRectHeight = Knob - 12,
            };
            el.ExtraSettings["MouseRadius"] = "0";
            panel.Elements.Add(el);
        }

        // Pedalboard FIRST, then the manuals: GrandOrgue (and Ripieno's layout, GoManualControl) takes the first Manual element
        // of a panel with HasPedals as the pedal and lays its keys out as pedals. With the pedal last (19 Nov 2026) the Positivo
        // came out as a pedalboard (sharps taking room, a keyboard twice as wide) and the pedal as a manual (sharps on top of the
        // naturals, squeezed into a third of its bed); the preview did not show it, it reads ManualIndex instead
        var keys = KeyImages(dir);
        {
            var el = new GoPanelElement { ElementType = PanelElementType.Manual, ManualIndex = 0, PositionX = PedalX(), PositionY = PedalY };
            foreach (var kv in keys.Pedal) el.ExtraSettings[kv.Key] = kv.Value;
            panel.Elements.Add(el);
        }
        for (int m = 1; m <= 3; m++)
        {
            var div = Divisions[m];
            int naturals = Enumerable.Range(div.First, div.Keys).Count(k => !IsSharp(k));
            var el = new GoPanelElement { ElementType = PanelElementType.Manual, ManualIndex = m, PositionX = (W - naturals * NatW) / 2, PositionY = ManualY[m] };
            foreach (var kv in keys.Manual) el.ExtraSettings[kv.Key] = kv.Value;
            el.ExtraSettings["DisplayKeys"] = div.Keys.ToString();
            el.ExtraSettings["DisplayFirstNote"] = div.First.ToString();
            panel.Elements.Add(el);
        }

        // Swell shoe of the Espressivo, right of the pedalboard
        {
            var el = new GoPanelElement { ElementType = PanelElementType.Enclosure, ElementIndex = 1, PositionX = ShoeX, PositionY = ShoeY, Width = ShoeW, Height = ShoeH, LabelText = "" };
            for (int s = 0; s < 8; s++)
            {
                string p = Path.Combine(dir, "Pedaliera", $"espressione-{s}.png");
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                int stage = s;
                Save(p, ShoeW, ShoeH, dc => SwellShoe(dc, stage / 7.0));
                el.Bitmaps.Add(Rel(p));
            }
            el.MouseRectLeft = 0; el.MouseRectTop = 0; el.MouseRectWidth = ShoeW; el.MouseRectHeight = ShoeH;
            panel.Elements.Add(el);
        }
        Preview(organ, panel, folder, Path.Combine(dir, "anteprima.png"));
        return panel;

        string Rel(string full) => Path.GetRelativePath(folder, full);
    }

    /// <summary>
    /// The panel as a player draws it, with a registration drawn and a chord held, laid out by Ripieno's own key rules
    /// (ManualKeyLayout): to look at the console without opening a window.
    /// </summary>
    private static void Preview(GoOrgan organ, GoPanel panel, string folder, string path)
    {
        var loaded = new Dictionary<string, SKImage>(StringComparer.OrdinalIgnoreCase);
        SKImage Load(string rel)
        {
            if (!loaded.TryGetValue(rel, out var b))
                loaded[rel] = b = SKImage.FromEncodedData(Path.Combine(folder, rel)) ?? throw new IOException("Immagine non leggibile: " + rel);
            return b;
        }
        var held = new HashSet<int> { 48, 52, 55, 60, 64 };
        // the first Manual element is the pedal, whatever ManualIndex says: the rule GrandOrgue and Ripieno lay keys out by
        var pedalElement = panel.Elements.FirstOrDefault(e => e.ElementType == PanelElementType.Manual);
        int n = 0;
        Save(path, W, H, dc =>
        {
            foreach (var img in panel.Images) dc.DrawImage(Load(img.ImagePath), new Rect(img.PositionX, img.PositionY, img.Width, img.Height));
            foreach (var el in panel.Elements)
            {
                if (el.ElementType == PanelElementType.Manual)
                {
                    var manual = organ.Manuals[el.ManualIndex];
                    var keys = Ripieno.Core.Models.Go.ManualKeyLayout.Compute(el, manual, ReferenceEquals(el, pedalElement), rel =>
                    {
                        var b = Load(rel);
                        return (b.Width, b.Height);
                    });
                    // naturals first, then the sharps over them, as GrandOrgue does
                    foreach (var k in keys.OrderBy(k => k.IsSharp && el.ManualIndex != 0))
                    {
                        bool down = el.ManualIndex == 2 && held.Contains(k.Note) || el.ManualIndex == 0 && k.Note == 36;
                        string? file = down ? k.ImageOn : k.ImageOff;
                        if (file != null) dc.DrawImage(Load(file), new Rect(el.PositionX + k.X, el.PositionY + k.Y, k.Width, k.Height));
                    }
                }
                else if (el.ElementType == PanelElementType.Enclosure)
                    dc.DrawImage(Load(el.Bitmaps[5]), new Rect(el.PositionX, el.PositionY, el.Width, el.Height));
                else
                {
                    // a plenum drawn on the Grand'Organo and a few others
                    bool on = el.ElementType == PanelElementType.Stop && (el.ManualIndex == 2 && el.ElementIndex <= 6 || el.ManualIndex == 0 && el.ElementIndex <= 2)
                              || (n++ % 7 == 3);
                    dc.DrawImage(Load(on ? el.ImageOn! : el.ImageOff!), new Rect(el.PositionX, el.PositionY, el.Width, el.Height));
                }
            }
        });
        foreach (var b in loaded.Values) b.Dispose();
    }

    private sealed record KnobSpec(PanelElementType Type, int Manual, int Index, string Line1, string Line2, Kind Kind, string File, bool Numeral = false);

    private static readonly Dictionary<string, string> Numerals = new()
    {
        ["Decimaquinta"] = "XV", ["Decimanona"] = "XIX", ["Vigesimaseconda"] = "XXII", ["Vigesimasesta"] = "XXVI",
        ["Vigesimanona"] = "XXIX", ["Trigesimaterza"] = "XXXIII", ["Trigesimasesta"] = "XXXVI",
        ["Quintadecima"] = "XV", ["XXXIII-VI"] = "XXXIII-VI", ["Due di pieno"] = "II ½",
    };

    private static List<KnobSpec> Knobs(GoOrgan organ, int manual)
    {
        var div = Divisions[manual];
        var list = new List<KnobSpec>();
        for (int i = 0; i < div.Stops.Length; i++)
        {
            var s = div.Stops[i];
            bool numeral = Numerals.TryGetValue(s.Name, out var roman);
            list.Add(new KnobSpec(PanelElementType.Stop, manual, i + 1, numeral ? roman! : s.Name, s.Feet, s.Kind, $"{div.Name} {s.FullName}", numeral));
        }
        return list;
    }

    private static List<KnobSpec> CouplerKnobs(GoOrgan organ)
    {
        var list = new List<KnobSpec>();
        foreach (int m in new[] { 2, 1, 0 })
            for (int i = 0; i < organ.Manuals[m].Couplers.Count; i++)
            {
                string name = organ.Manuals[m].Couplers[i].Name;
                list.Add(new KnobSpec(PanelElementType.Coupler, m, i + 1, "Unione", name["Unione ".Length..], Kind.Unione, name));
            }
        return list;
    }

    // ------------------------------------------------------------------ drawing helpers

    private static void Save(string path, int w, int h, Action<Dc> draw)
    {
        // 1 unit = 1 pixel (the WPF version rendered at 96 dpi), premultiplied BGRA as WPF's Pbgra32
        using var surface = NewSurface(w, h);
        surface.Canvas.Clear(SKColors.Transparent);
        draw(new Dc(surface.Canvas));
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var f = File.Create(path);
        data.SaveTo(f);
    }

    private static Color C(byte r, byte g, byte b, byte a = 255) => new(r, g, b, a);
    private static Brush B(Color c) => Brush.Solid(c);

    private static TextLine Text(string s, double size, Color color, int weight, bool italic = false) => new(s, Face(weight, italic), size, color);

    /// <summary>A soft round shadow: rings of falling darkness.</summary>
    private static void Shadow(Dc dc, Point c, double r, double blur, double alpha)
    {
        double inner = r / (r + blur);
        var g = Brush.Radial(new(0.5, 0.5), new(0.5, 0.5), 0.5, 0.5,
            (C(0, 0, 0, (byte)(alpha * 255)), 0), (C(0, 0, 0, (byte)(alpha * 200)), inner), (C(0, 0, 0, 0), 1));
        dc.DrawEllipse(g, null, c, r + blur, r + blur);
    }

    // ------------------------------------------------------------------ the knob

    private static Color InkOf(Kind k) => k switch
    {
        Kind.Principale => C(22, 18, 16),
        Kind.Flauto => C(24, 78, 40),
        Kind.Mutazione => C(28, 52, 118),
        Kind.Ancia => C(160, 22, 22),
        Kind.Unione => C(92, 36, 104),
        _ => C(110, 70, 10),
    };

    /// <summary>
    /// One knob, off or on. 20 Nov 2026, user: «gli stop non si accendono ma aumentano solo di dimensione, fa in modo che si
    /// accendono come lampadina»: the knob keeps its size, an engaged one lights up like a lamp (warm glowing porcelain, a
    /// halo around it, a bright collar) and an off one is a shade dimmer, so the two read apart at a glance.
    /// </summary>
    private static void DrawKnob(Dc dc, KnobSpec spec, bool pulled)
    {
        // drawn on a 112 px grid, scaled to the knob size
        dc.PushScale(Knob / 112.0);
        var c = new Point(56, 56);
        const double face = 41;
        if (pulled)
        {
            // the halo: warm light spilling onto the jamb around the knob
            var halo = Brush.Radial(new(0.5, 0.5), new(0.5, 0.5), 0.5, 0.5,
                (C(255, 214, 120, 230), 0.70), (C(255, 180, 70, 120), 0.84), (C(255, 160, 40, 0), 1));
            dc.DrawEllipse(halo, null, c, 56, 56);
        }
        // the collar in the jamb: a gilded ring with a dark hole, bright when the knob is lit
        dc.DrawEllipse(B(C(20, 12, 8, 200)), null, c, 47, 47);
        var gold = pulled
            ? Brush.Linear(new(0.2, 1), new(0.8, 0), (C(230, 170, 70), 0), (C(250, 206, 110), 0.5), (C(255, 240, 190), 1))
            : Brush.Linear(new(0.2, 1), new(0.8, 0), (C(120, 84, 28), 0), (C(176, 130, 52), 0.5), (C(236, 200, 120), 1));
        dc.DrawEllipse(null, new Pen(gold, pulled ? 3.5 : 3), c, 46, 46);
        Shadow(dc, new Point(c.X + 2, c.Y + 3), face, 4, pulled ? 0.25 : 0.5);

        // the ebony ring around the porcelain
        var ebony = pulled
            ? Brush.Radial(new(0.35, 0.3), new(0.5, 0.5), 0.6, 0.6, (C(150, 104, 52), 0), (C(40, 24, 10), 1))
            : Brush.Radial(new(0.35, 0.3), new(0.5, 0.5), 0.6, 0.6, (C(86, 64, 50), 0), (C(10, 6, 4), 1));
        dc.DrawEllipse(ebony, null, c, face, face);
        // the porcelain face: lit from within when on (warm lamp light, brightest in the middle), plain and dimmer when off
        double pr = face - 6;
        var porcelain = pulled
            ? Brush.Radial(new(0.5, 0.45), new(0.5, 0.48), 0.6, 0.6,
                (C(255, 255, 236), 0), (C(255, 244, 190), 0.5), (C(255, 214, 120), 0.86), (C(236, 170, 70), 1))
            : Brush.Radial(new(0.36, 0.3), new(0.45, 0.42), 0.62, 0.62,
                (C(232, 228, 218), 0), (C(214, 207, 192), 0.45), (C(188, 178, 160), 0.88), (C(150, 138, 118), 1));
        dc.DrawEllipse(porcelain, new Pen(B(pulled ? C(255, 200, 110, 220) : C(120, 100, 70, 160)), pulled ? 1.4 : 0.8), c, pr, pr);
        // thin coloured ring of the family, as on old Italian knobs
        dc.DrawEllipse(null, new Pen(B(InkOf(spec.Kind).WithAlpha(150)), 1.2), c, pr - 4, pr - 4);

        // the lettering
        var ink = InkOf(spec.Kind);
        const double scale = 1;   // the same lettering on and off: the light tells them apart, not the size
        double maxW = (pr - 4) * 2;
        if (spec.Numeral)
        {
            var big = Fit(spec.Line1, 30 * scale, maxW * 0.86, ink, FontWeights.Black);
            var feet = Text(spec.Line2, 16 * scale, ink, FontWeights.Bold, FontStyles.Italic);
            dc.DrawText(big, new Point(c.X - big.Width / 2, c.Y - big.Height / 2 - 9 * scale));
            dc.DrawText(feet, new Point(c.X - feet.Width / 2, c.Y + 10 * scale));
        }
        else
        {
            var lines = Split(spec.Line1);
            var formatted = lines.Select(l => Fit(l, 17 * scale, maxW * (lines.Count > 1 ? 0.74 : 0.86), ink, FontWeights.Black)).ToList();
            var feet = spec.Line2.Length > 0 ? Text(spec.Line2, (spec.Kind == Kind.Unione ? 17 : 16) * scale, ink, FontWeights.Bold, spec.Kind == Kind.Unione ? FontStyles.Normal : FontStyles.Italic) : null;
            double total = formatted.Sum(f => f.Height * 0.86) + (feet != null ? feet.Height * 0.9 + 2 : 0);
            double y = c.Y - total / 2;
            foreach (var f in formatted)
            {
                dc.DrawText(f, new Point(c.X - f.Width / 2, y));
                y += f.Height * 0.86;
            }
            if (feet != null) dc.DrawText(feet, new Point(c.X - feet.Width / 2, y + 2));
        }
        // the glaze: a soft highlight top left
        var glaze = Brush.Radial(new(0.3, 0.22), new(0.32, 0.25), 0.38, 0.3,
            (C(255, 255, 255, pulled ? (byte)150 : (byte)90), 0), (C(255, 255, 255, 0), 1));
        dc.DrawEllipse(glaze, null, c, pr, pr);
        dc.Pop();
    }

    private static List<string> Split(string name)
    {
        string upper = name.ToUpperInvariant();
        var words = upper.Split(' ');
        // one long word goes on two lines, broken after a vowel near its middle (CONTRAB-BASSO, PRINCI-PALE)
        if (words.Length == 1) return upper.Length > 7 ? Hyphenate(upper) : [upper];
        if (words.Length == 2) return [words[0], words[1]];
        // "Flauto in VIII" -> "FLAUTO" / "IN VIII"
        return [words[0], string.Join(' ', words.Skip(1))];
    }

    /// <summary>Italian syllables: V-CV, VC-CV (BOM-BARDA, COR-NETTO), but V-CCV before br/tr/pl... and s+consonant.</summary>
    private static List<string> Hyphenate(string w)
    {
        const string vowels = "AEIOU";
        string[] together = ["BR", "CR", "DR", "FR", "GR", "PR", "TR", "VR", "BL", "CL", "FL", "GL", "PL", "CH", "GH", "GN", "SC"];
        var cuts = new List<int>();
        for (int i = 1; i < w.Length - 2; i++)
        {
            if (!vowels.Contains(w[i - 1]) || vowels.Contains(w[i])) continue;
            if (vowels.Contains(w[i + 1])) { cuts.Add(i); continue; }
            string pair = w.Substring(i, 2);
            cuts.Add(w[i] == 'S' || together.Contains(pair) ? i : i + 1);
        }
        cuts.RemoveAll(c => c < 2 || c > w.Length - 3);
        if (cuts.Count == 0) return [w];
        int best = cuts.MinBy(c => Math.Abs(c - w.Length / 2.0));
        return [w[..best] + "-", w[best..]];
    }

    private static TextLine Fit(string s, double size, double maxWidth, Color ink, int weight)
    {
        var t = Text(s, size, ink, weight);
        while (t.Width > maxWidth && size > 6) { size -= 0.5; t = Text(s, size, ink, weight); }
        return t;
    }

    // ------------------------------------------------------------------ background: case, façade, jambs

    private static void Background(Dc dc, List<(string Text, double X, double Y)> headings, int jambW)
    {
        // the church behind: deep warm dark
        var church = Brush.Linear(C(28, 20, 16), C(8, 6, 5), 90);
        dc.DrawRectangle(church, null, new Rect(0, 0, W, H));

        // the whole console in walnut, a cornice on top with the gilded name board
        dc.DrawImage(Wood(W, H, vertical: true, seed: 11, dark: 1.0), new Rect(0, 0, W, H));
        dc.DrawImage(Wood(W, TopBar, vertical: false, seed: 5, dark: 0.7), new Rect(0, 0, W, TopBar));
        GoldRule(dc, TopBar - 4);

        // the name of the organ, bottom right, no frame, flush right, in italics (user, 22 Nov 2026)
        {
            double right = W - JambX + 8;
            var name = Text("Organo Ripieno Fourier", 40, C(244, 210, 128), FontWeights.SemiBold, FontStyles.Italic);
            var sub = Text("Suono ricostruito dalle armoniche", 25, C(226, 190, 112), FontWeights.Normal, FontStyles.Italic);
            double y = H - 22 - sub.Height - 6 - name.Height;
            dc.DrawText(Text("Organo Ripieno Fourier", 40, C(10, 6, 2), FontWeights.SemiBold, FontStyles.Italic), new Point(right - name.Width + 1.5, y + 1.5));
            dc.DrawText(name, new Point(right - name.Width, y));
            dc.DrawText(Text("Suono ricostruito dalle armoniche", 25, C(10, 6, 2), FontWeights.Normal, FontStyles.Italic), new Point(right - sub.Width + 1, y + name.Height + 7));
            dc.DrawText(sub, new Point(right - sub.Width, y + name.Height + 6));
        }

        // music desk above the manuals
        var desk = new Rect(ManualX0 - 20, JambTop + 14, 32 * NatW + 40, ManualY[3] - JambTop - 14 - 90);
        dc.DrawRectangle(Brush.Linear(C(0, 0, 0, 110), C(0, 0, 0, 40), 90), null, desk);
        dc.DrawRectangle(null, new Pen(GoldBrush(), 2), desk);
        dc.DrawRectangle(null, new Pen(B(C(0, 0, 0, 120)), 1.5), new Rect(desk.X + 8, desk.Y + 8, desk.Width - 16, desk.Height - 16));
        CarveDesk(dc, desk);
        var ledge = new Rect(desk.X - 10, desk.Bottom - 6, desk.Width + 20, 22);
        dc.DrawImage(Wood((int)ledge.Width, 22, false, 8, 0.6), ledge);
        dc.DrawRectangle(null, new Pen(GoldBrush(), 1.2), ledge);

        // keyboard well, darker and recessed
        var well = new Rect(ManualX0 - 40, ManualY[3] - 40, 32 * NatW + 80, ManualY[1] + NatH - ManualY[3] + 60);
        dc.DrawRectangle(Brush.Linear(C(0, 0, 0, 150), C(0, 0, 0, 60), 90), null, well);
        dc.DrawRectangle(null, new Pen(GoldBrush(), 2), new Rect(well.X - 3, well.Y - 3, well.Width + 6, well.Height + 6));
        // key cheeks of each manual and the name strips
        string[] names = ["", "I  ·  POSITIVO", "II  ·  GRAND'ORGANO", "III  ·  ESPRESSIVO"];
        for (int m = 1; m <= 3; m++)
        {
            int y = ManualY[m];
            var slip = new Rect(ManualX0 - 8, y - 34, 32 * NatW + 16, 32);
            dc.DrawImage(Wood((int)slip.Width, 32, false, 20 + m, 0.55), slip);
            dc.DrawRectangle(null, new Pen(B(C(0, 0, 0, 120)), 1), slip);
            var label = Text(names[m], 25, C(250, 220, 142), FontWeights.Bold);
            dc.DrawText(Text(names[m], 25, C(10, 6, 2), FontWeights.Bold), new Point(W / 2 - label.Width / 2 + 1.2, y - 34 + (32 - label.Height) / 2 + 1.2));
            dc.DrawText(label, new Point(W / 2 - label.Width / 2, y - 34 + (32 - label.Height) / 2));
            // cheeks
            foreach (double x in new[] { ManualX0 - 32.0, ManualX0 + 32 * NatW + 2.0 })
            {
                dc.DrawImage(Wood(30, NatH + 4, true, 30 + m, 0.75), new Rect(x, y - 2, 30, NatH + 4));
                dc.DrawRectangle(null, new Pen(B(C(0, 0, 0, 140)), 1), new Rect(x, y - 2, 30, NatH + 4));
            }
            // shadow of the keys on the bed
            dc.DrawRectangle(B(C(0, 0, 0, 90)), null, new Rect(ManualX0, y + NatH, 32 * NatW, 8));
        }

        // jambs: panels a shade lighter with a gilded frame, headings in gold
        foreach (double x in new[] { JambX - 30.0, W - JambX - jambW - 30.0 })
        {
            var r = new Rect(x, JambTop, jambW + 60, H - JambTop - 10);
            dc.DrawRectangle(Brush.Linear(C(255, 230, 200, 18), C(0, 0, 0, 60), 0), null, r);
            dc.DrawRectangle(null, new Pen(GoldBrush(), 2.5), r);
            dc.DrawRectangle(null, new Pen(B(C(0, 0, 0, 120)), 1.5), new Rect(r.X + 6, r.Y + 6, r.Width - 12, r.Height - 12));
        }
        foreach (var (text, x, y) in headings)
        {
            var t = Text(text, 42, C(252, 222, 140), FontWeights.Bold);
            dc.DrawText(Text(text, 42, C(10, 6, 2), FontWeights.Bold), new Point(x - t.Width / 2 + 1.5, y - t.Height / 2 + 1.5));
            dc.DrawText(t, new Point(x - t.Width / 2, y - t.Height / 2));
            double reach = jambW / 2.0 - 16;
            dc.DrawLine(new Pen(GoldBrush(), 1.5), new Point(x - reach, y + 18), new Point(x - t.Width / 2 - 16, y + 18));
            dc.DrawLine(new Pen(GoldBrush(), 1.5), new Point(x + t.Width / 2 + 16, y + 18), new Point(x + reach, y + 18));
        }

        // pedalboard bed
        int px = PedalX(), pw = PedalWidth();
        var bed = new Rect(px - 14, PedalY - 20, pw + 28, PedNatH + 40);
        dc.DrawRectangle(Brush.Linear(C(20, 12, 8), C(48, 30, 18), 90), null, bed);
        dc.DrawRectangle(null, new Pen(GoldBrush(), 1.5), bed);
        void Label(string s, double size, double x, double y)
        {
            dc.DrawText(Text(s, size, C(10, 6, 2), FontWeights.Bold), new Point(x + 1.2, y + 1.2));
            dc.DrawText(Text(s, size, C(250, 220, 142), FontWeights.Bold), new Point(x, y));
        }
        Label("PEDALE", 27, px - 14, PedalY - 54);
        // the shoe's name above it, centred on it, as wide as the room beside the pedalboard allows
        double esize = 17;
        var exp = Text("ESPRESSIONE", esize, C(0, 0, 0), FontWeights.Bold);
        while (exp.Width > ShoeW + 36 && esize > 10) exp = Text("ESPRESSIONE", esize -= 0.5, C(0, 0, 0), FontWeights.Bold);
        Label("ESPRESSIONE", esize, ShoeX + ShoeW / 2.0 - exp.Width / 2, ShoeY - 26);
    }

    // ------------------------------------------------------------------ the music desk: a carved crucifix and the IHS in its sun

    private static SKImage? grain;

    /// <summary>
    /// A shape carved in relief: a soft shadow, a light edge up-left and a dark edge down-right under the face (the bevel),
    /// the face in honey-coloured wood with a veil of grain over it.
    /// </summary>
    private static void Carve(Dc dc, SKPath g, Color top, Color bottom)
    {
        SKPath Moved(double dx, double dy) { var c = new SKPath(g); c.Offset((float)dx, (float)dy); return c; }
        dc.DrawGeometry(B(C(0, 0, 0, 130)), null, Moved(4, 5));
        dc.DrawGeometry(B(C(255, 226, 172, 210)), null, Moved(-1.6, -1.6));
        dc.DrawGeometry(B(C(36, 20, 6, 235)), null, Moved(1.6, 1.6));
        dc.DrawGeometry(Brush.Linear(new(0, 0), new(1, 1), (top, 0), (bottom, 1)), new Pen(B(C(60, 34, 12, 150)), 0.8), g);
        grain ??= Wood(256, 256, true, 91, 1.0);
        // the grain tiled from the picture's origin, as WPF's ImageBrush with an absolute 256 px viewport
        dc.DrawGeometry(Brush.Tiled(grain, 0.32), null, g);
    }

    private static SKPath Bar(Point a, Point b, double width)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
        dx /= len; dy /= len;
        double nx = -dy * width / 2, ny = dx * width / 2;
        var path = Poly(new(a.X + nx, a.Y + ny), new(b.X + nx, b.Y + ny), new(b.X - nx, b.Y - ny), new(a.X - nx, a.Y - ny));
        path.AddPath(Circle(a, width / 2));
        path.AddPath(Circle(b, width / 2));
        return path;
    }

    private static SKPath Poly(params Point[] pts)
    {
        var path = new SKPath { FillType = SKPathFillType.Winding };
        path.MoveTo(pts[0].Sk);
        foreach (var p in pts.Skip(1)) path.LineTo(p.Sk);
        path.Close();
        return path;
    }

    private static SKPath Circle(Point c, double r)
    {
        var path = new SKPath { FillType = SKPathFillType.Winding };
        path.AddOval(new Rect(c.X - r, c.Y - r, 2 * r, 2 * r).Sk);
        return path;
    }

    private static void CarveDesk(Dc dc, Rect desk)
    {
        Color honey1 = C(226, 176, 108), honey2 = C(150, 100, 50), pale1 = C(240, 196, 130), pale2 = C(176, 122, 64);

        // ---- the IHS in its sun, in the middle of the desk (user, 22 Nov 2026: no crucifix, the sun at the centre)
        var mc = new Point(desk.X + desk.Width / 2, desk.Y + desk.Height / 2);
        Point Q(double r, double deg) { double a = (deg - 90) * Math.PI / 180; return new Point(mc.X + r * Math.Cos(a), mc.Y + r * Math.Sin(a)); }
        // outer ring with the inscription
        var ring = Circle(mc, 154);
        ring.AddPath(Circle(mc, 112));
        ring.FillType = SKPathFillType.EvenOdd;
        Carve(dc, ring, honey1, honey2);
        const string words = "·  VOCATVM  EST  NOMEN  EIVS  IESVS  ·";
        double step = 360.0 / words.Length;
        for (int i = 0; i < words.Length; i++)
        {
            if (words[i] == ' ') continue;
            var ch = Text(words[i].ToString(), 24, C(60, 32, 8), FontWeights.Black);
            var chLight = Text(words[i].ToString(), 24, C(255, 226, 172, 190), FontWeights.Black);
            dc.PushTranslate(mc.X, mc.Y);
            dc.PushRotate(i * step);
            dc.DrawText(chLight, new Point(-ch.Width / 2 + 0.9, -133 - ch.Height / 2 + 0.9));
            dc.DrawText(ch, new Point(-ch.Width / 2, -133 - ch.Height / 2));
            dc.Pop(); dc.Pop();
        }
        // the sun: a recessed field, long and short rays, a raised boss in the middle
        dc.DrawEllipse(Brush.Radial(new(0.5, 0.5), new(0.5, 0.5), 0.5, 0.5, (C(110, 66, 28), 0), (C(60, 34, 12), 1)), new Pen(B(C(30, 16, 4)), 2), mc, 108, 108);
        var rays = new SKPath { FillType = SKPathFillType.Winding };
        for (int i = 0; i < 28; i++)
        {
            double a = i * 360.0 / 28, len = i % 2 == 0 ? 102 : 84;
            rays.AddPath(Poly(Q(56, a - 5.5), Q(len, a), Q(56, a + 5.5)));
        }
        Carve(dc, rays, pale1, pale2);
        var boss = Circle(mc, 62);
        Carve(dc, boss, pale1, honey2);
        // IHS, with the cross on the bar of the H and the three nails below
        var ihs = Text("IHS", 54, C(64, 34, 10), FontWeights.Black);
        var ihsLight = Text("IHS", 54, C(255, 226, 172, 200), FontWeights.Black);
        var tp = new Point(mc.X - ihs.Width / 2, mc.Y - ihs.Height / 2 + 12);
        dc.DrawText(ihsLight, new Point(tp.X + 1, tp.Y + 1));
        dc.DrawText(ihs, tp);
        var small = new SKPath { FillType = SKPathFillType.Winding };
        small.AddRect(new Rect(mc.X - 3.5, mc.Y - 54, 7, 32).Sk);
        small.AddRect(new Rect(mc.X - 11, mc.Y - 47, 22, 6.5).Sk);
        Carve(dc, small, honey1, honey2);
        for (int i = -1; i <= 1; i++)
            dc.DrawGeometry(B(C(64, 34, 10)), null, Poly(new Point(mc.X + i * 9 - 2.5, mc.Y + 42), new Point(mc.X + i * 9 + 2.5, mc.Y + 42), new Point(mc.X + i * 9, mc.Y + 54)));
    }

    private static Brush GoldBrush() => Brush.Linear(new(0, 0), new(1, 1), (C(150, 108, 40), 0), (C(196, 150, 66), 0.5), (C(244, 214, 140), 1));

    private static void GoldRule(Dc dc, double y)
    {
        var g = Brush.Linear(new(0, 0), new(0, 1), (C(120, 84, 30), 0), (C(200, 156, 70), 0.6), (C(250, 222, 150), 1));
        dc.DrawRectangle(g, null, new Rect(0, y, W, 4));
    }

    // ------------------------------------------------------------------ wood

    /// <summary>Walnut drawn from noise: long grain, rings bent by turbulence, fine pores, a coat of varnish.</summary>
    private static SKImage Wood(int w, int h, bool vertical, int seed, double dark)
    {
        w = Math.Max(1, w); h = Math.Max(1, h);
        var px = new byte[w * h * 4];
        var noise = new ValueNoise(seed);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double u = vertical ? x : y, v = vertical ? y : x;
                double turb = noise.Fbm(u * 0.012, v * 0.0016, 4);
                double ring = Math.Sin((u * 0.045 + turb * 9) * Math.PI);
                double fine = noise.Fbm(u * 0.35, v * 0.02, 2);
                double pore = noise.At(u * 1.3, v * 0.08) > 0.82 ? 0.75 : 1;
                double t = 0.5 + 0.32 * ring + 0.18 * (fine - 0.5);
                t = Math.Clamp(t, 0, 1);
                // dark walnut to warm brown
                double r = (46 + 70 * t) * pore * dark, g = (26 + 40 * t) * pore * dark, b = (14 + 22 * t) * pore * dark;
                int o = (y * w + x) * 4;
                px[o] = (byte)Math.Clamp(b, 0, 255); px[o + 1] = (byte)Math.Clamp(g, 0, 255); px[o + 2] = (byte)Math.Clamp(r, 0, 255); px[o + 3] = 255;
            }
        using var bmp = Pixels(w, h, px);
        // varnish: a broad soft sheen
        using var surface = NewSurface(w, h);
        var dc = new Dc(surface.Canvas);
        dc.DrawImage(bmp, new Rect(0, 0, w, h));
        var sheen = Brush.Linear(new(0, 0), vertical ? new(1, 0) : new(0, 1), (C(255, 236, 200, 34), 0), (C(255, 240, 210, 10), 0.4), (C(0, 0, 0, 40), 1));
        dc.DrawRectangle(sheen, null, new Rect(0, 0, w, h));
        return surface.Snapshot();
    }

    /// <summary>An opaque picture from its BGRA bytes.</summary>
    private static SKImage Pixels(int w, int h, byte[] px)
    {
        using var bitmap = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        Marshal.Copy(px, 0, bitmap.GetPixels(), px.Length);
        return SKImage.FromBitmap(bitmap);
    }

    private sealed class ValueNoise(int seed)
    {
        private readonly int _seed = seed * 7919 + 17;
        private double Hash(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + _seed * 2147483647);
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777215.0;
            }
        }
        public double At(double x, double y)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            double tx = x - xi, ty = y - yi;
            tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
            double a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
            return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty;
        }
        public double Fbm(double x, double y, int octaves)
        {
            double sum = 0, amp = 0.5, norm = 0;
            for (int i = 0; i < octaves; i++) { sum += amp * At(x, y); norm += amp; x *= 2.03; y *= 2.03; amp *= 0.5; }
            return sum / norm;
        }
    }

    // ------------------------------------------------------------------ keys

    private static readonly string[] KeyNames = ["C", "Cis", "D", "Dis", "E", "F", "Fis", "G", "Gis", "A", "Ais", "B"];
    private static bool IsSharp(int n) => (n % 12) is 1 or 3 or 6 or 8 or 10;

    private static (Dictionary<string, string> Manual, Dictionary<string, string> Pedal) KeyImages(string dir)
    {
        string keysDir = Path.Combine(dir, "Tastiere");
        Directory.CreateDirectory(keysDir);
        var manual = new Dictionary<string, string> { ["DisplayKeys"] = "54", ["DisplayFirstNote"] = "36" };
        var pedal = new Dictionary<string, string> { ["DisplayKeys"] = "30", ["DisplayFirstNote"] = "36" };
        string folder = Path.GetDirectoryName(dir)!;
        string Rel(string p) => Path.GetRelativePath(folder, p);

        foreach (var (prefix, note) in new[] { ("", -1), ("First", 36), ("Last", 89) })
            for (int n = 0; n < 12; n++)
            {
                if (note >= 0 && n != note % 12) continue;
                string name = prefix + KeyNames[n];
                bool sharp = IsSharp(n);
                bool left = !sharp && prefix != "First" && IsSharp((n + 11) % 12);
                bool right = !sharp && prefix != "Last" && IsSharp((n + 1) % 12);
                foreach (bool down in new[] { false, true })
                {
                    string file = Path.Combine(keysDir, $"{name}-{(down ? "giu" : "su")}.png");
                    if (sharp) Save(file, SharpW, SharpH, dc => SharpKey(dc, down));
                    else Save(file, NatW, NatH, dc => NaturalKey(dc, left, right, down));
                    manual[(down ? "ImageOn_" : "ImageOff_") + name] = Rel(file);
                }
                if (!sharp) manual["Width_" + name] = NatW.ToString();
                manual["Offset_" + name] = sharp ? (-SharpW / 2).ToString() : "0";
            }

        foreach (var (prefix, note) in new[] { ("", -1), ("First", 36), ("Last", 65) })
            for (int n = 0; n < 12; n++)
            {
                if (note >= 0 && n != note % 12) continue;
                string name = prefix + KeyNames[n];
                bool sharp = IsSharp(n);
                foreach (bool down in new[] { false, true })
                {
                    string file = Path.Combine(keysDir, $"Pedale-{name}-{(down ? "giu" : "su")}.png");
                    Save(file, PedW, PedNatH, dc => PedalKey(dc, sharp, down));
                    pedal[(down ? "ImageOn_" : "ImageOff_") + name] = Rel(file);
                }
            }
        return (manual, pedal);
    }

    private static void NaturalKey(Dc dc, bool notchLeft, bool notchRight, bool down)
    {
        // bone: warm ivory white, a little darker towards the player when pressed
        double l = notchLeft ? Notch : 0, r = NatW - (notchRight ? Notch : 0);
        var g = Poly(new(l + 0.5, 0), new(r - 0.5, 0), new(r - 0.5, SharpH + 2), new(NatW - 1, SharpH + 2),
            new(NatW - 1, NatH - 1), new(1, NatH - 1), new(1, SharpH + 2), new(l + 0.5, SharpH + 2));
        var bone = Brush.Linear(new(0, 0), new(0, 1),
            (down ? C(206, 196, 172) : C(236, 228, 206), 0), (down ? C(222, 212, 188) : C(250, 245, 230), 0.7),
            (down ? C(196, 184, 158) : C(232, 222, 198), 0.97), (C(150, 136, 110), 1));
        dc.DrawGeometry(bone, new Pen(B(C(90, 78, 60, 200)), 1), g);
        // side shading, the front edge, a hint of grain
        dc.DrawRectangle(Brush.Linear(C(0, 0, 0, 30), C(0, 0, 0, 0), 0), null, new Rect(1, SharpH + 2, 4, NatH - SharpH - 3));
        dc.DrawRectangle(B(C(120, 104, 80, down ? (byte)160 : (byte)110)), null, new Rect(1, NatH - 7, NatW - 2, 6));
        for (int i = 0; i < 3; i++)
            dc.DrawLine(new Pen(B(C(180, 166, 136, 60)), 0.6), new Point(6 + i * 7, SharpH + 10), new Point(7 + i * 7, NatH - 12));
        if (down) dc.DrawRectangle(B(C(0, 0, 0, 40)), null, new Rect(1, 0, NatW - 2, 10));
    }

    private static void SharpKey(Dc dc, bool down)
    {
        var ebony = Brush.Linear(new(0, 0.5), new(1, 0.5), (C(8, 6, 6), 0), (down ? C(34, 30, 28) : C(58, 52, 48), 0.45), (C(6, 4, 4), 1));
        dc.DrawRoundedRectangle(B(C(0, 0, 0, 140)), null, new Rect(1, 2, SharpW - 1, SharpH - 1), 2, 2);
        dc.DrawRoundedRectangle(ebony, null, new Rect(0.5, 0, SharpW - 2, SharpH - (down ? 6 : 3)), 2, 2);
        // the sloped front of the sharp
        dc.DrawRectangle(Brush.Linear(C(70, 64, 60), C(14, 10, 10), 90), null, new Rect(1.5, SharpH - (down ? 14 : 16), SharpW - 4, 10));
        dc.DrawLine(new Pen(B(C(140, 130, 124, down ? (byte)60 : (byte)120)), 1), new Point(SharpW * 0.45, 4), new Point(SharpW * 0.45, SharpH - 20));
    }

    private static void PedalKey(Dc dc, bool sharp, bool down)
    {
        if (sharp)
        {
            // a raised block of oak capped in ebony
            double w = PedW - 4, x = (PedW - w) / 2;
            dc.DrawRoundedRectangle(B(C(0, 0, 0, 150)), null, new Rect(x + 2, 4, w, PedSharpH), 3, 3);
            using (var wood = Wood((int)w, PedSharpH - 40, true, 99, 0.9)) dc.DrawImage(wood, new Rect(x, down ? 6 : 2, w, PedSharpH - 40));
            var cap = Brush.Linear(C(60, 54, 50), C(6, 4, 4), 0);
            dc.DrawRoundedRectangle(cap, null, new Rect(x, PedSharpH - 44 + (down ? 4 : 0), w, 40), 3, 3);
            return;
        }
        double nw = PedW - 4, nx = (PedW - nw) / 2;
        dc.DrawRectangle(B(C(0, 0, 0, 140)), null, new Rect(nx + 2, 4, nw, PedNatH - 4));
        using (var oak = OakBar((int)nw, PedNatH - 8, down)) dc.DrawImage(oak, new Rect(nx, down ? 6 : 0, nw, PedNatH - 8));
        dc.DrawRectangle(null, new Pen(B(C(60, 40, 20, 180)), 1), new Rect(nx, down ? 6 : 0, nw, PedNatH - 8));
    }

    private static SKImage OakBar(int w, int h, bool down)
    {
        var px = new byte[w * h * 4];
        var noise = new ValueNoise(42);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double t = 0.55 + 0.3 * Math.Sin((x * 0.5 + noise.Fbm(x * 0.2, y * 0.01, 3) * 6) * Math.PI) * 0.5 + 0.15 * (noise.At(x * 0.8, y * 0.05) - 0.5);
                double shade = down ? 0.82 : 1;
                double edge = 1 - 0.25 * Math.Pow(Math.Abs(x - w / 2.0) / (w / 2.0), 3);
                int o = (y * w + x) * 4;
                px[o] = (byte)Math.Clamp((70 + 50 * t) * shade * edge, 0, 255);
                px[o + 1] = (byte)Math.Clamp((120 + 60 * t) * shade * edge, 0, 255);
                px[o + 2] = (byte)Math.Clamp((168 + 60 * t) * shade * edge, 0, 255);
                px[o + 3] = 255;
            }
        return Pixels(w, h, px);
    }

    private static int PedalWidth()
    {
        int x = 0;
        for (int i = 0; i < 30; i++)
        {
            int n = 36 + i;
            bool nextSharp = i + 1 < 30 && IsSharp(n + 1);
            x += IsSharp(n) ? PedW : !nextSharp ? 2 * PedW : PedW;
        }
        return x;
    }

    private static int PedalX() => (W - PedalWidth()) / 2;

    // the swell shoe stands right of the pedalboard, level with its bed
    private static int ShoeX => PedalX() + PedalWidth() + 14 + 10;
    private static int ShoeY => PedalY - 10;

    private static void SwellShoe(Dc dc, double open)
    {
        // the shoe seen from above: longer (tilted forward) as the box opens
        double len = ShoeH * (0.6 + 0.35 * open), x = 8, w = ShoeW - 16;
        dc.DrawRoundedRectangle(B(C(0, 0, 0, 150)), null, new Rect(x + 3, ShoeH - len + 3, w, len - 6), 8, 8);
        using (var wood = Wood((int)w, (int)len - 6, true, 77, 0.8 + 0.2 * open)) dc.DrawImage(wood, new Rect(x, ShoeH - len, w, len - 6));
        dc.DrawRoundedRectangle(null, new Pen(GoldBrush(), 1.5), new Rect(x, ShoeH - len, w, len - 6), 8, 8);
        // rubber tread
        for (int i = 0; i < 4; i++)
            dc.DrawRectangle(B(C(18, 14, 12, 200)), null, new Rect(x + 8, ShoeH - len + 12 + i * (len - 30) / 4, w - 16, 5));
        var t = Text($"{(int)(open * 100)}%", 11, C(234, 200, 120), FontWeights.SemiBold);
        dc.DrawText(t, new Point(x + w / 2 - t.Width / 2, Math.Max(2, ShoeH - len - 16)));
    }

    // ------------------------------------------------------------------ the few WPF drawing notions the code above is written in

    private static SKSurface NewSurface(int w, int h) =>
        SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul)) ?? throw new InvalidOperationException($"Superficie {w}x{h} non creata");

    private readonly record struct Point(double X, double Y)
    {
        public SKPoint Sk => new((float)X, (float)Y);
    }

    private readonly record struct Rect(double X, double Y, double Width, double Height)
    {
        public double Bottom => Y + Height;
        public SKRect Sk => SKRect.Create((float)X, (float)Y, (float)Width, (float)Height);
    }

    private static class FontWeights { public const int Normal = 400, SemiBold = 600, Bold = 700, Black = 900; }
    private static class FontStyles { public const bool Normal = false, Italic = true; }

    private static readonly Dictionary<(int, bool), SKTypeface> Faces = [];
    private static readonly Dictionary<SKTypeface, SKShaper> Shapers = [];

    /// <summary>The serif face nearest to the weight asked, as WPF picks it (Palatino has regular and bold: black and semibold get bold).</summary>
    private static SKTypeface Face(int weight, bool italic)
    {
        if (Faces.TryGetValue((weight, italic), out var face)) return face;
        var style = new SKFontStyle(weight, (int)SKFontStyleWidth.Normal, italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        foreach (string family in SerifFamilies)
        {
            var tf = SKTypeface.FromFamilyName(family, style);
            if (tf != null && string.Equals(tf.FamilyName, family, StringComparison.OrdinalIgnoreCase)) { face = tf; break; }
            tf?.Dispose();
        }
        // none of them installed: the system's serif, else its default face
        face ??= SKTypeface.FromFamilyName("serif", style) ?? SKTypeface.Default;
        return Faces[(weight, italic)] = face;
    }

    /// <summary>
    /// A line of text measured as WPF's FormattedText: Width = advance, Height = line spacing, drawn by its top-left corner.
    /// Shaped by HarfBuzz as WPF shapes it: without the kerning pairs (AV, TT, VA...) «OTTAVA» comes out 6 % wider and the
    /// knob lettering is shrunk to fit.
    /// </summary>
    private sealed class TextLine
    {
        public readonly string Value;
        public readonly SKFont Font;
        public readonly SKShaper Shaper;
        public readonly Color Color;
        public readonly double Width, Height, Baseline;

        public TextLine(string value, SKTypeface face, double size, Color color)
        {
            Value = value; Color = color;
            if (!Shapers.TryGetValue(face, out var shaper)) Shapers[face] = shaper = new SKShaper(face);
            Shaper = shaper;
            // letters drawn smooth (no hinting, grey anti-aliasing): the picture is scaled to the window, hinted stems break up when shrunk
            Font = new SKFont(face, (float)size) { Edging = SKFontEdging.Antialias, Hinting = SKFontHinting.None, Subpixel = true, LinearMetrics = true };
            Font.GetFontMetrics(out var m);
            Width = Shaper.Shape(value, Font).Width;
            Baseline = -m.Ascent;
            Height = Font.Spacing;
        }
    }

    /// <summary>A WPF-like brush: a solid colour, or a shader laid on the bounds of the shape it fills (WPF's RelativeToBoundingBox).</summary>
    private sealed class Brush
    {
        private readonly Color color;
        private readonly Func<SKRect, SKShader>? shader;
        private readonly byte alpha = 255;

        private Brush(Color color, Func<SKRect, SKShader>? shader, double opacity = 1)
        {
            this.color = color; this.shader = shader; alpha = (byte)Math.Round(255 * Math.Clamp(opacity, 0, 1));
        }

        public static Brush Solid(Color c) => new(c, null);

        /// <summary>WPF's LinearGradientBrush(c1, c2, angle): from the top-left corner towards (cos, sin) of the box.</summary>
        public static Brush Linear(Color from, Color to, double angle)
        {
            double a = angle * Math.PI / 180;
            return Linear(new(0, 0), new(Math.Cos(a), Math.Sin(a)), (from, 0), (to, 1));
        }

        public static Brush Linear(Point start, Point end, params (Color Color, double At)[] stops) => new(default, b =>
        {
            var (colors, at) = Stops(stops);
            return SKShader.CreateLinearGradient(new SKPoint(b.Left + (float)start.X * b.Width, b.Top + (float)start.Y * b.Height),
                new SKPoint(b.Left + (float)end.X * b.Width, b.Top + (float)end.Y * b.Height), colors, at, SKShaderTileMode.Clamp);
        });

        /// <summary>WPF's RadialGradientBrush: offset 0 at the origin, 1 on the ellipse of centre and radii, all relative to the box.</summary>
        public static Brush Radial(Point origin, Point center, double rx, double ry, params (Color Color, double At)[] stops) => new(default, b =>
        {
            var (colors, at) = Stops(stops);
            // a space where the ellipse is the unit circle at (0, 0)
            var m = SKMatrix.CreateTranslation(b.Left, b.Top)
                .PreConcat(SKMatrix.CreateScale(b.Width, b.Height))
                .PreConcat(SKMatrix.CreateTranslation((float)center.X, (float)center.Y))
                .PreConcat(SKMatrix.CreateScale((float)rx, (float)ry));
            var focus = new SKPoint((float)((origin.X - center.X) / rx), (float)((origin.Y - center.Y) / ry));
            return focus == SKPoint.Empty
                ? SKShader.CreateRadialGradient(SKPoint.Empty, 1, colors, at, SKShaderTileMode.Clamp, m)
                : SKShader.CreateTwoPointConicalGradient(focus, 0, SKPoint.Empty, 1, colors, at, SKShaderTileMode.Clamp, m);
        });

        /// <summary>A picture repeated from the canvas origin, at its own size, with an opacity.</summary>
        public static Brush Tiled(SKImage image, double opacity) =>
            new(default, _ => SKShader.CreateImage(image, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat), opacity);

        private static (Color[] Colors, float[] At) Stops((Color Color, double At)[] stops)
        {
            var sorted = stops.OrderBy(s => s.At).ToArray();
            return (sorted.Select(s => s.Color).ToArray(), sorted.Select(s => (float)s.At).ToArray());
        }

        public void Apply(SKPaint paint, SKRect bounds)
        {
            if (shader == null) { paint.Color = color; return; }
            paint.Color = SKColors.Black.WithAlpha(alpha);
            paint.Shader = shader(bounds);
        }
    }

    private sealed record Pen(Brush Brush, double Thickness);

    /// <summary>The drawing calls of WPF's DrawingContext the console uses, on a Skia canvas.</summary>
    private sealed class Dc(SKCanvas canvas)
    {
        private static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear, SKMipmapMode.None);

        public void DrawGeometry(Brush? fill, Pen? pen, SKPath path) => Draw(fill, pen, path, path.Bounds);

        public void DrawEllipse(Brush? fill, Pen? pen, Point c, double rx, double ry)
        {
            using var path = new SKPath();
            path.AddOval(new Rect(c.X - rx, c.Y - ry, 2 * rx, 2 * ry).Sk);
            Draw(fill, pen, path, path.Bounds);
        }

        public void DrawRectangle(Brush? fill, Pen? pen, Rect r)
        {
            using var path = new SKPath();
            path.AddRect(r.Sk);
            Draw(fill, pen, path, r.Sk);
        }

        public void DrawRoundedRectangle(Brush? fill, Pen? pen, Rect r, double rx, double ry)
        {
            using var path = new SKPath();
            path.AddRoundRect(r.Sk, (float)rx, (float)ry);
            Draw(fill, pen, path, r.Sk);
        }

        public void DrawLine(Pen pen, Point a, Point b)
        {
            using var path = new SKPath();
            path.MoveTo(a.Sk);
            path.LineTo(b.Sk);
            // a straight line has a box with no height (or width): the pen's brush is laid on the stroked box
            var box = path.Bounds;
            box.Inflate((float)pen.Thickness / 2, (float)pen.Thickness / 2);
            Draw(null, pen, path, box);
        }

        public void DrawImage(SKImage image, Rect r)
        {
            using var paint = new SKPaint { IsAntialias = true };
            canvas.DrawImage(image, r.Sk, Sampling, paint);
        }

        public void DrawText(TextLine t, Point topLeft)
        {
            using var paint = new SKPaint { IsAntialias = true, Color = t.Color };
            canvas.DrawShapedText(t.Shaper, t.Value, (float)topLeft.X, (float)(topLeft.Y + t.Baseline), t.Font, paint);
        }

        public void PushScale(double s) { canvas.Save(); canvas.Scale((float)s); }
        public void PushTranslate(double x, double y) { canvas.Save(); canvas.Translate((float)x, (float)y); }
        public void PushRotate(double degrees) { canvas.Save(); canvas.RotateDegrees((float)degrees); }
        public void Pop() => canvas.Restore();

        private void Draw(Brush? fill, Pen? pen, SKPath path, SKRect bounds)
        {
            if (fill != null)
            {
                using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill };
                fill.Apply(paint, bounds);
                canvas.DrawPath(path, paint);
                paint.Shader?.Dispose();
            }
            if (pen != null)
            {
                // WPF's pen: flat caps, mitred joins with limit 10
                using var paint = new SKPaint
                {
                    IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)pen.Thickness,
                    StrokeCap = SKStrokeCap.Butt, StrokeJoin = SKStrokeJoin.Miter, StrokeMiter = 10,
                };
                pen.Brush.Apply(paint, bounds);
                canvas.DrawPath(path, paint);
                paint.Shader?.Dispose();
            }
        }
    }
}
