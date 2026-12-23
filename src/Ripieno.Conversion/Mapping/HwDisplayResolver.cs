using Ripieno.Core.Models.Hw;

namespace Ripieno.Conversion.Mapping;

/// <summary>Bitmap set of a Hauptwerk ImageSet placed on a display page.</summary>
public class HwImageInfo
{
    public int ImageSetInstanceId { get; init; }
    public int DisplayPageId { get; init; }
    public int InstallationPackageId { get; init; }
    public int PositionX { get; init; }
    public int PositionY { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string? MaskFile { get; init; }
    /// <summary>ImageIndexWithinSet (1-based) -> bitmap file name.</summary>
    public IReadOnlyDictionary<int, string> Bitmaps { get; init; } = new Dictionary<int, string>();
    public int ClickLeft { get; init; }
    public int ClickTop { get; init; }
    public int ClickRight { get; init; }
    public int ClickBottom { get; init; }
    public bool HasClickArea => ClickRight > ClickLeft && ClickBottom > ClickTop;

    public string? GetBitmap(int index) =>
        Bitmaps.TryGetValue(index, out var f) ? f : (Bitmaps.Count > 0 ? Bitmaps.Values.First() : null);
}

/// <summary>Text attached to an image instance (e.g. the label of a drawstop).</summary>
public class HwTextInfo
{
    public string Text { get; init; } = string.Empty;
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public bool RelativeToImage { get; init; }
    public int FontSizePixels { get; init; }
    public string? FontName { get; init; }
    public string Colour { get; init; } = "Black";

    /// <summary>
    /// The same size expressed in points, which is what GrandOrgue expects in DispLabelFontSize
    /// (GOGUIButton does m_Font.SetPoints(size)). Hauptwerk specifies the font in pixels, so at
    /// the usual 96 dpi one pixel is 0.75 points; writing the pixel value verbatim made every
    /// label roughly a third too big and pushed it outside its drawstop.
    /// </summary>
    public int FontSizePoints => PixelsToPoints(FontSizePixels);

    /// <summary>Converts a Hauptwerk pixel font size into the points GrandOrgue reads.</summary>
    public static int PixelsToPoints(int pixels) =>
        Math.Clamp((int)Math.Round(pixels * 72.0 / 96.0, MidpointRounding.AwayFromZero), 1, 50);
}

/// <summary>
/// Resolves how Hauptwerk objects (switches, enclosures, keyboards) are drawn on a display page.
/// Hauptwerk separates the logical switch of a stop from the clickable switch drawn on the console;
/// the two are connected through SwitchLinkage rows, so we walk that graph.
/// </summary>
public class HwDisplayResolver
{
    private readonly HwObjectGraph _graph;
    private readonly Dictionary<int, List<int>> _switchSources = new(); // dest -> sources
    private readonly Dictionary<int, List<int>> _switchDests = new();   // source -> dests
    private readonly Dictionary<int, List<HwLink>> _linksTo = new();   // dest -> linkage rows
    private readonly Dictionary<int, List<int>> _ctrlSources = new();
    private readonly Dictionary<int, List<int>> _ctrlDests = new();
    private readonly Dictionary<int, HwObject> _imageSetInstances = new();
    private readonly Dictionary<int, List<HwObject>> _imageSetElements = new();
    private readonly Dictionary<int, List<HwObject>> _textsByInstance = new();
    private readonly Dictionary<int, List<HwObject>> _ccStagesByImageSet = new();

