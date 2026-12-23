namespace Ripieno.Player.Services;

/// <summary>
/// How a size on disk is written for the user (a file in the picker, the room an import needs, the space free on a disk):
/// the one owner, in decimal units as Windows' Explorer counts them on the label of a disk: «850 KB», «12,4 MB», «3,2 GB»,
/// «48 GB» (no decimals from 10 up).
/// </summary>
public static class SizeText
{
    public static string Of(long bytes) => bytes switch
    {
        < 1_000 => L.F("{0} byte", bytes),
        < 1_000_000 => $"{bytes / 1e3:0} KB",
        < 10_000_000 => $"{bytes / 1e6:0.0} MB",
        < 1_000_000_000 => $"{bytes / 1e6:0} MB",
        < 10_000_000_000 => $"{bytes / 1e9:0.0} GB",
        _ => $"{bytes / 1e9:0} GB",
    };
}
