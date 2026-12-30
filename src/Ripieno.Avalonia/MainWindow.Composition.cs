using Ripieno.Avalonia.Pages;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>«Crea composizione…» on the home page (28 Nov 2026): the page that makes an organ of stops of the library's organs.</summary>
public sealed partial class MainWindow
{
    /// <param name="existing">A composition opened again to review it («Modifica composizione…»), null = a new one.</param>
    private async Task ShowCompositionAsync(string? existing = null)
    {
        if (await SessionOrTellAsync() is not { } session) return;
        // The caches of the library that have samples: the Fourier ones play from numbers, not from samples to share
        var caches = _all.Where(c => IsPackage(c.Path) && OrganVariants.KindOf(c.Path) == CacheKind.Samples && File.Exists(c.Path))
            .Select(c => (c.Path, c.Name)).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var page = new CompositionPage(session, caches, made =>
        {
            ShowHome();
            if (made == null) return;
            // 30 Nov 2026, user: the composition just made shows first, top left, with its picture (drawn again when changed)
            // the card says the composition's name (renamed on the page, the file keeps its first one)
            _settings.TouchRecent(made, CompositionName(made));
            _settings.Save();
            _prefs.PutFirst(made);
            foreach (string picture in OrganPictureFiles.ForCard(made)) try { File.Delete(picture); } catch (IOException) { }
            _picturesTried.Remove(made);
            Refresh();
            _selected = made;
        }, existing);
        _host.Child = page.View;
        _escBack = (page.View, () => ShowHome());
    }

    /// <summary>The name inside the composition's file, else the file's own.</summary>
    private static string CompositionName(string file)
    {
        try { return Ripieno.Player.Engine.Loading.Composition.OrganComposition.Read(file).Name; }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException) { return Path.GetFileNameWithoutExtension(file); }
    }
}
