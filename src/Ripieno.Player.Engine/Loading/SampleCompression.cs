namespace Ripieno.Player.Engine.Loading;

public enum CompressionMode
{
    /// <summary>
    /// Load everything raw; once the memory runs out the release tails are compressed losslessly, all of them: what is
    /// still to load and what was already loaded (17 Nov 2026, user: no question, the loading page just says it).
    /// </summary>
    Auto,
    Off,
    On,
}

/// <summary>How the loader keeps the release tails of the samples in memory (see <see cref="Samples.OpusTail"/>).</summary>
/// <param name="BitrateKbps">Opus bitrate for a stereo tail (mono gets half); 0 = lossless (<see cref="Samples.LosslessBlock"/>).</param>
/// <param name="BudgetBytes">Memory the samples may take before compression starts in Auto mode; 0 = 70% of the memory free now.</param>
public sealed record SampleCompression(CompressionMode Mode = CompressionMode.Auto, int BitrateKbps = 192, long BudgetBytes = 0)
{
    public static readonly SampleCompression Default = new();

    /// <summary>Folder of the on-disk cache of compressed tails (see <see cref="SampleCache"/>); null = no cache.</summary>
    public string? CacheFolder { get; init; }

    /// <summary>
    /// Keep every sample of the organ in one package in <see cref="CacheFolder"/> (<see cref="WholeOrganPack"/>), made in the
    /// background during the first load and read by the next ones.
    /// </summary>
    public bool WholeOrganCache { get; init; }

    /// <summary>
    /// Where the organ's package is looked for (12 Nov 2026: packages can live in any of the user's organ folders); a new one
    /// is made in the first. Empty = <see cref="CacheFolder"/> only.
    /// </summary>
    public IReadOnlyList<string> PackageFolders { get; init; } = [];

    /// <summary>
    /// Samples read on demand from the organ's package (<see cref="DemandSamples"/>, 10 Nov 2026): only their first moments
    /// are loaded, the rest is decoded when played and ahead of play while the PC has memory to spare. Needs the package;
    /// without one the organ loads whole. Replaces the compression of the tails.
    /// The load decodes only the start of every sample (and the moments from its cue point), so it is almost immediate;
    /// a damaged sample in the package shows up only when it is played. Until 16 Nov 2026 that was a second choice
    /// («Solo l'inizio») beside decoding every sample whole once at load: one option since, by the user's decision -
    /// the memory was the same either way, only the loading time differed.
    /// </summary>
    public bool OnDemand { get; init; }

    /// <summary>Raw frames kept after the release's first frame, as seconds: covers the release alignment and the decoder's start.</summary>
    public const double HeadSeconds = 0.4;

    /// <summary>A tail shorter than this is not worth compressing (seconds).</summary>
    public const double MinTailSeconds = 0.5;

    /// <summary>The budget: 70% of the free RAM, and always two reserves below it, so compression starts well before the loading has to stop.</summary>
    public long EffectiveBudget
    {
        get
        {
            if (BudgetBytes > 0) return BudgetBytes;
            long free = SystemMemory.AvailableBytes();
            return Math.Max(0, Math.Min((long)(free * 0.7), free - 2 * EffectiveReserve));
        }
    }

    /// <summary>
    /// RAM the PC must always keep free while an organ loads, whatever the mode; 0 = 10% of the RAM, at least 1.5 GB.
    /// 9 Nov 2026: Litomysl (8 GB) on a 16 GB PC filled the memory and froze the whole PC: the budget was taken once at the
    /// start and nothing watched the RAM afterwards (other programs, the compression's working memory).
    /// </summary>
    public long ReserveBytes { get; init; }

    public long EffectiveReserve => ReserveBytes > 0 ? ReserveBytes : DefaultReserve;

    /// <summary>
    /// The reserve with no setting: 10% of the RAM, at least 1.5 GB. The memory bars leave it out of what the organ can use
    /// (13 Nov 2026, user: the bar must be full where the loading stops, not 1.6 GB earlier).
    /// </summary>
    public static long DefaultReserve => Math.Max(1536L << 20, SystemMemory.TotalBytes() / 10);

    /// <summary>
    /// Auto mode, told once when the samples loaded so far fill the budget: from then on every release tail is compressed.
    /// Nothing is asked (17 Nov 2026: before, the user had to choose between compressing and stopping). Called on a loader thread.
    /// </summary>
    public Action<MemoryShortage>? OnMemoryShort { get; init; }
}

/// <param name="LoadedBytes">Samples in memory when the budget ran out.</param>
/// <param name="BudgetBytes">What the samples could take.</param>
/// <param name="EstimatedBytes">The whole organ, raw (from the file sizes).</param>
/// <param name="PcFull">The PC itself was about to run out of RAM (the loading stopped by itself to keep the PC usable).</param>
public sealed record MemoryShortage(long LoadedBytes, long BudgetBytes, long EstimatedBytes, bool PcFull = false);

/// <summary>The PC was about to fill up while loading: the loading stopped to keep it usable.</summary>
public sealed class MemoryShortException(MemoryShortage shortage) : Exception(
    L.F("La RAM del PC stava per finire: ho fermato il caricamento prima che il PC si bloccasse (caricati {0:0.0} GB "
      + "su circa {1:0.0} GB). Chiudi gli altri programmi, oppure nelle Impostazioni di caricamento dell'organo "
      + "accendi «Campioni caricati su richiesta» o scegli una qualità più bassa.", shortage.LoadedBytes / 1073741824.0, shortage.EstimatedBytes / 1073741824.0))
{
    public MemoryShortage Shortage { get; } = shortage;
}
