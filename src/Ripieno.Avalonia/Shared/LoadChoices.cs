using System.Globalization;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Services;

namespace Ripieno.Player;

/// <summary>
/// The loading choices of one organ and everything their page says about them, without drawing: the quality ladder, the
/// options it lights, the memory each takes against the RAM free. One source for every front end (WPF LoadOptionsPanel,
/// Avalonia LoadOptionsPage): a page shows this and writes the touches back.
/// </summary>
public sealed class LoadChoices
{
    private const double Gb = 1073741824.0;

    public enum Tone { Plain, Good, Danger }

    public MicrophonePlan Plan { get; }
    public IReadOnlyList<QualityStep> Steps { get; }

    /// <summary>RAM the samples can have, less what the loader always leaves to the PC; and the RAM of the PC.</summary>
    public long FreeBytes { get; }
    public long TotalBytes { get; }

    public bool Stereo { get; set; }

    /// <summary>24 bit; never on for a set that has only 16 (<see cref="CanDeep"/>).</summary>
    public bool Deep { get => _deep; set => _deep = value && CanDeep; }
    private bool _deep;

    /// <summary>
    /// The set has more than 16 bits to give (QualityLadder.IsDeep, the one owner). On a 16-bit set the «24 bit» tile is
    /// off and not a choice (14 Dec 2026, user: «se fai solo 16 bit la card rimane 16 bit non attivabile»): lit, it
    /// changed nothing of what is loaded.
    /// </summary>
    public bool CanDeep { get; }

    public bool Far { get; set; }

    /// <summary>
    /// The microphones this organ was not recorded with, which <see cref="Far"/> invents (InventedMicrophones, the one
    /// owner of which and how); empty = it has them all and the page shows no tile.
    /// </summary>
    public IReadOnlyList<string> Inventable { get; }

    /// <summary>«Qualità del suono»: the cache of the organ a load opens (null = the first there is, samples first).</summary>
    public Engine.Loading.Import.CacheKind? Sound { get; set; }

    /// <summary>Never on where the PC cannot do it (<see cref="DemandSamples.Possible"/>).</summary>
    public bool OnDemand { get => _onDemand; set => _onDemand = value && DemandSamples.Possible; }
    private bool _onDemand;

    /// <summary>Tails compressed up front as the last rung chosen says (Opus rate, 0 = lossless); null = only if the memory runs out.</summary>
    public int? Kbps { get; private set; }

    private readonly Dictionary<string, bool> _real = new(StringComparer.Ordinal);

    /// <param name="plan">The organ's files measured (MicrophoneSelection.Measure); its labels are empty for a set recorded with one microphone.</param>
    /// <param name="load">The choices to start from.</param>
    /// <param name="freeBytes">RAM the samples can have: free now, plus what the organ loaded now gives back.</param>
    public LoadChoices(MicrophonePlan plan, OrganLoad load, long freeBytes)
    {
        Plan = plan;
        // Less the RAM the loader always leaves to the PC: «ci sta» must mean the loading does not stop half way
        // (13 Nov 2026, Litomysl 7.5 GB «ci sta» with 8.1 free, stopped at 6.5 by the 1.6 GB reserve)
        FreeBytes = Math.Max(0, freeBytes - SampleCompression.DefaultReserve);
        TotalBytes = SystemMemory.TotalBytes();
        Steps = QualityLadder.Steps(plan, FreeBytes);
        Kbps = load.SampleCompression == CompressionMode.On ? load.CompressionKbps : null;
        var saved = plan.Complete(load.Microphones);
        foreach (string label in plan.Labels) _real[label] = saved[label] == MicMode.Real;
        Far = load.FarMicrophone;
        Inventable = Ripieno.Player.Engine.Sound.InventedMicrophones.NamesFor(plan.Labels);
        Stereo = !load.LoadStereoAsMono;
        CanDeep = QualityLadder.IsDeep(plan);
        Deep = load.FullResolution;
        OnDemand = load.OnDemand;
        Sound = load.Sound;
        KeepMainReal();
        // An organ never set up starts from the highest rung that fits; so does one saved with no real microphone, which
        // cannot load (14 Nov 2026: the Skinner opened with every microphone simulated and the page in red)
        if (!load.Chosen || !Valid) ApplyRecommended();
    }

