using Avalonia.Controls;
using Ripieno.Player.Controls;
using Ripieno.Player.Themes;

namespace Ripieno.Avalonia.Pages;

/// <summary>
/// Before a background is shown (the «Sfondo» cards of «Aspetto» and «Crea composizione», the organ's console): its
/// pictures are made off the screen's thread, with «Sto caricando gli sfondi» and a bar when it takes a while
/// (6 Dec 2026, user: «lo sfondo ci impiega a caricare … una barra di progressione sto caricando gli sfondi»).
/// What a background needs is <see cref="WoodSurface.Make"/>; the waiting box is <see cref="TouchChoice.WhileBusy"/>.
/// </summary>
internal static class GroundsReady
{
    /// <summary>Ends when every background given is ready to draw; at once (no box, same turn) when they all already are.</summary>
    public static Task For(Window? owner, IEnumerable<ConsoleTheme?> themes)
    {
        var missing = themes.OfType<ConsoleTheme>().Where(t => !WoodSurface.Made(t)).ToList();
        if (missing.Count == 0) return Task.CompletedTask;
        return TouchChoice.WhileBusy(owner, Ripieno.Player.Views.WaitTexts.LoadingGrounds, progress =>
        {
            int done = 0;
            Parallel.ForEach(missing, theme =>
            {
                WoodSurface.Make(theme);
                progress((double)Interlocked.Increment(ref done) / missing.Count);
            });
        }, () => L.T("Legni, marmi e pareti si preparano la prima volta, poi restano pronti."));
    }
}
