using System.IO;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// A composition and its Fourier are ONE organ (30 Dec 2026, user: after «Crea…» «ci sono 2 snap»): one card, one set of
/// loading choices, one bin. Files only in a temporary folder.
/// </summary>
[Collection("Repertori")]   // one after the other: OrganVariants.Compositions is one for all, and its list changed under who was reading it (30 Dec 2026)
public sealed class CompositionSoundsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "RipienoCompositionSounds-" + Guid.NewGuid().ToString("N"));
    private readonly Func<IEnumerable<string>>? _before = OrganVariants.Compositions;
    private readonly bool _settingsWere = PlayerSettings.ReadOnly, _prefsWere = LibraryPrefs.ReadOnly;
    private readonly List<string> _compositions = [];

    public CompositionSoundsTests()
    {
        Directory.CreateDirectory(Caches);
        Directory.CreateDirectory(Path.Combine(_dir, "Composizioni"));
        OrganVariants.Compositions = () => _compositions;
        PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;   // the tests never write the user's files
    }

    public void Dispose()
    {
        OrganVariants.Compositions = _before;
        (PlayerSettings.ReadOnly, LibraryPrefs.ReadOnly) = (_settingsWere, _prefsWere);
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string Caches => Path.Combine(_dir, "Organi");
    private string Cache(string name) => Path.Combine(Caches, name + WholeOrganPack.Extension);

    private string Composition(string name, string? file = null)
    {
        var c = new OrganComposition { Name = name };
        c.Sources.Add(new CompositionSource { Id = "F01", OrganName = "Pibrac", Cache = Cache("Pibrac") });
        c.Stops.Add(new CompositionStop { Source = "F01", SourceName = "Montre 8", Name = "Montre 8", Division = 1 });
        string path = Path.Combine(_dir, "Composizioni", (file ?? name) + OrganComposition.Extension);
        c.Write(path);
        _compositions.Add(path);
        return path;
    }

    private string Touch(string path) { File.WriteAllBytes(path, new byte[16]); return path; }

    /// <summary>The Fourier of <paramref name="composition"/> as «Crea…» leaves it: beside the first source, and written down as its own.</summary>
    private string Fourier(string composition)
    {
        string file = Touch(FourierCache.PathFor(composition, CacheKind.FourierFaithful));
        FourierCache.Claim(composition, file);
        return file;
    }

    [Fact]
    public void The_home_shows_one_card_and_both_sounds_are_offered()
    {
        string pibrac = Touch(Cache("Pibrac")), x = Composition("x");
        Assert.False(OrganVariants.Of(x).Has(CacheKind.FourierFaithful));
        string fourier = Fourier(x);
        Assert.Equal([pibrac, x], OrganVariants.Cards([pibrac, fourier, x]));
        Assert.Equal([x, pibrac], OrganVariants.Cards([fourier, pibrac, x]));   // whichever comes first
        Assert.Equal(x, OrganVariants.BaseOf(fourier));
        Assert.Equal((x, x, fourier), (OrganVariants.Of(fourier).Base, OrganVariants.Of(x).Samples, OrganVariants.Of(x).Faithful));
        // Its composition deleted, the Fourier is an organ by itself again, never lost
        _compositions.Clear();
        Assert.Equal([pibrac, fourier], OrganVariants.Cards([pibrac, fourier]));
    }

    /// <summary>Review of 30 Dec 2026: whose a Fourier is was read in its name.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]   // the organ kept only as a Fourier: no samples beside it to tell
    public void An_organ_s_own_Fourier_is_never_taken_for_a_composition_s(bool samplesToo)
    {
        string pibrac = Cache("Pibrac"), own = Touch(Cache("Serina (Fourier fedele)")), serina = Cache("Serina"), same = Composition("Serina");
        Touch(pibrac);
        if (samplesToo) Touch(serina);
        Assert.Null(OrganVariants.CompositionOf(own));
        Assert.Null(OrganVariants.Of(same).Faithful);
        Assert.Equal(own, OrganVariants.Of(serina).Faithful);
        Assert.Equal(samplesToo ? serina : own, FourierCache.NameTaken(same, []));   // «Crea…» refused, nothing written over
        Assert.Equal([same], OrganRemoval.Variants(same));                            // nor binned with the composition
        Assert.Equal(samplesToo ? serina : own, FourierCache.NameTaken(same, [Caches]));
    }

    [Fact]
    public void An_organ_of_the_composition_s_name_imported_later_does_not_take_its_Fourier()
    {
        Touch(Cache("Pibrac"));
        string x = Composition("Serina"), fourier = Fourier(x), organ = Touch(Cache("Serina"));
        Assert.Equal(fourier, OrganVariants.Of(x).Faithful);
        Assert.Null(OrganVariants.Of(organ).Faithful);
        Assert.Equal([organ], OrganRemoval.Variants(organ));
        Assert.Equal(x, FourierCache.NameTaken(organ, []));   // and does not make its own over it
        // The composition's gone, the organ makes its own: it is the organ's
        File.Delete(fourier);
        Assert.Null(FourierCache.NameTaken(organ, []));
        Touch(fourier);
        FourierCache.Release(fourier);
        Assert.Equal(fourier, OrganVariants.Of(organ).Faithful);
        Assert.Null(OrganVariants.Of(x).Faithful);
    }

    [Fact]
    public void Of_two_compositions_with_one_name_the_first_keeps_its_Fourier()
    {
        Touch(Cache("Pibrac"));
        string first = Composition("x"), second = Composition("x", file: "x (2)"), fourier = Fourier(first);
        Assert.Equal(first, OrganVariants.CompositionOf(fourier));
        Assert.Null(OrganVariants.Of(second).Faithful);
        Assert.Equal(fourier, FourierCache.NameTaken(second, []));   // refused, not written over
        Assert.Null(FourierCache.NameTaken(first, [Caches]));        // its own is made new
    }

    [Fact]
    public void Its_first_organ_moved_to_another_folder_the_Fourier_is_still_its()
    {
        Touch(Cache("Pibrac"));
        string x = Composition("x"), fourier = Fourier(x), elsewhere = Path.Combine(_dir, "Altri");
        Directory.CreateDirectory(elsewhere);
        var c = OrganComposition.Read(x);
        c.Sources[0].Cache = Touch(Path.Combine(elsewhere, "Pibrac" + WholeOrganPack.Extension));
        Rewrite(c, x);
        Assert.Equal(fourier, OrganVariants.Of(x).Faithful);
        string moved = Path.Combine(elsewhere, Path.GetFileName(fourier));   // and when it was moved with it
        File.Move(fourier, moved);
        Assert.Equal(moved, OrganVariants.Of(x).Faithful);
        Assert.Equal(x, OrganVariants.CompositionOf(moved));
    }

    [Fact]
    public void One_of_its_organs_gone_the_Fourier_plays_and_the_card_stays()
    {
        string pibrac = Touch(Cache("Pibrac")), x = Composition("x"), fourier = Fourier(x);
        File.Delete(pibrac);
        Assert.Equal(fourier, new PlayerSettings().VariantToLoad(x));
        Assert.Equal([x], OrganVariants.Cards([fourier, x]));
        Assert.Equal([x, fourier], OrganRemoval.Variants(x));
        File.Delete(fourier);
        Assert.Equal([x], OrganVariants.Cards([x]));                // nothing plays: still there to be seen and binned
        Assert.Equal(x, new PlayerSettings().VariantToLoad(x));    // the load says which organs are missing
    }

    [Fact]
    public void Chosen_again_from_its_file_after_its_Fourier_it_is_not_doubled()
    {
        Touch(Cache("Pibrac"));
        string from = Path.Combine(_dir, "chiavetta" + OrganComposition.Extension), work = Path.Combine(_dir, "lavoro");
        File.Copy(Composition("x"), from);
        _compositions.Clear();
        string taken = OrganComposition.TakeIn(from, work, [], out _);
        _compositions.Add(taken);
        Fourier(taken);
        Assert.Equal(taken, OrganComposition.TakeIn(from, work, [], out _));
        // Taken to another PC, it does not say that a file there is its Fourier
        Assert.Null(OrganComposition.Read(OrganComposition.TakeIn(taken, Path.Combine(_dir, "altro PC"), [], out _)).FourierFile);
    }

    /// <summary>Written with another time, however quick the test is: the grouping reads a composition again when its time changes.</summary>
    private static void Rewrite(OrganComposition c, string path)
    {
        var before = File.GetLastWriteTimeUtc(path);
        c.Write(path);
        if (File.GetLastWriteTimeUtc(path) == before) File.SetLastWriteTimeUtc(path, before.AddSeconds(1));
    }

    [Fact]
    public void The_sound_chosen_is_the_one_loaded_and_the_choices_are_shared()
    {
        Touch(Cache("Pibrac"));
        string x = Composition("x"), fourier = Fourier(x);
        var settings = new PlayerSettings();
        Assert.Equal(x, settings.VariantToLoad(x));
        settings.KeepLoad(x, settings.LoadFor(x).Copy() with { Sound = CacheKind.FourierFaithful });
        Assert.Equal(fourier, settings.VariantToLoad(x));
        Assert.Same(settings.LoadFor(x), settings.LoadFor(fourier));
        File.Delete(fourier);
        Assert.Equal(x, settings.VariantToLoad(x));   // gone from the disk: its samples again
    }

    [Theory]
    [InlineData(0, true, false)]
    [InlineData(1, false, false)]
    [InlineData(2, true, true)]
    public async Task The_bin_takes_the_Fourier_or_all_and_never_the_organs(int answer, bool compositionStays, bool fourierStays)
    {
        string pibrac = Touch(Cache("Pibrac")), x = Composition("x"), fourier = Fourier(x);
        var settings = new PlayerSettings();
        settings.LoadFor(x).Sound = CacheKind.FourierFaithful;
        OrganRemoval.Question? asked = null;
        Assert.Equal(answer == 1, await OrganRemoval.RunAsync(x, "x", [null], q => { asked = q; return Task.FromResult(answer); }, new LibraryPrefs(), settings));
        Assert.Equal(OrganRemoval.FourierOrComposition("x").Text, asked!.Text);
        Assert.Equal((compositionStays, fourierStays, true), (File.Exists(x), File.Exists(fourier), File.Exists(pibrac)));
        if (answer == 0) Assert.Equal(CacheKind.Samples, settings.LoadFor(x).Sound);
    }

    [Fact]
    public async Task Made_again_with_the_name_of_one_binned_it_is_on_the_home_page()
    {
        Touch(Cache("Pibrac"));
        string x = Composition("x");
        var prefs = new LibraryPrefs();
        Assert.True(await OrganRemoval.RunAsync(x, "x", [null], _ => Task.FromResult(0), prefs, new PlayerSettings()));
        Assert.False(File.Exists(x));
        Assert.False(prefs.IsHidden(x));   // gone, not «taken off the list»
        Composition("x");
        Assert.True(prefs.Shows(x));
        prefs.Hide("a.organ");
        Assert.False(prefs.Shows("a.organ"));   // a .organ taken off the list stays off
    }

    /// <summary>User: «se è cestinata la devi cestinare».</summary>
    [Fact]
    public async Task Binned_it_leaves_no_look_nor_sound_for_the_next_one_of_its_name()
    {
        Touch(Cache("Pibrac"));
        string x = Composition("x"), fourier = Fourier(x);
        // As a load opens them, in the work folder; names of this test alone, taken away at the end whatever happens
        string Opened(string of)
        {
            string folder = Path.Combine(OrganSession.WorkFolder, SampleCache.OpenedFolder, "prova " + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, WholeOrganPack.MarkerName), of + "|1");
            string organ = Path.Combine(folder, "x.organ");
            File.WriteAllText(organ, "[Organ]");
            return organ;
        }
        string a = Opened(x), b = Opened(fourier), other = Opened(Cache("Pibrac"));
        try
        {
            var settings = new PlayerSettings();
            foreach (string organ in new[] { a, b, other }) { settings.ViewFor(organ).ThemeName = "scelto"; settings.AudioFor(organ).ReverbOn = true; }
            // Held open by another program the Fourier stops the bin: nothing is gone by halves
            using (File.Open(fourier, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Assert.False(await OrganRemoval.RunAsync(x, "x", [null], _ => Task.FromResult(1), new LibraryPrefs(), settings));
                if (OperatingSystem.IsWindows()) Assert.Equal((true, true, 3), (File.Exists(x), File.Exists(fourier), settings.OrganViews.Count));
            }
            // The Fourier alone, to make it again: what was set on it is kept, as for every organ
            if (OperatingSystem.IsWindows())
            {
                Assert.False(await OrganRemoval.RunAsync(x, "x", [null], _ => Task.FromResult(0), new LibraryPrefs(), settings));
                Assert.Equal((true, false, 3), (File.Exists(x), File.Exists(fourier), settings.OrganViews.Count));
                Fourier(x);
                b = Opened(fourier);
                settings.ViewFor(b).ThemeName = "scelto";
            }
            Assert.True(await OrganRemoval.RunAsync(x, "x", [null], _ => Task.FromResult(1), new LibraryPrefs(), settings));
            Assert.False(settings.OrganViews.ContainsKey(a) || settings.OrganViews.ContainsKey(b) || settings.OrganAudios.ContainsKey(a));
            Assert.True(settings.OrganViews.ContainsKey(other) && settings.OrganAudios.ContainsKey(other));
            Assert.Equal((false, false, true), (File.Exists(a), File.Exists(b), File.Exists(other)));
        }
        finally
        {
            foreach (string organ in new[] { a, b, other })
                if (Path.GetDirectoryName(organ) is { } folder && Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_Fourier_being_played_is_not_deleted()
    {
        Touch(Cache("Pibrac"));
        string x = Composition("x"), fourier = Fourier(x);
        Assert.Equal([x, fourier], OrganRemoval.Variants(x));
    }

    [Fact]
    public void Renamed_the_Fourier_follows_and_a_changed_stop_makes_it_old()
    {
        Touch(Cache("Pibrac"));
        string x = Composition("x"), fourier = Fourier(x);
        Assert.False(OrganImportFlow.FourierIsOld(OrganVariants.Of(x)));
        var c = OrganComposition.Read(x);
        c.Name = "Piccolo";
        Rewrite(c, x);
        OrganImportFlow.FourierFollows(new PlayerSettings(), x);
        Assert.False(File.Exists(fourier));
        Assert.Equal(Cache("Piccolo (Fourier fedele)"), OrganVariants.Of(x).Faithful);
        Assert.False(OrganImportFlow.FourierIsOld(OrganVariants.Of(x)));   // only the name changed
        c = OrganComposition.Read(x);
        c.Stops[0].Name = "Principale 8";
        Rewrite(c, x);
        Assert.True(OrganImportFlow.FourierIsOld(OrganVariants.Of(x)));
        // Onto a name already taken it does not go: it stays, and is still its own
        Touch(Cache("Serina (Fourier fedele)"));
        c = OrganComposition.Read(x);
        c.Name = "Serina";
        Rewrite(c, x);
        OrganImportFlow.FourierFollows(new PlayerSettings(), x);
        Assert.Equal(Cache("Piccolo (Fourier fedele)"), OrganVariants.Of(x).Faithful);
    }

    [Fact]
    public void Opened_the_first_time_the_Fourier_looks_as_the_composition_does()
    {
        var settings = new PlayerSettings();
        settings.OrganViews["comp.organ"] = new OrganView { ThemeName = "poi", Original = new OrganView { ThemeName = "Cavaillé" } };
        settings.AudioFor("comp.organ").ReverbOn = true;
        settings.StartAs("fourier.organ", "comp.organ");
        Assert.Equal("Cavaillé", settings.ViewFor("fourier.organ").ThemeName);
        Assert.Null(settings.ViewFor("fourier.organ").Original);
        Assert.True(settings.AudioFor("fourier.organ").ReverbOn);
        settings.ViewFor("fourier.organ").ThemeName = "scelto";
        settings.StartAs("fourier.organ", "comp.organ");
        Assert.Equal("scelto", settings.ViewFor("fourier.organ").ThemeName);
    }
}