    /// <summary>
    /// The main microphone is always real and not a choice (14 Nov 2026, user: «il microfono standard deve essere sempre
    /// acceso, ma neanche opzionale»): the simulated ones are made from it, with none the organ is mute.
    /// </summary>
    private void KeepMainReal()
    {
        if (Plan.Labels.Count > 0) _real[Plan.Labels[0]] = true;
    }

    public static bool IsMain(int microphone) => microphone == 0;

    public bool IsReal(string label) => _real[label];

    public void SetReal(string label, bool real)
    {
        _real[label] = real;
        KeepMainReal();
    }

    /// <summary>What the page says now; valid only when <see cref="Valid"/>.</summary>
    public OrganLoad Result => new()
    {
        SampleBits = Deep ? 24 : 16,
        LoadStereoAsMono = !Stereo,
        SampleCompression = Kbps != null ? CompressionMode.On : CompressionMode.Auto,
        CompressionKbps = Kbps ?? 0,
        WholeOrganCache = true,
        FarMicrophone = Far,
        OnDemand = OnDemand,
        Sound = Sound,
        Microphones = _real.Count == 0 ? null : _real.ToDictionary(m => m.Key, m => m.Value ? MicMode.Real : MicMode.Simulated, StringComparer.Ordinal),
    };

    /// <summary>False only when a set with several microphones has none loaded for real.</summary>
    public bool Valid => _real.Count == 0 || _real.Values.Any(real => real);

    /// <summary>A rung chosen: the options become what it says.</summary>
    public void Apply(QualityStep step) => Apply(Of(step));

    private void Apply(Choice choice)
    {
        Stereo = !choice.Mono;
        Deep = choice.Deep;
        Kbps = choice.Kbps;
        foreach (var (label, mode) in choice.Mics)
            if (_real.ContainsKey(label)) _real[label] = mode == MicMode.Real;
        KeepMainReal();
    }

    /// <summary>What the options can be set to: a rung of the ladder, the page as it is now, or a step of <see cref="Cuts"/>.</summary>
    private readonly record struct Choice(IReadOnlyDictionary<string, MicMode> Mics, bool Deep, bool Mono, int? Kbps)
    {
        public LoadCost Cost => LoadCost.From(Deep, Mono, new SampleCompression(Kbps != null ? CompressionMode.On : CompressionMode.Off, Kbps ?? 0));
    }

    private static Choice Of(QualityStep step) => new(step.Microphones, step.FullResolution, step.Mono, step.CompressKbps);

    /// <summary>The page as it is set now.</summary>
    private Choice Now()
    {
        var result = Result;
        return new(Mics(result), result.FullResolution, result.LoadStereoAsMono, Kbps);
    }

    /// <summary>Everything the set has: every microphone real, its full bits, stereo, the tails untouched.</summary>
    private Choice Everything() =>
        new(Plan.Labels.ToDictionary(l => l, _ => MicMode.Real, StringComparer.Ordinal), CanDeep, false, null);

    private static IReadOnlyDictionary<string, MicMode> Mics(OrganLoad result) => result.Microphones ?? new Dictionary<string, MicMode>();

    /// <summary>
    /// Memory a rung takes as the page would load it: whole, or with «Su richiesta» only the starts of the pipes
    /// (14 Nov 2026: with «Su richiesta» lit, «Massima» still said «non ci sta» at 29 GB while it needs a few).
    /// </summary>
    private long RungBytes(QualityStep step, bool onDemand) =>
        Plan.Bytes(step.Microphones, step.Cost, onDemand);

