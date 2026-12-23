namespace Ripieno.Player.Engine.Loading.Import;

/// <summary>
/// The caches of one organ as ONE organ (23 Nov 2026, user: «nella home ci sia solo 1 organo e nelle impostazioni di
/// caricamento puoi scegliere la qualità: wav originale, fourier fedele e fourier ridotto»). The three caches stay three
/// files side by side - «Nome.ripienoCache» (samples), «Nome (Fourier fedele).ripienoCache», «Nome (Fourier
/// ridotto).ripienoCache» - and this is the one place that knows they belong together: the home page shows one card per
/// group, the bin deletes the whole group, the load opens the variant chosen in the organ's loading settings.
/// <para>
/// The group's key (<see cref="Base"/>) is the path of the samples cache, whether it exists or not; a path that is not a
/// cache (a plain .organ) is a group of its own.
/// </para>
/// </summary>
public sealed record OrganVariants(string Base, string? Samples, string? Faithful, string? Reduced)
{
    /// <summary>Every variant a group may hold on the disk, samples first (the bin deletes them all).</summary>
    public static readonly CacheKind[] Kinds = [CacheKind.Samples, CacheKind.FourierFaithful, CacheKind.FourierReduced];

    /// <summary>
    /// The variants offered, made and loaded: the samples and ONE Fourier (2 Dec 2026, user: «togli la possibilità di
    /// fare il fourier ridotto, lascia solo quello fedele e non chiamarlo fedele ma solo Fourier»). A «ridotto» cache
    /// made earlier still belongs to its group, so the bin takes it away, but it is never loaded again.
    /// </summary>
    public static readonly CacheKind[] Offered = [CacheKind.Samples, CacheKind.FourierFaithful];

    /// <summary>The Fourier variant «Crea…» makes from the samples cache; the one already there is made new.</summary>
    public static readonly CacheKind[] FourierKinds = [CacheKind.FourierFaithful];

    /// <summary>The variant a path is: by the suffix of its name (« (Fourier fedele)»...), samples otherwise.</summary>
    public static CacheKind KindOf(string path)
    {
        if (!IsCache(path)) return CacheKind.Samples;
        string stem = Path.GetFileNameWithoutExtension(path);
        foreach (var kind in Kinds)
            if (kind != CacheKind.Samples && stem.EndsWith(FourierCache.NameSuffix(kind), StringComparison.OrdinalIgnoreCase)) return kind;
        return CacheKind.Samples;
    }

    /// <summary>The key of the group: the path of its samples cache (a plain .organ is its own key).</summary>
    public static string BaseOf(string path)
    {
        var kind = KindOf(path);
        if (kind == CacheKind.Samples) return path;
        string stem = Path.GetFileNameWithoutExtension(path);
        return Path.Combine(Path.GetDirectoryName(path) ?? "", stem[..^FourierCache.NameSuffix(kind).Length] + Path.GetExtension(path));
    }

    /// <summary>Where the variant <paramref name="kind"/> of the organ <paramref name="path"/> (any of its variants) lives.</summary>
    public static string PathOf(string path, CacheKind kind)
    {
        string b = BaseOf(path);
        if (kind == CacheKind.Samples || !IsCache(b)) return b;
        return Path.Combine(Path.GetDirectoryName(b) ?? "", Path.GetFileNameWithoutExtension(b) + FourierCache.NameSuffix(kind) + Path.GetExtension(b));
    }

    /// <summary>The name of the organ without the variant's suffix («Pibrac (Fourier fedele)» -> «Pibrac»).</summary>
    public static string NameOf(string name)
    {
        foreach (var kind in Kinds)
            if (kind != CacheKind.Samples && name.EndsWith(FourierCache.NameSuffix(kind), StringComparison.OrdinalIgnoreCase))
                return name[..^FourierCache.NameSuffix(kind).Length];
        return name;
    }

    /// <summary>The variants of <paramref name="path"/>'s organ that are on the disk now.</summary>
    public static OrganVariants Of(string path) => Of(path, File.Exists);

    /// <summary>The same, with <paramref name="exists"/> saying which files there are (a listing already made, or the tests).</summary>
    public static OrganVariants Of(string path, Func<string, bool> exists)
    {
        string b = BaseOf(path);
        string? Have(CacheKind kind) => PathOf(b, kind) is var p && exists(p) ? p : null;
        return new OrganVariants(b, Have(CacheKind.Samples), IsCache(b) ? Have(CacheKind.FourierFaithful) : null, IsCache(b) ? Have(CacheKind.FourierReduced) : null);
    }

    /// <summary>
    /// The home page's cards out of a listing of organ files: one per group, in the order the groups are first met; the
    /// card is the samples cache when there is one, else the first Fourier variant there is.
    /// </summary>
    public static List<string> Cards(IEnumerable<string> files)
    {
        var all = files.ToList();
        var there = new HashSet<string>(all, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cards = new List<string>();
        foreach (string file in all)
            if (seen.Add(BaseOf(file)) && Of(file, there.Contains).Card is { } card) cards.Add(card);
        return cards;
    }

    public string? PathFor(CacheKind kind) => kind switch
    {
        CacheKind.Samples => Samples,
        CacheKind.FourierFaithful => Faithful,
        _ => Reduced,
    };

    public bool Has(CacheKind kind) => PathFor(kind) != null;

    /// <summary>Every variant on the disk, samples first.</summary>
    public IReadOnlyList<string> Existing => Kinds.Select(PathFor).OfType<string>().ToList();

    /// <summary>
    /// The file the home page shows for the organ: the samples cache, else the first Fourier one; null = none left. An
    /// old «ridotto» alone still makes a card, so the bin can take it away.
    /// </summary>
    public string? Card => Existing.FirstOrDefault();

    /// <summary>The variant an organ never set up opens with: the first offered there is, samples preferred.</summary>
    public CacheKind? Default => Offered.Cast<CacheKind?>().FirstOrDefault(k => Has(k!.Value));

    /// <summary>
    /// What a load opens: the variant <paramref name="wanted"/> when it is offered and there, else the default one, with
    /// <c>FellBack</c> true when a wanted variant was missing (the caller writes it in the log).
    /// </summary>
    public (string? Path, CacheKind? Kind, bool FellBack) Resolve(CacheKind? wanted)
    {
        if (wanted is { } w && Offered.Contains(w) && PathFor(w) is { } path) return (path, w, false);
        var fallback = Default;
        return (fallback is { } f ? PathFor(f) : null, fallback, wanted != null);
    }

    /// <summary>
    /// The Fourier variant can be made only from the samples cache, which must be there; the one already there is made
    /// new. The import makes only the samples cache (2 Dec 2026): the Fourier one is made later, from here.
    /// </summary>
    public bool CanMake(CacheKind kind) => FourierKinds.Contains(kind) && Samples != null;

    private static bool IsCache(string path) => path.EndsWith(WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase);
}
