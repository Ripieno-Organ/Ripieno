using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;

namespace Ripieno.Player.Engine.Layout;

/// <summary>
/// Makes the panel editor show what the player (and GrandOrgue) shows, from the same layout: the editor model only holds what
/// the ODF writes explicitly, while GrandOrgue also places elements by rows and columns, draws its own bitmaps and wood, and
/// reads an old-format main panel from [Organ] and the objects themselves.
/// <list type="bullet">
/// <item>Old format (no [Panel000] with NumberOfGUIElements): each panel is rebuilt as a new-format one, every element at the
/// place the layout gave it, with the display keys of its object. Saving it writes a [Panel000] that GrandOrgue draws the same.</item>
/// <item>New format: elements left to rows and columns (no PositionX/PositionY), or piled at 0,0 by a conversion, get the
/// position the layout gave them.</item>
/// <item>Both: GrandOrgue's own bitmaps (drawstops, pistons, keys, label plates, wood) are attached for display only.</item>
/// </list>
/// </summary>
public static class GoPanelAlignment
{
    /// <param name="odfImageSize">Pixel size of an image named in the ODF, or null when it cannot be read.</param>
    public static void Apply(GoOrgan organ, IReadOnlyDictionary<string, OdfSection> sections,
        Func<string, (int Width, int Height)?> odfImageSize)
    {
        var scenes = GoPanelLayout.Build(sections, odfImageSize);
        if (scenes.Count > 0 && !scenes[0].IsNewFormat) HandOverDisplayedObjects(organ);
        var aligned = new List<GoPanel>();
        var replaced = new HashSet<GoPanel>(ReferenceEqualityComparer.Instance);

        foreach (var scene in scenes)
        {
            string panelSection = scene.Group.Equals("Organ", StringComparison.OrdinalIgnoreCase) ? "Panel000" : scene.Group;
            var existing = organ.Panels.FirstOrDefault(p => string.Equals(p.SourceSection, panelSection, StringComparison.OrdinalIgnoreCase));
            GoPanel panel;
            if (scene.IsNewFormat && existing != null)
            {
                panel = existing;
                FillNewFormat(panel, scene);
            }
            else
            {
                panel = FromOldFormat(scene, sections);
                if (existing != null) replaced.Add(existing);
            }
            panel.Underlay.Clear();
            foreach (var wood in scene.Items.OfType<GoWoodItem>())
                panel.Underlay.Add(new GoPanelImage
                {
                    ImagePath = wood.Image,
                    PositionX = wood.Rect.X,
                    PositionY = wood.Rect.Y,
                    Width = wood.Rect.Width,
                    Height = wood.Rect.Height,
                });
            aligned.Add(panel);
        }

        // Panels the player does not build (past NumberOfPanels) stay as they were, after the others
        foreach (var panel in organ.Panels)
            if (!aligned.Contains(panel) && !replaced.Contains(panel)) aligned.Add(panel);

        organ.Panels.Clear();
        foreach (var panel in aligned) organ.Panels.Add(panel);
    }

    /// <summary>
    /// GrandOrgue still draws every object marked Displayed=Y on a new-format main panel, at its default grid place: once the
    /// console is rebuilt as [Panel000] elements, the flags must go or everything would be drawn twice. Combinations then keep
    /// storing those stops even if the ODF asked to store displayed drawstops only.
    /// </summary>
    private static void HandOverDisplayedObjects(GoOrgan organ)
    {
        foreach (var manual in organ.Manuals)
        {
            manual.Displayed = false;
            foreach (var stop in manual.Stops) stop.Displayed = false;
            foreach (var coupler in manual.Couplers) coupler.Displayed = false;
        }
        foreach (var tremulant in organ.Tremulants) tremulant.Displayed = false;
        foreach (var sw in organ.Switches) sw.Displayed = false;
        organ.CombinationsStoreNonDisplayedDrawstops = true;
    }

    // ------------------------------------------------------------------ new format

    private static void FillNewFormat(GoPanel panel, GoPanelScene scene)
    {
        var byGroup = new Dictionary<string, GoSceneItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in scene.Items)
            if (item.Group != null) byGroup.TryAdd(item.Group, item);

