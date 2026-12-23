using Ripieno.Core.Audio;
using Xunit;

namespace Ripieno.Core.Tests;

/// <summary>
/// The smpl chunk's pitch fraction is the only thing that tells how many cents a sample is off its
/// note; losing part of it moves every pipe of the set by the same amount.
/// </summary>
public sealed class WavMetadataReaderTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"gostudio-smpl-{Guid.NewGuid():N}.wav");

    public void Dispose() => File.Delete(_path);

    [Theory]
    [InlineData(0x80000000u, 50.0)]
    [InlineData(0x1C28F5C3u, 11.0)]   // 11 cents, what COMPOSITE001's C sounded sharp by
    [InlineData(0u, 0.0)]
    public void PitchFractionIsReadInExactCents(uint rawFraction, double expectedCents)
    {
        WriteWavWithSmpl(unityNote: 60, rawFraction);
        var meta = new WavMetadataReader().ReadMetadata(_path);

        Assert.NotNull(meta);
        Assert.Equal(60, meta!.MidiUnityNote);
        Assert.Equal(expectedCents, meta.MidiPitchFraction, 3);
    }

    private void WriteWavWithSmpl(int unityNote, uint rawFraction)
    {
        using var w = new BinaryWriter(File.Create(_path));
        w.Write("RIFF"u8); w.Write(4 + (8 + 16) + (8 + 36) + (8 + 2)); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16);
        w.Write((short)1); w.Write((short)1); w.Write(48000); w.Write(96000); w.Write((short)2); w.Write((short)16);
        w.Write("smpl"u8); w.Write(36);
        w.Write(0); w.Write(0); w.Write(20833); w.Write(unityNote); w.Write(rawFraction);
        w.Write(0); w.Write(0); w.Write(0); w.Write(0);
        w.Write("data"u8); w.Write(2); w.Write((short)0);
    }
}
