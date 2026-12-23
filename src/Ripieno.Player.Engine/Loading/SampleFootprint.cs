namespace Ripieno.Player.Engine.Loading;

/// <summary>What a sample is made of, as the cache index knows it without reading its sound.</summary>
/// <param name="Deep">It has more than 16 bits: full resolution keeps a third byte per sample.</param>
/// <param name="Cue">Cue point (the release recorded after the attack); -1 = none.</param>
public readonly record struct SampleShape(int Frames, int Rate, int Channels, int Cue, bool Deep);

/// <summary>
/// The memory a sample takes once loaded, at a choice of bits, mono and «Su richiesta»: the ONE place the loading
/// settings page asks (6 Dec 2026: the page said 0.7 GB, Buckeburg on demand took 1.9). The counts are those of
/// <see cref="Samples.SampleData.PermanentBytes"/> for what <see cref="OrganLoader"/> and <see cref="DemandSamples"/> keep;
/// the frames kept on demand come from <see cref="DemandSamples.StartFrames"/>, the rule the reading itself follows.
/// </summary>
public static class SampleFootprint
{
    /// <summary>Bytes of one frame in memory: 2 per channel, 3 when a deep sample keeps its full resolution; mono halves stereo.</summary>
    public static long FrameBytes(SampleShape s, bool fullResolution, bool mono) =>
        (mono && s.Channels == 2 ? 1 : s.Channels) * (fullResolution && s.Deep ? 3L : 2L);

    /// <summary>The whole sample loaded raw.</summary>
    public static long Whole(SampleShape s, bool fullResolution, bool mono) => s.Frames * FrameBytes(s, fullResolution, mono);

    /// <summary>What «Su richiesta» keeps for good: the start and the moments from the cue point, or the whole of a short sample.</summary>
    public static long Start(SampleShape s, bool fullResolution, bool mono)
    {
        var (head, window, whole) = DemandSamples.StartFrames(s.Frames, s.Rate, s.Cue);
        return whole ? Whole(s, fullResolution, mono) : (head + window) * FrameBytes(s, fullResolution, mono);
    }

    /// <summary>The sample as a load at these settings keeps it (compression aside: the caller scales the tails).</summary>
    public static long Loaded(SampleShape s, bool fullResolution, bool mono, bool onDemand) =>
        onDemand ? Start(s, fullResolution, mono) : Whole(s, fullResolution, mono);
}
