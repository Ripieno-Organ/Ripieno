namespace Ripieno.Player.Engine.Liturgy;

/// <summary>
/// The rule of the starred pieces, one for the PC (FavouriteCanti, kept in its settings) and the phone (kept in its own
/// file): a piece is known by its file name, so a move keeps its star; the list stays in the order the stars were given.
/// </summary>
public static class StarredPieces
{
    /// <summary>The identity of a piece among the favourites: its file name («Pange lingua.cantoRipieno»).</summary>
    public static string KeyOf(string path) => Path.GetFileName(path);

    public static bool Is(List<string> starred, string path)
    {
        string key = KeyOf(path);
        // A plain loop: the lists are short and this is read once per tile, with no lambda to allocate
        foreach (string favourite in starred)
            if (string.Equals(favourite, key, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Stars or unstars the piece; true when something changed.</summary>
    public static bool Set(List<string> starred, string path, bool on)
    {
        string key = KeyOf(path);
        if (key.Length == 0 || Is(starred, path) == on) return false;
        if (on) starred.Add(key);
        else starred.RemoveAll(f => string.Equals(f, key, StringComparison.OrdinalIgnoreCase));
        return true;
    }

    /// <summary>Puts a piece where <paramref name="other"/> is, the ones between moving along by one.</summary>
    public static bool MoveTo(List<string> starred, string path, string other)
    {
        int Place(string p) => starred.FindIndex(f => string.Equals(f, KeyOf(p), StringComparison.OrdinalIgnoreCase));
        int from = Place(path), to = Place(other);
        if (from < 0 || to < 0 || from == to) return false;
        string key = starred[from];
        starred.RemoveAt(from);
        starred.Insert(to, key);
        return true;
    }

    /// <summary>The star of a piece: full when it is a favourite.</summary>
    public static string Star(bool on) => on ? "★" : "☆";
}
