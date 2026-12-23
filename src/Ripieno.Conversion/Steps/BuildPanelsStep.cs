using Ripieno.Core.Imaging;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Models.Hw;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

/// <summary>
/// Converts the Hauptwerk console (DisplayPage) into GrandOrgue Panel000 in the "new format"
/// (NumberOfGUIElements + [Panel000ElementNNN]):
///  - background/decorative ImageSetInstances become [Panel000ImageNNN];
///  - the switch that drives each stop/coupler/tremulant becomes a Type=Switch element drawn
///    with the Hauptwerk on/off bitmaps at the Hauptwerk position;
///  - enclosures become Type=Enclosure elements with the Hauptwerk bitmap stages;
///  - keyboards become Type=Manual elements at the Hauptwerk position;
///  - free texts become Type=Label elements, texts attached to a control become its label.
/// The main page becomes Panel000; every other page (side jambs with the drawstops, ...) becomes Panel001.., and a control
/// drawn on another page is not repeated on the main one.
/// </summary>
public class BuildPanelsStep : IConversionStep
{
    public string Name => "Build Panels";

    private static int A(HwObject o, string n, string c, int d = 0) => HwDisplayResolver.A(o, n, c, d);
    private static string? S(HwObject o, string n, string c) => HwDisplayResolver.S(o, n, c);

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        var organ = context.GoOrgan;

        if (!context.Options.ConvertPanels)
        {
            organ.Panels.Add(CreateDefaultPanel(context));
            return Task.CompletedTask;
        }

        var page = SelectMainPage(context);
        if (page == null)
        {
            organ.Panels.Add(CreateDefaultPanel(context));
            context.LogInfo("No DisplayPage found, created default panel (GrandOrgue layout engine)");
            return Task.CompletedTask;
        }

        context.MainDisplayPageId = page.Id;
        var others = context.HwGraph.GetObjectsByType("DisplayPage").Where(p => p.Id != page.Id).OrderBy(p => p.Id).ToList();
        organ.Panels.Add(BuildPanel(context, page, isMain: true, othersConverted: others.Count > 0));
        context.IdMapper.MapObject(IdMapper.MakeHwUid("DisplayPage", page.Id), "Panel000", 0);