    /// <summary>
    /// With «Su richiesta», the samples played whole come on top of the starts while the organ plays: counted as much again
    /// as the starts (never more than the whole organ). 13 Dec 2026, Buckeburg with its 4 microphones real at 24 bit: starts
    /// 4.41 GB, then 4.75 GB more played in the Passacaglia with a full registration; the page had said it fit and the PC
    /// (16 GB) paged, the audio stopping for 100-400 ms. Loaded whole it is the load itself.
    /// </summary>
    public const double PlayedShare = 1.0;

    /// <summary>Memory a choice needs while the organ plays: what «ci sta», the lit rung and the advice are judged by.</summary>
    private long PlayingBytes(IReadOnlyDictionary<string, MicMode> mics, LoadCost cost, bool onDemand)
    {
        if (!onDemand) return Plan.Estimate(mics, cost);
        // On demand nothing is compressed: the whole organ that caps the count is the raw one (14 Dec 2026: a rung with
        // Opus tails was capped by its compressed size, less than it can take)
        // The tables of the pipes played live (a Fourier variant) are there from the load and do not grow
        long live = Plan.LiveBytes(mics);
        long whole = Plan.Estimate(mics, cost with { TailFactor = 1, CompressKbps = null }) - live;
        return live + Math.Min(whole, (long)((Plan.Bytes(mics, cost, onDemand: true) - live) * (1 + PlayedShare)));
    }

    private long PlayingBytes(QualityStep step, bool onDemand) => PlayingBytes(step.Microphones, step.Cost, onDemand);

    private long PlayingBytes(Choice choice) => PlayingBytes(choice.Mics, choice.Cost, OnDemand);

    private bool FitsComfortably(long playing) => playing <= FreeBytes * QualityLadder.Comfortable;

    /// <summary>
    /// Share of the free RAM a choice may need and still load. With «Su richiesta» the comfortable one: the memory grows
    /// while playing, and Buckeburg at 93 % of it (counted ×2) paged, 13 Dec 2026. Loaded whole the memory does not grow
    /// while playing: up to «al limite» (13 Dec 2026, user, Litomysl whole at 76 % refused: «caricando tutto in memoria
    /// non aumenta mentre suoni»).
    /// </summary>
    private double LoadableShare => OnDemand ? QualityLadder.Comfortable : 0.95;

    /// <summary>
    /// What the advice and the check before a load judge by. Never a block: 13 Dec 2026, user: «lo dici che c'è il rischio
    /// ma fammelo sempre caricare» (the page had refused loads that could be loaded); the load button is always on.
    /// </summary>
    private bool Loadable(long playing) => playing <= FreeBytes * LoadableShare;

    /// <summary>«suonando circa X GB» with «Su richiesta», «in memoria circa X GB» loaded whole.</summary>
    private string NeedWords(long bytes) =>
        OnDemand ? L.F("suonando servono circa {0:0.0} GB", bytes / Gb) : L.F("in memoria servono circa {0:0.0} GB", bytes / Gb);

    /// <summary>
    /// What to give up from <paramref name="start"/> when it does not fit, every other choice kept, in the user's order
    /// (13 Dec 2026): first the real microphones but the main one («consigliare di caricare con 1 solo microfono e lasciare
    /// che vengano simulati»), then 24 bit, then stereo («se ancora la ram non basta metti anche a 16 bit o anche lo stereo
    /// come ultimo»); loaded whole, the ladder's stereo rungs with compressed tails come before mono; last, the lowest rung.
    /// The ONE order: the first load, «Consigliato per questo PC» and the advice in red all follow it (14 Dec 2026, user's
    /// ok: before, the first load went down the ladder, 16 bit before the microphones, and the advice said otherwise).
    /// </summary>
    private IEnumerable<Choice> Cuts(Choice start)
    {
        var main = MainOnly();
        yield return start with { Mics = main };
        yield return start with { Mics = main, Deep = false };
        if (!start.Mono && !OnDemand)
            for (int i = Steps.Count - 1; i > 0; i--)
                if (Steps[i] is { Mono: false, CompressKbps: not null } step && step.Microphones.Values.Count(m => m == MicMode.Real) <= 1)
                    yield return Of(step);
        yield return start with { Mics = main, Deep = false, Mono = true };
        yield return Of(Steps[0]);
    }