    public HwDisplayResolver(HwObjectGraph graph)
    {
        _graph = graph;

        foreach (var l in graph.GetObjectsByType("SwitchLinkage"))
        {
            int src = A(l, "SourceSwitchID", "a");
            int dst = A(l, "DestSwitchID", "b");
            if (src <= 0 || dst <= 0) continue;
            // a row that only pushes the other in does not drive it (HwSwitchLogic.ExcludedBy reads those)
            if (A(l, "EngageLinkActionCode", "f", 1) == 2) continue;
            Add(_switchSources, dst, src);
            Add(_switchDests, src, dst);
            Add(_linksTo, dst, new HwLink(src, A(l, "ConditionSwitchID", "c"),
                S(l, "SourceSwitchLinkIfEngaged", "d") == "N",
                !ConditionOn(l, "e")));
        }
        foreach (var l in graph.GetObjectsByType("ContinuousControlLinkage"))
        {
            int src = A(l, "SourceControlID", "a");
            int dst = A(l, "DestControlID", "b");
            if (src <= 0 || dst <= 0) continue;
            Add(_ctrlSources, dst, src);
            Add(_ctrlDests, src, dst);
        }
        // Delayed stop action (e.g. Friesach): the drawn switch is only the ConditionSwitchID of the
        // linkages feeding a hidden control, whose stage switch is the one that drives the stop.
        foreach (var st in graph.GetObjectsByType("ContinuousControlStageSwitch"))
        {
            int dst = A(st, "ControlledSwitchID", "d");
            if (dst <= 0) continue;
            int cc = A(st, "ContinuousControlID", "b");
            foreach (var l in graph.GetObjectsByType("ContinuousControlLinkage"))
            {
                int cond = A(l, "ConditionSwitchID", "h");
                if (cond <= 0 || cond == dst || A(l, "DestControlID", "b") != cc) continue;
                Add(_switchSources, dst, cond);
                Add(_switchDests, cond, dst);
            }
        }
        foreach (var i in graph.GetObjectsByType("ImageSetInstance"))
            _imageSetInstances[i.Id] = i;
        foreach (var e in graph.GetObjectsByType("ImageSetElement"))
            Add(_imageSetElements, A(e, "ImageSetID", "a"), e);
        foreach (var t in graph.GetObjectsByType("TextInstance"))
        {
            int inst = A(t, "AttachedToImageSetInstanceID", "k");
            if (inst > 0) Add(_textsByInstance, inst, t);
        }
        foreach (var s in graph.GetObjectsByType("ContinuousControlImageSetStage"))
            Add(_ccStagesByImageSet, A(s, "ImageSetID", "a"), s);
    }

    /// <summary>A SwitchLinkage row: dest follows Source (negated when SourceNot) while Condition (0 = none) is engaged.</summary>
    public record HwLink(int Source, int Condition, bool SourceNot, bool ConditionNot);

    /// <summary>The linkage rows that drive <paramref name="destSwitchId"/>.</summary>
    public IReadOnlyList<HwLink> GetLinksTo(int destSwitchId) =>
        _linksTo.TryGetValue(destSwitchId, out var l) ? l : Array.Empty<HwLink>();

    /// <summary>Switches that always mirror this one (plain linkage rows, either direction).</summary>
    public IEnumerable<int> GetPlainNeighbours(int switchId)
    {
        foreach (var l in GetLinksTo(switchId))
            if (l.Condition <= 0 && !l.SourceNot) yield return l.Source;
        if (_switchDests.TryGetValue(switchId, out var dests))
            foreach (var d in dests)
                if (GetLinksTo(d).Any(l => l.Source == switchId && l.Condition <= 0 && !l.SourceNot))
                    yield return d;
    }

    // ---------- attribute helpers (full name first, compressed code as fallback) ----------

    public static int A(HwObject o, string name, string code, int def = 0) => o.GetInt(name, o.GetInt(code, def));
    public static string? S(HwObject o, string name, string code) => o.GetString(name) ?? o.GetString(code);

    /// <summary>
    /// ConditionSwitchLinkIfEngaged of a linkage or key action: Hauptwerk's default is N. A compacted file writes «Y» and
    /// leaves N out; in the 121 server sets it never writes «N» (18 Dec 2026: «Grt.uni» of Great American was read as
    /// «on while engaged» and the unison off worked the other way round). Only meaningful with a ConditionSwitchID.
    /// </summary>
    public static bool ConditionOn(HwObject o, string code) => B(o, "ConditionSwitchLinkIfEngaged", code, false);
    public static bool B(HwObject o, string name, string code, bool def = false)
    {
        var v = S(o, name, code);
        return v == null ? def : v.Equals("Y", StringComparison.OrdinalIgnoreCase);
    }

