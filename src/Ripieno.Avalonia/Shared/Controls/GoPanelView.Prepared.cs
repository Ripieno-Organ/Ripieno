using System.IO;
using Ripieno.Player.Services;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Services;

namespace Ripieno.Player.Controls;

/// <summary>
/// 10 Nov 2026 (measured on St. Maria Nordheim: the window froze ~4 s on «Preparazione…»): every panel view of the loaded
/// organ read and parsed the .organ again and decoded its bitmaps, masks applied, on the UI thread while being built
/// and drawn. Now the .organ is read once, its panels laid out and every bitmap decoded on a worker thread while the
/// loading page is still on screen; the views of the loaded organ take them from here.
/// </summary>
public sealed partial class GoPanelView
{
    /// <summary>The loaded organ's panels: titles, layouts and one image cache already holding every bitmap they draw.</summary>
    public sealed record Prepared(string OrganPath, IReadOnlyList<string> Titles, IReadOnlyList<GoPanelScene> Scenes, GoImageSource Images);

    private static Prepared? _prepared;

    /// <summary>Reads, lays out and decodes on the calling thread (a worker); null when the .organ cannot be read.</summary>
    public static Prepared? Prepare(string organPath)
    {
        if (!File.Exists(organPath)) return null;
        try
        {
            var images = GoImageSource.For(organPath);
            var sections = OdfReader.ParseSections(organPath);
            var scenes = GoPanelLayout.Build(sections, images.OdfSize);
            // the bitmaps are frozen, so decoded here they can be drawn by the UI thread
            foreach (var scene in scenes)
                foreach (var (image, mask) in Bitmaps(scene))
                    images.Load(image, mask);
            return new Prepared(organPath, GoPanelLayout.PanelNames(sections), scenes, images);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
                                       or ArgumentException or IndexOutOfRangeException or InvalidOperationException)
        {
            AudioLoadLog.AppendError("pannelli dell'ODF non preparati", ex);
            return null; // the views read the .organ themselves, as before
        }
    }

    /// <summary>Makes these the panels the views of the loaded organ use (UI thread, before the console is built).</summary>
    public static void UsePrepared(Prepared? prepared) => _prepared = prepared;

    private static Prepared? PreparedFor(string? organPath) =>
        organPath != null && _prepared is { } p && string.Equals(p.OrganPath, organPath, StringComparison.OrdinalIgnoreCase) ? p : null;

    /// <summary>Every (bitmap, mask) pair the drawing of a scene asks for.</summary>
    private static IEnumerable<(string? Image, string? Mask)> Bitmaps(GoPanelScene scene)
    {
        foreach (var item in scene.Items)
        {
            switch (item)
            {
                case GoWoodItem w:
                    yield return (w.Image, null);
                    break;
                case GoImageItem i:
                    yield return (i.Image, i.Mask);
                    break;
                case GoLabelItem l:
                    yield return (l.Image, l.Mask);
                    break;
                case GoButtonItem b:
                    yield return (b.ImageOn, b.MaskOn);
                    yield return (b.ImageOff, b.MaskOff);
                    break;
                case GoManualItem m:
                    foreach (var k in m.Keys)
                    {
                        yield return (k.ImageOn, k.MaskOn);
                        yield return (k.ImageOff, k.MaskOff);
                    }
                    break;
                case GoEnclosureItem e:
                    for (int n = 0; n < e.Bitmaps.Count; n++) yield return (e.Bitmaps[n], e.Masks[n]);
                    break;
            }
        }
    }
}
