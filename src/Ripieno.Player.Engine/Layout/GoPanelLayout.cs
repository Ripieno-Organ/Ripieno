using Ripieno.Core.Parsing.Go;

namespace Ripieno.Player.Engine.Layout;

/// <summary>
/// Lays out the panels of a .organ exactly as GrandOrgue does (GOGUIPanel::Load + Layout):
/// the elements the ODF positions keep their place, the others go where GrandOrgue's automatic
/// console puts them (drawstop jambs, piston rows under each keyboard, enclosures above the
/// pedal), on GrandOrgue's own wood, drawstop, piston and key bitmaps when the ODF has none.
/// </summary>
public static class GoPanelLayout
{
    /// <summary>The titles of the panels <see cref="Build"/> returns, without laying them out: main panel first.</summary>
    public static IReadOnlyList<string> PanelNames(IReadOnlyDictionary<string, OdfSection> sections)
    {
        var cfg = new GoOdfConfig(sections);
        var names = new List<string> { PanelName(cfg, null) };
        int extra = cfg.Int("Organ", "NumberOfPanels", 0, 0, 100);
        for (int i = 1; i <= extra; i++)
            if (cfg.HasSection($"Panel{i:D3}")) names.Add(PanelName(cfg, $"Panel{i:D3}"));
        return names;
    }

    /// <param name="group">null for the main panel, PanelNNN for the others.</param>
    internal static string PanelName(GoOdfConfig cfg, string? group) => group == null
        ? (cfg.Has("Panel000", "NumberOfGUIElements") ? cfg.Str("Panel000", "Name") : null) ?? cfg.Str("Organ", "ChurchName", "Console")
        : cfg.Str(group, "Name", group);

    /// <summary>The main panel followed by the NumberOfPanels extra ones.</summary>
    /// <param name="odfImageSize">Pixel size of an image named in the ODF (relative path), or null when it cannot be read.</param>
    public static IReadOnlyList<GoPanelScene> Build(IReadOnlyDictionary<string, OdfSection> sections,
        Func<string, (int Width, int Height)?> odfImageSize)
    {
        var cfg = new GoOdfConfig(sections);
        var scenes = new List<GoPanelScene> { new GoPanelBuilder(cfg, null, odfImageSize).Build() };
        int extra = cfg.Int("Organ", "NumberOfPanels", 0, 0, 100);
        for (int i = 1; i <= extra; i++)
            if (cfg.HasSection($"Panel{i:D3}"))
                scenes.Add(new GoPanelBuilder(cfg, $"Panel{i:D3}", odfImageSize).Build());
        return scenes;
    }
}

internal sealed class GoPanelBuilder
{
    private readonly GoOdfConfig _cfg;
    private readonly GoPanelContext _ctx;
    private readonly string _name, _panelGroup, _prefix;
    private readonly bool _isMain, _newFormat;
    private readonly List<GoPanelControl> _background = new();
    private readonly List<GoPanelControl> _controls = new();
    private readonly Dictionary<string, (int Row, int Col)> _cells = new();

    /// <param name="group">null for the main panel, PanelNNN for the others.</param>
    public GoPanelBuilder(GoOdfConfig cfg, string? group, Func<string, (int, int)?> odfImageSize)
    {
        _cfg = cfg;
        _newFormat = cfg.Has("Panel000", "NumberOfGUIElements");
        _isMain = group == null;
        if (_isMain)
        {
            _panelGroup = _newFormat ? "Panel000" : "Organ";
            _prefix = _newFormat ? "Panel000" : "";
        }
        else
        {
            _panelGroup = _prefix = group!;
        }
        _name = GoPanelLayout.PanelName(cfg, group);
        var metrics = GoDisplayMetrics.Read(cfg, _panelGroup);
        if (_isMain && _newFormat) AssignUnplacedCells(metrics);
        _ctx = new GoPanelContext
        {
            Config = cfg,
            Metrics = metrics,
            Layout = new GoLayoutEngine(metrics),
            OdfImageSize = odfImageSize,
        };
    }

    private int FirstManualIndex => _cfg.Bool("Organ", "HasPedals", false) ? 0 : 1;
    private int ManualAndPedalCount => _cfg.Int("Organ", "NumberOfManuals", 0, 0, 16);
    private int OrganCount(string key) => _cfg.Int("Organ", key, 0, 0, 999);