    // ---------- switches ----------

    /// <summary>
    /// Finds the switch drawn on <paramref name="displayPageId"/> (0 = any page) that drives
    /// <paramref name="switchId"/>, walking SwitchLinkage rows from destination back to source.
    /// </summary>
    public HwObject? FindDisplaySwitch(int switchId, int displayPageId)
    {
        if (switchId <= 0) return null;
        var best = new Dictionary<int, int>();
        // The most direct way first, not just the shortest: a rule that holds only while another switch is on (the knobs of
        // a free combination, Szczecinek) is no drawing of the stop while the stop's own tablet is reached with fewer conditions
        var nearest = new PriorityQueue<(int id, int depth, int conditions), (int conditions, int depth, int order)>();
        int order = 0;
        nearest.Enqueue((switchId, 0, 0), (0, 0, order++));
        HwObject? anyPage = null;

        while (nearest.Count > 0)
        {
            var (id, depth, conditions) = nearest.Dequeue();
            if (depth > 8 || best.TryGetValue(id, out int seen) && seen <= depth) continue;
            best[id] = depth;

            var sw = _graph.GetObject("Switch", id);
            if (sw != null)
            {
                int inst = A(sw, "Disp_ImageSetInstanceID", "k");
                if (inst > 0 && _imageSetInstances.TryGetValue(inst, out var instance))
                {
                    int page = A(instance, "DisplayPageID", "e");
                    if (displayPageId <= 0 || page == displayPageId) return sw;
                    anyPage ??= sw;
                }
            }

            if (_switchSources.TryGetValue(id, out var sources))
                foreach (var s in sources)
                {
                    int through = conditions + (IsConditional(s, id) ? 1 : 0);
                    nearest.Enqueue((s, depth + 1, through), (through, depth + 1, order++));
                }
        }

        // Second chance: walk towards destinations (some sets link the other way round)
        var visited = new HashSet<int>();
        var queue = new Queue<(int id, int depth)>();
        queue.Enqueue((switchId, 0));
        while (queue.Count > 0)
        {
            var (id, depth) = queue.Dequeue();
            if (!visited.Add(id) || depth > 4) continue;
            var sw = _graph.GetObject("Switch", id);
            if (sw != null)
            {
                int inst = A(sw, "Disp_ImageSetInstanceID", "k");
                if (inst > 0 && _imageSetInstances.TryGetValue(inst, out var instance))
                {
                    int page = A(instance, "DisplayPageID", "e");
                    if (displayPageId <= 0 || page == displayPageId) return sw;
                    anyPage ??= sw;
                }
            }
            if (_switchDests.TryGetValue(id, out var dests))
                foreach (var d in dests) queue.Enqueue((d, depth + 1));
        }

        return anyPage;
    }

    /// <summary>Every row from <paramref name="source"/> to <paramref name="dest"/> needs another switch to be engaged or not.</summary>
    private bool IsConditional(int source, int dest)
    {
        bool conditional = false;
        foreach (var link in GetLinksTo(dest))
        {
            if (link.Source != source) continue;
            if (link.Condition <= 0) return false;
            conditional = true;
        }
        return conditional;
    }

    // ---------- enclosures ----------

    /// <summary>Finds the continuous control drawn on the page that feeds the given control.</summary>
    public HwObject? FindDisplayControl(int controlId, int displayPageId)
    {
        if (controlId <= 0) return null;
        var visited = new HashSet<int>();
        var queue = new Queue<(int id, int depth)>();
        queue.Enqueue((controlId, 0));
        HwObject? anyPage = null;

        while (queue.Count > 0)
        {
            var (id, depth) = queue.Dequeue();
            if (!visited.Add(id) || depth > 8) continue;

            var cc = _graph.GetObject("ContinuousControl", id);
            if (cc != null)
            {
                int inst = A(cc, "ImageSetInstanceID", "j");
                if (inst > 0 && _imageSetInstances.TryGetValue(inst, out var instance))
                {
                    int page = A(instance, "DisplayPageID", "e");
                    if (displayPageId <= 0 || page == displayPageId) return cc;
                    anyPage ??= cc;
                }
            }
            if (_ctrlSources.TryGetValue(id, out var sources))
                foreach (var s in sources) queue.Enqueue((s, depth + 1));
            if (_ctrlDests.TryGetValue(id, out var dests))
                foreach (var d in dests) queue.Enqueue((d, depth + 1));
        }
        return anyPage;
    }

