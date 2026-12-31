namespace Ripieno.Player.Engine.Sound;

/// <summary>
/// A sample to bake and its frames once they are there (<see cref="Baking"/>). Nothing of the baking is kept on the
/// disk (31 Dec 2026, user: «mai salvare in più la cache su disco»): the file of the baked samples of 30 Dec was as
/// big as the organ in memory (Cracow: 13.9 GB, and 52-57 s to read back), so an organ is baked at every load, while
/// it is read. <see cref="DropOld"/> takes away the files the versions before left.
/// </summary>
internal static class BakedCache
{
    internal sealed class Entry
    {
        public required int Samples;      // frames * channels of the baked sample
        public required bool HasLow;
        public short[]? Data;
        public byte[]? Low;
    }

    /// <summary>The baked samples kept in <paramref name="folder"/> by 0.9.265-0.9.269 («.cottura»): deleted, nothing reads them.</summary>
    public static void DropOld(string? folder)
    {
        try
        {
            if (folder == null || !Directory.Exists(folder)) return;
            foreach (string old in Directory.EnumerateFiles(folder, "*.cottura")) File.Delete(old);
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { }
    }
}
