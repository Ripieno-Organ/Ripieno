using Avalonia.Controls;
using Ripieno.Avalonia.Pages;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>«Crea composizione» in the pictures of the pages: on the first composition of this PC (or RIPIENO_SHOT_COMPOSIZIONE), when there is one.</summary>
internal static partial class Shots
{
    private static (string Name, Func<Control> Make)[] CompositionPages(OrganSession session)
    {
        string? file = Environment.GetEnvironmentVariable("RIPIENO_SHOT_COMPOSIZIONE") is { Length: > 0 } wanted && File.Exists(wanted)
            ? wanted : OrganComposition.All(OrganSession.WorkFolder).FirstOrDefault();
        var empty = new (string, Func<Control>)[] { ("composizione - vuota", () => new PageHost(new CompositionPage(session, [], _ => { }).View)) };
        if (file == null) return empty;
        try
        {
            var c = OrganComposition.Read(file);
            var built = CompositionBuilder.Build(c, CompositionBuilder.OpenSources(c, OrganSession.WorkFolder));
            var caches = c.Sources.Select(s => (s.Cache, s.OrganName)).ToList();
            return
            [
                .. empty,
                ("composizione - registri", () => new PageHost(CompositionPage.ForShots(session, caches, OrganComposition.Read(file), built, finish: false).View)),
                ("composizione - rifinitura", () => new PageHost(CompositionPage.ForShots(session, caches, OrganComposition.Read(file), built, finish: true).View)),
                ("composizione - aspetto", () => new PageHost(CompositionPage.ForShots(session, caches, OrganComposition.Read(file), built, finish: true, look: true).View)),
            ];
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("scatti: composizione non letta " + file, ex);
            return empty;
        }
    }
}
