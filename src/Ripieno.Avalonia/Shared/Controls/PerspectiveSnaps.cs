using System.Collections.Concurrent;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Ripieno.Player.Controls;

/// <summary>
/// The small pictures of the kits «in prospettiva» shipped inside Ripieno (28 Nov 2026): a kit's manuals, one to
/// <see cref="MaxManuals"/>, and its pedalboards, as the live 3D draws them (made by <c>--temi --anteprime-prospettiva</c>).
/// They show the kits where the live 3D is not laid: the previews of the look page, the other screens, a PC without the
/// 3D. They replace the ~85 MB of pictures cut from the first 3D (PerspectiveKeyboard). Keys do not move on them.
/// </summary>
public static class PerspectiveSnaps
{
    /// <summary>The most manuals a console of Ripieno draws in perspective; an organ with more shows this many.</summary>
    public const int MaxManuals = 5;

    public static string ManualsFile(string look, int manuals) => $"tastiere-{Slug(look)}-{Math.Clamp(manuals, 1, MaxManuals)}.webp";

    public static string PedalsFile(string pedals) => $"pedaliera-{Slug(pedals)}.webp";

    private static string Slug(string name) =>
        string.Join('-', new string(name.ToLowerInvariant().Select(c => c < 128 && char.IsLetterOrDigit(c) ? c : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static readonly ConcurrentDictionary<string, Bitmap?> Read = new();

    /// <summary>The picture of <paramref name="manuals"/> manuals of the kit <paramref name="look"/>; null when not there.</summary>
    public static Bitmap? Manuals(string? look, int manuals) => look == null ? null : Get(ManualsFile(look, manuals));

    /// <summary>The picture of the kit pedalboard <paramref name="pedals"/>; null when not there.</summary>
    public static Bitmap? Pedals(string? pedals) => pedals == null ? null : Get(PedalsFile(pedals));

    private static Bitmap? Get(string file) => Read.GetOrAdd(file, f =>
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://Ripieno/PerspectiveSnaps/" + f));
            return new Bitmap(stream);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    });
}