        // The other pages (side jambs with the drawstops, ...) become Panel001..: a page with nothing on it is left out
        foreach (var other in others)
        {
            var extra = BuildPanel(context, other, isMain: false, othersConverted: true);
            if (extra.Elements.Count == 0 && extra.Images.Count == 0) continue;
            organ.Panels.Add(extra);
            context.IdMapper.MapObject(IdMapper.MakeHwUid("DisplayPage", other.Id), $"Panel{organ.Panels.Count - 1:D3}", organ.Panels.Count - 1);
        }
        // once every page is built: a page can make a switch a follower after an earlier page drew its button
        foreach (var panel in organ.Panels) DropCoveredFollowers(context, panel);
        return Task.CompletedTask;
    }

    private static GoPanel BuildPanel(ConversionContext context, HwObject page, bool isMain, bool othersConverted)
    {
        var organ = context.GoOrgan;
        var display = context.Display;

        var panel = new GoPanel
        {
            Name = S(page, "Name", "b") ?? "Console",
            HasPedals = organ.HasPedals,
        };

        // Screen size from _General, refined below by the placed images
        var general = context.HwGraph.General;
        if (general != null)
        {
            panel.ScreenWidth = Math.Max(100, A(general, "Display_ConsoleScreenWidthPixels", "l", 0));
            panel.ScreenHeight = Math.Max(100, A(general, "Display_ConsoleScreenHeightPixels", "m", 0));
        }

        var usedInstances = new HashSet<int>(); // ImageSetInstances rendered as interactive elements
        var controlInstances = CollectControlInstances(context); // instances belonging to any HW control

        AddSwitchElements(context, panel, page.Id, usedInstances, isMain, othersConverted);
        AddIndicatorElements(context, panel, page.Id, usedInstances);
        AddControlPictures(context, panel, page.Id, usedInstances);
        AddCombinationElements(context, panel, page.Id, usedInstances);
        AddEnclosureElements(context, panel, page.Id, usedInstances, isMain, othersConverted);
        AddManualElements(context, panel, page.Id, isMain);
        AddStaticImages(context, panel, page.Id, usedInstances, controlInstances);
        if (context.Options.ConvertLabels)
            AddLabels(context, panel, page.Id, usedInstances, controlInstances);

        // Switches with no picture of their own get GrandOrgue's default drawstop: piled at 0,0 they lay over the console's
        // first stop and over each other (12 Dec 2026, Jeuxdorgues 2: three «Coupler: Ext… to Orig…» on «PedTrompette8»).
        // They go in a column past the right edge of the picture, where the panel grows to hold them
        var standIns = panel.Elements.Where(e => e.ElementType == PanelElementType.Switch && e.Width <= 0
                                                  && e.PositionX == 0 && e.PositionY == 0).ToList();
        if (standIns.Count > 0)
        {
            int right = Math.Max(panel.ScreenWidth, panel.Images.Select(i => i.PositionX + i.Width).DefaultIfEmpty(0).Max());
            for (int k = 0; k < standIns.Count; k++)
            {
                standIns[k].PositionX = right + 8;
                standIns[k].PositionY = 8 + k * StandInStep;
            }
            panel.ScreenWidth = right + 8 + StandInStep;
            panel.ScreenHeight = Math.Max(panel.ScreenHeight, 8 + standIns.Count * StandInStep);
        }

        // Grow the panel so nothing is out of range (GO rejects positions beyond the screen)
        foreach (var img in panel.Images)
        {
            panel.ScreenWidth = Math.Max(panel.ScreenWidth, img.PositionX + Math.Max(img.Width, 1));
            panel.ScreenHeight = Math.Max(panel.ScreenHeight, img.PositionY + Math.Max(img.Height, 1));
        }
        foreach (var el in panel.Elements)
        {
            var (w, h) = Reach(el);
            panel.ScreenWidth = Math.Max(panel.ScreenWidth, el.PositionX + w);
            panel.ScreenHeight = Math.Max(panel.ScreenHeight, el.PositionY + h);
        }
        panel.ScreenWidth = Math.Clamp(panel.ScreenWidth, 100, 32000);
        panel.ScreenHeight = Math.Clamp(panel.ScreenHeight, 100, 32000);

        context.LogInfo($"Panel '{panel.Name}' (page {page.Id}): {panel.ScreenWidth}x{panel.ScreenHeight}, " +
                        $"{panel.Images.Count} images, {panel.Elements.Count} elements " +
                        $"({panel.Elements.Count(e => e.ElementType == PanelElementType.Switch)} switches, " +
                        $"{panel.Elements.Count(e => e.ElementType == PanelElementType.Enclosure)} enclosures, " +
                        $"{panel.Elements.Count(e => e.ElementType == PanelElementType.Manual)} manuals, " +
                        $"{panel.Elements.Count(e => e.ElementType == PanelElementType.Label)} labels)");
        return panel;
    }

    // ------------------------------------------------------------------ page selection

    private static HwObject? SelectMainPage(ConversionContext context)
    {
        var pages = context.HwGraph.GetObjectsByType("DisplayPage").OrderBy(p => p.Id).ToList();
        if (pages.Count == 0) return null;

        var general = context.HwGraph.General;
        int defaultPage = general != null ? A(general, "SpecialObjects_DefaultDisplayPageID", "j1") : 0;
        var byDefault = pages.FirstOrDefault(p => p.Id == defaultPage);
        if (byDefault != null) return byDefault;

        // Prefer a page that is not a crescendo/settings page
        return pages.FirstOrDefault(p =>
        {
            string n = S(p, "Name", "b") ?? "";
            return !n.Contains("CRESC", StringComparison.OrdinalIgnoreCase);
        }) ?? pages[0];
    }

    private static GoPanel CreateDefaultPanel(ConversionContext context)
    {
        // No console picture: let GrandOrgue lay everything out itself
        var organ = context.GoOrgan;
        foreach (var m in organ.Manuals) m.Displayed = true;
        foreach (var s in organ.Switches) s.Displayed = true;
        foreach (var t in organ.Tremulants) t.Displayed = true;
        int stops = organ.Switches.Count + organ.Tremulants.Count;
        return new GoPanel
        {
            Name = "Console",
            HasPedals = organ.HasPedals,
            DrawstopCols = Math.Clamp((stops + 15) / 16 * 2, 2, 12),
            DrawstopRows = Math.Clamp((stops + 1) / 2, 1, 20),
        };
    }

    /// <summary>Room for one GrandOrgue default drawstop (64 px) and a gap.</summary>
    private const int StandInStep = 72;

    // ------------------------------------------------------------------ switches

    private static void AddSwitchElements(ConversionContext context, GoPanel panel, int pageId, HashSet<int> used, bool isMain, bool othersConverted)
    {
        var display = context.Display;
        var organ = context.GoOrgan;
        int elsewhere = 0;
        // The button drawn for each picture: a Hauptwerk button that drives several switches through linkages («Tromba 8P.
        // Trombone 8 P.» of Costa Serina pulls three stops) is ONE button, the other switches follow it (11 Dec 2026: they
        // were three buttons in the same place, a click pulled only the top one)
        var drawnFor = new Dictionary<int, int>();

        for (int i = 0; i < organ.Switches.Count; i++)
        {
            int goIndex = i + 1;
            string? hwUid = context.IdMapper.GetHwUid($"Switch{goIndex:D3}");
            if (hwUid == null || !int.TryParse(hwUid.Split('_').Last(), out int hwSwitchId)) continue;
            if (context.ComputedSwitches.ContainsValue(goIndex)) continue; // no button of its own

            var dispSwitch = display.FindDisplaySwitch(hwSwitchId, pageId);
            var instance = dispSwitch != null ? display.GetImageSetInstance(A(dispSwitch, "Disp_ImageSetInstanceID", "k")) : null;
            var info = instance != null ? display.GetImageInfo(instance) : null;

            if (info == null || info.DisplayPageId != pageId)
            {
                organ.Switches[i].Displayed = false;
                // A switch drawn on another converted page has its place there. Only the main page shows a stand-in
                // (a GO default drawstop at the panel edge) for a switch drawn nowhere, or when the other pages are not converted
                if (!isMain || othersConverted && display.FindDisplaySwitch(hwSwitchId, 0) != null)
                {
                    elsewhere++;
                    continue;
                }
                panel.Elements.Add(new GoPanelElement
                {
                    ElementType = PanelElementType.Switch,
                    ElementIndex = goIndex,
                    PositionX = 0,
                    PositionY = 0,
                });
                context.LogWarning($"Switch '{organ.Switches[i].Name}' has no console image, placed with default bitmap");
                continue;
            }

            used.Add(info.ImageSetInstanceId);
            if (drawnFor.TryGetValue(info.ImageSetInstanceId, out int leader))
            {
                var follower = organ.Switches[i];
                if (follower.Function == "Input" && follower.SwitchRefs.Count == 0)
                {
                    follower.Function = "Or";
                    follower.SwitchRefs.Add(leader);
                    follower.Displayed = false;
                    context.LogInfo($"Switch '{follower.Name}' follows '{organ.Switches[leader - 1].Name}': one button drives both");
                    continue;
                }
            }
            else drawnFor[info.ImageSetInstanceId] = goIndex;

            int onIdx = A(dispSwitch!, "Disp_ImageSetIndexEngaged", "l", 2);
            int offIdx = A(dispSwitch!, "Disp_ImageSetIndexDisengaged", "m", 1);
            string? onFile = info.GetBitmap(onIdx);
            string? offFile = info.GetBitmap(offIdx);

            var (width, height) = ResolveImageSize(context, info, onFile ?? offFile);
            (width, height) = GrowToClickArea(info, width, height);

            var el = new GoPanelElement
            {
                ElementType = PanelElementType.Switch,
                ElementIndex = goIndex,
                PositionX = info.PositionX,
                PositionY = info.PositionY,
                Width = width,
                Height = height,
                ImageOn = onFile != null ? context.Paths.Resolve(info.InstallationPackageId, onFile) : null,
                ImageOff = offFile != null ? context.Paths.Resolve(info.InstallationPackageId, offFile) : null,
                LabelText = string.Empty, // the bitmap (or the attached text below) is the label
            };
            if (!string.IsNullOrEmpty(info.MaskFile))
            {
                el.MaskOn = context.Paths.Resolve(info.InstallationPackageId, info.MaskFile);
                el.MaskOff = el.MaskOn;
            }
            ApplyClickArea(info, el);

            ApplyAttachedText(display, info, el);
            panel.Elements.Add(el);
        }
        if (elsewhere > 0) context.LogInfo($"Page {pageId}: {elsewhere} switches not drawn here (they are on another page)");
    }

    /// <summary>
    /// A switch that only follows another (Function=Or of one switch) has no button of its own where its leader's button is:
    /// drawn over it, it took the click and did nothing (11 Dec 2026, Serina: «Violone ext» over «Violone», «XV norm» over «XV»).
    /// </summary>
    private static void DropCoveredFollowers(ConversionContext context, GoPanel panel)
    {
        var switches = context.GoOrgan.Switches;
        bool Valid(GoPanelElement e) => e.ElementType == PanelElementType.Switch && e.ElementIndex >= 1 && e.ElementIndex <= switches.Count;

        // Plain switches drawn in exactly the same place are ONE button on the console (12 Dec 2026: Lutheran Buda «PlenoP»,
        // «Pleno1», «Pleno2» three pictures on one spot, Grenzing «Basson Hautbois 8'» twice): the first drives the others
        var firstAt = new Dictionary<(int, int, int, int), int>();
        foreach (var el in panel.Elements.Where(Valid).ToList())
        {
            var sw = switches[el.ElementIndex - 1];
            if (sw.Function != "Input" || sw.SwitchRefs.Count != 0 || el.Width <= 0) continue;
            var at = (el.PositionX, el.PositionY, el.Width, el.Height);
            if (!firstAt.TryGetValue(at, out int leader)) { firstAt[at] = el.ElementIndex; continue; }
            if (leader == el.ElementIndex) continue;
            sw.Function = "Or";
            sw.SwitchRefs.Add(leader);
            sw.Displayed = false;
            panel.Elements.Remove(el);
            context.LogInfo($"Switch '{sw.Name}' drawn where '{switches[leader - 1].Name}' is: one button drives both");
        }

        // A computed switch (And/Or of others) cannot be clicked: drawn OVER a plain button it takes the click and does
        // nothing. Drawn under it (the pictures of a split knob or of a lever, which AddIndicatorElements and
        // AddControlPictures put first) it is what shows the state, and the button above gets the click: kept (17 Dec 2026;
        // from 12 Dec they were dropped too, and Nordheim's «Gedeckt 8 RC 000» knobs no longer moved)
        var buttons = new List<GoPanelElement>();
        foreach (var el in panel.Elements.Where(Valid).ToList())
        {
            var sw = switches[el.ElementIndex - 1];
            if (sw.Function == "Input") { buttons.Add(el); continue; }
            if (!buttons.Any(k => Covers(k, el))) continue;
            panel.Elements.Remove(el);
            context.LogInfo($"Switch '{sw.Name}' is computed: its picture over another button dropped");
        }

        var pictures = panel.Elements.Where(e => Valid(e) && context.ComputedSwitches.ContainsValue(e.ElementIndex)).ToHashSet();
        var byIndex = panel.Elements.Where(e => e.ElementType == PanelElementType.Switch).GroupBy(e => e.ElementIndex).ToDictionary(g => g.Key, g => g.First());
        foreach (var el in byIndex.Values.ToList())
        {
            if (el.ElementIndex < 1 || el.ElementIndex > switches.Count) continue;
            var sw = switches[el.ElementIndex - 1];
            if (sw.Function == "Input" || sw.SwitchRefs.Count != 1 || pictures.Contains(el) || !byIndex.TryGetValue(sw.SwitchRefs[0], out var leader)) continue;
            if (Covers(leader, el) || Covers(el, leader))
            {
                panel.Elements.Remove(el);
                context.LogInfo($"Switch '{sw.Name}' follows '{switches[sw.SwitchRefs[0] - 1].Name}': its button over the leader's dropped");
            }
        }
    }

    /// <summary>Whether most of the smaller of the two buttons lies under the other.</summary>
    private static bool Covers(GoPanelElement a, GoPanelElement b)
    {
        int w = Math.Min(a.PositionX + a.Width, b.PositionX + b.Width) - Math.Max(a.PositionX, b.PositionX);
        int h = Math.Min(a.PositionY + a.Height, b.PositionY + b.Height) - Math.Max(a.PositionY, b.PositionY);
        if (w <= 0 || h <= 0) return false;
        double smaller = Math.Min((double)Math.Max(1, a.Width) * Math.Max(1, a.Height), (double)Math.Max(1, b.Width) * Math.Max(1, b.Height));
        return w * (double)h / smaller > 0.5;
    }

    /// <summary>
    /// Hauptwerk "half stops" (bass/treble) are drawn with a tiny transparent marker bitmap while the
    /// ImageSet's clickable area is the real button; sizing the element from the bitmap left a few
    /// untouchable pixels. A marker of 16 px or less is stretched over the clickable area.
    /// </summary>
    private static (int Width, int Height) GrowToClickArea(HwImageInfo info, int width, int height)
    {
        if (!info.HasClickArea || width > 16 || height > 16) return (width, height);
        if (info.ClickRight <= width && info.ClickBottom <= height) return (width, height);
        return (Math.Max(width, info.ClickRight), Math.Max(height, info.ClickBottom));
    }

    /// <summary>
    /// Display-only Hauptwerk switches (the 4 states of a split-stop knob picture) whose state is a logic
    /// combination (AND / NOT) of switches that exist in the GO organ: they become GrandOrgue And/Not switches
    /// drawn as panel elements, placed before the clickable ones so the halves stay on top.
    /// </summary>
    private static void AddIndicatorElements(ConversionContext context, GoPanel panel, int pageId, HashSet<int> used)
    {
        var display = context.Display;
        var organ = context.GoOrgan;
        var inserted = new List<GoPanelElement>();

        foreach (var sw in context.HwGraph.GetObjectsByType("Switch").OrderBy(s => s.Id))
        {
            if (HwDisplayResolver.B(sw, "Clickable", "i")) continue;
            if (context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Switch", sw.Id)) > 0) continue;
            var instance = display.GetImageSetInstance(A(sw, "Disp_ImageSetInstanceID", "k"));
            var info = instance != null ? display.GetImageInfo(instance) : null;
            if (info == null || info.DisplayPageId != pageId || used.Contains(info.ImageSetInstanceId)) continue;

            var links = display.GetLinksTo(sw.Id);
            if (links.Count != 1) continue;
            var link = links[0];

            int a = ResolveMirror(context, link.Source, NotOf, 0);
            if (a == 0) continue;
            int b = link.Condition > 0 ? ResolveMirror(context, link.Condition, NotOf, 0) : 0;
            if (link.Condition > 0 && b == 0) continue;

            int onIdx = A(sw, "Disp_ImageSetIndexEngaged", "l", 2);
            int offIdx = A(sw, "Disp_ImageSetIndexDisengaged", "m", 1);
            string? onFile = info.GetBitmap(onIdx);
            string? offFile = info.GetBitmap(offIdx);
            if (onFile == null || offFile == null) continue;

            var inputs = new List<int> { link.SourceNot ? NotOf(a) : a };
            if (b > 0) inputs.Add(link.ConditionNot ? NotOf(b) : b);

            var goSwitch = new GoSwitch
            {
                Name = S(sw, "Name", "b") ?? $"Indicator {sw.Id}",
                Function = "And",
                Displayed = false,
                StoreInDivisional = false,
                StoreInGeneral = false,
            };
            goSwitch.SwitchRefs.AddRange(inputs);
            organ.Switches.Add(goSwitch);
            int goIndex = organ.Switches.Count;
            context.IdMapper.MapObject(IdMapper.MakeHwUid("Switch", sw.Id), $"Switch{goIndex:D3}", goIndex);
            used.Add(info.ImageSetInstanceId);

            var (width, height) = ResolveImageSize(context, info, onFile);
            var el = new GoPanelElement
            {
                ElementType = PanelElementType.Switch,
                ElementIndex = goIndex,
                PositionX = info.PositionX,
                PositionY = info.PositionY,
                Width = width,
                Height = height,
                ImageOn = context.Paths.Resolve(info.InstallationPackageId, onFile),
                ImageOff = context.Paths.Resolve(info.InstallationPackageId, offFile),
                LabelText = string.Empty,
            };
            if (!string.IsNullOrEmpty(info.MaskFile))
            {
                el.MaskOn = context.Paths.Resolve(info.InstallationPackageId, info.MaskFile);
                el.MaskOff = el.MaskOn;
            }
            inserted.Add(el);
        }

        // Drawn first = underneath the clickable elements
        for (int i = 0; i < inserted.Count; i++) panel.Elements.Insert(i, inserted[i]);
        if (inserted.Count > 0)
            context.LogInfo($"Indicator switches (split-stop knob states) drawn: {inserted.Count}");

        int NotOf(int idx) => BuildSwitchesStep.NotOf(context, idx);
    }

    /// <summary>More buttons than this behind one picture are not drawn (2^n states).</summary>
    private const int MostPictureInputs = 4;

    /// <summary>
    /// Pictures Hauptwerk draws from a continuous control the organist does not touch, whose value follows some buttons: a
    /// lever of three positions (17 Dec 2026, Azzio's Sesquialtera stayed still: its control was dropped), a stop knob that
    /// slides. The buttons themselves are invisible areas over it. Each picture becomes an element drawn while its state
    /// holds, under the buttons that take the clicks.
    /// </summary>
    private static void AddControlPictures(ConversionContext context, GoPanel panel, int pageId, HashSet<int> used)
    {
        var display = context.Display;
        var logic = context.Logic;
        var inserted = new List<GoPanelElement>();

        foreach (var control in context.HwGraph.GetObjectsByType("ContinuousControl").OrderBy(c => c.Id))
        {
            if (HwDisplayResolver.B(control, "Clickable", "h")) continue;
            var instance = display.GetImageSetInstance(A(control, "ImageSetInstanceID", "j"));
            var info = instance != null ? display.GetImageInfo(instance) : null;
            if (info == null || info.DisplayPageId != pageId || used.Contains(info.ImageSetInstanceId)) continue;

            if (logic.InputsOfControl(control.Id) is not { Count: > 0 and <= MostPictureInputs } inputs) continue;
            var buttons = inputs.ToDictionary(i => i, i => logic.SwitchesOf(i)
                .Select(s => context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Switch", s))).FirstOrDefault(g => g > 0));
            if (buttons.Values.Any(g => g <= 0)) continue; // follows a button this organ does not have

            // the picture of every state of the buttons
            var order = inputs.ToList();
            var pictures = new int[1 << order.Count];
            for (int state = 0; state < pictures.Length; state++)
                pictures[state] = logic.ValueOf(control.Id, HwSwitchLogic.With(inputs, order.Where((_, bit) => (state >> bit & 1) != 0).ToArray())) is { } value
                    ? logic.PictureAt(display.GetImageSetId(instance!), value) : 0;
            var shown = pictures.Distinct().ToList();
            if (shown.Count < 2 || shown.Any(p => p <= 0 || !info.Bitmaps.ContainsKey(p))) continue;

            var (width, height) = ResolveImageSize(context, info, info.GetBitmap(shown[0]));
            if (width <= 0 || height <= 0) continue;
            used.Add(info.ImageSetInstanceId);
            string name = S(control, "Name", "b") ?? $"Picture {control.Id}";
            string Path(int picture) => context.Paths.Resolve(info.InstallationPackageId, info.GetBitmap(picture)!);

            if (shown.Count == 2) AddPicture(shown[1], Path(shown[0])); // pictures[0] = every button off
            else foreach (int picture in shown) AddPicture(picture, Blank(context, width, height));

            void AddPicture(int picture, string off)
            {
                var el = new GoPanelElement
                {
                    ElementType = PanelElementType.Switch,
                    ElementIndex = WhileIn(context, order.Select(i => buttons[i]).ToList(), s => pictures[s] == picture, $"{name} {picture}"),
                    PositionX = info.PositionX,
                    PositionY = info.PositionY,
                    Width = width,
                    Height = height,
                    ImageOn = Path(picture),
                    ImageOff = off,
                    LabelText = string.Empty,
                };
                if (!string.IsNullOrEmpty(info.MaskFile))
                {
                    el.MaskOn = context.Paths.Resolve(info.InstallationPackageId, info.MaskFile);
                    el.MaskOff = el.MaskOn;
                }
                inserted.Add(el);
            }
        }

        for (int i = 0; i < inserted.Count; i++) panel.Elements.Insert(i, inserted[i]);
        if (inserted.Count > 0) context.LogInfo($"Pictures that follow the stops (levers, sliding knobs): {inserted.Count}");
    }

    /// <summary>The file of a picture with nothing on it, made by the conversion beside the .organ.</summary>
    private static string Blank(ConversionContext context, int width, int height)
    {
        string file = $"Ripieno-trasparente-{width}x{height}.png";
        if (!context.GeneratedImages.ContainsKey(file)) context.GeneratedImages[file] = TransparentPng.Create(width, height);
        return file;
    }

    /// <summary>
    /// The computed switch that is on in the states asked for (bit k = button k engaged): one And when the states differ in
    /// nothing else, an Or of them otherwise.
    /// </summary>
    private static int WhileIn(ConversionContext context, List<int> buttons, Func<int, bool> wanted, string name)
    {
        int all = (1 << buttons.Count) - 1;
        var states = Enumerable.Range(0, all + 1).Where(wanted).ToList();
        int engaged = states.Aggregate(all, (a, s) => a & s), released = states.Aggregate(all, (a, s) => a & ~s);
        int needed = engaged | released;
        bool one = states.Count == 1 << System.Numerics.BitOperations.PopCount((uint)(all & ~needed));

        int And(int on, int off) => BuildSwitchesStep.Computed(context, "And", buttons.Select((go, k) =>
            (on >> k & 1) != 0 ? go : (off >> k & 1) != 0 ? BuildSwitchesStep.NotOf(context, go) : 0).Where(go => go > 0).ToList(), name);
        return one ? And(engaged, released)
            : BuildSwitchesStep.Computed(context, "Or", states.Select(s => And(s, all & ~s)).ToList(), name);
    }

    /// <summary>The GO switch that always mirrors a Hauptwerk switch (itself or a plain-linked neighbour), 0 if none.</summary>
    private static int ResolveMirror(ConversionContext context, int hwSwitchId, Func<int, int> notOf, int depth)
    {
        var seen = new HashSet<int>();
        var queue = new Queue<int>();
        queue.Enqueue(hwSwitchId);
        while (queue.Count > 0)
        {
            int id = queue.Dequeue();
            if (!seen.Add(id) || seen.Count > 12) continue;
            int idx = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Switch", id));
            if (idx > 0) return idx;
            foreach (var n in context.Display.GetPlainNeighbours(id)) queue.Enqueue(n);
        }
        // A pure negation of another switch (Hauptwerk "StdPg_Stop_!2101" style helpers)
        var links = context.Display.GetLinksTo(hwSwitchId);
        if (depth < 4 && links.Count == 1 && links[0].Condition <= 0 && links[0].SourceNot)
        {
            int inner = ResolveMirror(context, links[0].Source, notOf, depth + 1);
            if (inner > 0) return notOf(inner);
        }
        return 0;
    }

    /// <summary>
    /// Hauptwerk lets the clickable area stick out of the bitmap, GrandOrgue refuses to load the
    /// organ when MouseRect goes past the element's Width/Height ("Out of range value"), so the
    /// area is clipped to the element.
    /// </summary>
    private static void ApplyClickArea(HwImageInfo info, GoPanelElement el)
    {
        if (!info.HasClickArea) return;

        int left = Math.Max(0, info.ClickLeft);
        int top = Math.Max(0, info.ClickTop);
        int right = info.ClickRight;
        int bottom = info.ClickBottom;
        if (el.Width > 0)
        {
            left = Math.Min(left, el.Width - 1);
            right = Math.Min(right, el.Width);
        }
        if (el.Height > 0)
        {
            top = Math.Min(top, el.Height - 1);
            bottom = Math.Min(bottom, el.Height);
        }

        el.MouseRectLeft = left;
        el.MouseRectTop = top;
        el.MouseRectWidth = Math.Max(1, right - left);
        el.MouseRectHeight = Math.Max(1, bottom - top);
    }

    /// <summary>
    /// Size of a drawn image. Hauptwerk ImageSets normally omit ImageWidthPixels/ImageHeightPixels
    /// and take the size from the bitmap, so we read the bitmap header; the clickable area is the
    /// last resort when the file cannot be found.
    /// </summary>
    private static (int Width, int Height) ResolveImageSize(ConversionContext context, HwImageInfo info, string? file)
    {
        if (info.Width > 0 && info.Height > 0) return (info.Width, info.Height);

        if (!string.IsNullOrEmpty(file))
        {
            var absolute = context.Paths.ResolveAbsolute(info.InstallationPackageId, file);
            var size = ImageSizeReader.TryGetSize(absolute);
            if (size != null) return size.Value;
        }

        if (info.HasClickArea)
            return (info.ClickRight - info.ClickLeft, info.ClickBottom - info.ClickTop);

        return (0, 0);
    }

    private static void ApplyAttachedText(HwDisplayResolver display, HwImageInfo info, GoPanelElement el)
    {
        var text = display.GetAttachedText(info.ImageSetInstanceId);
        if (text == null || string.IsNullOrWhiteSpace(text.Text)) return;

        el.LabelText = text.Text;
        el.LabelColour = text.Colour;
        // GrandOrgue reads DispLabelFontSize in points, Hauptwerk writes pixels
        el.LabelFontSize = text.FontSizePoints;
        el.LabelFontName = text.FontName;
        if (text.RelativeToImage && el.Width > 0 && el.Height > 0)
        {
            int left = Math.Clamp(text.X, 0, el.Width - 1);
            int top = Math.Clamp(text.Y, 0, el.Height - 1);
            int w = text.Width > 0 ? Math.Min(text.Width, el.Width - left) : el.Width - left;
            int h = text.Height > 0 ? Math.Min(text.Height, el.Height - top) : el.Height - top;
            el.TextRectLeft = left;
            el.TextRectTop = top;
            el.TextRectWidth = Math.Max(1, w);
            el.TextRectHeight = Math.Max(1, h);
        }
    }

    // ------------------------------------------------------------------ combination pistons

    /// <summary>
    /// Draws the combination pistons: the generals and divisionals built by
    /// <see cref="BuildCombinationsStep"/>, plus GrandOrgue's own Set and general cancel buttons.
    ///
    /// The piston that fires a Hauptwerk combination is a Switch whose
    /// DefaultInputOutputSwitchAsgnCode equals the CombinationTypeCode, so the console button is
    /// found by walking the switch linkage from there, exactly as for a drawstop.
    /// </summary>
    private static void AddCombinationElements(ConversionContext context, GoPanel panel, int pageId, HashSet<int> used)
    {
        if (!context.Options.ConvertCombinations) return;

        var display = context.Display;
        var organ = context.GoOrgan;

        // Hauptwerk switch that fires each combination code
        var switchByCode = new Dictionary<int, int>();
        foreach (var sw in context.HwGraph.GetObjectsByType("Switch"))
        {
            int code = A(sw, "DefaultInputOutputSwitchAsgnCode", "c");
            if (code > 0) switchByCode.TryAdd(code, sw.Id);
        }

        int drawn = 0, missing = 0;
        // One picture is one piston: a combination reaching through linkages the picture already drawn for another
        // (12 Dec 2026, Grenzing: the divisionals of two manuals on the same spot) gets no second button over it
        var pistonPictures = new HashSet<int>();

        foreach (var comb in context.HwGraph.GetObjectsByType("Combination").OrderBy(c => c.Id))
        {
            int code = A(comb, "CombinationTypeCode", "c");
            var kind = BuildCombinationsStep.Classify(code);
            if (kind == BuildCombinationsStep.CombinationKind.None) continue;

            if (!switchByCode.TryGetValue(code, out int hwSwitchId)) continue;
            var info = FindConsoleImage(display, hwSwitchId, pageId, out var dispSwitch);
            if (info == null) { missing++; continue; }
            if (!pistonPictures.Add(info.ImageSetInstanceId)) continue;

            var el = new GoPanelElement();
            switch (kind)
            {
                case BuildCombinationsStep.CombinationKind.MasterCapture:
                    el.CustomType = "Set";
                    break;
                case BuildCombinationsStep.CombinationKind.GeneralCancel:
                    el.CustomType = "GC";
                    break;
                case BuildCombinationsStep.CombinationKind.General:
                {
                    int index = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Combination", comb.Id));
                    if (index <= 0) continue;
                    el.ElementType = PanelElementType.General;
                    el.ElementIndex = index;
                    break;
                }
                case BuildCombinationsStep.CombinationKind.Divisional:
                {
                    string? goUid = context.IdMapper.GetGoUid(IdMapper.MakeHwUid("Combination", comb.Id));
                    if (goUid == null) continue; // a division without its own keyboard
                    int index = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Combination", comb.Id));
                    el.ElementType = PanelElementType.Divisional;
                    el.ElementIndex = index;
                    el.ManualIndex = ManualOfDivisional(goUid);
                    break;
                }
            }

            used.Add(info.ImageSetInstanceId);
            ApplyConsoleImage(context, info, dispSwitch!, el);
            // Two pictures on exactly one spot are one piston too (Grenzing: divisionals of manuals 2 and 3 at 670,430)
            if (IsSpeck(el)) continue;
            if (panel.Elements.Any(o => o.ElementType is PanelElementType.General or PanelElementType.Divisional
                    && o.PositionX == el.PositionX && o.PositionY == el.PositionY && o.Width == el.Width && o.Height == el.Height))
                continue;
            panel.Elements.Add(el);
            drawn++;
        }

        // The master capture switch is named in _General, not through a combination code
        var general = context.HwGraph.General;
        int masterCapture = general != null ? A(general, "SpecialObjects_MasterCaptureSwitchID", "k1") : 0;
        if (masterCapture > 0 && !panel.Elements.Any(e => e.CustomType == "Set"))
        {
            var info = FindConsoleImage(display, masterCapture, pageId, out var dispSwitch);
            if (info != null)
            {
                var el = new GoPanelElement { CustomType = "Set" };
                used.Add(info.ImageSetInstanceId);
                ApplyConsoleImage(context, info, dispSwitch!, el);
                if (!IsSpeck(el))
                {
                    panel.Elements.Add(el);
                    drawn++;
                }
            }
        }

        context.LogInfo($"Combination pistons drawn on the console: {drawn}" +
                        (missing > 0 ? $" ({missing} have no console image)" : ""));
    }

    /// <summary>
    /// A piston drawn a pixel or two wide is a hidden marker, not a button: over a stop it stole its click (12 Dec 2026,
    /// Utrecht and Rotterdam: «Set» 1x1 on «RW Fluit 2»).
    /// </summary>
    private static bool IsSpeck(GoPanelElement el) => el.Width > 0 && el.Height > 0 && el.Width * el.Height <= 4;

    /// <summary>Index of the manual a divisional belongs to, from its "ManualNNNDivisionalNNN" uid.</summary>
    private static int ManualOfDivisional(string goUid)
    {
        int start = "Manual".Length;
        return int.TryParse(goUid.AsSpan(start, 3), out int manual) ? manual : 0;
    }

    /// <summary>The console image of the switch that drives <paramref name="hwSwitchId"/>, if any.</summary>
    private static HwImageInfo? FindConsoleImage(HwDisplayResolver display, int hwSwitchId, int pageId,
        out HwObject? dispSwitch)
    {
        dispSwitch = display.FindDisplaySwitch(hwSwitchId, pageId);
        if (dispSwitch == null) return null;
        var instance = display.GetImageSetInstance(A(dispSwitch, "Disp_ImageSetInstanceID", "k"));
        var info = instance != null ? display.GetImageInfo(instance) : null;
        return info != null && info.DisplayPageId == pageId ? info : null;
    }

    /// <summary>Position, bitmaps, click area and label of a button drawn with Hauptwerk images.</summary>
    private static void ApplyConsoleImage(ConversionContext context, HwImageInfo info, HwObject dispSwitch,
        GoPanelElement el)
    {
        int onIdx = A(dispSwitch, "Disp_ImageSetIndexEngaged", "l", 2);
        int offIdx = A(dispSwitch, "Disp_ImageSetIndexDisengaged", "m", 1);
        string? onFile = info.GetBitmap(onIdx);
        string? offFile = info.GetBitmap(offIdx);
        var (width, height) = ResolveImageSize(context, info, onFile ?? offFile);
        (width, height) = GrowToClickArea(info, width, height);

        el.PositionX = info.PositionX;
        el.PositionY = info.PositionY;
        el.Width = width;
        el.Height = height;
        el.ImageOn = onFile != null ? context.Paths.Resolve(info.InstallationPackageId, onFile) : null;
        el.ImageOff = offFile != null ? context.Paths.Resolve(info.InstallationPackageId, offFile) : null;
        el.LabelText = string.Empty;
        if (!string.IsNullOrEmpty(info.MaskFile))
        {
            el.MaskOn = context.Paths.Resolve(info.InstallationPackageId, info.MaskFile);
            el.MaskOff = el.MaskOn;
        }
        ApplyClickArea(info, el);
        ApplyAttachedText(context.Display, info, el);
    }

    // ------------------------------------------------------------------ enclosures

    private static void AddEnclosureElements(ConversionContext context, GoPanel panel, int pageId, HashSet<int> used, bool isMain, bool othersConverted)
    {
        var display = context.Display;
        var organ = context.GoOrgan;
        var hwEnclosures = context.HwGraph.GetObjectsByType("Enclosure").OrderBy(e => e.Id).ToList();

        for (int i = 0; i < organ.Enclosures.Count && i < hwEnclosures.Count; i++)
        {
            var hwEnc = hwEnclosures[i];
            int shutterCtrl = A(hwEnc, "ShutterPositionContinuousControlID", "c");
            var dispCtrl = display.FindDisplayControl(shutterCtrl, pageId);
            var instance = dispCtrl != null ? display.GetImageSetInstance(A(dispCtrl, "ImageSetInstanceID", "j")) : null;
            var info = instance != null ? display.GetImageInfo(instance) : null;

            var el = new GoPanelElement
            {
                ElementType = PanelElementType.Enclosure,
                ElementIndex = i + 1,
            };

            if (info != null && info.DisplayPageId == pageId && info.Bitmaps.Count > 0)
            {
                used.Add(info.ImageSetInstanceId);
                el.PositionX = info.PositionX;
                el.PositionY = info.PositionY;
                el.Width = info.Width;
                el.Height = info.Height;
                el.LabelText = string.Empty;
                foreach (var bmp in display.GetEnclosureBitmaps(info, display.GetImageSetId(instance!)))
                    el.Bitmaps.Add(context.Paths.Resolve(info.InstallationPackageId, bmp));
                if (!string.IsNullOrEmpty(info.MaskFile))
                    el.MaskOn = context.Paths.Resolve(info.InstallationPackageId, info.MaskFile);
            }
            else
            {
                // Drawn on another converted page: it has its place there
                if (!isMain || othersConverted && display.FindDisplayControl(shutterCtrl, 0) != null) continue;
                // GO default enclosure bitmaps, stacked at the right edge
                el.PositionX = Math.Max(0, panel.ScreenWidth - 60);
                el.PositionY = 10 + i * 130;
                context.LogWarning($"Enclosure '{organ.Enclosures[i].Name}' has no console image, placed with default bitmap");
            }
            panel.Elements.Add(el);
        }
    }

    // ------------------------------------------------------------------ manuals

    /// <summary>The number GrandOrgue gives a manual: the pedal is 0 only when the organ has one, otherwise the first manual is 1.</summary>
    internal static int OdfManualNumber(GoOrgan organ, int listIndex) => organ.HasPedals ? listIndex : listIndex + 1;

    private static void AddManualElements(ConversionContext context, GoPanel panel, int pageId, bool isMain)
    {
        var organ = context.GoOrgan;
        var keyboards = context.HwGraph.GetObjectsByType("Keyboard").ToList();
        var placed = new HashSet<int>();

        // Display keyboards: KeyGen_DisplayPageID (k), position (l, m), division (x)
        foreach (var kb in keyboards.OrderBy(k => k.Id))
        {
            if (A(kb, "KeyGen_DisplayPageID", "k") != pageId) continue;
            int x = A(kb, "KeyGen_DispKeyboardLeftXPos", "l", -1);
            int y = A(kb, "KeyGen_DispKeyboardTopYPos", "m", -1);
            if (x < 0 || y < 0) continue;

            int manualIdx = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Keyboard", kb.Id));
            if (manualIdx < 0)
            {
                int divId = A(kb, "Hint_PrimaryAssociatedDivisionID", "x");
                manualIdx = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Division", divId));
            }
            if (manualIdx < 0 || manualIdx >= organ.Manuals.Count || !placed.Add(manualIdx)) continue;

            organ.Manuals[manualIdx].Displayed = false; // drawn by the element, not the layout engine
            organ.Manuals[manualIdx].PositionX = x;
            organ.Manuals[manualIdx].PositionY = y;
            var el = new GoPanelElement
            {
                ElementType = PanelElementType.Manual,
                ManualIndex = OdfManualNumber(organ, manualIdx),
                PositionX = x,
                PositionY = y,
            };
            ApplyKeyImages(context, kb, organ.Manuals[manualIdx], el);
            panel.Elements.Add(el);
        }

        AddKeysDrawnOneByOne(context, panel, pageId, placed);

        // A console with no keyboard of its own keeps Displayed=Y, so the layout engine draws them (main page; the other
        // pages run after it and switch the flag off for the keyboards they draw). Where the set draws some, the one it
        // leaves out is a floating division (Redemeer's Positive): the layout engine put it over the pedalboard (17 Dec 2026)
        if (isMain)
        for (int i = 0; i < organ.Manuals.Count; i++)
            if (!placed.Contains(i)) organ.Manuals[i].Displayed = placed.Count == 0;
    }

    /// <summary>
    /// A keyboard with no position of its own: every KeyboardKey is a switch drawn on the page with its own image
    /// (Strassburg). Each key is written with its image and its distance from the one before.
    /// </summary>
    private static void AddKeysDrawnOneByOne(ConversionContext context, GoPanel panel, int pageId, HashSet<int> placed)
    {
        var organ = context.GoOrgan;
        var display = context.Display;
        foreach (var keys in context.HwGraph.GetObjectsByType("KeyboardKey").GroupBy(k => A(k, "KeyboardID", "a")))
        {
            int manualIdx = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Keyboard", keys.Key));
            if (manualIdx < 0 || manualIdx >= organ.Manuals.Count || placed.Contains(manualIdx)) continue;
            var drawn = new List<(int Note, HwImageInfo Info, HwObject Switch)>();
            foreach (var key in keys)
            {
                var sw = display.FindDisplaySwitch(A(key, "SwitchID", "b"), pageId);
                if (sw == null) continue;
                var instance = display.GetImageSetInstance(A(sw, "Disp_ImageSetInstanceID", "k"));
                if (instance == null || A(instance, "DisplayPageID", "e") != pageId) continue;
                if (display.GetImageInfo(instance) is { } info) drawn.Add((A(key, "NormalMIDINoteNumber", "c", 60), info, sw));
            }
            if (drawn.Count == 0) continue;
            drawn.Sort((p, q) => p.Note.CompareTo(q.Note));

            int left = drawn.Min(k => k.Info.PositionX), top = drawn.Min(k => k.Info.PositionY);
            var manual = organ.Manuals[manualIdx];
            manual.Displayed = false;
            manual.PositionX = left;
            manual.PositionY = top;
            var el = new GoPanelElement { ElementType = PanelElementType.Manual, ManualIndex = OdfManualNumber(organ, manualIdx), PositionX = left, PositionY = top };
            el.ExtraSettings["DisplayKeys"] = drawn.Count.ToString();
            el.ExtraSettings["DisplayFirstNote"] = drawn[0].Note.ToString();
            int pen = left;
            // A keyboard may skip notes (Azzio's first octave has no C#: keys 36, 38, 39...). GrandOrgue reads
            // DisplayFirstNote + i unless DisplayKeyNNN (the MIDI note that lights the key) says otherwise: without it
            // every key after the gap lit its right-hand neighbour (18 Dec 2026)
            bool gaps = drawn.Where((d, i) => d.Note != drawn[0].Note + i).Any();
            for (int i = 0; i < drawn.Count; i++)
            {
                var (note, info, sw) = drawn[i];
                string k = $"Key{i + 1:D3}";
                if (gaps)
                {
                    el.ExtraSettings[$"DisplayKey{i + 1:D3}"] = note.ToString();
                    el.ExtraSettings[$"DisplayKey{i + 1:D3}Note"] = note.ToString();
                }
                string? on = info.GetBitmap(A(sw, "Disp_ImageSetIndexEngaged", "l", 2)), off = info.GetBitmap(A(sw, "Disp_ImageSetIndexDisengaged", "m", 1));
                if (on != null) el.ExtraSettings[k + "ImageOn"] = context.Paths.Resolve(info.InstallationPackageId, on);
                if (off != null) el.ExtraSettings[k + "ImageOff"] = context.Paths.Resolve(info.InstallationPackageId, off);
                el.ExtraSettings[k + "Offset"] = (info.PositionX - pen).ToString();
                el.ExtraSettings[k + "YOffset"] = (info.PositionY - top).ToString();
                int next = i + 1 < drawn.Count ? drawn[i + 1].Info.PositionX : pen;
                int width = Math.Max(0, next - pen);
                el.ExtraSettings[k + "Width"] = width.ToString();
                pen += width;
            }
            placed.Add(manualIdx);
            panel.Elements.Add(el);
        }
    }

    /// <summary>
    /// Draws the keyboard with the Hauptwerk key bitmaps instead of the GrandOrgue built-in ones.
    ///
    /// Hauptwerk describes a keyboard with a KeyImageSet: one ImageSet per key shape (CF, D, EB,
    /// G, A, Sharp plus the special shapes for the two ends) and the horizontal spacing between
    /// consecutive keys. GrandOrgue names the same things after the note of the key
    /// (ImageOn_C, Width_Cis, Offset_D, with a First/Last prefix at the ends), so each shape is
    /// written once for the octave and once more for the first and the last key.
    /// Without these the manual is drawn with GrandOrgue's own key bitmaps, which are a
    /// different width, and the keyboard ends up wider than the console picture.
    /// </summary>
    private static void ApplyKeyImages(ConversionContext context, HwObject keyboard, GoManual manual, GoPanelElement el)
    {
        var display = context.Display;
        var keyImageSet = display.GetKeyImageSet(keyboard);
        if (keyImageSet == null)
        {
            context.LogWarning($"Keyboard '{manual.Name}' has no KeyImageSet, drawn with the GrandOrgue default keys");
            return;
        }

        var (upIndex, downIndex) = display.GetKeyImageIndices(keyImageSet);

        int keyCount = A(keyboard, "KeyGen_NumberOfKeys", "h", manual.NumberOfAccessibleKeys);
        int firstNote = A(keyboard, "KeyGen_MIDINoteNumberOfFirstKey", "i", manual.FirstAccessibleKeyMIDINoteNumber);
        if (keyCount > 0 && keyCount <= manual.NumberOfAccessibleKeys)
            el.ExtraSettings["DisplayKeys"] = keyCount.ToString();
        if (firstNote > 0)
            el.ExtraSettings["DisplayFirstNote"] = firstNote.ToString();
        int lastNote = firstNote + Math.Max(keyCount, 1) - 1;

        // The 12 shapes of a full octave, then the two ends which use their own shape
        foreach (var shape in HwDisplayResolver.KeyShapes)
            WriteKeyShape(context, keyImageSet, shape, shape.HwType, shape.GoType, upIndex, downIndex, el);

        var firstShape = HwDisplayResolver.KeyShapes[firstNote % 12];
        WriteKeyShape(context, keyImageSet, firstShape, firstShape.HwTypeFirst, firstShape.GoTypeFirst,
            upIndex, downIndex, el);

        // The last key needs no width: nothing is drawn to its right
        var lastShape = HwDisplayResolver.KeyShapes[lastNote % 12];
        WriteKeyShape(context, keyImageSet, lastShape, lastShape.HwTypeLast, lastShape.GoTypeLast,
            upIndex, downIndex, el, writeWidth: false);
    }

    /// <summary>
    /// The size an element covers on the screen. A keyboard has no Width/Height of its own (its keys have) and a label
    /// none either: both were left out, so a pedalboard or a label past the declared screen was cut off (12 Dec 2026,
    /// Oosterwijtwerd: screen 965x800, pedalboard down to 870, the right column of labels at 910).
    /// </summary>
    private static (int Width, int Height) Reach(GoPanelElement el)
    {
        int w = Math.Max(el.Width, 1), h = Math.Max(el.Height, 1);
        if (KeyboardReach.TryGetValue(el, out var keys)) return (Math.Max(w, keys.Width), Math.Max(h, keys.Height));
        if (el.ElementType == PanelElementType.Label && el.Width <= 0)
        {
            int size = Math.Max(el.LabelFontSize, 7);
            return (Math.Max(w, (el.LabelText?.Length ?? 0) * size * 3 / 4 + size), Math.Max(h, size * 2));
        }
        return (w, h);
    }

    /// <summary>Width and height of each keyboard drawn, from its key pictures (not written into the ODF).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GoPanelElement, KeyboardSize> KeyboardReach = new();
    private sealed record KeyboardSize(int Width, int Height);

    private static void GrowKeyboardReach(GoPanelElement el, int width, int height)
    {
        var old = KeyboardReach.TryGetValue(el, out var k) ? k : new KeyboardSize(0, 0);
        KeyboardReach.AddOrUpdate(el, new KeyboardSize(Math.Max(old.Width, width), Math.Max(old.Height, height)));
    }

    private static void WriteKeyShape(ConversionContext context, HwObject keyImageSet,
        HwDisplayResolver.KeyShape shape, string hwType, string goType,
        int upIndex, int downIndex, GoPanelElement el, bool writeWidth = true)
    {
        var display = context.Display;
        var images = display.GetKeyShapeImages(keyImageSet, hwType);
        if (images != null)
        {
            string? up = images.GetBitmap(upIndex);
            string? down = images.GetBitmap(downIndex);
            if (!string.IsNullOrEmpty(up))
            {
                el.ExtraSettings["ImageOff_" + goType] = context.Paths.Resolve(images.InstallationPackageId, up);
                var absolute = context.Paths.ResolveAbsolute(images.InstallationPackageId, up);
                var size = absolute != null ? ImageSizeReader.TryGetSize(absolute) : null;
                if (size != null) GrowKeyboardReach(el, 0, size.Value.Height);
            }
            if (!string.IsNullOrEmpty(down))
                el.ExtraSettings["ImageOn_" + goType] = context.Paths.Resolve(images.InstallationPackageId, down);
            if (!string.IsNullOrEmpty(images.MaskFile))
            {
                string mask = context.Paths.Resolve(images.InstallationPackageId, images.MaskFile);
                el.ExtraSettings["MaskOff_" + goType] = mask;
                el.ExtraSettings["MaskOn_" + goType] = mask;
            }
        }

        if (writeWidth)
        {
            int spacing = display.GetKeySpacing(keyImageSet, shape);
            if (spacing > 0) el.ExtraSettings["Width_" + goType] = spacing.ToString();
        }
        el.ExtraSettings["Offset_" + goType] = "0";
    }

    // ------------------------------------------------------------------ images & labels

    /// <summary>
    /// ImageSetInstances that belong to a Hauptwerk control (switch or continuous control).
    /// Those of controls we did not convert (combination pistons, setter...) would appear as
    /// dead buttons, so they are neither drawn as images nor labelled.
    /// </summary>
    private static HashSet<int> CollectControlInstances(ConversionContext context)
    {
        var controlInstances = new HashSet<int>();
        foreach (var sw in context.HwGraph.GetObjectsByType("Switch"))
        {
            int inst = A(sw, "Disp_ImageSetInstanceID", "k");
            if (inst > 0) controlInstances.Add(inst);
        }
        foreach (var cc in context.HwGraph.GetObjectsByType("ContinuousControl"))
        {
            int inst = A(cc, "ImageSetInstanceID", "j");
            if (inst > 0) controlInstances.Add(inst);
        }
        return controlInstances;
    }

    private static void AddStaticImages(ConversionContext context, GoPanel panel, int pageId,
        HashSet<int> used, HashSet<int> controlInstances)
    {
        var display = context.Display;
        var instances = context.HwGraph.GetObjectsByType("ImageSetInstance")
            .Where(i => A(i, "DisplayPageID", "e") == pageId)
            .OrderBy(i => A(i, "ScreenLayerNumber", "f"))
            .ThenBy(i => i.Id)
            .ToList();

        foreach (var inst in instances)
        {
            if (used.Contains(inst.Id) || controlInstances.Contains(inst.Id)) continue;
            var info = display.GetImageInfo(inst);
            if (info == null) continue;

            int defaultIdx = A(inst, "DefaultImageIndexWithinSet", "d", 1);
            string? file = info.GetBitmap(defaultIdx);
            if (string.IsNullOrEmpty(file)) continue;

            var img = new GoPanelImage
            {
                ImagePath = context.Paths.Resolve(info.InstallationPackageId, file),
                MaskPath = string.IsNullOrEmpty(info.MaskFile) ? null : context.Paths.Resolve(info.InstallationPackageId, info.MaskFile),
                PositionX = Math.Max(0, info.PositionX),
                PositionY = Math.Max(0, info.PositionY),
            };

            // Tiled backgrounds give right/bottom edges instead of a size
            int right = A(inst, "RightXPosPixelsIfTiling", "i");
            int bottom = A(inst, "BottomYPosPixelsIfTiling", "j");
            if (right > img.PositionX && bottom > img.PositionY)
            {
                img.Width = right - img.PositionX;
                img.Height = bottom - img.PositionY;
            }
            else
            {
                img.Width = info.Width;
                img.Height = info.Height;
            }
            panel.Images.Add(img);
        }
    }

    private static void AddLabels(ConversionContext context, GoPanel panel, int pageId,
        HashSet<int> used, HashSet<int> controlInstances)
    {
        var display = context.Display;
        var texts = context.HwGraph.GetObjectsByType("TextInstance")
            .Where(t => A(t, "DisplayPageID", "e") == pageId)
            .OrderBy(t => t.Id)
            .ToList();

        foreach (var t in texts)
        {
            var info = display.GetTextInfo(t);
            if (string.IsNullOrWhiteSpace(info.Text)) continue;

            int attached = A(t, "AttachedToImageSetInstanceID", "k");
            if (attached > 0 && used.Contains(attached)) continue; // already the label of an element
            if (attached > 0 && controlInstances.Contains(attached)) continue; // label of a control not converted

            int x = info.X, y = info.Y;
            if (attached > 0 && info.RelativeToImage)
            {
                var imgInfo = display.GetImageInfo(attached);
                if (imgInfo == null) continue; // text of a control we did not convert
                x += imgInfo.PositionX;
                y += imgInfo.PositionY;
            }

            panel.Elements.Add(new GoPanelElement
            {
                ElementType = PanelElementType.Label,
                LabelText = info.Text,
                PositionX = Math.Max(0, x),
                PositionY = Math.Max(0, y),
                Width = info.Width,
                Height = info.Height,
                LabelColour = info.Colour,
                LabelFontSize = info.FontSizePoints,
                LabelFontName = info.FontName,
            });
        }
    }
}