    /// <summary>Bitmaps of an enclosure image set ordered by increasing control value (closed -> open).</summary>
    public List<string> GetEnclosureBitmaps(HwImageInfo info, int imageSetId)
    {
        var result = new List<string>();
        if (_ccStagesByImageSet.TryGetValue(imageSetId, out var stages))
        {
            foreach (var st in stages.OrderBy(s => A(s, "HighestContinuousControlValue", "b")))
            {
                var f = info.GetBitmap(A(st, "ImageSetIndex", "c", 1));
                if (f != null) result.Add(f);
            }
        }
        if (result.Count == 0)
            result.AddRange(info.Bitmaps.OrderBy(k => k.Key).Select(k => k.Value));
        return result;
    }

    // ---------- images ----------

    public HwObject? GetImageSetInstance(int instanceId) =>
        _imageSetInstances.TryGetValue(instanceId, out var i) ? i : null;

    public HwImageInfo? GetImageInfo(int imageSetInstanceId)
    {
        var instance = GetImageSetInstance(imageSetInstanceId);
        return instance == null ? null : GetImageInfo(instance);
    }

    public HwImageInfo? GetImageInfo(HwObject instance)
    {
        int imageSetId = A(instance, "ImageSetID", "c");
        var imageSet = _graph.GetObject("ImageSet", imageSetId);
        if (imageSet == null) return null;

        var bitmaps = new Dictionary<int, string>();
        if (_imageSetElements.TryGetValue(imageSetId, out var elements))
        {
            foreach (var e in elements)
            {
                var file = S(e, "BitmapFilename", "d");
                if (string.IsNullOrEmpty(file)) continue;
                bitmaps[A(e, "ImageIndexWithinSet", "b", 1)] = file;
            }
        }

        return new HwImageInfo
        {
            ImageSetInstanceId = instance.Id,
            DisplayPageId = A(instance, "DisplayPageID", "e"),
            InstallationPackageId = A(imageSet, "InstallationPackageID", "c"),
            PositionX = A(instance, "LeftXPosPixels", "g"),
            PositionY = A(instance, "TopYPosPixels", "h"),
            Width = A(imageSet, "ImageWidthPixels", "d"),
            Height = A(imageSet, "ImageHeightPixels", "e"),
            MaskFile = S(imageSet, "TransparencyMaskBitmapFilename", "j"),
            Bitmaps = bitmaps,
            ClickLeft = A(imageSet, "ClickableAreaLeftRelativeXPosPixels", "f"),
            ClickRight = A(imageSet, "ClickableAreaRightRelativeXPosPixels", "g"),
            ClickTop = A(imageSet, "ClickableAreaTopRelativeYPosPixels", "h"),
            ClickBottom = A(imageSet, "ClickableAreaBottomRelativeYPosPixels", "i"),
        };
    }

    public int GetImageSetId(HwObject instance) => A(instance, "ImageSetID", "c");

    // ---------- keyboards ----------

    /// <summary>
    /// How one key shape of a Hauptwerk KeyImageSet maps onto the GrandOrgue Manual element.
    /// GrandOrgue names its key attributes after the note (ImageOn_C, Width_Cis, ...) with a
    /// First/Last prefix for the two ends of the keyboard; Hauptwerk instead names them after
    /// the physical shape of the key (CF, D, EB, G, A, Sharp, WholeNatural, ...).
    /// </summary>
    public record KeyShape(
        string HwType,        // KeyShapeImageSetID_<HwType>
        string HwTypeFirst,   // shape used when this is the first key of the keyboard
        string HwTypeLast,    // shape used when this is the last key of the keyboard
        string HwSpacing,     // HorizSpacingPixels_<HwSpacing>: advance to the next key
        string GoType)        // ImageOn_<GoType>, Width_<GoType>, ...
    {
        public string GoTypeFirst => "First" + GoType;
        public string GoTypeLast => "Last" + GoType;
    }