    public GoPanelScene Build()
    {
        if (!_cfg.Bool(_panelGroup, "HasPedals", false)) _ctx.Layout.RegisterManual(null);
        _background.Add(new GoHw1Background(_ctx));

        for (int i = 1; i <= _cfg.Int(_panelGroup, "NumberOfImages", 0, 0, 999); i++)
            _controls.Add(new GoImageControl(_ctx, $"{_prefix}Image{i:D3}"));

        if (_isMain) LoadMainPanelObjects();
        else if (!_newFormat) LoadOldExtraPanel();

        if (!_newFormat)
            for (int i = 1; i <= _cfg.Int(_panelGroup, "NumberOfLabels", 0, 0, 999); i++)
                _controls.Add(new GoLabelControl(_ctx, $"{_prefix}Label{i:D3}"));

        if (_newFormat)
            for (int i = 1; i <= _cfg.Int(_panelGroup, "NumberOfGUIElements", 0, 0, 999); i++)
                LoadElement($"{_panelGroup}Element{i:D3}");

        _ctx.Layout.Update();
        foreach (var c in _background.Concat(_controls)) c.Layout();
        var items = _background.Concat(_controls)
            .SelectMany(c => c.Group == null ? c.Items() : c.Items().Select(i => i with { Group = c.Group }))
            .ToList();
        // A keyboard or a button past the declared screen grows the scene: GrandOrgue cuts it off, Ripieno shows the whole
        // console (12 Dec 2026: Iba's pedalboard down to 831 on a 800 screen, Villa Seligmann, Othfresen, Burea...)
        int width = _ctx.Metrics.ScreenWidth, height = _ctx.Metrics.ScreenHeight;
        foreach (var item in items.Where(i => i is GoManualItem or GoButtonItem && i.Rect.IsValid))
        {
            width = Math.Max(width, item.Rect.X + item.Rect.Width);
            height = Math.Max(height, item.Rect.Y + item.Rect.Height);
        }
        return new GoPanelScene(_name, width, height, items)
        {
            Group = _panelGroup,
            IsNewFormat = _newFormat, // GrandOrgue reads every panel in the format of Panel000
        };
    }

    // ------------------------------------------------------------------ main panel: the objects marked Displayed

    private void LoadMainPanelObjects()
    {
        for (int i = 1; i <= OrganCount("NumberOfEnclosures"); i++)
            if (_cfg.Bool($"Enclosure{i:D3}", "Displayed", !_newFormat))
                _controls.Add(new GoEnclosureControl(_ctx, $"Enclosure{i:D3}", i - 1));

        if (!_newFormat)
            for (int i = 1; i <= _cfg.Int(_panelGroup, "NumberOfSetterElements", 0, 0, 999); i++)
                AddSetter($"SetterElement{i:D3}");

        AddDisplayed("Tremulant", "NumberOfTremulants", GoControlKind.Tremulant, false);
        AddDisplayed("DivisionalCoupler", "NumberOfDivisionalCouplers", GoControlKind.DivisionalCoupler, false);
        AddDisplayed("General", "NumberOfGenerals", GoControlKind.General, true);
        AddDisplayed("ReversiblePiston", "NumberOfReversiblePistons", GoControlKind.ReversiblePiston, true);
        AddDisplayed("Switch", "NumberOfSwitches", GoControlKind.Switch, false);

        for (int m = FirstManualIndex; m <= ManualAndPedalCount; m++)
        {
            string manualGroup = $"Manual{m:D3}";
            if (_cfg.Bool(manualGroup, "Displayed", false)) AddManual(manualGroup, m);
            AddManualButtons(manualGroup, m, "Coupler", "NumberOfCouplers", GoControlKind.Coupler, false);
            AddManualButtons(manualGroup, m, "Stop", "NumberOfStops", GoControlKind.Stop, false);
            AddManualButtons(manualGroup, m, "Divisional", "NumberOfDivisionals", GoControlKind.Divisional, true);
        }
    }

    private void AddDisplayed(string prefix, string countKey, GoControlKind kind, bool piston)
    {
        for (int i = 1; i <= OrganCount(countKey); i++)
        {
            string group = $"{prefix}{i:D3}";
            if (_cfg.Bool(group, "Displayed", false))
                _controls.Add(new GoButtonControl(_ctx, group, group, new GoControlRef(kind, i), piston));
        }
    }

    private void AddManualButtons(string manualGroup, int manual, string prefix, string countKey, GoControlKind kind, bool piston)
    {
        for (int j = 1; j <= _cfg.Int(manualGroup, countKey, 0, 0, 999); j++)
        {
            int global = _cfg.Int(manualGroup, $"{prefix}{j:D3}", 0, 0, 999);
            string group = $"{prefix}{global:D3}";
            if (global > 0 && _cfg.Bool(group, "Displayed", false))
                _controls.Add(new GoButtonControl(_ctx, group, group, new GoControlRef(kind, j, manual), piston));
        }
    }

