using System.Security.Cryptography;
using System.Text.Json;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Engine.Loading;

/// <summary>
/// The microphone plan of an organ opened from its cache (<see cref="MicrophoneSelection.Measure"/>), kept in the package
/// as a measure (7 Dec 2026, rule computed-once-kept): it is made of the .organ and the package's samples, which do not
/// change, and walking its ~27000 files took 0.7 s at every loading settings page. Stamped with a version and the hash
/// of the .organ; the microphones and their groups are found again from the .organ (cheap, and they hold its objects).
/// </summary>
internal sealed record KeptPlan(int Version, string Organ, Dictionary<string, long> BytesByLabel, long CommonBytes,
    Dictionary<string, long> ReleaseBytesByLabel, long CommonReleaseBytes, int BytesPerSampleOnDisk,
    Dictionary<string, List<SampledFile>> Samples, KeptPlan.FileColumns Files)
{
    /// <summary>Raised whenever Measure counts differently.</summary>
    private const int CurrentVersion = 1;
    private const string Name = "piano-microfoni.json";

    /// <summary>The planned files column by column: tens of thousands of them read back quickly.</summary>
    internal sealed record FileColumns(int[] Frames, int[] Rate, int[] Channels, int[] Cue, bool[] Deep, int[][] Ranks);

    /// <summary>The hash of the .organ the plan was made of, null when it cannot be read.</summary>
    public static string? StampOf(string organPath)
    {
        try { return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(organPath))); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The plan the package keeps for this .organ, null when it has none or one of another version or organ.</summary>
    public static KeptPlan? Read(WholeOrganPack pack, string organStamp)
    {
        try
        {
            return pack.ReadMeasure(Name) is { } bytes && JsonSerializer.Deserialize<KeptPlan>(bytes) is { } kept
                && kept.Version == CurrentVersion && kept.Organ == organStamp && kept.Files.Ranks.Length == kept.Files.Frames.Length
                ? kept : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or NotSupportedException or InvalidDataException)
        {
            EngineLog.Report("piano dei microfoni non letto dal pacchetto", ex);
            return null;
        }
    }

    /// <summary>Keeps <paramref name="plan"/> in the package, in the background: the page does not wait for the write.</summary>
    public static void Keep(string packagePath, string organStamp, MicrophonePlan plan)
    {
        var files = plan.Files!;
        var kept = new KeptPlan(CurrentVersion, organStamp,
            new Dictionary<string, long>(plan.BytesByLabel, StringComparer.Ordinal), plan.CommonBytes,
            new Dictionary<string, long>(plan.ReleaseBytesByLabel, StringComparer.Ordinal), plan.CommonReleaseBytes, plan.BytesPerSampleOnDisk,
            plan.Samples.ToDictionary(s => s.Key, s => s.Value.Files.ToList(), StringComparer.Ordinal),
            new FileColumns(files.Select(f => f.Shape.Frames).ToArray(), files.Select(f => f.Shape.Rate).ToArray(),
                files.Select(f => f.Shape.Channels).ToArray(), files.Select(f => f.Shape.Cue).ToArray(),
                files.Select(f => f.Shape.Deep).ToArray(), files.Select(f => f.Ranks).ToArray()));
        Task.Run(() => WholeOrganPack.KeepMeasure(packagePath, Name, JsonSerializer.SerializeToUtf8Bytes(kept)));
    }

    /// <summary>The plan again, with the microphones and groups found now on the same .organ.</summary>
    public MicrophonePlan ToPlan(IReadOnlyList<string> labels, IReadOnlyList<PerspectiveGroup> groups)
    {
        var files = new PlannedFile[Files.Frames.Length];
        for (int i = 0; i < files.Length; i++)
            files[i] = new PlannedFile(new SampleShape(Files.Frames[i], Files.Rate[i], Files.Channels[i], Files.Cue[i], Files.Deep[i]), Files.Ranks[i]);
        return new MicrophonePlan(labels, BytesByLabel, CommonBytes, groups.Count)
        {
            Files = files,
            GroupList = groups,
            ReleaseBytesByLabel = ReleaseBytesByLabel,
            CommonReleaseBytes = CommonReleaseBytes,
            BytesPerSampleOnDisk = BytesPerSampleOnDisk,
            Samples = Samples.ToDictionary(s => s.Key, s => new MemorySample(s.Value), StringComparer.Ordinal),
        };
    }
}
