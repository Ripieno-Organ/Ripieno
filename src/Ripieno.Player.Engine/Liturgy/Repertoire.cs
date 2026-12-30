namespace Ripieno.Player.Engine.Liturgy;

/// <summary>One song of the Mass: its moment, the MIDI file and how many verses the choir sings.</summary>
public sealed class RepertoireItem
{
    public string Moment { get; set; } = "";
    public string? Path { get; set; }
    public int Verses { get; set; } = 3;

    /// <summary>Organ reduction of a band arrangement: null = decided from the file (OrganReduction.LooksLikeArrangement).</summary>
    public bool? Reduce { get; set; }

    /// <summary>Playing speed of this song (1 = as written, 0.5..1.5): the organist sets it once, it is kept with the song.</summary>
    public double Speed { get; set; } = 1;

    /// <summary>Whether the choir sings verses: null = by moment (Santo and Alleluia are sung once).</summary>
    public bool? Strophic { get; set; }

    /// <summary>By default from the moment (MassMoments: Santo, Gloria, Agnello di Dio... once); a made-up moment has verses.</summary>
    public bool HasVerses => Strophic ?? MassMoments.Find(Moment)?.Strophic ?? true;

    /// <summary>The stanzas (1-based) the choir leaves out this time (5 Nov 2026): chosen on the stand reading their words.</summary>
    public List<int> SkipStanzas { get; set; } = new();

    /// <summary>
    /// The stanza sung in each round, for <paramref name="written"/> stanzas with words: the ones not skipped, then the skipped
    /// ones (what «Ancora una strofa» brings), then any beyond them (a hymn repeated on the same notes), <paramref name="rounds"/> in all.
    /// </summary>
    public IReadOnlyList<int> StanzaOrder(int written, int rounds) => StanzaOrder(written, rounds, SkipStanzas);

    public static IReadOnlyList<int> StanzaOrder(int written, int rounds, IReadOnlyCollection<int> skip)
    {
        var order = Enumerable.Range(1, written).Where(k => !skip.Contains(k)).ToList();
        order.AddRange(Enumerable.Range(1, written).Where(k => !order.Contains(k)));
        for (int k = written + 1; order.Count < rounds; k++) order.Add(k);
        return order;
    }

    /// <summary>How many of <paramref name="written"/> stanzas are sung (at least one).</summary>
    public int ChosenStanzas(int written) => Math.Max(1, Enumerable.Range(1, written).Count(k => !SkipStanzas.Contains(k)));

    /// <summary>How many times the file is played: the verses stepper, or once for a song without verses.</summary>
    public int EffectiveVerses => HasVerses ? Verses : 1;

    /// <summary>
    /// The registration the organist chose for this song, per organ (key = the organ file's path): the drawn stops as
    /// "manual|stop". An organ without an entry gets the plain automatic registration (HymnRegistration).
    /// </summary>
    public Dictionary<string, string[]> Registrations { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string[]? RegistrationFor(string organKey) => Registrations.TryGetValue(organKey, out var r) ? r : null;

    /// <summary>
    /// How many times the piece is played in the celebration (11 Nov 2026, user: the Alleluia is sung before and after the
    /// verse read by the priest, sometimes again after the Gospel): null = by moment (Alleluia and its Lenten acclamation 2, else 1).
    /// </summary>
    public int? Repeats { get; set; }

    public int EffectiveRepeats => Math.Clamp(Repeats ?? DefaultRepeats(Moment), 1, MaxRepeats);

    public const int MaxRepeats = 4;

    public static int DefaultRepeats(string moment) =>
        moment.Equals("Alleluia", StringComparison.OrdinalIgnoreCase) || moment.Equals("Acclamazione al Vangelo", StringComparison.OrdinalIgnoreCase) ? 2 : 1;

    /// <summary>Times the piece was played on <see cref="PlayedOn"/> (11 Nov 2026: a piece played is ticked and not started again).</summary>
    public int Played { get; set; }

    /// <summary>The day of <see cref="Played"/>: another day starts from nothing, so the same list serves next Sunday.</summary>
    public DateTime? PlayedOn { get; set; }

    /// <summary>Times played today.</summary>
    public int PlayedToday(DateTime today) => PlayedOn?.Date == today.Date ? Played : 0;

    /// <summary>Played as many times as wanted today: ticked, not started again until the tick is taken off.</summary>
    public bool Done(DateTime today) => PlayedToday(today) >= EffectiveRepeats;

    /// <summary>One more time played today.</summary>
    public void MarkPlayed(DateTime today)
    {
        Played = PlayedToday(today) + 1;
        PlayedOn = today.Date;
    }

    /// <summary>The tick taken off (or put on by hand): not played, or played every time.</summary>
    public void SetDone(bool done, DateTime today)
    {
        Played = done ? EffectiveRepeats : 0;
        PlayedOn = done ? today.Date : null;
    }

    /// <summary>The file name without extension, empty when no file is chosen.</summary>
    public string Title => string.IsNullOrEmpty(Path) ? "" : System.IO.Path.GetFileNameWithoutExtension(Ripieno.Core.Io.OrganPath.FileName(Path));
}

/// <summary>
/// The songs of one Sunday (or one kind of celebration) in the order of the Mass. New repertoires start from the
/// usual moments; the organist fills the ones the choir sings and leaves the others empty.
/// </summary>
public sealed class Repertoire
{
    public string Name { get; set; } = "Domenica";

    /// <summary>The kind of celebration it started from (Celebrations), null for the repertoires made before 6 Nov 2026.</summary>
    public string? Celebration { get; set; }

    public List<RepertoireItem> Items { get; set; } = new();

    /// <summary>The moments of an ordinary Sunday in their order.</summary>
    public static IReadOnlyList<string> Moments => Celebrations.All[0].Moments;

    public static Repertoire New(string name) => Celebrations.NewRepertoire(name, Celebrations.All[0]);
}
