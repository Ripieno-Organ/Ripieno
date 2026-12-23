using Ripieno.Player.Engine.Liturgy;

namespace Ripieno.Player.Tests;

/// <summary>The catalogue of sung moments and the celebrations a repertoire starts from (6 Nov 2026).</summary>
public class MassMomentsTests
{
    [Fact]
    public void Every_celebration_uses_only_moments_of_the_catalogue()
    {
        Assert.All(Celebrations.All, c => Assert.All(c.Moments, m => Assert.NotNull(MassMoments.Find(m))));
        Assert.Equal(Celebrations.All.Count, Celebrations.All.Select(c => c.Name).Distinct().Count());
        Assert.All(Celebrations.All, c => Assert.Contains(c.Group, Celebrations.Groups));
    }

    [Theory]
    [InlineData("Avvento")]
    [InlineData("Quaresima")]
    [InlineData("Mercoledì delle Ceneri")]
    public void Penitential_seasons_have_no_gloria(string name) =>
        Assert.DoesNotContain("Gloria", Celebrations.Find(name)!.Moments);

    [Fact]
    public void Lent_sings_the_gospel_acclamation_instead_of_the_alleluia()
    {
        var lent = Celebrations.Find("Quaresima")!.Moments;
        Assert.DoesNotContain("Alleluia", lent);
        Assert.Contains("Acclamazione al Vangelo", lent);
    }

    [Fact]
    public void An_added_moment_goes_to_its_place_in_the_mass()
    {
        var r = Repertoire.New("Domenica");
        MassMoments.Insert(r.Items, "Tuo è il regno");
        MassMoments.Insert(r.Items, "Comunione");
        MassMoments.Insert(r.Items, "Kalenda");
        MassMoments.Insert(r.Items, "Canto alla Madonna di Loreto");   // made up: before the end
        var names = r.Items.Select(i => i.Moment).ToList();
        Assert.Equal("Kalenda", names[0]);
        Assert.Equal(names.IndexOf("Padre nostro") + 1, names.IndexOf("Tuo è il regno"));
        Assert.Equal(2, names.Count(n => n == "Comunione"));
        Assert.Equal(names.LastIndexOf("Comunione") + 1, names.IndexOf("Canto alla Madonna di Loreto"));
        Assert.Equal("Finale", names[^1]);
    }

    [Fact]
    public void Insert_works_on_an_empty_list_and_keeps_the_catalogue_spelling()
    {
        var items = new List<RepertoireItem>();
        MassMoments.Insert(items, "finale");
        MassMoments.Insert(items, "salmo");
        Assert.Equal(["Salmo", "Finale"], items.Select(i => i.Moment));
    }

    [Fact]
    public void Sort_puts_a_list_moved_by_hand_back_in_the_order_of_the_liturgy()
    {
        // the user's «Domenica» of 6 Nov 2026: Salmo had been moved after the Offertorio
        var items = new[] { "Ingresso", "Gloria", "Alleluia", "Offertorio", "Salmo", "Santo", "Comunione", "Padre nostro", "Comunione", "Finale" }
            .Select(m => new RepertoireItem { Moment = m }).ToList();
        var second = items[8];
        Assert.True(MassMoments.Sort(items));
        Assert.Equal(["Ingresso", "Gloria", "Salmo", "Alleluia", "Offertorio", "Santo", "Padre nostro", "Comunione", "Comunione", "Finale"],
            items.Select(i => i.Moment));
        Assert.Same(second, items[8]); // the two Comunioni keep their order
        Assert.False(MassMoments.Sort(items));
    }

    [Fact]
    public void A_sunday_offers_only_its_moments_and_each_once()
    {
        var sunday = Celebrations.Find("Domenica")!;
        var items = Celebrations.NewRepertoire("Domenica", sunday).Items;
        Assert.False(Celebrations.CanAdd(sunday, items, "Kalenda"));               // Christmas night only
        Assert.False(Celebrations.CanAdd(sunday, items, "Imposizione delle ceneri"));
        Assert.False(Celebrations.CanAdd(sunday, items, "Salmo"));                 // already there
        Assert.True(Celebrations.CanAdd(sunday, items, "Credo"));
        Assert.True(Celebrations.CanAdd(sunday, items, "Comunione"));              // may come twice
        Assert.False(Celebrations.CanAdd(Celebrations.Find("Quaresima")!, [], "Gloria"));
        Assert.False(Celebrations.CanAdd(Celebrations.Find("Quaresima")!, [], "Alleluia"));
    }

    [Fact]
    public void Tidy_clears_the_list_the_user_had_built_by_hand()
    {
        // the user's «Domenica» of 6 Nov 2026: three Kalenda, two Salmi, two Ceneri, a wedding moment, Offertorio twice
        var items = new[] { "Kalenda", "Kalenda", "Kalenda", "Lucernario", "Ingresso", "Gloria", "Alleluia", "Offertorio", "Salmo", "Salmo",
                "Imposizione delle ceneri", "Dopo il consenso", "Offertorio", "Santo", "Padre nostro", "Agnello di Dio", "Comunione", "Firma dei registri", "Finale" }
            .Select(m => new RepertoireItem { Moment = m }).ToList();
        items[13].Path = @"C:\Canti\Santo - Bonfitto.mxl";
        var sunday = Celebrations.Of(new Repertoire { Name = "Domenica" });   // made before 6 Nov: no celebration stored
        Assert.True(Celebrations.Tidy(sunday, items));
        Assert.Equal(["Ingresso", "Gloria", "Salmo", "Alleluia", "Offertorio", "Santo", "Padre nostro", "Agnello di Dio", "Comunione", "Finale"],
            items.Select(i => i.Moment));
        Assert.NotNull(items[5].Path);
        Assert.False(Celebrations.Tidy(sunday, items));
    }

    [Fact]
    public void Changing_the_celebration_keeps_the_songs_of_the_moments_it_has()
    {
        var repertoire = Celebrations.NewRepertoire("Domenica", Celebrations.Find("Domenica")!);
        repertoire.Items.First(i => i.Moment == "Gloria").Path = @"C:\Canti\Gloria.mxl";
        repertoire.Items.First(i => i.Moment == "Santo").Path = @"C:\Canti\Santo.mxl";
        var lost = Celebrations.ChangeTo(repertoire, Celebrations.Find("Quaresima")!);
        Assert.Equal(["Gloria"], lost);   // no Gloria in Lent
        Assert.Equal("Quaresima", repertoire.Celebration);
        Assert.Equal(@"C:\Canti\Santo.mxl", repertoire.Items.First(i => i.Moment == "Santo").Path);
        Assert.Contains(repertoire.Items, i => i.Moment == "Acclamazione al Vangelo");
        Assert.DoesNotContain(repertoire.Items, i => i.Moment is "Gloria" or "Alleluia");
    }

    [Theory]
    [InlineData("Santo", false)]
    [InlineData("Gloria", false)]
    [InlineData("Agnello di Dio", false)]
    [InlineData("Salmo", true)]
    [InlineData("Comunione", true)]
    [InlineData("Un momento mio", true)]
    public void Verses_by_default_follow_the_moment(string moment, bool verses) =>
        Assert.Equal(verses, new RepertoireItem { Moment = moment }.HasVerses);

    [Fact]
    public void The_archive_folder_may_use_another_name()
    {
        Assert.Contains("Mariani", MassMoments.FolderNames("Canto mariano"));
        Assert.Equal("Alleluia", MassMoments.FolderNames("Acclamazione al Vangelo").ElementAt(1));
        Assert.Equal(["Pippo"], MassMoments.FolderNames("Pippo"));
    }
}