    /// <summary>
    /// The first of <paramref name="choices"/> that fits comfortably while playing; when none does, the first that still
    /// loads without the warning (loaded whole, up to «al limite»); else the last one, the smallest.
    /// </summary>
    private Choice Pick(IEnumerable<Choice> choices)
    {
        var all = choices.ToList();
        foreach (var choice in all) if (FitsComfortably(PlayingBytes(choice))) return choice;
        foreach (var choice in all) if (Loadable(PlayingBytes(choice))) return choice;
        return all[^1];
    }

    /// <summary>
    /// The most of the set that fits this PC: everything, else what <see cref="Cuts"/> gives up. 5 Dec 2026, user: «con
    /// predefinita i 24 bit ci stanno sempre, ma se devi ripiega a 16 solo se poca memoria».
    /// </summary>
    private Choice Recommended() => Pick([Everything(), .. Cuts(Everything())]);

    /// <summary>What to change of the page as it is now, when it does not fit.</summary>
    private Choice Advised() => Pick(Cuts(Now()));

    /// <summary>
    /// Memory the samples take as the page is set now: the number the text under «Cosa carica», the RAM bar and the lit
    /// rung all say (6 Dec 2026: «Ottima» said 0.7 GB, its 16 bit, while 24 bit lit by hand made the text say 1.0).
    /// </summary>
    public long CurrentBytes()
    {
        var result = Result;
        return Plan.Bytes(Mics(result), result.Cost, result.OnDemand);
    }

    /// <summary><see cref="PlayingBytes(IReadOnlyDictionary{string, MicMode}, LoadCost, bool)"/> as the page is set now.</summary>
    private long CurrentPlayingBytes()
    {
        var result = Result;
        return PlayingBytes(Mics(result), result.Cost, result.OnDemand);
    }

    /// <summary>
    /// When the choice does not fit while playing, what to give up (<see cref="Advised"/>): said in words. Empty when the
    /// choice fits.
    /// </summary>
    private string Advice()
    {
        if (Loadable(CurrentPlayingBytes())) return "";
        var advised = Advised();
        long playing = PlayingBytes(advised);
        // Even the smallest choice does not fit: nothing to advise, only the RAM to free
        if (!Loadable(playing)) return "\n" + NothingFits;
        return "\n" + L.T("Puoi caricarlo lo stesso, ma l'audio rischia scatti.") + " "
            + L.F("Consigliato: {0} ({1}).", Words(advised), NeedWords(playing));
    }

    private static string NothingFits =>
        L.T("Su questo PC non ci sta nemmeno la qualità più bassa: puoi caricarlo lo stesso, ma per un audio senza scatti chiudi altri programmi.");

    /// <summary>What <paramref name="choice"/> changes of the page as it is now, in words.</summary>
    private string Words(Choice choice)
    {
        var words = new List<string>();
        if (Plan.Labels.Count > 1 && choice.Mics.Values.Count(m => m == MicMode.Real) < _real.Values.Count(real => real))
            words.Add(L.T("un solo microfono vero, gli altri simulati da lui senza memoria"));
        if (!choice.Deep && Deep) words.Add(L.T("16 bit invece di 24"));
        if (choice.Mono && Stereo) words.Add(L.T("mono invece di stereo"));
        if (choice.Kbps is int kbps && choice.Kbps != Kbps)
            words.Add(kbps == 0 ? L.T("code compresse senza perdita") : L.F("code compresse Opus {0} kbps", kbps));
        return string.Join(", ", words);
    }

