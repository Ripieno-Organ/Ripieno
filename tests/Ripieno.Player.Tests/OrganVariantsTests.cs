using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.Player.Tests;

/// <summary>
/// The caches of one organ as one organ (23 Nov 2026, user: «nella home ci sia solo 1 organo»): samples, Fourier fedele
/// and Fourier ridotto grouped, the card, the variant a load opens and its fall-back, the ticks of the import.
/// </summary>
public sealed class OrganVariantsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ripieno-variants-" + Guid.NewGuid().ToString("N"));

    public OrganVariantsTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private string P(string name) => Path.Combine(_dir, name + ".ripienoCache");

    [Fact]
    public void A_variant_knows_its_kind_and_its_base()
    {
        Assert.Equal(CacheKind.FourierFaithful, OrganVariants.KindOf(P("Pibrac (Fourier fedele)")));
        Assert.Equal(CacheKind.FourierReduced, OrganVariants.KindOf(P("Pibrac (Fourier ridotto)")));
        Assert.Equal(CacheKind.Samples, OrganVariants.KindOf(P("Pibrac")));
        Assert.Equal(P("Pibrac"), OrganVariants.BaseOf(P("Pibrac (Fourier ridotto)")));
        Assert.Equal(P("Pibrac (Fourier fedele)"), OrganVariants.PathOf(P("Pibrac (Fourier ridotto)"), CacheKind.FourierFaithful));
        Assert.Equal("Pibrac", OrganVariants.NameOf("Pibrac (Fourier fedele)"));
        // A plain .organ is a group of its own: no Fourier name made up for it
        string organ = Path.Combine(_dir, "Pibrac.organ");
        Assert.Equal(organ, OrganVariants.PathOf(organ, CacheKind.FourierFaithful));
    }

    [Fact]
    public void Samples_and_two_Fourier_caches_are_one_card_the_samples_one()
    {
        string[] files = [P("Pibrac (Fourier fedele)"), P("Pibrac"), P("Pibrac (Fourier ridotto)"), P("Litomysl"), Path.Combine(_dir, "Altro.organ")];
        Assert.Equal([P("Pibrac"), P("Litomysl"), Path.Combine(_dir, "Altro.organ")], OrganVariants.Cards(files));
    }

    [Fact]
    public void Fourier_only_is_one_card_the_first_Fourier_there_is()
    {
        Assert.Equal([P("Pibrac (Fourier fedele)")], OrganVariants.Cards([P("Pibrac (Fourier ridotto)"), P("Pibrac (Fourier fedele)")]));
        Assert.Equal([P("Pibrac (Fourier ridotto)")], OrganVariants.Cards([P("Pibrac (Fourier ridotto)")]));
    }

    [Fact]
    public void The_load_opens_the_chosen_variant_or_falls_back_to_the_first_there_is()
    {
        var there = new HashSet<string>([P("Org"), P("Org (Fourier fedele)")], StringComparer.OrdinalIgnoreCase);
        var v = OrganVariants.Of(P("Org (Fourier fedele)"), there.Contains);
        Assert.Equal(CacheKind.Samples, v.Default);
        Assert.Equal((P("Org (Fourier fedele)"), (CacheKind?)CacheKind.FourierFaithful, false), v.Resolve(CacheKind.FourierFaithful));
        // Nothing chosen: samples first, no fall-back said
        Assert.Equal((P("Org"), (CacheKind?)CacheKind.Samples, false), v.Resolve(null));
        // Chosen but gone (or no longer offered): back to the default, and said
        Assert.Equal((P("Org"), (CacheKind?)CacheKind.Samples, true), v.Resolve(CacheKind.FourierReduced));
        Assert.True(v.CanMake(CacheKind.FourierFaithful));    // already there: made new
        Assert.False(v.CanMake(CacheKind.Samples));

        // Without the samples cache no Fourier can be made, and the default is the Fourier one
        var fourierOnly = OrganVariants.Of(P("Org"), new HashSet<string>([P("Org (Fourier fedele)")]).Contains);
        Assert.Equal(CacheKind.FourierFaithful, fourierOnly.Default);
        Assert.False(fourierOnly.CanMake(CacheKind.FourierFaithful));
        Assert.Equal(P("Org (Fourier fedele)"), fourierOnly.Card);
    }

    [Fact]
    public void Every_variant_on_disk_is_listed_for_the_bin()
    {
        foreach (string name in new[] { "Org", "Org (Fourier fedele)", "Org (Fourier ridotto)", "Altro" }) File.WriteAllText(P(name), "x");
        Assert.Equal([P("Org"), P("Org (Fourier fedele)"), P("Org (Fourier ridotto)")], OrganVariants.Of(P("Org (Fourier fedele)")).Existing);
        File.Delete(P("Org"));
        Assert.Equal([P("Org (Fourier fedele)"), P("Org (Fourier ridotto)")], OrganVariants.Of(P("Org")).Existing);
    }

    [Fact]
    public void An_old_reduced_cache_is_never_loaded_nor_made_but_the_bin_still_sees_it()
    {
        // 2 Dec 2026: one Fourier only, «ridotto» no longer offered
        foreach (string name in new[] { "Org", "Org (Fourier ridotto)" }) File.WriteAllText(P(name), "x");
        var v = OrganVariants.Of(P("Org"));
        Assert.Equal((P("Org"), CacheKind.Samples, true), v.Resolve(CacheKind.FourierReduced));
        Assert.False(v.CanMake(CacheKind.FourierReduced));
        Assert.True(v.CanMake(CacheKind.FourierFaithful));
        Assert.Equal([P("Org"), P("Org (Fourier ridotto)")], v.Existing);
        Assert.Equal([CacheKind.FourierFaithful], OrganVariants.FourierKinds);
    }
}
