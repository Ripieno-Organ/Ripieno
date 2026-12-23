using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.Player.Tests;

/// <summary>
/// The measure of the only microphone of a set, the source of the simulated «Lontano» (16 Nov 2026: measured again at
/// every load it took 13.5 s of Litomysl's analysis). Kept beside the other measures of the organ, used again only for
/// the same way of loading.
/// </summary>
public sealed class SingleMicrophoneCacheTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-single-mic-" + Guid.NewGuid().ToString("N"));

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string Organ()
    {
        Directory.CreateDirectory(_dir);
        string organ = Path.Combine(_dir, "Prova.organ");
        File.WriteAllText(organ, "[Organizzazione]\n");
        return organ;
    }

    private static PerspectiveMeasure Measure() => new("Reale", 42, -1.25, 0, 0.12, [0.1, -2.5, 3.333333333333], 3.5, [3.1, 2.9],
        -4.2, DelayReliable: false, ReverberantShare: double.NaN, RoomOctaves: [1.5, double.NaN], SustainOctaves: null);

    [Fact]
    public void The_measure_comes_back_identical_for_the_same_way_of_loading()
    {
        string organ = Organ();
        string path = PerspectiveCache.SinglePathFor(Path.Combine(_dir, "cache"), organ)!;
        var written = Measure();
        PerspectiveCache.WriteSingle(path, organ, "stereo|inizi", written);

        var read = PerspectiveCache.ReadSingle(path, organ, "stereo|inizi");

        Assert.NotNull(read);
        Assert.Equal(written.Label, read!.Label);
        Assert.Equal(written.LevelDb, read.LevelDb);
        Assert.Equal(written.EqDb, read.EqDb);
        Assert.Equal(written.OctaveDecaySeconds, read.OctaveDecaySeconds);
        Assert.True(double.IsNaN(read.ReverberantShare));
        Assert.Equal(written.RoomOctaves, read.RoomOctaves);
        Assert.False(read.DelayReliable);
    }

    [Fact]
    public void Every_way_of_loading_keeps_its_own_measure()
    {
        string organ = Organ();
        string path = PerspectiveCache.SinglePathFor(Path.Combine(_dir, "cache"), organ)!;
        PerspectiveCache.WriteSingle(path, organ, "stereo|inizi", Measure() with { LevelDb = 1 });
        PerspectiveCache.WriteSingle(path, organ, "mono|inizi", Measure() with { LevelDb = 2 });

        // Back to stereo after mono: the stereo measure is still there
        Assert.Equal(1, PerspectiveCache.ReadSingle(path, organ, "stereo|inizi")!.LevelDb);
        Assert.Equal(2, PerspectiveCache.ReadSingle(path, organ, "mono|inizi")!.LevelDb);
    }

    [Fact]
    public void Another_way_of_loading_or_a_changed_organ_measures_again()
    {
        string organ = Organ();
        string path = PerspectiveCache.SinglePathFor(Path.Combine(_dir, "cache"), organ)!;
        PerspectiveCache.WriteSingle(path, organ, "stereo|inizi", Measure());

        Assert.Null(PerspectiveCache.ReadSingle(path, organ, "mono|inizi"));
        Assert.Null(PerspectiveCache.ReadSingle(path, organ, "stereo|interi"));

        File.AppendAllText(organ, "; cambiato\n");
        Assert.Null(PerspectiveCache.ReadSingle(path, organ, "stereo|inizi"));
    }

    [Fact]
    public void Without_a_cache_folder_nothing_is_kept()
    {
        string organ = Organ();
        Assert.Null(PerspectiveCache.SinglePathFor(null, organ));
        PerspectiveCache.WriteSingle(null, organ, "stereo|inizi", Measure());
        Assert.Null(PerspectiveCache.ReadSingle(null, organ, "stereo|inizi"));
    }
}