        foreach (var el in panel.Elements)
        {
            if (el.SourceSection == null || !byGroup.TryGetValue(el.SourceSection, out var item)) continue;
            var (x, y) = Origin(item);
            // A conversion that left its drawstops at 0,0 gets them on the grid (GoPanelBuilder.AssignUnplacedCells): adopt it
            bool regridded = item is GoButtonItem && el.PositionX == 0 && el.PositionY == 0 && (x != 0 || y != 0);
            if (!el.HasPositionX || regridded) el.PositionX = x;
            if (!el.HasPositionY || regridded) el.PositionY = y;
            el.HasPositionX = el.HasPositionY = true;
            AttachDefaults(el, item);
        }
    }

    // ------------------------------------------------------------------ old format

    private static GoPanel FromOldFormat(GoPanelScene scene, IReadOnlyDictionary<string, OdfSection> sections)
    {
        var panel = sections.TryGetValue(scene.Group, out var panelSection)
            ? OdfReader.ReadPanelSettings(panelSection)
            : new GoPanel();
        panel.Name = scene.Name;
        panel.ScreenWidth = scene.Width;
        panel.ScreenHeight = scene.Height;
        panel.SourceSection = null;
        if (scene.Group.Equals("Organ", StringComparison.OrdinalIgnoreCase) && panelSection != null)
            panel.HasPedals = panelSection.GetBool("HasPedals");

        foreach (var item in scene.Items)
        {
            if (item is GoWoodItem) continue;
            if (item is GoImageItem image)
            {
                panel.Images.Add(new GoPanelImage
                {
                    ImagePath = image.Image,
                    MaskPath = image.Mask,
                    PositionX = image.Rect.X,
                    PositionY = image.Rect.Y,
                    Width = image.Rect.Width,
                    Height = image.Rect.Height,
                    TileOffsetX = image.TileOffsetX,
                    TileOffsetY = image.TileOffsetY,
                });
                continue;
            }
            if (item.Group == null || !sections.TryGetValue(item.Group, out var display)) continue;
            var el = OldFormatElement(item, display);
            if (el == null) continue;
            AttachDefaults(el, item);
            panel.Elements.Add(el);
        }
        return panel;
    }

    private static GoPanelElement? OldFormatElement(GoSceneItem item, OdfSection display)
    {
        var (x, y) = Origin(item);
        switch (item)
        {
            case GoManualItem manual:
                return OdfReader.ReadOldFormatElement(display, "Manual", manual.OdfManual, 0, x, y);
            case GoEnclosureItem enclosure:
                return OdfReader.ReadOldFormatElement(display, "Enclosure", -1, enclosure.Enclosure + 1, x, y);
            case GoLabelItem label:
                return OdfReader.ReadOldFormatElement(display, label.SetterName ?? "Label", -1, 0, x, y);
            case GoButtonItem button:
            {
                var c = button.Control;
                string type = c.Kind == GoControlKind.Setter ? c.SetterName ?? "" : c.Kind.ToString();
                if (type.Length == 0) return null;
                bool perManual = c.Kind is GoControlKind.Stop or GoControlKind.Coupler or GoControlKind.Divisional;
                var el = OdfReader.ReadOldFormatElement(display, type, perManual ? c.Manual : -1,
                    c.Kind == GoControlKind.Setter ? 0 : c.Index, x, y);
                if (el == null) return null;
                // The writer only says DisplayAsPiston=Y; a General shown as a drawstop must say N
                el.DisplayAsPiston = button.IsPiston;
                if (!button.IsPiston && PistonByDefault(c.Kind)) el.ExtraSettings["DisplayAsPiston"] = "N";
                return el;
            }
            default:
                return null;
        }
    }

    private static bool PistonByDefault(GoControlKind kind) =>
        kind is GoControlKind.General or GoControlKind.ReversiblePiston or GoControlKind.Divisional or GoControlKind.Setter;

    // ------------------------------------------------------------------ both

    /// <summary>The element's PositionX/PositionY: the top-left corner, or the keyboard's origin.</summary>
    private static (int X, int Y) Origin(GoSceneItem item) => item is GoManualItem manual
        ? (manual.OriginX, manual.OriginY)
        : (item.Rect.X, item.Rect.Y);

    /// <summary>GrandOrgue's own bitmaps for what the ODF leaves to it, for display in the editor.</summary>
    private static void AttachDefaults(GoPanelElement el, GoSceneItem item)
    {
        switch (item)
        {
            case GoButtonItem button when el.ImageOff == null && el.ImageOn == null:
                el.DefaultImage = button.ImageOff;
                el.DefaultMask = button.MaskOff;
                break;
            case GoEnclosureItem enclosure when el.Bitmaps.Count == 0 && enclosure.Bitmaps.Count > 0:
                el.DefaultImage = enclosure.Bitmaps[0];
                el.DefaultMask = enclosure.Masks.Count > 0 ? enclosure.Masks[0] : null;
                break;
            case GoLabelItem label when !el.ExtraSettings.ContainsKey("Image"):
                el.DefaultImage = label.Image;
                el.DefaultMask = label.Mask;
                break;
            case GoManualItem manual:
                el.DefaultKeys.Clear();
                foreach (var key in manual.Keys.Where(k => !k.IsSharp).Concat(manual.Keys.Where(k => k.IsSharp)))
                    el.DefaultKeys.Add(new GoPanelImage
                    {
                        ImagePath = key.ImageOff,
                        MaskPath = key.MaskOff,
                        PositionX = key.Rect.X - manual.OriginX,
                        PositionY = key.Rect.Y - manual.OriginY,
                        Width = key.Rect.Width,
                        Height = key.Rect.Height,
                    });
                break;
        }
    }
}
