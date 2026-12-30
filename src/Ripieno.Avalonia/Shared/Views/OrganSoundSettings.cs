using System.Globalization;
using System.IO;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Sound;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// Impostazioni organo › «Suono» without drawing, for both programs (WPF SettingsView organ mode, Avalonia
/// OrganSoundPage): the ranges, lists and texts of the sound of one organ, and what a change writes. Every change is heard
/// at once and kept for the organ (<see cref="Changed"/>). Port rule (docs/avalonia-port.md): one source.
/// </summary>
public static class OrganSoundSettings
{
    public const double GainMin = -24, GainMax = 12, BrightnessMin = -12, BrightnessMax = 12, DetuneMax = 10, DetuneStep = 0.5;
    public const double PitchMin = -100, PitchMax = 100, WetMin = -30, WetMax = 6, NoiseMin = -24, NoiseMax = 12, MicMin = -24, MicMax = 12;

    public static string Title(OrganSession session) => L.F("Suono di questo organo: {0}", session.Organ?.Name);
    public static string Hint => L.T("Valgono solo per questo organo, si sentono subito e restano salvate.");
    public static string VolumeText => L.T("Volume");
    public static string VolumeTip => L.T("Lo stesso volume della barra in alto, uno per tutti gli organi (con «Stesso volume per tutti gli organi» spento ogni organo tiene il suo). Per un organo più forte o più piano degli altri: «Livello dell'organo»");
    /// <summary>The organ's own gain (<see cref="OrganAudio.GainDb"/>), on top of the volume: what makes one organ louder or softer than the others when the volume is one for all.</summary>
    public static string GainText => L.T("Livello dell'organo");
    public static string GainTip => L.T("In più o in meno rispetto al volume, di solito a 0");
    public static string BrightnessText => L.T("Brillantezza");
    public static string DetuneText => L.T("Scordatura casuale");
    public static string DetuneTip => L.T("Ogni nota parte un po' stonata, come le canne vere (1 cent è il valore classico)");
    public static string TailText => L.T("Coda del rilascio");
    public static string TemperamentText => L.T("Temperamento");
    public static string TemperamentTip => L.T("«Originale» lascia l'intonazione del set; gli altri spostano ogni nota dei cent del temperamento. Vale per le note nuove.");

    /// <summary>The tip for the organ loaded: with what «Come registrato» does where it is offered, and the pitch the organ then has when it is not 440.</summary>
    public static string TemperamentTipFor(OrganSession session)
    {
        var loaded = session.Loaded;
        if (!Temperaments.RecordedOffered(loaded?.OrganPath, OrganSession.WorkFolder)) return TemperamentTip;
        string tip = TemperamentTip + " " + L.T("«Come registrato» fa suonare ogni canna all'altezza a cui è stata registrata, senza la correzione che l'importazione aggiunge per portarla al temperamento equabile: è l'accordatura vera dell'organo, e il computer lavora meno.");
        if (loaded == null) return tip;
        double recorded = RecordedPitch.Diapason(loaded.Sound.Pipes), tuned = RecordedPitch.TunedDiapason(loaded.Sound.Pipes);
        return Math.Abs(recorded - tuned) < 0.5 ? tip : tip + "\n" + L.F("Questo organo è stato registrato con il La a {0:0} Hz: con «Come registrato» suona a quell'altezza, con gli altri a {1:0} Hz.", recorded, tuned);
    }
    public static string PitchText => L.T("Diapason");
    public static string PitchTip => L.T("Accordatura generale in cent rispetto al set (si assume il set a La = 440 Hz). Le note tenute seguono subito.");
    public static string PresetTip => L.T("Preset calcolati rispetto a La = 440 Hz");
    public static string EnrichmentTitle => L.T("Arricchimento del suono");
    public static string StereoText => L.T("Stereo simulato");
    public static string StereoTip => L.T("Solo per set registrati in mono: canne Do a sinistra, Do# a destra");
    public static string StereoRoomText => L.T("Stereo con la sala");
    public static string StereoRoomTip => L.T("Ogni lato sente le canne come due microfoni in una sala: più vivo e più vicino a una registrazione stereo vera. Spento: solo il bilanciamento sinistra/destra di prima");
    public static string AllStereoText => L.T("Tutto in stereo (anche con le casse surround)");
    public static string AllStereoTip => L.T("Con un impianto surround i microfoni lontani o posteriori di questo organo, veri o simulati, suonano dalle casse dietro. Acceso: tutto dalle due casse davanti, come su un impianto stereo");

