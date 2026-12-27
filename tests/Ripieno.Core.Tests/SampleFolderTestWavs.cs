namespace Ripieno.Core.Tests;

/// <summary>Tiny PCM WAV files for the sample-folder tests.</summary>
internal static class SampleFolderTestWavs
{
    /// <summary>16-bit mono WAV: silence, or a sine at <paramref name="sineHz"/>; optional smpl chunk.</summary>
    public static string Write(string path, double sineHz = 0, double seconds = 0.05, int rate = 44100,
        int? unityNote = null, uint pitchFraction = 0)
    {
        // the tests name their files the Windows way («Bordone\036.wav»): on Linux that would be one file name
        path = Ripieno.Core.Io.OrganPath.Local(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        int frames = (int)(seconds * rate);
        int smplSize = unityNote != null ? 36 : 0;
        using var w = new BinaryWriter(File.Create(path));
        w.Write("RIFF"u8);
        w.Write(4 + (8 + 16) + (smplSize > 0 ? 8 + smplSize : 0) + 8 + frames * 2);
        w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        if (unityNote != null)
        {
            w.Write("smpl"u8); w.Write(36);
            w.Write(0); w.Write(0); w.Write(1_000_000_000 / rate); w.Write(unityNote.Value); w.Write(pitchFraction);
            w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        }
        w.Write("data"u8); w.Write(frames * 2);
        for (int i = 0; i < frames; i++)
        {
            double v = sineHz > 0 ? 0.5 * Math.Sin(2 * Math.PI * sineHz * i / rate) : 0;
            w.Write((short)Math.Round(v * 32767));
        }
        return path;
    }
}
