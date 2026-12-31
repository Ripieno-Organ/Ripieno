using System.Runtime.InteropServices;
using Ripieno.Player.Engine.Samples;

namespace Ripieno.Player.Engine.Loading;

/// <summary>What the native codec is told of a sample of a package (lib.rs, PackSample): keep the order.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct PackSample
{
    public int Channels, Frames;
    /// <summary>Split layout: the low bits are wanted and part 3 is there. Plain: the package holds them.</summary>
    public int Low;
    /// <summary>Plain layout only: the low bits are wanted.</summary>
    public int Full;
    public int Mono, Part1, Part2, Part3;
}

/// <summary>
/// Where a sample read on demand is in its package and what it is made of, for the native decoders (decoders.rs,
/// Place): keep the order.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct NativePlace
{
    public int File, Layout, Channels, Frames, Rate, HasLow, Part1, Part2, Part3, WindowStart, HeadLow, Pad;
    public long Offset;
}

public sealed partial class WholeOrganPack
{
    /// <summary>
    /// Where the native decoders find a sample (12 Dec 2026: they read the package by themselves): the file that
    /// holds it - this package or one it reads samples from - and its entry of the index. False when the package
    /// does not hold it readable.
    /// </summary>
    internal bool Place(string key, out string file, out NativePlace place)
    {
        file = "";
        place = default;
        if (Locate(key) is not { } found || found.Entry.Layout == Layout.Unreadable) return false;
        var e = found.Entry;
        file = found.Owner.FilePath;
        place = new NativePlace
        {
            Layout = (int)e.Layout, Channels = e.Channels, Frames = e.Frames, Rate = e.Rate, HasLow = e.HasLow ? 1 : 0,
            Part1 = e.Part1, Part2 = e.Part2, Part3 = e.Part3, Offset = e.Offset,
        };
        return true;
    }

    /// <summary>Samples kept in the plain layout: the ones that reach full scale at 24 bit, or whose side does not fit 16 bits.</summary>
    public int PlainCount => _entries.Values.Count(e => e.Layout == Layout.Plain) + _sources.Sum(s => s.PlainCount);
}

/// <summary>
/// A sample of the package in the split layout decoded a piece at a time into its arrays: <see cref="Available"/>
/// frames are final. Bit-exact with <see cref="WholeOrganPack.Read"/>, which is this done in one step; the decoding
/// itself is the native engine's (pack.rs), the same its decoders use for the samples read on demand.
/// </summary>
/// <summary>
/// The buffers a thread decodes sample after sample into when the frames are only passing through (baked at once,
/// Sound.Baking.AtRead): as long as the longest sample so far, never a part of the organ, so reading an organ to bake
/// it leaves no holes in the memory (31 Dec 2026: Pibrac's first baked load ended 285 MB above the unbaked one).
/// </summary>
internal sealed class SampleScratch
{
    private short[] _shorts = [];
    private byte[] _bytes = [];

    public short[] Shorts(int count) => _shorts.Length >= count ? _shorts : _shorts = GC.AllocateUninitializedArray<short>(count + count / 4);

    public byte[] Bytes(int count) => _bytes.Length >= count ? _bytes : _bytes = GC.AllocateUninitializedArray<byte>(count + count / 4);
}

internal sealed class ProgressiveSample
{
    public readonly short[] Data;
    public readonly byte[]? Low;
    public readonly int Channels, Frames;
    private int _available;
    private readonly int _count;

    private readonly byte[] _bytes;
    private PackSample _sample;
    private DeltaBlock.Cursor _first, _second;

    /// <summary>Frames decoded and final.</summary>
    public int Available => _available;

    public bool Done => _available >= Frames;

    /// <param name="part2">0 when the quality does not read the side; <paramref name="part3"/>: 0 without the low bits.</param>
    /// <param name="first">Where part 1 starts in <paramref name="bytes"/> when they do not start at the sample's first frame
    /// (<see cref="WholeOrganPack.ReadCueWindow"/>); <paramref name="second"/>: the same for part 2.</param>
    public ProgressiveSample(byte[] bytes, int sourceChannels, int frames, bool low, bool mono, int part1, int part2, int part3,
        DeltaBlock.Cursor first = default, DeltaBlock.Cursor second = default, bool wholeAtOnce = false, SampleScratch? scratch = null)
    {
        _bytes = bytes;
        _first = first;
        _second = second;
        Frames = frames;
        _sample = new PackSample { Channels = sourceChannels, Frames = frames, Low = low ? 1 : 0, Mono = mono ? 1 : 0, Part1 = part1, Part2 = part2, Part3 = part3 };
        Channels = sourceChannels == 2 && !mono ? 2 : 1;
        // (decoded in one step right after: nobody sees the arrays before they are full, so they are not cleared first)
        _count = frames * Channels;
        // (into the caller's passing buffers, longer than the sample may be: only wholeAtOnce, they are not cleared)
        Data = scratch != null ? scratch.Shorts(_count) : wholeAtOnce ? SampleMemory.ShortsToFill(_count) : SampleMemory.Shorts(_count);
        Low = !low ? null : scratch != null ? scratch.Bytes(_count) : wholeAtOnce ? SampleMemory.BytesToFill(_count) : SampleMemory.Bytes(_count);
    }

    /// <summary>Decodes about <paramref name="frames"/> more frames (rounded down to 64, or to the end); true when the sample is whole.</summary>
    public unsafe bool Step(int frames)
    {
        if (Done) return true;
        // Whole blocks of 64 frames until the end, where the last block is short: a cursor resumes only at a block boundary
        int from = _available, to = frames >= Frames - from ? Frames : Math.Min(Frames, from + Math.Max(64, frames / 64 * 64));
        Sound.NativeAudio.EnsureReady();
        fixed (byte* bytes = _bytes)
        fixed (short* data = Data)
        fixed (byte* low = Low)
        fixed (PackSample* sample = &_sample)
        fixed (DeltaBlock.Cursor* first = &_first, second = &_second)
            DeltaBlock.Check(Sound.NativeAudio.ripieno_pack_split(bytes, Math.Min(_bytes.Length, _sample.Part1 + _sample.Part2 + _sample.Part3), sample, first, second, from, to, data, low, _count));
        _available = to;
        return Done;
    }
}