    /// <summary>The 12 key shapes of one octave, indexed by semitone (0 = C).</summary>
    public static readonly IReadOnlyList<KeyShape> KeyShapes = new[]
    {
        new KeyShape("CF",    "CF",         "WholeNatural", "LeftOfCFSharpFromLeftOfCF",   "C"),
        new KeyShape("Sharp", "Sharp",      "Sharp",        "LeftOfDGFromLeftOfCFSharp",   "Cis"),
        new KeyShape("D",     "FirstKeyDA", "LastKeyDG",    "LeftOfDASharpFromLeftOfDA",   "D"),
        new KeyShape("Sharp", "Sharp",      "Sharp",        "LeftOfEBFromLeftOfDASharp",   "Dis"),
        new KeyShape("EB",    "WholeNatural", "EB",         "LeftOfNaturalFromLeftOfNatural", "E"),
        new KeyShape("CF",    "CF",         "WholeNatural", "LeftOfCFSharpFromLeftOfCF",   "F"),
        new KeyShape("Sharp", "Sharp",      "Sharp",        "LeftOfDGFromLeftOfCFSharp",   "Fis"),
        new KeyShape("G",     "FirstKeyG",  "LastKeyDG",    "LeftOfGSharpFromLeftOfG",     "G"),
        new KeyShape("Sharp", "Sharp",      "Sharp",        "LeftOfAFromLeftOfGSharp",     "Gis"),
        new KeyShape("A",     "FirstKeyDA", "LastKeyA",     "LeftOfDASharpFromLeftOfDA",   "A"),
        new KeyShape("Sharp", "Sharp",      "Sharp",        "LeftOfEBFromLeftOfDASharp",   "Ais"),
        new KeyShape("EB",    "WholeNatural", "EB",         "LeftOfNaturalFromLeftOfNatural", "B"),
    };

    /// <summary>Compressed attribute code of KeyShapeImageSetID_&lt;type&gt;, by shape name.</summary>
    private static readonly Dictionary<string, string> KeyShapeCodes = new()
    {
        ["CF"] = "c",
        ["D"] = "d",
        ["EB"] = "e",
        ["G"] = "f",
        ["A"] = "g",
        ["WholeNatural"] = "h",
        ["Sharp"] = "i",
        ["FirstKeyDA"] = "j",
        ["FirstKeyG"] = "k",
        ["LastKeyDG"] = "l",
        ["LastKeyA"] = "m",
    };

    /// <summary>Compressed attribute code of HorizSpacingPixels_&lt;name&gt;, by spacing name.</summary>
    private static readonly Dictionary<string, string> KeySpacingCodes = new()
    {
        ["LeftOfNaturalFromLeftOfNatural"] = "q",
        ["LeftOfCFSharpFromLeftOfCF"] = "r",
        ["LeftOfDASharpFromLeftOfDA"] = "s",
        ["LeftOfGSharpFromLeftOfG"] = "t",
        ["LeftOfDGFromLeftOfCFSharp"] = "u",
        ["LeftOfEBFromLeftOfDASharp"] = "v",
        ["LeftOfAFromLeftOfGSharp"] = "w",
    };

    /// <summary>The KeyImageSet used to draw a keyboard, or null when it has none.</summary>
    public HwObject? GetKeyImageSet(HwObject keyboard) =>
        _graph.GetObject("KeyImageSet", A(keyboard, "KeyGen_KeyImageSetID", "j"));

    /// <summary>Image index within each key image set for the released / pressed key.</summary>
    public (int Up, int Down) GetKeyImageIndices(HwObject keyImageSet) =>
        (A(keyImageSet, "ImageIndexWithinImageSets_Disengaged", "p", 1),
         A(keyImageSet, "ImageIndexWithinImageSets_Engaged", "n", 2));

