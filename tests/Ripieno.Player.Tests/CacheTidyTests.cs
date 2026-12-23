using Ripieno.Player.Engine.Loading;

namespace Ripieno.Player.Tests;

/// <summary>No litter in the organs folder (8 Nov 2026, user: «non lasciare sporcizia»).</summary>
public sealed class CacheTidyTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ripieno-tidy-" + Guid.NewGuid().ToString("N"));

    public CacheTidyTests() => Directory.CreateDirectory(_root);

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    [Fact]
    public void Measures_of_an_organ_opened_from_a_package_live_inside_its_own_folder()
    {
        string organ = Path.Combine(_root, "Aperti", "Foo (1234ABCD)", "Foo.organ");
        Assert.Equal(Path.Combine(_root, "Aperti", "Foo (1234ABCD)", "misure"), SampleCache.OrganFolder(_root, organ));
        // an organ in its own folder keeps a hash-named folder
        string other = SampleCache.OrganFolder(_root, Path.Combine(_root, "..", "altrove", "Bar.organ"));
        Assert.Equal(_root, Path.GetDirectoryName(other));
        Assert.Equal(16, Path.GetFileName(other).Length);
    }

    [Fact]
    public void Tidy_removes_the_folder_of_an_organ_whose_package_is_gone_and_the_empty_imports_folder()
    {
        string package = Path.Combine(_root, "Vivo.ripienoCache");
        File.WriteAllBytes(package, [1]);
        string alive = Path.Combine(_root, "Aperti", "Vivo (11111111)"), dead = Path.Combine(_root, "Aperti", "Morto (22222222)");
        foreach (string dir in new[] { alive, dead }) Directory.CreateDirectory(Path.Combine(dir, "misure"));
        File.WriteAllText(Path.Combine(alive, WholeOrganPack.MarkerName), package + "|1");
        File.WriteAllText(Path.Combine(dead, WholeOrganPack.MarkerName), Path.Combine(_root, "Morto.ripienoCache") + "|1");
        Directory.CreateDirectory(Path.Combine(_root, "Importazioni"));

        SampleCache.Tidy(_root);

        Assert.True(Directory.Exists(alive));
        Assert.False(Directory.Exists(dead));
        Assert.False(Directory.Exists(Path.Combine(_root, "Importazioni")));
    }

    [Fact]
    public void Tidy_keeps_imports_in_progress()
    {
        string imports = Path.Combine(_root, "Importazioni");
        Directory.CreateDirectory(imports);
        File.WriteAllBytes(Path.Combine(imports, "mezzo.ripienoCache-parziale"), [1]);
        SampleCache.Tidy(_root);
        Assert.True(File.Exists(Path.Combine(imports, "mezzo.ripienoCache-parziale")));
    }

    [Fact]
    public void Clearing_the_cache_never_deletes_the_opened_organs_or_the_imports_in_progress()
    {
        string organ = Path.Combine(_root, "Aperti", "Foo (1234ABCD)");
        Directory.CreateDirectory(Path.Combine(organ, "misure"));
        File.WriteAllText(Path.Combine(organ, "Foo.organ"), "x");
        File.WriteAllText(Path.Combine(organ, "misure", "analisi.json"), "{}");
        string imports = Path.Combine(_root, "Importazioni");
        Directory.CreateDirectory(imports);
        File.WriteAllBytes(Path.Combine(imports, "mezzo.ripienoCache-parziale"), [1]);
        Directory.CreateDirectory(Path.Combine(_root, "0123456789ABCDEF"));

        SampleCache.Clear(_root);

        Assert.True(File.Exists(Path.Combine(organ, "Foo.organ")));
        Assert.False(Directory.Exists(Path.Combine(organ, "misure")));      // measures are cache
        Assert.True(File.Exists(Path.Combine(imports, "mezzo.ripienoCache-parziale")));
        Assert.False(Directory.Exists(Path.Combine(_root, "0123456789ABCDEF")));
    }

    [Fact]
    public void The_hash_named_folders_of_the_old_layout_are_swept_and_nothing_else()
    {
        Directory.CreateDirectory(Path.Combine(_root, "0123456789ABCDEF"));
        Directory.CreateDirectory(Path.Combine(_root, "Aperti"));
        Directory.CreateDirectory(Path.Combine(_root, "Importazioni"));
        Directory.CreateDirectory(Path.Combine(_root, "0123456789ABCDEG"));   // not hex
        Assert.Equal(1, SampleCache.RemoveHashFolders(_root));
        Assert.True(Directory.Exists(Path.Combine(_root, "Aperti")));
        Assert.True(Directory.Exists(Path.Combine(_root, "Importazioni")));
        Assert.True(Directory.Exists(Path.Combine(_root, "0123456789ABCDEG")));
    }

    [Fact]
    public void A_folder_of_the_user_in_the_organs_folder_is_never_cache()
    {
        // 11 Nov 2026: the cache root is the «Organi» folder of the library; an organ kept there in its own folder was
        // deleted, samples and all, by the 60-day rule (and by «Svuota la cache»)
        string mine = Path.Combine(_root, "Il mio organo");
        Directory.CreateDirectory(Path.Combine(mine, "pipes"));
        File.WriteAllText(Path.Combine(mine, "mio.organ"), "x");
        File.WriteAllBytes(Path.Combine(mine, "pipes", "c.wav"), [1, 2, 3]);
        Directory.SetLastWriteTimeUtc(mine, DateTime.UtcNow.AddDays(-400));
        string cache = Path.Combine(_root, "0123456789ABCDEF");
        Directory.CreateDirectory(cache);
        Directory.SetLastWriteTimeUtc(cache, DateTime.UtcNow.AddDays(-400));

        SampleCache.DeleteStale(_root, TimeSpan.FromDays(60));
        Assert.True(File.Exists(Path.Combine(mine, "pipes", "c.wav")));
        Assert.False(Directory.Exists(cache));

        SampleCache.Clear(_root);
        Assert.True(File.Exists(Path.Combine(mine, "mio.organ")));
        Assert.True(File.Exists(Path.Combine(mine, "pipes", "c.wav")));
    }
}