    /// <summary>
    /// Saved choices that do not fit while playing (<see cref="FitsWhilePlaying"/>): the advice is lit at once, and the
    /// notice says why and what changed. Nothing is kept until the page's buttons (13 Dec 2026, user: «meglio andare nelle
    /// impostazioni e poi avvisare, magari togliendo direttamente i microfoni»).
    /// </summary>
    public string ApplyAdvice()
    {
        long playing = CurrentPlayingBytes();
        // The RAM free is measured again between the check and the page: choices that fit now are left alone, no notice
        // (14 Dec 2026: the microphones were taken off all the same, with «servono 8,2 GB, più di … 9,0 GB»)
        if (Loadable(playing)) return "";
        var advised = Advised();
        long then = PlayingBytes(advised);
        // Said before the options change: the words compare the advice with the choice as it was (14 Dec 2026: the notice
        // said only «un solo microfono vero» while 16 bit and mono had been lit too)
        string words = Words(advised);
        Apply(advised);
        string chosen = Loadable(then)
            ? L.F("Ho già scelto: {0}. Le altre scelte restano come prima; {1}.", words, NeedWords(then))
                + "\n\n" + L.T("Tocca il pulsante in basso per caricarlo così, oppure cambia le scelte.")
            : NothingFits;
        return L.F(OnDemand
                    ? "Con le scelte salvate, mentre suoni, servirebbero circa {0:0.0} GB, più di quanto questo PC tiene libero comodamente "
                      + "(circa {1:0.0} GB): il computer userebbe il disco come memoria e l'audio andrebbe a scatti, con blocchi e note che suonano male."
                    : "Con le scelte salvate l'organo intero in memoria prenderebbe circa {0:0.0} GB, più di quanto questo PC può dargli "
                      + "(circa {1:0.0} GB): il computer userebbe il disco come memoria e l'audio andrebbe a scatti, con blocchi e note che suonano male.",
                playing / Gb, FreeBytes * LoadableShare / Gb)
            + "\n\n" + chosen;
    }

    /// <summary>«Consigliato per questo PC», and an organ never set up: the options become <see cref="Recommended"/>.</summary>
    public void ApplyRecommended() => Apply(Recommended());

    /// <summary>
    /// The memory the samples of <paramref name="organ"/> take with the saved choices <paramref name="load"/>: the number
    /// the settings page promised, which the loading page repeats and the audio log checks against the load. Counted is
    /// false when the cache does not hold every file and the number is a guess. Tables is the part of Bytes taken by the
    /// tables of the pipes played live (a Fourier variant), which the loader does not count among its samples.
    /// Reads the organ's files: off the UI thread.
    /// </summary>
    public static (long Bytes, long Tables, bool Counted) Promised(string organ, OrganLoad load)
    {
        // The loading page asks with the card's path (a cache, a composition): counted on the .organ it opens as (6 Dec 2026:
        // a cache threw, a composition was read as an empty .organ, and the «Cache» row said 0)
        organ = OrganSession.OrganFileOf(organ);
        var plan = MicrophoneSelection.Measure(organ, OrganLoader.ReadOdf(organ));
        var choices = new LoadChoices(plan, load, 0);
        return (choices.CurrentBytes(), plan.LiveBytes(Mics(choices.Result)), plan.Files != null);
    }

    /// <summary>
    /// Whether the saved choices <paramref name="load"/> of <paramref name="organ"/> fit comfortably while playing, judged as
    /// the page judges them. 13 Dec 2026: an organ already set up loads from its card without the page, and Buckeburg with
    /// every microphone at 24 bit loaded with no word of the RAM. Reads the organ's files: off the UI thread.
    /// </summary>
    public static bool FitsWhilePlaying(string organ, OrganLoad load, long freeBytes)
    {
        organ = OrganSession.OrganFileOf(organ);
        var plan = MicrophoneSelection.Measure(organ, OrganLoader.ReadOdf(organ));
        var choices = new LoadChoices(plan, load, freeBytes);
        return !choices.Valid || choices.Loadable(choices.CurrentPlayingBytes());
    }

