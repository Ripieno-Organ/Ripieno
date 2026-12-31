using System.IO;
using Ripieno.Avalonia.Pages;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Services;

namespace Ripieno.Player.Ui.Tests;

/// <summary>
/// The home page's work on organs, shared by the WPF and the Avalonia program (19 Nov 2026): order by hand, the bin,
/// what «Carica nuovo organo» loads at once. Files only in a temporary folder.
/// </summary>
[Collection("Repertori")]   // one after the other: OrganVariants.Compositions is one for all, and its list changed under who was reading it (30 Dec 2026)
public sealed class HomeOrganActionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "RipienoHomeTests-" + Guid.NewGuid().ToString("N"));

    public HomeOrganActionsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public void Move_puts_the_card_in_the_place_of_the_one_it_is_dropped_on()
    {
        var prefs = new LibraryPrefs();
        Assert.Equal(["c", "a", "b", "d"], prefs.Move(["a", "b", "c", "d"], "c", "a"));
        Assert.Equal(["c", "a", "b", "d"], prefs.ManualOrder);
        // Forward: the others shift back by one
        Assert.Equal(["a", "c", "d", "b"], prefs.Move(["a", "b", "c", "d"], "b", "d"));
    }

    [Fact]
    public void Move_onto_itself_or_an_unknown_card_changes_nothing()
    {
        var prefs = new LibraryPrefs { ManualOrder = ["x"] };
        Assert.Equal(["a", "b"], prefs.Move(["a", "b"], "a", "a"));
        Assert.Equal(["a", "b"], prefs.Move(["a", "b"], "a", "zz"));
        Assert.Equal(["x"], prefs.ManualOrder);
    }

    [Fact]
    public void Manual_order_starts_from_the_order_on_screen()
    {
        var prefs = new LibraryPrefs { Sort = LibrarySort.Recent, ManualOrder = ["old"] };
        Assert.True(prefs.ChooseSort(LibrarySort.Manual, ["b", "a"]));
        Assert.Equal(["b", "a"], prefs.ManualOrder);
        Assert.False(prefs.ChooseSort(LibrarySort.Manual, ["a", "b"]));
        Assert.Equal(["b", "a"], prefs.ManualOrder);
        Assert.True(prefs.ChooseSort(LibrarySort.Current, ["a", "b"]));
        Assert.Equal(["b", "a"], prefs.ManualOrder);
    }

    [Fact]
    public void The_bin_never_deletes_a_file_that_is_not_a_cache()
    {
        string organ = Path.Combine(_dir, "Pibrac.organ");
        File.WriteAllText(organ, "[Organ]");
        var plan = OrganRemoval.Plan(organ, "Pibrac");
        Assert.NotNull(plan.Refusal);
        Assert.Null(plan.Confirm);
        Assert.True(File.Exists(organ));
        Assert.False(OrganRemoval.IsCache(organ));
        Assert.Equal(3, OrganRemoval.ListQuestion("Pibrac").Answers.Length);
    }

    [Fact]
    public void A_cache_is_deleted_from_the_disk_after_its_question()
    {
        string cache = Path.Combine(_dir, "Pibrac" + WholeOrganPack.Extension);
        File.WriteAllBytes(cache, new byte[4096]);
        Assert.True(OrganRemoval.IsCache(cache));
        var plan = OrganRemoval.Plan(cache, "Pibrac");
        Assert.Null(plan.Refusal);
        Assert.Contains("Pibrac", plan.Confirm!.Title);
        Assert.Equal(2, plan.Confirm.Answers.Length);
        Assert.True(File.Exists(cache));   // the plan alone touches nothing
        Assert.Null(OrganRemoval.Delete(plan));
        Assert.False(File.Exists(cache));
    }

    /// <summary>
    /// 28 Dec 2026, review of the question on the tuning at a Hauptwerk import: the answer of an import left half-made
    /// waits for the archives that complete it (that import asks nothing), and the last answer, also given by Esc,
    /// writes nothing at all.
    /// </summary>
    [Fact]
    public void The_tuning_answer_of_a_half_made_import_waits_for_its_end_and_the_last_answer_changes_nothing()
    {
        var settings = new PlayerSettings();
        var waiting = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        string half = Path.Combine(_dir, "Azzio.ripieno-parziale"), whole = Path.Combine(_dir, "Azzio" + WholeOrganPack.Extension);
        OrganImportFlow.ApplyTuning(settings, waiting, new ImportResult(ImportOutcome.Incomplete, half, "", []), true, null);
        Assert.True(waiting["azzio"]);
        OrganImportFlow.ApplyTuning(settings, waiting, new ImportResult(ImportOutcome.Done, whole, "", []), null, null);
        Assert.Empty(waiting);

        OrganImportFlow.ApplyTuning(settings, waiting, new ImportResult(ImportOutcome.Done, whole, "", []), false, null);
        OrganImportFlow.ApplyTuning(settings, waiting, new ImportResult(ImportOutcome.Failed, null, "", []), true, null);
        Assert.Empty(waiting);
        Assert.Empty(settings.OrganAudios);
    }

    /// <summary>7 Dec 2026, review: an organ imported into another organ folder can read its sounds from this cache.</summary>
    [Fact]
    public void A_cache_another_folder_s_organ_reads_its_sounds_from_is_not_deleted()
    {
        string here = Path.Combine(_dir, "E"), there = Path.Combine(_dir, "D");
        string cache = Path.Combine(here, "Primo" + WholeOrganPack.Extension), user = Path.Combine(there, "Secondo" + WholeOrganPack.Extension);
        using (var first = WholeOrganPack.Builder.Open(cache))
        {
            first.AddAttachment("a.txt", [1], 0);
            first.Commit();
        }
        using (var second = WholeOrganPack.Builder.Open(user))
        {
            Assert.True(second.AddSampleSource(cache));
            second.Commit();
        }
        // Looked for only beside the cache, the other organ is not seen; with every organ folder it is, and the cache stays
        Assert.Null(OrganRemoval.Plan(cache, "Primo").Refusal);
        var plan = OrganRemoval.Plan(cache, "Primo", [there]);
        Assert.NotNull(plan.Refusal);
        Assert.Contains("Secondo", plan.Refusal!.Text);
        Assert.Null(plan.Confirm);
    }

    /// <summary>17 Dec 2026, user: the bin lets one choose, only the Fourier cache or the whole organ.</summary>
    [Theory]
    [InlineData(0, true, false)]
    [InlineData(1, false, false)]
    [InlineData(2, true, true)]
    public async Task The_bin_asks_whether_only_the_Fourier_cache_goes(int answer, bool samplesStay, bool fourierStays)
    {
        string samples = Path.Combine(_dir, "Azzio" + WholeOrganPack.Extension);
        string fourier = OrganVariants.PathOf(samples, CacheKind.FourierFaithful);
        File.WriteAllBytes(samples, new byte[16]);
        File.WriteAllBytes(fourier, new byte[16]);
        var settings = new PlayerSettings();
        settings.LoadFor(samples).Sound = CacheKind.FourierFaithful;
        var prefs = new LibraryPrefs();
        int asked = 0;
        bool was = PlayerSettings.ReadOnly, prefsWas = LibraryPrefs.ReadOnly;
        PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;   // the test never writes the user's files
        try
        {
            // True = the organ is gone from the home page: only when everything went
            Assert.Equal(answer == 1, await OrganRemoval.RunAsync(samples, "Azzio", [null], _ => { asked++; return Task.FromResult(answer); }, prefs, settings));
            Assert.Equal(1, asked);
            Assert.Equal(samplesStay, File.Exists(samples));
            Assert.Equal(fourierStays, File.Exists(fourier));
            if (answer != 1) Assert.Equal(answer == 0 ? CacheKind.Samples : CacheKind.FourierFaithful, settings.LoadFor(samples).Sound);
        }
        finally { (PlayerSettings.ReadOnly, LibraryPrefs.ReadOnly) = (was, prefsWas); }
    }

    /// <summary>
    /// The baked samples 0.9.265-0.9.269 kept among the organ's measures (.cottura, as big as the organ in memory; since
    /// 0.9.270 nothing of the baking is kept, and a load deletes them): counted with the measures, and gone with the
    /// organ, while another organ's stay.
    /// </summary>
    [Fact]
    public async Task The_baked_samples_go_with_the_binned_organ()
    {
        string cache = Path.Combine(_dir, "Pibrac" + WholeOrganPack.Extension), other = Path.Combine(_dir, "Serina" + WholeOrganPack.Extension);
        // As a load leaves them, in the work folder; names of this test alone, taken away at the end whatever happens
        var opened = new List<string>();
        string[] Baked(string package)
        {
            File.WriteAllBytes(package, new byte[16]);
            string folder = Path.Combine(OrganSession.WorkFolder, SampleCache.OpenedFolder, "prova " + Guid.NewGuid().ToString("N")), organ = Path.Combine(folder, "x.organ");
            opened.Add(folder);
            string measures = SampleCache.OrganFolder(OrganSession.WorkFolder, organ);   // where OrganLoader.BakedFile puts them
            Directory.CreateDirectory(measures);
            File.WriteAllText(Path.Combine(folder, WholeOrganPack.MarkerName), package + "|1");
            string[] files = [Path.Combine(measures, "analisi-cotta-0123456789.cottura"), Path.Combine(measures, "analisi-cotta-ABCDEF0123.cottura")];
            foreach (string file in files) File.WriteAllBytes(file, new byte[1000]);
            Assert.Equal(2000, SampleCache.SizeOnDisk(OrganSession.WorkFolder, organ));
            return files;
        }
        bool was = PlayerSettings.ReadOnly, prefsWas = LibraryPrefs.ReadOnly;
        PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;   // the test never writes the user's files
        try
        {
            string[] gone = Baked(cache), kept = Baked(other);
            Assert.True(await OrganRemoval.RunAsync(cache, "Pibrac", [null], _ => Task.FromResult(0), new LibraryPrefs(), new PlayerSettings()));
            Assert.All(gone, f => Assert.False(File.Exists(f)));
            Assert.All(kept, f => Assert.True(File.Exists(f)));
        }
        finally
        {
            (PlayerSettings.ReadOnly, LibraryPrefs.ReadOnly) = (was, prefsWas);
            foreach (string folder in opened) if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>30 Dec 2026, user: a composition made in Fourier can be taken to the phone.</summary>
    [Fact]
    public void A_composition_offers_its_Fourier_and_always_opens_with_its_samples()
    {
        string composition = Path.Combine(_dir, "Piccolo" + OrganComposition.Extension), plain = Path.Combine(_dir, "a.organ");
        File.WriteAllText(composition, "{}");
        File.WriteAllText(plain, "[Organ]");
        Assert.Null(OrganImportFlow.SoundsOf(plain));
        var sounds = OrganImportFlow.SoundsOf(composition)!;
        Assert.True(sounds.CanMake(CacheKind.FourierFaithful));
        Assert.False(sounds.Has(CacheKind.FourierFaithful));
        Assert.Equal((composition, CacheKind.Samples), (sounds.Resolve(null).Path, sounds.Resolve(null).Kind));
        Assert.Equal(composition, sounds.Resolve(CacheKind.FourierFaithful).Path);
    }

    [Fact]
    public void The_loaded_organ_is_not_removed()
    {
        Assert.NotNull(OrganRemoval.LoadedNotice(@"C:\Organi\Pibrac.organ", @"c:\organi\pibrac.ORGAN", "Pibrac"));
        Assert.Null(OrganRemoval.LoadedNotice(null, @"C:\Organi\Pibrac.organ", "Pibrac"));
        Assert.Null(OrganRemoval.LoadedNotice(@"C:\Organi\Altro.organ", @"C:\Organi\Pibrac.organ", "Pibrac"));
    }

    [Fact]
    public void A_plain_organ_loads_at_once_a_zipped_one_is_imported()
    {
        string plain = Path.Combine(_dir, "a.organ"), zipped = Path.Combine(_dir, "b.organ"), gz = Path.Combine(_dir, "c.organ");
        File.WriteAllText(plain, "[Organ]");
        File.WriteAllBytes(zipped, [(byte)'P', (byte)'K', 3, 4]);
        File.WriteAllBytes(gz, [0x1F, 0x8B, 8, 0]);
        Assert.True(OrganImportFlow.LoadsDirectly([plain]));
        Assert.False(OrganImportFlow.LoadsDirectly([zipped]));
        Assert.False(OrganImportFlow.LoadsDirectly([gz]));
        Assert.False(OrganImportFlow.LoadsDirectly([plain, zipped]));
        Assert.False(OrganImportFlow.LoadsDirectly([Path.Combine(_dir, "set.rar")]));
    }

    [Fact]
    public void Files_chosen_together_can_be_joined_and_separated()
    {
        IReadOnlyList<string> a = ["a.rar"], b = ["b.rar", "b.r00"], c = ["c.organ"], mix = ["m" + OrganComposition.Extension];
        IReadOnlyList<IReadOnlyList<string>> all = [mix, a, b, c];
        Assert.False(OrganImportFlow.CanJoin([a]));
        Assert.False(OrganImportFlow.CanJoin([a, mix]));
        Assert.True(OrganImportFlow.CanJoin([a, b]));
        var joined = OrganImportFlow.Join(all, [b, a]);
        Assert.Equal(3, joined.Count);
        Assert.Equal(["a.rar", "b.rar", "b.r00"], joined[1]);
        Assert.False(OrganImportFlow.CanSplit(b));   // volumes of one archive are one file
        var apart = OrganImportFlow.Split(joined, [joined[1]]);
        Assert.Equal(["m" + OrganComposition.Extension, "a.rar", "b.rar", "c.organ"], apart.Select(g => g.Single()));
        // The compositions last: the organs they need are in by then
        Assert.Equal([a, b, c, mix], OrganImportFlow.InOrder(all));
    }

    [Fact]
    public void The_system_window_offers_both_cases_where_names_have_case()
    {
        Assert.Equal(["*.zip"], SystemFilePicker.PatternsFor(["*.zip"], caseMatters: false));
        Assert.Equal(["*.zip", "*.ZIP"], SystemFilePicker.PatternsFor(["*.zip"], caseMatters: true));
        Assert.Contains("*" + OrganComposition.Extension, OrganImportFlow.Patterns);
    }

    [Fact]
    public void Which_organ_keeps_only_an_organ_as_answer()
    {
        string[] labels = ["Uno", "Due"];
        Assert.Equal(["Uno", "Due", "Annulla"], OrganImportFlow.WhichOrganAnswers(labels));
        Assert.Equal(1, OrganImportFlow.Chosen(1, labels));
        Assert.Null(OrganImportFlow.Chosen(2, labels));   // «Annulla»
        Assert.Null(OrganImportFlow.Chosen(-1, labels));  // Esc
    }

    [Fact]
    public async Task The_bin_asks_first_and_does_nothing_when_cancelled_or_busy()
    {
        string cache = Path.Combine(_dir, "Pibrac" + WholeOrganPack.Extension), organ = Path.Combine(_dir, "Pibrac.organ");
        File.WriteAllBytes(cache, new byte[16]);
        File.WriteAllText(organ, "[Organ]");
        var asked = new List<string>();
        Task<int> No(OrganRemoval.Question q) { asked.Add(q.Title); return Task.FromResult(q.Answers.Length - 1); }
        var prefs = new LibraryPrefs();
        // The organ being played: one notice, nothing else
        Assert.False(await OrganRemoval.RunAsync(cache, "Pibrac", [null, cache], No, prefs, new PlayerSettings()));
        Assert.Single(asked);
        // A cache: its own question, «No» keeps it; a .organ: «Annulla» keeps it on the list
        Assert.False(await OrganRemoval.RunAsync(cache, "Pibrac", [null], No, prefs, new PlayerSettings()));
        Assert.False(await OrganRemoval.RunAsync(organ, "Pibrac", [null], No, prefs, new PlayerSettings()));
        Assert.Equal(3, asked.Count);
        Assert.True(File.Exists(cache) && File.Exists(organ));
        Assert.Empty(prefs.Hidden);
    }
}