    /// <summary>Horizontal advance in pixels from this key to the next one, 0 when unspecified.</summary>
    public int GetKeySpacing(HwObject keyImageSet, KeyShape shape) =>
        A(keyImageSet, "HorizSpacingPixels_" + shape.HwSpacing, KeySpacingCodes[shape.HwSpacing]);

    /// <summary>Bitmaps of one key shape, or null when that shape has no image set.</summary>
    public HwImageInfo? GetKeyShapeImages(HwObject keyImageSet, string hwType)
    {
        if (!KeyShapeCodes.TryGetValue(hwType, out var code)) return null;
        int imageSetId = A(keyImageSet, "KeyShapeImageSetID_" + hwType, code);
        return imageSetId <= 0 ? null : GetImageSetImages(imageSetId);
    }

    /// <summary>
    /// Bitmaps of an ImageSet referenced directly (not through an instance), as key shapes are.
    /// Position is meaningless here, only the files and the mask matter.
    /// </summary>
    public HwImageInfo? GetImageSetImages(int imageSetId)
    {
        var imageSet = _graph.GetObject("ImageSet", imageSetId);
        if (imageSet == null) return null;

        var bitmaps = new Dictionary<int, string>();
        if (_imageSetElements.TryGetValue(imageSetId, out var elements))
        {
            foreach (var e in elements)
            {
                var file = S(e, "BitmapFilename", "d");
                if (string.IsNullOrEmpty(file)) continue;
                bitmaps[A(e, "ImageIndexWithinSet", "b", 1)] = file;
            }
        }
        if (bitmaps.Count == 0) return null;

        return new HwImageInfo
        {
            InstallationPackageId = A(imageSet, "InstallationPackageID", "c"),
            Width = A(imageSet, "ImageWidthPixels", "d"),
            Height = A(imageSet, "ImageHeightPixels", "e"),
            MaskFile = S(imageSet, "TransparencyMaskBitmapFilename", "j"),
            Bitmaps = bitmaps,
        };
    }

    // ---------- texts ----------

    public HwTextInfo? GetAttachedText(int imageSetInstanceId)
    {
        if (!_textsByInstance.TryGetValue(imageSetInstanceId, out var texts)) return null;
        var t = texts.FirstOrDefault(x => !string.IsNullOrWhiteSpace(S(x, "Text", "d")));
        return t == null ? null : GetTextInfo(t);
    }

    public HwTextInfo GetTextInfo(HwObject text)
    {
        var style = _graph.GetObject("TextStyle", A(text, "TextStyleID", "c"));
        int fontSize = style != null ? A(style, "Font_SizePixels", "f", 10) : 10;
        string? fontName = style != null ? S(style, "Face_WindowsName", "c") : null;
        string colour = "Black";
        if (style != null && (style.HasAttribute("Colour_Red") || style.HasAttribute("j")))
        {
            int r = Math.Clamp(A(style, "Colour_Red", "j"), 0, 255);
            int g = Math.Clamp(A(style, "Colour_Green", "k"), 0, 255);
            int b = Math.Clamp(A(style, "Colour_Blue", "l"), 0, 255);
            colour = $"#{r:X2}{g:X2}{b:X2}";
        }

        return new HwTextInfo
        {
            Text = S(text, "Text", "d") ?? string.Empty,
            X = A(text, "XPosPixels", "f"),
            Y = A(text, "YPosPixels", "g"),
            Width = A(text, "BoundingBoxWidthPixelsIfWordWrap", "h"),
            Height = A(text, "BoundingBoxHeightPixelsIfWordWrap", "i"),
            RelativeToImage = A(text, "AttachedToImageSetInstanceID", "k") > 0
                              && B(text, "PosRelativeToTopLeftOfImageSetInstance", "l", true),
            FontSizePixels = fontSize,
            FontName = fontName,
            Colour = colour,
        };
    }

    private static void Add<T>(Dictionary<int, List<T>> dict, int key, T value)
    {
        if (!dict.TryGetValue(key, out var list))
        {
            list = new List<T>();
            dict[key] = list;
        }
        list.Add(value);
    }
}