    /// <summary>What is playing behind now, or why nothing is; for the organ's sound page.</summary>
    public static string SurroundNow(OrganSession session)
    {
        if (session.Audio.Channels <= 2) return L.T("Surround: la scheda suona in stereo");
        string behind = session.Engine?.Surround.Behind ?? "";
        return behind.Length == 0 ? L.T("Surround: questo organo non ha microfoni posteriori, suona davanti") : L.F("Surround: dietro suona {0}", behind);
    }

    public static string ReleaseExtText => L.T("Allunga i rilasci troncati");
    public static string ReleaseExtTip => L.T("Prolunga le code che il set taglia mentre si sentono ancora");
    public static string LoopSmoothText => L.T("Ammorbidisci i loop che fanno clic");
    public static string LoopSmoothTip => L.T("Dissolve il punto di ritorno dei loop che fanno clic");
    public static string SwellBoxText => L.T("La cassa espressiva chiusa scurisce il suono");
    public static string SwellBoxTip => L.T("Chiudendo la cassa il suono non si abbassa soltanto: perde gli acuti, come in una cassa vera. Spento: solo più piano, come GrandOrgue");
    public static string AutoLevelTip => L.T("La prima volta, alla fine del caricamento, Ripieno suona da sé l'organo pieno senza farlo sentire e lo porta allo stesso volume degli altri organi, alzandolo o abbassandolo (con «Stesso volume per tutti gli organi» spento lo abbassa soltanto, se al volume normale arriverebbe al limitatore). Il pieno resta pieno e un registro solo resta piano, e il volume non cambia mai mentre suoni: una misura nuova vale dal caricamento dopo");
    public static string ReverbText => L.T("Riverbero");
    public static string ReverbTip => L.T("Una chiesa o una sala dietro l'organo; si sente subito");
    public static string WetText => L.T("Quantità di riverbero");
    public static string ReverbFileText => L.T("Carica la tua chiesa…");
    public static string ReverbFileTip => L.T("Qualsiasi file WAV di risposta all'impulso (mono o stereo, qualsiasi frequenza)");
    public static string MicrophonesTip => L.T("Livello di ogni microfono caricato «Vero»: si sente subito.");

    /// <summary>The enrichment levels with their tooltips, in order.</summary>
    public static IReadOnlyList<(EnrichmentLevel Level, string Text, string Tip)> Levels =>
    [
        (EnrichmentLevel.Spento, L.T("Spento"), L.T("Il set suona come è stato registrato")),
        (EnrichmentLevel.Naturale, L.T("Naturale"), L.T("Solo ciò che al set manca, deciso dall'analisi")),
        (EnrichmentLevel.Ricco, L.T("Ricco"), L.T("Tutto acceso, anche dove il set non ne ha bisogno")),
    ];

    /// <summary>The release tail of the organ: first «as the general setting» (tag ""), then the general list.</summary>
    public static IReadOnlyList<GeneralSettings.Choice> Tails => [new(L.T("Come impostazione generale"), ""), .. GeneralSettings.Tails];

    public static string TailTag(OrganAudio audio) => audio.ReleaseTailMs is { } ms ? GeneralSettings.Tag(ms) : "";

