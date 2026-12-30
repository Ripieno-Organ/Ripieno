namespace Ripieno.Core.Models.Go;

/// <summary>
/// How new the Hauptwerk converter was when an organ was converted, the one owner (28 Dec 2026). A cache keeps the organ file
/// as the converter of its day wrote it: after a fix of the converter the old caches stay wrong and nothing said so (Azzio's
/// cache of 11 Dec lit the key beside the one pressed until it was imported again). The converter writes its level in the
/// head of the organ file, as a comment GrandOrgue ignores; an organ converted at a lower level is told «da importare di nuovo».
/// RAISE <see cref="Current"/> with every fix of the converter that changes what an organ already imported looks or sounds
/// like, and say which in the list.
/// </summary>
public static class HwConversionLevel
{
    /// <summary>
    /// 1 = 18 Dec 2026, the keys drawn of a keyboard with a note missing in its first octave (DisplayKeyNNN), levers with
    /// several positions, exclusive buttons.
    /// 2 = 29 Dec 2026, the wind system of the organ carried in the file (GoWind: an organ converted before has none and
    /// plays with the classic wind), and the continuous controls of compacted definitions read from the right letters.
    /// </summary>
    public const int Current = 2;

    public const string ConvertedMark = "; Converted from Hauptwerk by Ripieno";
    private const string LevelPrefix = "; RipienoConversion=";


    /// <summary>The lines the converter puts at the head of the organ file.</summary>
    public static IEnumerable<string> Header() => [ConvertedMark, LevelPrefix + Current.ToString(System.Globalization.CultureInfo.InvariantCulture)];

    /// <summary>
    /// True when the organ with these head comments, converted on <paramref name="madeUtc"/>, comes from a converter older
    /// than this one. An organ that is not a conversion from Hauptwerk is never old.
    /// </summary>
    public static bool IsOld(IEnumerable<string> headerComments, DateTime madeUtc)
    {
        bool converted = false;
        int? level = null;
        foreach (string line in headerComments)
        {
            string text = line.Trim();
            if (text == ConvertedMark) converted = true;
            else if (text.StartsWith(LevelPrefix, StringComparison.Ordinal)
                && int.TryParse(text[LevelPrefix.Length..], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n)) level = n;
        }
        if (!converted) return false;
        // An organ converted before the level was written (28 Dec 2026) is older than level 2 whatever its day
        return (level ?? 0) < Current;
    }

    public static string Notice => L.T("Da importare di nuovo: il convertitore di Ripieno è stato corretto dopo questa importazione, e l'organo può avere difetti già risolti (tasti disegnati spostati, registri che non si muovono). Importa di nuovo gli stessi file con «Carica nuovo organo».");
}
