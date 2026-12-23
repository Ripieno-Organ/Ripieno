using System.Text.RegularExpressions;
using Ripieno.Core.Models.Go;

namespace Ripieno.Core.Packaging;

/// <summary>
/// Every value of a <see cref="GoOrgan"/> that <see cref="Parsing.Go.OdfWriter"/> writes as a
/// file name: pipe samples (main, extra attacks, releases, also of old-style stops with inline
/// pipes), panel images and masks, button/drawstop bitmaps, enclosure stages, per-key manual
/// bitmaps (ImageOn_C, MaskOff_Sharp, Key012ImageOn, ...). GrandOrgue's own placeholders are left
/// alone: DUMMY pipes, REF: pipes and the built-in bitmaps "../GO:...".
/// </summary>
public static partial class OdfFileReferences
{
    /// <summary>
    /// Calls <paramref name="map"/> on every file reference and stores what it returns, so the
    /// same walk both collects (identity map) and rewrites the paths.
    /// </summary>
    public static void Visit(GoOrgan organ, Func<string, string> map)
    {
        string M(string value) => IsFileReference(value) ? map(value) : value;
        string? MN(string? value) => value is null ? null : M(value);

        var ranks = organ.Ranks.Concat(organ.Manuals.SelectMany(m => m.Stops)
            .Where(s => s.InlineRank != null).Select(s => s.InlineRank!));
        foreach (var rank in ranks)
            foreach (var pipe in rank.Pipes)
            {
                if (!pipe.IsDummy) pipe.SamplePath = M(pipe.SamplePath);
                foreach (var a in pipe.Attacks) a.SamplePath = M(a.SamplePath);
                foreach (var r in pipe.Releases) r.SamplePath = M(r.SamplePath);
            }

        foreach (var panel in organ.Panels)
        {
            foreach (var img in panel.Images)
            {
                img.ImagePath = M(img.ImagePath);
                img.MaskPath = MN(img.MaskPath);
            }
            foreach (var el in panel.Elements)
            {
                el.ImageOn = MN(el.ImageOn);
                el.ImageOff = MN(el.ImageOff);
                el.MaskOn = MN(el.MaskOn);
                el.MaskOff = MN(el.MaskOff);
                for (int i = 0; i < el.Bitmaps.Count; i++) el.Bitmaps[i] = M(el.Bitmaps[i]);
                foreach (var key in el.ExtraSettings.Keys.Where(IsFileKey).ToList())
                    el.ExtraSettings[key] = M(el.ExtraSettings[key]);
            }
        }
    }

    /// <summary>The distinct file references, as written in the ODF.</summary>
    public static List<string> Collect(GoOrgan organ)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<string>();
        Visit(organ, v =>
        {
            if (seen.Add(v)) list.Add(v);
            return v;
        });
        return list;
    }

    /// <summary>False for GrandOrgue placeholders that do not name a file of the organ.</summary>
    public static bool IsFileReference(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.Equals("DUMMY", StringComparison.OrdinalIgnoreCase)) return false;
        if (value.StartsWith("REF:", StringComparison.OrdinalIgnoreCase)) return false;
        // GOGuiImageCache: built-in bitmaps are registered as "../GO:<name>"
        string norm = value.Replace('\\', '/');
        if (norm.StartsWith("../GO:", StringComparison.Ordinal) || norm.StartsWith("GO:", StringComparison.Ordinal))
            return false;
        return true;
    }

    /// <summary>Manual per-key settings that hold a file (GOGUIManual::Load).</summary>
    private static bool IsFileKey(string key) =>
        key.StartsWith("ImageOn_", StringComparison.OrdinalIgnoreCase)
        || key.StartsWith("ImageOff_", StringComparison.OrdinalIgnoreCase)
        || key.StartsWith("MaskOn_", StringComparison.OrdinalIgnoreCase)
        || key.StartsWith("MaskOff_", StringComparison.OrdinalIgnoreCase)
        || PerKeyFile().IsMatch(key);

    [GeneratedRegex(@"^Key\d{3}(ImageOn|ImageOff|MaskOn|MaskOff)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PerKeyFile();

    /// <summary>
    /// True for an ODF key whose value GrandOrgue opens as a file, matched exactly as GO looks it
    /// up (case-sensitive, no trimming). From the sources in refs/grandorgue/src/grandorgue:
    /// GORank::Load / GOSoundingPipe::Load ("Pipe%03u", "%sAttack%03d", "%sRelease%03d", ReadFileName),
    /// GOGUIImage::Load and GOGUILabel ("Image", "Mask"), GOGUIButton ("ImageOn", "ImageOff",
    /// "MaskOn", "MaskOff"), GOGUIEnclosure ("Bitmap%03d", "Mask%03d"), GOGUIManual
    /// ("ImageOn_"/"ImageOff_"/"MaskOn_"/"MaskOff_" + key type, "Key%03dImageOn" ...).
    /// InfoFilename is not listed: it is never opened from a package.
    /// </summary>
    public static bool IsOdfFileKey(string key) => OdfFileKey().IsMatch(key);

    [GeneratedRegex(@"^(Pipe\d{3,}(Attack\d{3,}|Release\d{3,})?|Image|Mask|ImageOn|ImageOff|MaskOn|MaskOff|Bitmap\d{3,}|Mask\d{3,}|Key\d{3,}(ImageOn|ImageOff|MaskOn|MaskOff)|(ImageOn|ImageOff|MaskOn|MaskOff)_.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex OdfFileKey();
}
