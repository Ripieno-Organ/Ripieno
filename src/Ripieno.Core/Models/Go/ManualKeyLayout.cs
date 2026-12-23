namespace Ripieno.Core.Models.Go;

/// <summary>
/// Where GrandOrgue draws each key of a Manual panel element, ported from
/// GOGUIManual::Load (refs/grandorgue/src/grandorgue/gui/panels/GOGUIManual.cpp):
/// per-key ImageOn_/Width_/Offset_/YOffset_ settings by note name (with First/Last variants),
/// then Key001.. overrides; sharps of a manual take no width and are centred on the boundary.
/// </summary>
public static class ManualKeyLayout
{
    private static readonly string[] KeyNames = { "C", "Cis", "D", "Dis", "E", "F", "Fis", "G", "Gis", "A", "Ais", "B" };

    /// <param name="ImageOn">Bitmap of the pressed key (falls back to the released one)</param>
    /// <param name="Note">MIDI note the key plays</param>
    public record Key(int Index, bool IsSharp, string? ImageOff, string? MaskOff, int X, int Y, int Width, int Height,
        string? ImageOn = null, string? MaskOn = null, int Note = 0);

    /// <param name="isPedal">GrandOrgue's manual number 0: naturals without a sharp after them get double width.</param>
    /// <param name="imageSize">Pixel size of an ODF image path, or null when it cannot be read.</param>
    /// <returns>The keys, or an empty list when the element relies on GrandOrgue's built-in key bitmaps.</returns>
    public static IReadOnlyList<Key> Compute(GoPanelElement element, GoManual? manual, bool isPedal,
        Func<string, (int Width, int Height)?> imageSize)
    {
        var s = element.ExtraSettings;
        int firstNote = Int(s, "DisplayFirstNote", manual?.FirstAccessibleKeyMIDINoteNumber ?? 36);
        int count = Int(s, "DisplayKeys", manual?.NumberOfAccessibleKeys ?? 61);
        if (count <= 0) return Array.Empty<Key>();

        var notes = new int[count];
        var sharp = new bool[count];
        for (int i = 0; i < count; i++)
        {
            notes[i] = Int(s, $"DisplayKey{i + 1:D3}Note", firstNote + i);
            int n = notes[i];
            sharp[i] = !(((n % 12) < 5 && (n & 1) == 0) || ((n % 12) >= 5 && (n & 1) == 1));
        }

        var keys = new List<Key>(count);
        int x = 0;
        for (int i = 0; i < count; i++)
        {
            string name = KeyNames[notes[i] % 12];
            string baseName = i == 0 ? "First" + name : i + 1 == count ? "Last" + name : name;
            bool nextSharp = i + 1 < count && sharp[i + 1];

            // Like GrandOrgue, the end keys read only their First/Last settings, never the plain name
            string? off = Str(s, $"Key{i + 1:D3}ImageOff") ?? Str(s, "ImageOff_" + baseName)
                          ?? Str(s, $"Key{i + 1:D3}ImageOn") ?? Str(s, "ImageOn_" + baseName);
            string? mask = Str(s, $"Key{i + 1:D3}MaskOff") ?? Str(s, "MaskOff_" + baseName)
                           ?? Str(s, $"Key{i + 1:D3}MaskOn") ?? Str(s, "MaskOn_" + baseName);
            string? on = Str(s, $"Key{i + 1:D3}ImageOn") ?? Str(s, "ImageOn_" + baseName) ?? off;
            string? maskOn = Str(s, $"Key{i + 1:D3}MaskOn") ?? Str(s, "MaskOn_" + baseName) ?? mask;
            if (off == null) return Array.Empty<Key>(); // GrandOrgue's own key bitmaps: not ours to draw
            var size = imageSize(off);
            if (size == null) return Array.Empty<Key>();
            var (w, h) = size.Value;

            int width = w, offset = 0;
            if (sharp[i] && !isPedal) { width = 0; offset = -w / 2; }
            else if (isPedal && !nextSharp && !sharp[i]) width *= 2;

            width = Int(s, $"Key{i + 1:D3}Width", Int(s, "Width_" + baseName, width));
            offset = Int(s, $"Key{i + 1:D3}Offset", Int(s, "Offset_" + baseName, offset));
            int yOffset = Int(s, $"Key{i + 1:D3}YOffset", Int(s, "YOffset_" + baseName, 0));

            keys.Add(new Key(i, sharp[i], off, mask, x + offset, yOffset, w, h, on, maskOn, notes[i]));
            x += width;
        }
        return keys;
    }

    private static string? Str(Dictionary<string, string> s, string key) =>
        s.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : null;

    private static int Int(Dictionary<string, string> s, string key, int fallback) =>
        s.TryGetValue(key, out var v) && int.TryParse(v, out int n) ? n : fallback;
}