    /// <summary>What each rung says under its name: the memory, a note, and whether it fits. The lit rung says <see cref="CurrentBytes"/>.</summary>
    public IReadOnlyList<(string Size, string Note, bool Fits)> Sizes()
    {
        // The square that is the recommended choice; none when the ladder has no such rung (one microphone at 24 bit)
        var best = Recommended();
        int recommended = QualityLadder.Matching(Steps, best.Mics, best.Deep, best.Mono, best.Kbps);
        bool onDemand = OnDemand;
        int lit = Valid ? Rung().Level : -1;
        long current = lit >= 0 ? CurrentBytes() : 0, currentPlaying = lit >= 0 ? CurrentPlayingBytes() : 0;
        return Steps.Select((step, i) =>
        {
            // The size said is the load; whether it fits is judged while playing (PlayedShare)
            long bytes = i == lit ? current : RungBytes(step, onDemand);
            long playing = i == lit ? currentPlaying : PlayingBytes(step, onDemand);
            bool fits = FitsComfortably(playing), edge = !fits && playing <= FreeBytes * 0.95;
            string note = i == recommended && (fits || edge) ? L.T("consigliata") : fits ? (onDemand ? L.T("su richiesta") : "") : edge ? L.T("al limite") : L.T("non ci sta");
            return ($"{bytes / Gb:0.0} GB", note, fits || edge);
        }).ToList();
    }

    /// <summary>The memory a real microphone adds with these settings; null for a simulated one.</summary>
    public string? MicrophoneSize(string label)
    {
        if (!_real[label]) return null;
        var result = Result;
        // Counted as the squares count (the load, with «Su richiesta» the starts). 13 Dec 2026: it was measured against a
        // choice with no real microphone, which loads everything, and the tiles said «-12,0 GB», «-13,9 GB».
        // The main one: what it takes alone; another: what it adds to the choice as it is now
        long bytes = IsMain(Plan.Labels.ToList().IndexOf(label))
            ? Plan.Bytes(MainOnly(), result.Cost, result.OnDemand)
            : Plan.Bytes(Mics(result), result.Cost, result.OnDemand)
              - Plan.Bytes(new Dictionary<string, MicMode>(Mics(result), StringComparer.Ordinal) { [label] = MicMode.Simulated }, result.Cost, result.OnDemand);
        return (Math.Max(0, bytes) / Gb).ToString("0.0", CultureInfo.CurrentCulture) + " GB";
    }

    /// <summary>Only the main microphone real, the others simulated from it.</summary>
    private Dictionary<string, MicMode> MainOnly() =>
        Plan.Labels.Select((l, i) => (l, IsMain(i) ? MicMode.Real : MicMode.Simulated)).ToDictionary(x => x.l, x => x.Item2, StringComparer.Ordinal);

    /// <summary>
    /// The rung lit (-1 = none) and what is loaded, in words. Options set by hand may be no rung: then the closest one,
    /// <c>ByHand</c> (14 Nov 2026: before, a hand-made choice switched every square off).
    /// </summary>
    public (int Level, bool ByHand, string Detail) Rung()
    {
        var result = Result;
        int? kbps = result.SampleCompression == CompressionMode.On ? result.CompressionKbps : null;
        int matching = QualityLadder.Matching(Steps, result.Microphones, result.FullResolution, result.LoadStereoAsMono, kbps);
        if (matching >= 0) return (matching, false, $"{L.T(Steps[matching].Name)}: {Steps[matching].Detail}");
        if (!Valid) return (-1, false, L.T("Nessun microfono vero acceso."));
        int nearest = QualityLadder.Nearest(Steps, Plan, Plan.Estimate(Mics(result), result.Cost));
        return (nearest, true, L.F("Scelta a mano, vicina a «{0}»: {1}", L.T(Steps[nearest].Name),
            QualityLadder.Describe(Plan, result.Microphones, result.FullResolution, result.LoadStereoAsMono, kbps)));
    }

