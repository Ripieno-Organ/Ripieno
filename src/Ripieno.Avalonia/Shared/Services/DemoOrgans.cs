using System.IO;
using Ripieno.Core.Synthesis;

namespace Ripieno.Player.Services;

/// <summary>
/// The demo organs shipped with Ripieno (19 Nov 2026, user: «chi scarica Ripieno abbia già all'interno la sua demo, che poi
/// si genera al primo caricamento»): .ripienoSintesi files in «Organi demo» beside the program. Until its cache exists a demo
/// shows on the home page as «da preparare»; preparing it is an ordinary import (about 10 minutes, the pipes are made then).
/// </summary>
public static class DemoOrgans
{
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "Organi demo");

    /// <summary>What a pending demo's card asks before it is prepared (both programs).</summary>
    public static string Question => L.T(
        "Ripieno prepara sul tuo computer i suoni di questo organo sintetico: ci vogliono circa 10 minuti e circa 2 GB di disco, "
        + "una volta sola. Poi si apre come gli altri organi.");

    /// <summary>The first start's page on the demo organ (both programs): the language was just chosen, hence L.Pick.</summary>
    public static string FirstStartTitle => L.Pick("Organo dimostrativo", "Demo organ");

    public static string FirstStartText => L.Pick(
        "Ripieno contiene un organo sintetico italiano da provare subito: 3 tastiere e pedale, 40 registri. I suoi suoni si "
        + "preparano su questo computer, una volta sola: circa 10 minuti e circa 2 GB di disco.",
        "Ripieno comes with a synthetic Italian organ to try at once: 3 manuals and pedal, 40 stops. Its sounds are made on "
        + "this computer, once: about 10 minutes and about 2 GB of disk.");

    public static string PrepareNow => L.Pick("Prepara ora", "Prepare now");
    public static string Later => L.Pick("Più tardi", "Later");

    /// <summary>The home card's name of a demo not prepared yet.</summary>
    public static string PendingName(string name) => L.F("{0} · da preparare", name);

    public static IReadOnlyList<string> Files()
    {
        try { return Directory.Exists(Folder) ? Directory.GetFiles(Folder, "*" + SynthesizedOrgan.Extension).Order(StringComparer.OrdinalIgnoreCase).ToList() : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>
    /// The demos not prepared yet, with their names: a demo is prepared when a cache named after its organ is among
    /// <paramref name="libraryFiles"/> (the import names the cache by the organ's ChurchName). Deleting that cache brings the
    /// demo card back.
    /// </summary>
    public static IReadOnlyList<(string File, string Name)> Pending(IEnumerable<string> libraryFiles)
    {
        var caches = libraryFiles.Where(f => f.EndsWith(Engine.Loading.WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase))
            .Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var list = new List<(string, string)>();
        foreach (string file in Files())
        {
            string name = SynthesizedOrgan.OrganName(file) ?? Path.GetFileNameWithoutExtension(file);
            if (!caches.Contains(name)) list.Add((file, name));
        }
        return list;
    }
}
