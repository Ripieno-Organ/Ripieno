using System.IO;

namespace Ripieno.Player.Services;

/// <summary>
/// The favourite cantos (11 Dec 2026, user: «una stellina accanto da poter accendere e poi in alto da filtrare solo i
/// preferiti»): the ONE owner of «is this canto a favourite», of the star's words and of the «Solo preferiti» filter. Read
/// by the «Canti» page and by «Scegli canto…» of the Liturgia and of «Prove»; written only here.
/// <para>
/// Kept in this PC's settings (<see cref="PlayerSettings.FavouriteCanti"/>), never inside the .cantoRipieno (user: «sono i
/// miei preferiti»). A canto is known by its file name, the same identity <see cref="CantoLibrary.Find"/> follows when a
/// canto is moved with «Sposta…» (the repertoire finds it again by it): a move keeps the star by itself, a rename carries it
/// with <see cref="FollowRename"/>. Two cantos with the same file name in different folders share one star.
/// </para>
/// </summary>
public static class FavouriteCanti
{
    /// <summary>The identity of a canto among the favourites: its file name («Pange lingua.cantoRipieno»).</summary>
    public static string KeyOf(string path) => Path.GetFileName(path);

    /// <summary>True when the canto at <paramref name="path"/> is starred.</summary>
    public static bool Is(PlayerSettings settings, string path)
    {
        string key = KeyOf(path);
        // A plain loop: the lists are short and this is read once per tile, with no lambda to allocate
        foreach (string favourite in settings.FavouriteCanti)
            if (string.Equals(favourite, key, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Stars or unstars the canto, without saving; true when something changed.</summary>
    public static bool Set(PlayerSettings settings, string path, bool on)
    {
        string key = KeyOf(path);
        if (key.Length == 0 || Is(settings, path) == on) return false;
        if (on) settings.FavouriteCanti.Add(key);
        else settings.FavouriteCanti.RemoveAll(f => string.Equals(f, key, StringComparison.OrdinalIgnoreCase));
        return true;
    }

    /// <summary>The star touched: switched over and saved in the settings; returns whether the canto is now a favourite.</summary>
    public static bool Toggle(PlayerSettings settings, string path)
    {
        bool on = !Is(settings, path);
        if (Set(settings, path, on)) settings.Save();
        return on;
    }

    /// <summary>
    /// A canto renamed (the canto editor's «Nome…»): its star goes to the new name, without saving; true when something
    /// changed (the caller saves).
    /// </summary>
    public static bool FollowRename(PlayerSettings settings, string oldPath, string newPath)
    {
        if (!Is(settings, oldPath)) return false;
        Set(settings, oldPath, false);
        Set(settings, newPath, true);
        return true;
    }

    /// <summary>The <paramref name="items"/> whose canto (<paramref name="path"/>) is a favourite, in their order.</summary>
    public static List<T> Only<T>(PlayerSettings settings, IEnumerable<T> items, Func<T, string> path) =>
        items.Where(i => Is(settings, path(i))).ToList();

    /// <summary>
    /// «Solo preferiti» switched on: the «Canti» page and «Scegli canto…» show only the starred cantos. One switch for both,
    /// kept while Ripieno is open (as the celebration filter of «Canti»).
    /// </summary>
    public static bool OnlyFavourites { get; set; }

    // ------------------------------------------------------------------ words

    /// <summary>The star of a canto: full when it is a favourite.</summary>
    public static string Star(bool on) => on ? "★" : "☆";

    public static string StarTip(bool on) => on
        ? L.T("Togli il canto dai preferiti")
        : L.T("Segna il canto tra i preferiti (la stellina resta su questo computer)");

    /// <summary>The words on the filter's button, with its star.</summary>
    public static string FilterText => Star(true) + "  " + L.T("Solo preferiti");
    public static string FilterTip => L.T("Mostra solo i canti segnati con la stellina");
    public static string NoneHere => L.T("Nessun canto preferito qui. Tocca la stellina accanto a un canto per segnarlo, oppure togli «Solo preferiti».");
}