    /// <summary>
    /// The verdict under the options, and the RAM bar: the whole RAM, what the others hold, what the organ takes, and
    /// where the bar is full.
    /// </summary>
    public (string Text, Tone Tone, long Others, long Organ, long Limit) Estimate()
    {
        long others = TotalBytes - FreeBytes, limit = (long)(FreeBytes * 0.95);
        if (!Valid) return (L.T("Serve almeno un microfono vero: i simulati vengono ricreati da quello."), Tone.Danger, others, 0, FreeBytes);
        var result = Result;
        var cost = result.Cost;
        long need = Plan.Estimate(Mics(result), cost);
        if (result.OnDemand)
        {
            // Road B (10 Nov 2026): only the start of every pipe is loaded; the rest uses the RAM that is free while playing
            long start = CurrentBytes(), playing = CurrentPlayingBytes();
            string text = L.F("Su richiesta: al caricamento solo il primo mezzo secondo di ogni canna, circa {0:0.0} GB. Il resto (circa {1:0.0} GB "
                + "caricato tutto) arriva dalla cache quando suona e riempie la RAM libera (circa {2:0.0} GB), i tasti centrali per primi.",
                start / Gb, need / Gb, FreeBytes / Gb);
            if (Loadable(playing))
                return (text + " " + L.F("Suonando servono circa {0:0.0} GB: ci sta.", playing / Gb) + "\n" + OnDemandRisk, Tone.Good, others, start, limit);
            return (text + "\n" + OnDemandRisk + "\n" + L.F("Suonando servono circa {0:0.0} GB: troppi per questo PC, il computer userebbe il disco come memoria e l'audio "
                + "andrebbe a scatti.", playing / Gb) + Advice(), Tone.Danger, others, start, limit);
        }
        string head = L.F("Memoria per i campioni: circa {0:0.0} GB. RAM libera per l'organo: circa {1:0.0} GB (su {2:0.0} GB del PC).", need / Gb, FreeBytes / Gb, TotalBytes / Gb);
        string verdict = need <= FreeBytes * QualityLadder.Comfortable ? L.T("Ci sta: caricamento alla velocità del disco.")
            : need <= FreeBytes * 0.95 ? L.T("Al limite: il caricamento può rallentare e l'audio può avere scatti se apri altri programmi.")
            : L.T("Non ci sta: il computer userebbe il disco come memoria, il caricamento diventerebbe lentissimo e l'audio andrebbe a scatti.");
        return (head + "\n" + verdict + Advice(), need <= FreeBytes * 0.95 ? Tone.Good : Tone.Danger, others, need, limit);
    }

    /// <summary>What the page says about the organ's cache, and the cache file (null when there is none). Reads the disk: off the UI thread.</summary>
    public static (string Text, string? Package) CacheNote(string organPath)
    {
        var (bytes, package) = OrganSession.CacheBytes(organPath);
        // Opened from a cache (a library card is the cache itself): nothing to make again, the cache is the organ
        bool fromPackage = organPath.EndsWith(WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase) || WholeOrganPack.PackageNextTo(organPath) != null;
        string text = fromPackage ? (package == null ? L.T("Organo aperto da una cache che ora non si trova.") : L.T("Organo aperto dalla sua cache: i suoni si leggono da lì."))
            : package == null
            ? L.T("Nessuna cache: si fa al prossimo caricamento.") + (bytes > 0 ? L.F(" Misure: {0:0.00} GB.", bytes / Gb) : "")
            : L.F("Cache pronta, {0:0.00} GB con le misure.", bytes / Gb);
        return (text, package);
    }

    // ---- the words of the page, the same in every front end

    public static string QualityTitle => L.T("Qualità");
    public static string LoadsTitle => L.T("Cosa carica");
    public static string OptionsTitle => L.T("Opzioni");
    public static string OptionsHint => L.T("Si accendono con la qualità scelta; toccane una per accenderla o spegnerla.");
    public static string SuggestTitle => L.T("Consigliato per questo PC");
    public static string SuggestWhy => L.T("Sceglie la qualità più alta che sta comodamente nella RAM libera di questo PC, lasciando spazio al sistema e agli altri programmi.");
    public static string CacheWait => L.T("Calcolo lo spazio occupato…");