    private void AddManual(string group, int odfManual)
    {
        _background.Add(new GoManualBackground(_ctx, _ctx.Layout.ManualCount));
        _controls.Add(new GoManualControl(_ctx, group, odfManual));
    }

    private void AddSetter(string group)
    {
        string type = _cfg.Str(group, "Type", "");
        if (type.Length == 0) return;
        if (type.Contains("Label", StringComparison.OrdinalIgnoreCase))
            _controls.Add(new GoLabelControl(_ctx, group, type));
        else
            _controls.Add(new GoButtonControl(_ctx, group, null, new GoControlRef(GoControlKind.Setter, 0, SetterName: type), true));
    }

    /// <summary>Global section of a manual's n-th stop, coupler or divisional.</summary>
    private string ManualObjectGroup(int manual, string prefix, int local) =>
        $"{prefix}{_cfg.Int($"Manual{manual:D3}", $"{prefix}{local:D3}", 0, 0, 999):D3}";

    // ------------------------------------------------------------------ new format: [PanelNNNElementNNN]

    private void LoadElement(string group)
    {
        string type = _cfg.Str(group, "Type", "");
        int manual = _cfg.Int(group, "Manual", FirstManualIndex);
        switch (type)
        {
            case "Divisional":
            {
                int n = _cfg.Int(group, "Divisional", 1);
                Add(group, ManualObjectGroup(manual, "Divisional", n), new GoControlRef(GoControlKind.Divisional, n, manual), true);
                break;
            }
            case "Stop":
            {
                int n = _cfg.Int(group, "Stop", 1);
                Add(group, ManualObjectGroup(manual, "Stop", n), new GoControlRef(GoControlKind.Stop, n, manual), false);
                break;
            }
            case "Coupler":
            {
                int n = _cfg.Int(group, "Coupler", 1);
                Add(group, ManualObjectGroup(manual, "Coupler", n), new GoControlRef(GoControlKind.Coupler, n, manual), false);
                break;
            }
            case "Enclosure":
                _controls.Add(new GoEnclosureControl(_ctx, group, _cfg.Int(group, "Enclosure", 1) - 1));
                break;
            case "Tremulant": AddGlobal(group, "Tremulant", GoControlKind.Tremulant, false); break;
            case "DivisionalCoupler": AddGlobal(group, "DivisionalCoupler", GoControlKind.DivisionalCoupler, false); break;
            case "General": AddGlobal(group, "General", GoControlKind.General, true); break;
            case "ReversiblePiston": AddGlobal(group, "ReversiblePiston", GoControlKind.ReversiblePiston, true); break;
            case "Switch": AddGlobal(group, "Switch", GoControlKind.Switch, false); break;
            case "Label": _controls.Add(new GoLabelControl(_ctx, group)); break;
            case "Manual": AddManual(group, manual); break;
            default: AddSetter(group); break;
        }
    }

    private void AddGlobal(string group, string type, GoControlKind kind, bool piston)
    {
        int n = _cfg.Int(group, type, 1);
        Add(group, $"{type}{n:D3}", new GoControlRef(kind, n), piston);
    }

    private void Add(string group, string objectGroup, GoControlRef control, bool piston) =>
        _controls.Add(new GoButtonControl(_ctx, group, objectGroup, control, piston, _cells.TryGetValue(group, out var cell) ? cell : null));