    public static int? TailOf(string? tag) => int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out int ms) ? ms : null;

    /// <summary>The diapason presets, in cents from A = 440 Hz; the first one (tag "") is the title of the list.</summary>
    public static IReadOnlyList<GeneralSettings.Choice> PitchPresets =>
    [
        new(L.T("Diapason predefiniti…"), ""),
        new(L.T("La 415 Hz (barocco, -1 semitono)"), "-100"),
        new(L.T("La 435 Hz (diapason normale francese)"), "-20"),
        new(L.T("La 440 Hz (come il set)"), "0"),
        new(L.T("La 443 Hz"), "12"),
        new(L.T("La 445 Hz"), "20"),
        new(L.T("La 465 Hz (Chorton, organi nord-tedeschi)"), "96"),
    ];

    /// <summary>
    /// GrandOrgue's temperaments, grouped; the tag is the name the settings keep. The first ones say the A they give
    /// (28 Dec 2026, user: wanted 440 Hz and found «Originale», «Come registrato» and «Equabile» with no Hz): on an organ
    /// whose import corrected the pipes, «Originale» IS the equal temperament and is called so, as the question at the
    /// import calls it. «Equabile» adds the same nothing as «Originale»: one entry for the two.
    /// </summary>
    public static IReadOnlyList<GeneralSettings.Choice> TemperamentChoices(string? organPath, IReadOnlyList<PipeSound?>? pipes = null)
    {
        bool corrected = Corrected(organPath, pipes);
        string Name(Temperament t) =>
            pipes == null ? L.T(t.Name)
            : t.AsRecorded ? $"{L.T(t.Name)}  ·  {A(RecordedPitch.Diapason(pipes))}"
            : t.IsOriginal ? $"{L.T(corrected ? Temperaments.EqualTemperamentName : t.Name)}  ·  {A(RecordedPitch.TunedDiapason(pipes))}"
            : L.T(t.Name);
        return [.. Temperaments.For(organPath, OrganSession.WorkFolder).Where(t => t.Name != Temperaments.EqualName)
            .Select(t => new GeneralSettings.Choice(t.Group.Length == 0 ? Name(t) : $"{L.T(t.Name)}  ·  {t.Group}", t.Name))];
    }

    private static string A(double hz) => L.F("La {0} Hz", hz.ToString("0", L.Culture));

    /// <summary>The import tuned the pipes of this organ away from how they were recorded: its «Originale» is the equal temperament.</summary>
    private static bool Corrected(string? organPath, IReadOnlyList<PipeSound?>? pipes) =>
        pipes != null && Temperaments.RecordedOffered(organPath, OrganSession.WorkFolder) && RecordedPitch.Level(pipes) != 0;

    /// <summary>What the first entries of the list are, always in sight under it (a tip is not seen on a touch screen).</summary>
    public static string TemperamentNote(OrganSession session)
    {
        var loaded = session.Loaded;
        return Corrected(loaded?.OrganPath, loaded?.Sound.Pipes)
            ? L.T("«Temperamento equabile» è l'accordatura moderna, per suonare con un coro o con altri strumenti. «Come registrato» è l'accordatura vera dell'organo, e il computer lavora meno. Gli altri spostano ogni nota dei cent del temperamento.")
            : L.T("«Originale» è l'accordatura del set. Gli altri spostano ogni nota dei cent del temperamento.");
    }

    public static string TemperamentTag(OrganAudio audio, string? organPath)
    {
        string name = Temperaments.ByName(audio.Temperament, organPath, OrganSession.WorkFolder).Name;
        return name == Temperaments.EqualName ? Temperaments.OriginalName : name;
    }

    /// <summary>The room shown as chosen: the user's file, else the real church the saved choice stands for (an old synthetic one included).</summary>
    public static string ReverbTag(OrganAudio audio) =>
        string.Equals(audio.ReverbRoom, ReverbSettings.FileKind, StringComparison.OrdinalIgnoreCase) ? ReverbSettings.FileKind
        : ImpulseResponseCatalog.Resolve(audio.ReverbRoom) is { } r ? ImpulseResponseCatalog.TagOf(r) : audio.ReverbRoom;

    /// <summary>The bundled real churches and, if chosen, the user's file (the synthetic rooms went, 9 Dec 2026).</summary>
    public static IReadOnlyList<GeneralSettings.Choice> ReverbRooms(OrganAudio audio)
    {
        var rooms = new List<GeneralSettings.Choice>();
        foreach (var r in ImpulseResponseCatalog.Load())
            rooms.Add(new(L.F("{0}, {1:0.#} s", L.T(r.DisplayName), r.Rt60), ImpulseResponseCatalog.TagOf(r)));
        if (!string.IsNullOrWhiteSpace(audio.ReverbIrPath))
            rooms.Add(new(L.F("Il tuo file: {0}", Path.GetFileName(audio.ReverbIrPath)), ReverbSettings.FileKind));
        return rooms;
    }

    /// <summary>A file of the user's church chosen: the reverb uses it at once.</summary>
    public static void UseReverbFile(OrganSession session, OrganAudio audio, string file)
    {
        audio.ReverbIrPath = file;
        audio.ReverbRoom = ReverbSettings.FileKind;
        audio.ReverbOn = true;
        Changed(session);
    }

    /// <summary>
    /// What happened to the room after a change: "preparo la sala…" while it is built, then "" or why it cannot be used.
    /// <paramref name="show"/> is called with each line (on the caller's thread: it awaits).
    /// </summary>
    public static async Task ReportReverb(OrganSession session, Action<string> show)
    {
        var engine = session.Engine;
        if (engine == null) return;
        show(engine.ReverbBuilding ? L.T("preparo la sala…") : "");
        for (int i = 0; i < 100 && engine.ReverbBuilding; i++) await Task.Delay(100);
        show(engine.ReverbError == null ? "" : L.F("Non riesco a usare la sala: {0}", engine.ReverbError));
    }

    /// <summary>The check of the level measured on the full organ, with what was measured.</summary>
    /// <param name="trim">The correction the organ plays at (<see cref="OrganSession.LevelTrimDb"/>).</param>
    public static string AutoLevelText(OrganAudio audio, double trim) => L.T("Livello misurato sull'organo pieno") +
        (audio.MeasuredFullDb == null && audio.MeasuredTrimDb == null ? L.T(" (non ancora misurato)")
        : trim == 0 ? L.T(" (nessuna correzione)")
        : string.Create(L.Culture, $" ({trim:+0.0;-0.0} dB)"));

    /// <summary>One line about the sample set, from the analysis made at load ("" when there is none).</summary>
    public static string DescribeSet(SampleSetAnalysis? a)
    {
        if (a == null) return "";
        string room = a.Acoustics switch
        {
            SetAcoustics.Dry => L.T("ambiente asciutto"),
            SetAcoustics.Medium => L.T("ambiente di riverbero medio"),
            SetAcoustics.Wet => L.T("chiesa riverberante"),
            _ => L.T("ambiente non misurato"),
        };
        if (a.Acoustics != SetAcoustics.Unknown) room += string.Format(L.Culture, " ({0:0.0} s)", a.ReverbSeconds);
        string cut = a.HasTruncatedReleases ? L.F("rilasci troncati nel {0:P0} dei casi", a.TruncatedShare) : L.T("nessun rilascio troncato");
        return L.F("Il set: {0}, {1}, {2}, {3} loop con clic.", a.IsMono ? "mono" : "stereo", room, cut, a.ClickyLoops);
    }

    public static string Db(double db) => string.Create(L.Culture, $"{db:+0;-0;0} dB");
    public static string Cents(double cents) => string.Create(L.Culture, $"{cents:+0;-0;0} cent");

    /// <summary>The name of the diapason row with the A these cents give («Diapason · La 443 Hz»; the set taken at 440 Hz, as <see cref="PitchTip"/> says).</summary>
    public static string PitchTextAt(double cents) => PitchText + " · " + L.F("La {0} Hz", (440.0 * Math.Pow(2, cents / 1200.0)).ToString("0.#", L.Culture));
    public static string Detune(double cents) => string.Create(L.Culture, $"{cents:0.#} cent");
    public static string Percent(double percent) => string.Create(L.Culture, $"{percent:0}%");

    /// <summary>The action noises the organ's set really has, in order, with their name (the blower has its own row).</summary>
    public static IReadOnlyList<(GoNoiseKind Kind, string Text)> Noises(OrganSession session) =>
    [
        .. new[] { (GoNoiseKind.StopAction, L.T("Rumore dei registri")), (GoNoiseKind.KeyAction, L.T("Rumore dei tasti")) }
            .Where(n => session.OrganNoiseKinds.Contains(n.Item1)),
    ];

    public static (bool On, double Db) NoiseOf(OrganAudio audio, GoNoiseKind kind) =>
        kind == GoNoiseKind.StopAction ? (audio.StopNoiseOn, audio.StopNoiseDb) : (audio.KeyNoiseOn, audio.KeyNoiseDb);

    public static void SetNoise(OrganAudio audio, GoNoiseKind kind, bool on, double db)
    {
        if (kind == GoNoiseKind.StopAction) { audio.StopNoiseOn = on; audio.StopNoiseDb = db; }
        else { audio.KeyNoiseOn = on; audio.KeyNoiseDb = db; }
    }

    // ------------------------------------------------------------------ blower (10 Dec 2026: here, no longer in General Settings)

    public static string BlowerText => L.T("Elettroventilatore");
    public static string BlowerTip => L.T("Il rumore del motore che dà aria all'organo. «Originale» è quello registrato nel set, se c'è; i modelli di Ripieno, con lo scatto dell'accensione e la ventola che prende giri, valgono anche al posto dell'originale. Si sente subito.");
    public static string BlowerVolumeText => L.T("Volume elettroventilatore");
    public static string BlowerListen => L.T("▶ Ascolta");
    public static string BlowerStop => L.T("■ Ferma");
    public static string BlowerListenTip => L.T("Fa sentire per 5 secondi il modello scelto, dall'accensione; l'elettroventilatore dell'organo tace intanto");
    public static string BlowerNoAudio => L.T("Audio spento: avvia la scheda audio per ascoltare l'anteprima");

    /// <summary>
    /// The organ's blower choices: none, the recorded one when the set has it, then Ripieno's voices
    /// (<see cref="SyntheticBlower.Voices"/>); the tag is what <see cref="OrganAudio.Blower"/> keeps.
    /// </summary>
    public static IReadOnlyList<GeneralSettings.Choice> BlowerChoices(OrganSession session) =>
    [
        new(L.T("Spento"), OrganBlower.Off),
        .. session.Loaded?.Sound.OwnBlower == true ? [new GeneralSettings.Choice(L.T("Originale, registrato nel set"), OrganBlower.Original)] : Array.Empty<GeneralSettings.Choice>(),
        .. SyntheticBlower.Voices.Select(v => new GeneralSettings.Choice(L.F("{0} di Ripieno", L.T(v.Name)), v.Key)),
    ];

    /// <summary>The microphones loaded for real that some pipe sounds through (a slider each only when more than one).</summary>
    public static IReadOnlyList<string> HeardMicrophones(OrganSession session)
    {
        var sound = session.Loaded?.Sound;
        return sound == null ? [] : sound.Microphones.Where((_, m) => sound.Pipes.Any(p => p != null && p.Microphone == m)).ToList();
    }

    public static string MicrophoneText(string label) => L.F("Microfono {0}", label);

    public static double MicrophoneDb(OrganAudio audio, string label) => Math.Clamp(audio.MicrophoneLevelsDb?.GetValueOrDefault(label) ?? 0, MicMin, MicMax);

    public static void SetMicrophone(OrganAudio audio, string label, double db)
    {
        audio.MicrophoneLevelsDb ??= new Dictionary<string, double>(StringComparer.Ordinal);
        audio.MicrophoneLevelsDb[label] = db;
    }

    /// <summary>A change of the organ's sound: heard at once and kept for the organ.</summary>
    public static void Changed(OrganSession session)
    {
        session.ApplyOrganAudio();
        session.Settings.Save();
    }
}