    /// <summary>The title of the notice of <see cref="ApplyAdvice"/>.</summary>
    public static string TooMuchTitle => L.T("Memoria insufficiente");

    /// <summary>The line under «Qualità»: how to read the ladder for this organ.</summary>
    public static string QualityHint(MicrophonePlan plan) => L.T("Tocca un quadrato: più a destra, più fedele e più memoria. ")
        + (plan.Labels.Count > 0
            ? L.F("Questo organo è registrato con {0} microfoni: quelli non caricati sono simulati, salendo diventano veri, dal più vicino.", plan.Labels.Count)
            : L.T("Questo organo è registrato con un solo microfono."));

    public static string MicrophoneTitle(MicrophonePlan plan, int microphone) =>
        L.F("Microfono {0}", Ripieno.Player.Engine.Model.PerspectiveFinder.ItalianName(plan.Labels[microphone], microphone, plan.Labels.Count));
    public static string MicrophoneOn => L.T("vero: caricato dai suoi campioni");
    public static string MicrophoneOff => L.T("simulato: ricreato dai microfoni veri, nessuna memoria");
    public static string MainMicrophoneWhy => L.T("sempre vero: è il microfono principale, gli altri si ricreano da lui");

    public static string OnDemandTitle => L.T("Campioni caricati su richiesta");
    public static string OnDemandOn => L.T("Carica subito e parte con poca memoria: di ogni canna resta in memoria solo l'inizio, il resto si legge mentre suoni e la memoria sale.");

    /// <summary>
    /// What «Su richiesta» risks, said under the choices whenever it is lit (14 Dec 2026, user: «quando la attivi
    /// l'occupazione cala ma ti avvisa che comunque mentre attivi i registri carica quelli e l'occupazione ram sale e
    /// potresti avere dei problemi audio se la ram non è sufficiente e se l'ssd non riesce a caricare i campioni in tempo»).
    /// </summary>
    public static string OnDemandRisk => L.T("Attenzione: con «Su richiesta» la memoria parte bassa ma sale mentre tiri i registri e suoni, perché i loro campioni "
        + "vengono letti in quel momento. Se la RAM non basta, o se il disco non riesce a leggerli in tempo, l'audio può avere scatti e note in ritardo o tagliate.");

    public static string DeepBlockedWhy => L.T("questo set è registrato a 16 bit");
    public static string DeepBlockedLong => L.T("I campioni di questo organo sono a 16 bit: caricarli a 24 bit non cambierebbe né il suono né la memoria.");
    public static string OnDemandOff => L.T("tutto l'organo in RAM");
    public static string StereoTitle => L.T("Stereo");
    public static string StereoOn => L.T("immagine stereo, come registrato");
    public static string StereoOff => L.T("mono: metà memoria, senza immagine stereo");
    public static string DeepTitle => "24 bit";
    public static string DeepOn => L.T("qualità piena del set");
    public static string DeepOff => L.T("16 bit: un terzo di memoria in meno, differenza quasi inudibile");
    public static string FarTitle => L.T("Microfoni simulati");
    public string FarOn => L.F("{0}: il set non li ha, ricreati dai microfoni veri, nessuna memoria", string.Join(", ", Inventable));
    public static string FarOff => L.T("solo i microfoni registrati");
    /// <summary>What the loading page says after their names.</summary>
    public static string FarLoaded => L.T("ricreati dai microfoni veri, nessuna memoria");

    public static string OnDemandBlockedLong => L.F("«Campioni caricati su richiesta» decodifica i campioni mentre l'organo suona, nelle pause dell'audio: con meno di {0} core logici il suono si interromperebbe. Questo PC ne ha {1}: l'organo viene caricato tutto in RAM.", DemandSamples.MinCores, Environment.ProcessorCount);

    public static string OnDemandBlockedWhy => L.F("non su questo PC: servono almeno {0} core, ne ha {1}", DemandSamples.MinCores, Environment.ProcessorCount);
}