    /// <summary>
    /// Some Hauptwerk conversions leave every drawstop at PositionX=0, PositionY=0 with no row or column (the stops of such a set
    /// are drawn by Hauptwerk itself): they would all pile up in the corner and the organ could not be played from its own
    /// console (Cracov, 29 stops of 53 elements). They get the cells of the grid in order, the first half on the left jamb and
    /// the rest on the right, and the grid is made as large as that needs.
    /// </summary>
    private void AssignUnplacedCells(GoDisplayMetrics metrics)
    {
        var groups = new List<string>();
        int total = _cfg.Int(_panelGroup, "NumberOfGUIElements", 0, 0, 999), atOrigin = 0;
        for (int i = 1; i <= total; i++)
        {
            string group = $"{_panelGroup}Element{i:D3}";
            if (_cfg.Int(group, "PositionX", 0) == 0 && _cfg.Int(group, "PositionY", 0) == 0) atOrigin++;
            string type = _cfg.Str(group, "Type", "");
            if (type is not ("Stop" or "Coupler" or "Switch" or "Tremulant" or "DivisionalCoupler")) continue;
            if (_cfg.Int(group, "PositionX", 0) != 0 || _cfg.Int(group, "PositionY", 0) != 0) continue;
            if (_cfg.Has(group, "DispDrawstopRow") || _cfg.Has(group, "DispDrawstopCol")) continue;
            groups.Add(group);
        }
        // Only a panel the GrandOrgue grid has to draw (as GoBuiltInConsole.IsNeeded: half the elements or more at 0,0): a drawn
        // panel may keep a few hidden switches there on purpose
        if (groups.Count < 2 || atOrigin * 2 < total) return;

        int left = (groups.Count + 1) / 2;
        const int wantedRows = 8;
        int cols = Math.Clamp(2 * (int)Math.Ceiling(groups.Count / (2.0 * wantedRows)), 2, 12);
        int half = cols / 2;
        metrics.DrawstopCols = Math.Max(metrics.DrawstopCols, cols);
        half = metrics.DrawstopCols >> 1;
        int rows = (int)Math.Ceiling(left / (double)half);
        metrics.DrawstopRows = Math.Max(metrics.DrawstopRows, rows);
        for (int k = 0; k < groups.Count; k++)
        {
            bool onLeft = k < left;
            int j = onLeft ? k : k - left;
            _cells[groups[k]] = (1 + j / half, (onLeft ? 0 : half) + 1 + j % half);
        }
    }

    // ------------------------------------------------------------------ old format extra panels: [PanelNNNStopNNN]...

    private void LoadOldExtraPanel()
    {
        for (int i = 1; i <= _cfg.Int(_panelGroup, "NumberOfEnclosures", 0, 0, 999); i++)
        {
            int n = _cfg.Int(_panelGroup, $"Enclosure{i:D3}", 1);
            _controls.Add(new GoEnclosureControl(_ctx, $"{_prefix}Enclosure{n:D3}", n - 1));
        }
        for (int i = 1; i <= _cfg.Int(_panelGroup, "NumberOfSetterElements", 0, 0, 999); i++)
            AddSetter($"{_prefix}SetterElement{i:D3}");

        OldGlobal("Tremulant", "NumberOfTremulants", GoControlKind.Tremulant, false);
        OldGlobal("DivisionalCoupler", "NumberOfDivisionalCouplers", GoControlKind.DivisionalCoupler, false);
        OldGlobal("General", "NumberOfGenerals", GoControlKind.General, true);
        OldGlobal("ReversiblePiston", "NumberOfReversiblePistons", GoControlKind.ReversiblePiston, true);
        OldGlobal("Switch", "NumberOfSwitches", GoControlKind.Switch, false);

        int manuals = _cfg.Int(_panelGroup, "NumberOfManuals", 0, 0, 16);
        int first = _cfg.Bool(_panelGroup, "HasPedals", false) ? 0 : 1;
        for (int i = first; i <= manuals; i++)
        {
            int m = _cfg.Int(_panelGroup, $"Manual{i:D3}", FirstManualIndex);
            string group = $"{_prefix}Manual{m:D3}";
            _background.Add(new GoManualBackground(_ctx, i));
            _controls.Add(new GoManualControl(_ctx, group, m));
        }

        OldManualButtons("Coupler", "NumberOfCouplers", GoControlKind.Coupler, false);
        OldManualButtons("Stop", "NumberOfStops", GoControlKind.Stop, false);
        OldManualButtons("Divisional", "NumberOfDivisionals", GoControlKind.Divisional, true);
    }

    private void OldGlobal(string prefix, string countKey, GoControlKind kind, bool piston)
    {
        for (int i = 1; i <= _cfg.Int(_panelGroup, countKey, 0, 0, 999); i++)
        {
            int n = _cfg.Int(_panelGroup, $"{prefix}{i:D3}", 1);
            Add($"{_prefix}{prefix}{n:D3}", $"{prefix}{n:D3}", new GoControlRef(kind, n), piston);
        }
    }

    private void OldManualButtons(string prefix, string countKey, GoControlKind kind, bool piston)
    {
        for (int j = 1; j <= _cfg.Int(_panelGroup, countKey, 0, 0, 999); j++)
        {
            int manual = _cfg.Int(_panelGroup, $"{prefix}{j:D3}Manual", FirstManualIndex);
            int n = _cfg.Int(_panelGroup, $"{prefix}{j:D3}", 1);
            Add($"{_prefix}{prefix}{j:D3}", ManualObjectGroup(manual, prefix, n), new GoControlRef(kind, n, manual), piston);
        }
    }
}
