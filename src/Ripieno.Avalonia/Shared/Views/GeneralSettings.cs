using System.Globalization;
using System.IO;
using Ripieno.Player.Engine.Midi;
using Ripieno.Player.Engine.Sound;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// The general «Impostazioni» (Audio, MIDI, Cartelle, Registrazione e altro) without drawing, for both programs (WPF
/// SettingsView, Avalonia SettingsPage): what each list offers, what the status lines say, and what a choice changes and
/// saves. Port rule (docs/avalonia-port.md): one source, the pages only lay it out.
/// </summary>
public static class GeneralSettings
{
    /// <summary>An entry of a list: what is shown and what is kept (<paramref name="Tag"/>, as the settings write it).</summary>
    /// <param name="Off">Shown grey and not choosable (ASIO with no ASIO driver on the PC).</param>
    public sealed record Choice(string Text, string Tag, bool Off = false);

    private static Choice C(string text, object tag) => new(L.T(text), Convert.ToString(tag, CultureInfo.InvariantCulture)!);

    // ------------------------------------------------------------------ audio

    /// <summary>
    /// Windows: WASAPI, and ASIO choosable only when an ASIO driver is installed (9 Dec 2026, the user: grey «ASIO (non
    /// presente)» otherwise; read from the registry, <see cref="AudioOutput.DeviceNames"/>). Linux/macOS: the system's own audio.
    /// </summary>
    public static IReadOnlyList<Choice> Drivers => OperatingSystem.IsWindows()
        ?
        [
            C("WASAPI condiviso (sicuro)", AudioDriver.WasapiShared),
            C("WASAPI esclusivo (bassa latenza, consigliato)", AudioDriver.WasapiExclusive),
            AudioOutput.DeviceNames(AudioDriver.Asio).Count > 0
                ? C("ASIO (scheda audio professionale)", AudioDriver.Asio)
                : C("ASIO (non presente)", AudioDriver.Asio) with { Off = true },
        ]
        :
        [
            C(OperatingSystem.IsMacOS() ? "Audio di sistema (Core Audio)" : "Audio di sistema (ALSA, JACK, PulseAudio/PipeWire)", AudioDriver.WasapiShared),
        ];

    public static string ExclusiveAloneHint => L.T("Con WASAPI esclusivo la scheda audio è solo di Ripieno: browser, video e suoni di Windows restano muti finché Ripieno è aperto.");

    // The organ's samples set the quality (mostly 44.1/48 kHz, converted to the card's rate): 96 kHz only for 96 kHz sets or cards fixed at 96 kHz
    public static IReadOnlyList<Choice> Rates => [C("Automatica: quella della scheda audio (consigliata)", 0), C("44100 Hz", 44100), C("48000 Hz", 48000), C("96000 Hz (solo per organi registrati a 96 kHz o schede fisse a 96 kHz)", 96000)];

    public static IReadOnlyList<Choice> Buffers =>
        [C("64 campioni (ritardo minimo, molto carico)", 64), C("128 campioni (ritardo basso)", 128), C("256 campioni (equilibrato)", 256), C("512 campioni (consigliato, sicuro)", 512), C("1024 campioni (il più sicuro, ritardo avvertibile)", 1024)];

    /// <summary>The surround modes the card in use can open (<see cref="SurroundRouting.Offered"/>).</summary>
    public static IReadOnlyList<Choice> Surrounds(OrganSession session) => SurroundRouting.Offered(session.Audio.CardChannels).Select(m => m switch
    {
        SurroundMode.Stereo => C("Tutto in stereo", m),
        SurroundMode.Quad => C("4.0: due casse dietro", m),
        SurroundMode.Surround51 => C("5.1", m),
        SurroundMode.Surround71 => C("7.1", m),
        _ => C("Automatico: come le casse impostate nel sistema", m),
    }).ToList();

    public static string SurroundLabel => L.T("Casse (surround)");
    public static string SurroundTip => L.T("Con più di due casse, i microfoni lontani o posteriori degli organi che li hanno (anche quelli simulati) suonano dalle casse dietro, da soli. In automatico Ripieno segue Windows: se lì le casse sono impostate su «Stereo», o l'amplificatore è collegato in ottico (S/PDIF, che porta solo due canali), Ripieno vede uno stereo. Con ASIO, Linux e macOS non si può sapere quante casse ci sono: sceglilo qui. Si vedono solo le scelte che la scheda può aprire.");

    public static SurroundMode SurroundOf(string? tag) => Enum.TryParse<SurroundMode>(tag, out var m) ? m : SurroundMode.Auto;

    public static IReadOnlyList<Choice> Polyphonies => [C("1024 (computer lenti)", 1024), C("2048 (base)", 2048), C("4096 (consigliata)", 4096), C("8192 (massima, organi grandi)", 8192)];

    public static IReadOnlyList<Choice> MixThreads =>
        [C("Automatico: quanti ne servono (consigliato)", 0), C("1 core (come le versioni precedenti)", 1), C("2 core", 2), C("4 core", 4), C("8 core", 8)];

    public static IReadOnlyList<Choice> Qualities =>
    [
        // short like the other boxes' choices (a longer text widens the drop-down past the box): the detail is in QualityTip
        C("Automatica (consigliata)", QualityMode.Automatic),
        C("Massime prestazioni (computer lenti)", QualityMode.Performance),
        C("Massima qualità (CPU più che doppia)", QualityMode.Maximum),
    ];

    /// <summary>The release tails of the whole program (the organ settings add «Come impostazione generale» in front).</summary>
    public static IReadOnlyList<Choice> Tails =>
    [
        C("Intera (come registrata, consigliata)", 0), C("3 secondi", 3000), C("2 secondi", 2000), C("1,5 secondi", 1500),
        C("1 secondo", 1000), C("mezzo secondo", 500), C("un quarto di secondo (sala secca)", 250),
    ];

    public static string DriverLabel => L.T("Driver");
    public static string DeviceLabel => L.T("Dispositivo");
    public static string RateLabel => L.T("Frequenza di campionamento");
    public static string BufferLabel => L.T("Buffer (più piccolo = meno ritardo, più carico)");
    public static string PolyphonyLabel => L.T("Polifonia massima (voci)");
    public static string MixThreadsLabel => L.T("Core per il mix (molti registri e accordi pieni)");
    public static string QualityLabel => L.T("Qualità audio");   // not «Qualità del suono»: that is the organ's WAV/Fourier choice (OrganImportFlow.SoundTitle)
    public static string QualityTip => L.T("In automatico, finché il computer ce la fa si usa il filtro fine; sotto carico si torna prima al filtro normale (la differenza è solo nell'ultima ottava acuta) e si tolgono solo le code che non si sentono più. Solo se il computer resta davvero in ritardo si sfumano le code dei rilasci più vecchie, poi si accorciano i rilasci e infine si usa un'interpolazione più leggera; dopo qualche secondo tranquillo la qualità torna piena. Le note tenute e quelle appena suonate non vengono mai tolte. «Massime prestazioni» usa rilasci brevi e interpolazione leggera da subito, per i computer lenti. Si applica subito.") + " " + L.T("«Massime prestazioni» tiene anche ferma l'altezza del vento (il volume respira ancora): ogni canna costa molto meno.") + " " + L.T("«Massima qualità» è come «Automatica», ma finché il computer ha margine ogni canna è calcolata con un filtro ancora più fine (64 punti): alle misure il suono falso scende da 75-93 a 109-131 dB sotto la nota, una differenza che quasi nessuno sente. Usa da due a tre volte e mezzo il processore; sotto carico torna da sola al filtro di «Automatica», quindi non crepita di più.");
    public static string PerOrganNote => L.T("Microfoni, 16/24 bit, mono, compressione e cache si scelgono organo per organo: dalla pagina iniziale con «Impostazioni di caricamento».");
    public static string AlignText => L.T("Allinea la fase delle release all'attacco (niente buchi o click al rilascio del tasto)");
    public static string SameLevelText => L.T("Stesso volume per tutti gli organi (ognuno misurato sul suo organo pieno, alzato o abbassato)");
    public static string WindLanesText => L.T("Corsie del vento: molto meno processore con il vento vivo (in prova)");
    public static string WindLanesTip => L.T("Le canne dello stesso somiere che suonano alla loro altezza vengono sommate, e il vento le intona tutte insieme una volta sola invece che una per una: lo stesso suono con molto meno processore, soprattutto con il temperamento «Come registrato». Tutto l'organo suona 0,7 millisecondi dopo. Vale dalle note suonate da lì in poi.");
    public static string BakingText => L.T("Accordatura messa nei campioni al caricamento (in prova, insieme alle corsie del vento)");
    public static string BakingTip => L.T("Le canne che l'organo o il temperamento reintonano hanno i campioni già alla loro altezza, fatti una volta con il filtro più fine: mentre suonano non vanno più filtrate una per una. Rende con le corsie del vento accese. Con l'organo tutto in memoria ogni caricamento dura di più: i campioni si fanno mentre l'organo viene letto. Con «Su richiesta» non si fa: l'organo suona com'è. La memoria occupata resta la stessa e sul disco non si scrive niente. Vale dal prossimo caricamento dell'organo.");
    public static string SameLevelTip => L.T("Spento: come prima, un organo viene solo abbassato quando il suo pieno arriverebbe al limitatore, e gli organi registrati piano restano piano. Si applica subito.");

    // The guided first setup (SettingsPage with «guided»): one line in the bar for each step
    public static string GuideAskTitle => L.T("Configurazione iniziale");
    public static string GuideAskText => L.T("Vuoi configurare adesso le impostazioni generali (scheda audio, tastiere MIDI, cartelle degli organi)? Puoi farlo anche più tardi da «Impostazioni».");
    public static string GuideAskNow => L.T("Configura adesso");
    public static string GuideAskLater => L.T("Più tardi");
    public static string GuideSkip => L.T("Salta la configurazione");
    public static string GuideNext => L.T("Avanti ›");
    public static string GuideDone => L.T("Fine");
    public static string GuideAudio => L.T("Scheda audio: scegli il dispositivo, premi «Applica e riavvia l'audio», poi «Prova audio»");
    public static string GuideMidi => L.T("Tastiere: spunta gli ingressi MIDI, poi tocca ogni tastiera disegnata e premi un suo tasto");
    public static string GuideFolders => L.T("Cartelle: dove tieni gli organi e dove Ripieno prepara i suoni");
    public static string GuideMore => L.T("Registrazione e altro");

    /// <summary>«Configurazione iniziale · 1 di 3 · …»; a tab out of the steps shows only what it is.</summary>
    public static string GuideStep(int at, int steps, string what) =>
        at < 0 ? L.F("Configurazione iniziale · {0}", what) : L.F("Configurazione iniziale · {0} di {1} · {2}", at + 1, steps, what);

    public static string TailLabel => L.T("Coda del rilascio (accorcia il riverbero registrato nei campioni)");
    public static string ApplyAudioText => L.T("Applica e riavvia l'audio");
    public static string TestAudioText => L.T("Prova audio (inizio della Toccata di Bach)");
    public static string TestAudioTip => L.T("Suona poche note sull'organo caricato (senza organo, su un Ripieno di prova), per sentire se l'audio funziona");

    /// <summary>The tag of an entry, or <paramref name="fallback"/>; and the index of a tag in a list (0 when missing).</summary>
    public static int IntOf(string? tag, int fallback) => int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

    public static int IndexOf(IReadOnlyList<Choice> list, string? tag) => Math.Max(0, list.ToList().FindIndex(c => c.Tag == tag));

    public static string Tag(object value) => Convert.ToString(value, CultureInfo.InvariantCulture)!;

    public static AudioDriver DriverOf(string? tag) => Enum.TryParse<AudioDriver>(tag, out var d) ? d : AudioDriver.WasapiShared;

    public static QualityMode QualityOf(string? tag) => tag switch
    {
        nameof(QualityMode.Performance) => QualityMode.Performance,
        nameof(QualityMode.Maximum) => QualityMode.Maximum,
        _ => QualityMode.Automatic,
    };

    private static bool IsAsio(AudioDriver driver) => driver == AudioDriver.Asio && OperatingSystem.IsWindows();

    /// <summary>
    /// The devices of a driver: first the default one (shown, not kept), then a hint when ASIO has none, then the names.
    /// Names only, no driver opened: probing ASIO while the card plays froze the sound.
    /// </summary>
    public static List<string> Devices(AudioDriver driver)
    {
        var items = new List<string> { IsAsio(driver) ? L.T("(primo driver ASIO)") : OperatingSystem.IsWindows() ? L.T("(dispositivo predefinito di Windows)") : L.T("(dispositivo predefinito del sistema)") };
        var names = AudioOutput.DeviceNames(driver);
        if (IsAsio(driver) && names.Count == 0)
            items.Add(L.T("Nessun driver ASIO: usa quello della tua scheda, oppure installa FlexASIO o ASIO4ALL (gratuiti)"));
        items.AddRange(names);
        return items;
    }

    /// <summary>Where the saved device stands in <see cref="Devices"/> (0 = the default).</summary>
    public static int DeviceIndex(IReadOnlyList<string> devices, string? saved) => saved == null ? 0 : Math.Max(0, PortAudioOut.IndexOf(devices, saved));

    /// <summary>The card in use, or its error, and the notice of the session.</summary>
    public static string AudioStatus(OrganSession session) =>
        (session.AudioError != null ? L.F("Errore: {0}", session.AudioError) : session.Audio.Description)
        + (session.AudioNotice != null ? " · " + session.AudioNotice : "");

    /// <summary>What «Applica e riavvia l'audio» keeps; the device index 0 = the default of the driver.</summary>
    public sealed record AudioChoice(AudioDriver Driver, string? Device, int SampleRate, int BufferFrames, int MaxPolyphony, int MixThreads,
        QualityMode Quality, bool ReleaseAlignment, int ReleaseTailMs, SurroundMode Surround = SurroundMode.Auto);

    /// <summary>The choices as the settings hold them now.</summary>
    public static AudioChoice AudioNow(PlayerSettings s) =>
        new(s.Driver, s.AudioDevice, s.SampleRate, s.BufferFrames, s.MaxPolyphony, s.MixThreads, s.Quality, s.ReleaseAlignment, s.ReleaseTailMs, s.Surround);

    /// <summary>Saves the audio choices and opens the card again with them; gives the new status line.</summary>
    public static string ApplyAudio(OrganSession session, AudioChoice choice)
    {
        var s = session.Settings;
        s.Driver = choice.Driver;
        s.AudioDevice = choice.Device;
        s.SampleRate = choice.SampleRate;
        s.BufferFrames = choice.BufferFrames;
        s.MaxPolyphony = choice.MaxPolyphony;
        s.MixThreads = choice.MixThreads;
        s.Quality = choice.Quality;
        s.ReleaseAlignment = choice.ReleaseAlignment;
        s.ReleaseTailMs = choice.ReleaseTailMs;
        s.Surround = choice.Surround;
        s.Save();
        session.StartAudio();
        return AudioStatus(session);
    }

    /// <summary>The quality mode needs no restart: the running engine takes it at its next block.</summary>
    /// <summary>The same loudness for every organ, or the older way (<see cref="PlayerSettings.SameLevelForAll"/>): applied at once.</summary>
    public static void SetSameLevel(OrganSession session, bool on)
    {
        session.Settings.SameLevelForAll = on;
        session.Settings.Save();
        session.ApplyLevelRule();
    }

    /// <summary>The wind lanes (<see cref="PlayerSettings.WindLanes"/>): kept, and given to the engine that is playing.</summary>
    public static void SetWindLanes(OrganSession session, bool on)
    {
        session.Settings.WindLanes = on;
        session.Settings.Save();
        if (session.Engine is { } engine) engine.WindLanes = on;
    }

    /// <summary>The baking of the tuning (<see cref="PlayerSettings.Baking"/>): kept; the next load of an organ follows it.</summary>
    public static void SetBaking(OrganSession session, bool on)
    {
        session.Settings.Baking = on;
        session.Settings.Save();
    }

    public static void SetQuality(OrganSession session, QualityMode quality)
    {
        session.Settings.Quality = quality;
        session.Settings.Save();
        if (session.Engine is { } engine) engine.Quality = quality;
    }

    /// <summary>The level meter and the live line under it, read ten times a second while the page is on screen.</summary>
    public sealed class LevelMeter
    {
        private float _peak;

        /// <summary>The bar (0..1), the line, and whether «Prova audio» can be pressed.</summary>
        public (double Fraction, string Text, bool CanTest) Read(OrganSession session, bool testing)
        {
            var engine = session.Engine;
            if (engine == null)
                return (0, session.AudioError != null ? L.F("Audio spento: {0}", session.AudioError) : L.T("Audio spento"), false);
            // Peak of the last block, with a slow fall so a short note is still visible
            float peak = engine.Peak;
            _peak = peak > _peak ? peak : _peak * 0.85f;
            double db = _peak > 0.00001f ? 20 * Math.Log10(_peak) : -100;
            string text = L.F("Livello {0} · voci {1} · carico {2:0}%", db > -99 ? string.Create(L.Culture, $"{db:0.0} dB") : L.T("silenzio"), engine.ActiveVoices, engine.Load * 100);
            return (Math.Clamp((db + 60) / 60, 0, 1), text, !testing);
        }
    }

    public static string Testing => L.T("Suono…");

    // Opening of Bach's Toccata in D minor BWV 565 (public domain), in octaves as written: the quick mordent A-G-A and the A
    // held under its fermata, a breath, then G F E D running down, C# leaning on the D held under the second fermata
    // (9 Dec 2026, the user: the even rhythm of before did not sound right). MIDI note of the upper voice, milliseconds;
    // note 0 = a rest. The lower voice sounds an octave under.
    private static readonly (int Note, int Ms)[] Toccata =
    [
        (81, 75), (79, 75), (81, 1500), (0, 350),
        (79, 95), (77, 95), (76, 95), (74, 95), (73, 650), (74, 2300),
    ];

    /// <summary>
    /// Plays the opening on the first manual (not the pedal) of the loaded organ and tells whether sound came out; null when
    /// there is no organ or no engine to play it.
    /// </summary>
    public static async Task<string?> TestAudio(OrganSession session)
    {
        var engine = session.Engine;
        if (engine == null) return null;
        Action<int, bool> key;
        if (session.Organ is { } organ)
        {
            var manual = organ.Manuals.Count > 1 && organ.Odf.HasPedals ? organ.Manuals[1] : organ.Manuals.FirstOrDefault();
            if (manual == null) return null;
            key = (note, down) => session.Do(o => manual.SetMidiNoteState(note, down ? 90 : 0));
        }
        else
        {
            // No organ loaded: the stand-in Principale plays it (9 Dec 2026)
            await session.UseStandInWhenNoOrgan();
            key = (note, down) => { if (StandInOrgan.PipeOf(note) is >= 0 and var pipe) { if (down) engine.PipeOn(pipe); else engine.PipeOff(pipe); } };
        }
        float highest = 0;
        try
        {
            // Times kept on a clock, not summed waits (Windows rounds a short wait up to ~15 ms: the mordent dragged)
            var clock = System.Diagnostics.Stopwatch.StartNew();
            long due = 0;
            foreach (var (note, ms) in Toccata)
            {
                if (note > 0) { key(note, true); key(note - 12, true); }
                due += ms;
                while (clock.ElapsedMilliseconds < due)
                {
                    await Task.Delay(1);
                    highest = Math.Max(highest, engine.Peak);
                }
                if (note > 0) { key(note, false); key(note - 12, false); }
            }
            await Task.Delay(400);
            highest = Math.Max(highest, engine.Peak);
        }
        finally
        {
            foreach (var (note, _) in Toccata) if (note > 0) { key(note, false); key(note - 12, false); }
        }
        // Three different verdicts: the card is stopped (the engine is not even asked), the engine is silent (stops, volume),
        // the engine sounds but the device may not emit it (muted endpoint, wrong output)
        return session.AudioError != null
            ? L.F("La scheda audio è ferma ({0}): premi «Applica e riavvia l'audio» o scegli un altro dispositivo.", session.AudioError)
            : highest > 0.0005f
                ? L.T("L'organo ha prodotto suono.") + (session.AudioNotice != null ? L.F(" Attenzione: {0}.", session.AudioNotice) : "")
                  + (OperatingSystem.IsWindows()
                      ? L.T(" Se non lo senti: controlla il dispositivo di uscita (prova l'altra voce dello stesso dispositivo) e il volume di Windows.")
                      : L.T(" Se non lo senti: controlla il dispositivo di uscita (prova l'altra voce dello stesso dispositivo) e il volume del computer."))
                : L.T("L'organo non ha prodotto suono: controlla che ci siano registri tirati su questa tastiera e che il volume non sia al minimo.");
    }

    // ------------------------------------------------------------------ MIDI

    public static string MidiInputsHint => L.T("Ingressi MIDI da usare: sono tutti spuntati, togli la spunta a quelli che non vuoi. Gli ingressi collegati più tardi si aprono da soli finché lasci tutto spuntato.");
    public static string NoMidiDevice => L.T("Nessun dispositivo MIDI collegato.");
    public static string ReopenMidiText => L.T("Riapri gli ingressi MIDI");
    public static string ComputerKeysTitle => L.T("Tastiera del computer");
    public static string ComputerKeysHint => L.T("Suona una tastiera dell'organo con i tasti del computer. Fila Z X C V B N M = ottava bassa, fila Q W E R T Y U = ottava alta; i tasti S D G H J e 2 3 5 6 7 sono i tasti neri. Funziona quando l'organo è sullo schermo.");
    public static string ComputerKeysText => L.T("Suona con la tastiera del computer");
    public static string GlobalTitle => L.T("Tastiere MIDI per tutti gli organi");
    public static string GlobalHint => L.T("Le tastiere vere non cambiano da un organo all'altro: scegli come è fatta la tua console e a quale ingresso e canale è collegata ogni tastiera. Vale per tutti gli organi: se un organo ha meno tastiere prende quelle dal basso, e ogni modifica si salva da sola.");
    public static string AnyDevice => L.T("Qualsiasi dispositivo");
    public static string LearnKeyText => L.T("Premi un tasto…");

    /// <summary>Whether an input is ticked: all of them when the list kept is empty.</summary>
    public static bool MidiTicked(PlayerSettings settings, string device) => settings.MidiDevices.Count == 0 || settings.MidiDevices.Contains(device);

    /// <summary>The inputs open now.</summary>
    public static string MidiStatus(OrganSession session, bool afterReopen = false) =>
        session.Midi.OpenDevices.Count > 0
            ? L.F("Aperti: {0}", string.Join(", ", session.Midi.OpenDevices))
            : afterReopen ? L.T("Nessun ingresso MIDI aperto (occupato da un altro programma?).") : L.T("Nessun ingresso MIDI aperto.");

    /// <summary>
    /// Keeps the ticked inputs and opens them again. All ticked (or none) is stored as an empty list: every free input,
    /// also one plugged in later.
    /// </summary>
    public static string ApplyMidi(OrganSession session, IReadOnlyList<string> ticked, int shown)
    {
        session.Settings.MidiDevices = ticked.Count == shown ? [] : [.. ticked];
        session.Settings.Save();
        session.OpenMidi();
        return MidiStatus(session, afterReopen: true);
    }

    /// <summary>The line of the last MIDI message.</summary>
    public static string LastMessage(MidiMessage? m) => L.F("Ultimo messaggio MIDI: {0}", m is { } message ? Describe(message) : "—");

    public static string Describe(MidiMessage m) => m.Kind switch
    {
        MidiKind.NoteOn => L.F("{0} · canale {1} · nota {2} on (velocità {3})", m.Device, m.Channel, m.Data1, m.Data2),
        MidiKind.NoteOff => L.F("{0} · canale {1} · nota {2} off", m.Device, m.Channel, m.Data1),
        MidiKind.Controller => L.F("{0} · canale {1} · controller {2} = {3}", m.Device, m.Channel, m.Data1, m.Data2),
        _ => L.F("{0} · canale {1} · program change {2}", m.Device, m.Channel, m.Data1),
    };

    /// <summary>The devices of a MIDI box: any device, those connected, and a saved one unplugged now (or saving would forget it).</summary>
    public static List<string> MidiDeviceItems(IReadOnlyList<string> devices, string? selected)
    {
        var items = new List<string> { AnyDevice };
        items.AddRange(devices);
        if (selected != null && !devices.Contains(selected, StringComparer.OrdinalIgnoreCase)) items.Add(selected);
        return items;
    }

    /// <summary>Where the device of a binding stands in <see cref="MidiDeviceItems"/>.</summary>
    public static int MidiDeviceIndex(IReadOnlyList<string> items, string? selected) =>
        selected == null ? 0 : Math.Max(0, items.ToList().FindIndex(d => string.Equals(d, selected, StringComparison.OrdinalIgnoreCase)));

    /// <summary>The device chosen in a MIDI box (null = any).</summary>
    public static string? MidiDeviceOf(string? item) => item != null && item != AnyDevice ? item : null;

    /// <summary>The channels of a box: <paramref name="zero"/> («Nessuno», «Ogni canale») then 1..16.</summary>
    public static List<string> Channels(string zero) => [zero, .. Enumerable.Range(1, 16).Select(c => L.F("Canale {0}", c))];

    // ------------------------------------------------------------------ computer keyboard

    /// <summary>The keyboard played by the computer's keys: «Prima tastiera», then the manuals of the organ loaded.</summary>
    public static List<string> ComputerKeysManuals(OrganSession session) =>
        [L.T("Prima tastiera"), .. session.Organ?.Manuals.Select(m => m.Name) ?? []];

    public static IReadOnlyList<string> Octaves => ["-2", "-1", "0", "+1", "+2"];

    public static (int Manual, int Octave) ComputerKeysIndexes(PlayerSettings settings, int manuals) =>
        (settings.ComputerKeyboardManual + 1 < manuals ? Math.Max(0, settings.ComputerKeyboardManual + 1) : 0,
         Math.Clamp(settings.ComputerKeyboardOctave, -2, 2) + 2);

    public static void SaveComputerKeys(PlayerSettings settings, bool on, int manualIndex, int octaveIndex)
    {
        settings.ComputerKeyboardOn = on;
        settings.ComputerKeyboardManual = Math.Max(0, manualIndex) - 1;
        settings.ComputerKeyboardOctave = Math.Max(0, octaveIndex) - 2;
        settings.Save();
    }

    // ------------------------------------------------------------------ the keyboards of every organ

    /// <summary>The console kept (only one is), as manuals and pedal; two manuals and a pedalboard when none is kept.</summary>
    public static (int Manuals, bool Pedal) GlobalLayout(PlayerSettings settings)
    {
        if (settings.GlobalManualMidi.OrderByDescending(kv => kv.Value.Length).FirstOrDefault() is { Key: not null } mine && mine.Value.Length > 0)
        {
            bool pedal = mine.Key.EndsWith('p');
            return (Math.Clamp(mine.Value.Length - (pedal ? 1 : 0), 1, 6), pedal);
        }
        return (2, true);
    }

    /// <summary>The name of a row: the pedalboard first when there is one, then the keyboards from the lowest.</summary>
    public static string GlobalRowName(int row, bool pedal) => pedal && row == 0 ? L.T("Pedaliera") : L.F("Tastiera {0}", row + (pedal ? 0 : 1));

    /// <summary>
    /// The user's console drawn above the rows (7 Nov 2026, user: the keyboards and the pedalboard drawn in our theme, a
    /// tap on one = «Premi un tasto…»): pedal first when there is one, then the manuals from the lowest, as the rows.
    /// </summary>
    public static List<Engine.Model.ManualControl> GlobalDrawn(int manuals, bool pedal) =>
        Enumerable.Range(0, manuals + (pedal ? 1 : 0))
            .Select(i => Engine.Model.ManualControl.Drawn(GlobalRowName(i, pedal), pedal && i == 0 ? 32 : 61, 36))
            .ToList();

    /// <summary>The look of the keyboards drawn to be tapped: white keys and the first pedalboard, so all are in proportion.</summary>
    public static Themes.KeyboardTheme PickKeysLook => Themes.KeyboardTheme.Named("Bianco e nero");

    public static Themes.PedalboardTheme PickPedalsLook => Themes.PedalboardTheme.BuiltIn[0];

    public static string PickKeysTip => L.T("Tocca o clicca una tastiera (o la pedaliera) disegnata qui sotto per collegarla, poi suona un tasto di quella vera");

    /// <summary>
    /// The lines of the box beside a drawn keyboard: what plays it (12 Dec 2026, user: «affianco scrive tastiera, se premo
    /// il midi scrive midi 1... anche il numero dispositivo»). The MIDI input by name and channel, the computer's keys;
    /// nothing when neither is set (no box).
    /// </summary>
    public static IReadOnlyList<string> KeyboardSource(MidiBinding binding, bool computerKeys)
    {
        var lines = new List<string>();
        if (binding.IsSet) lines.Add("MIDI · " + binding);
        if (computerKeys) lines.Add(ComputerKeysChoice.ButtonText);
        return lines;
    }

    /// <summary>
    /// 15 Nov 2026, user: the keys played on a real keyboard light up on the drawn one it is connected to (device and
    /// channel as chosen in the rows, saved or not), so a wrong connection is seen at once. True when a key changed.
    /// </summary>
    public static bool LightGlobalKey(MidiMessage m, IReadOnlyList<Engine.Model.ManualControl> drawn, IReadOnlyList<MidiBinding> rows)
    {
        if (m.Kind is not (MidiKind.NoteOn or MidiKind.NoteOff)) return false;
        bool changed = false;
        for (int i = 0; i < rows.Count && i < drawn.Count; i++)
        {
            var row = rows[i];
            if (row.Channel <= 0 || row.Channel != m.Channel) continue;
            if (row.Device is { } d && !string.Equals(d, m.Device, StringComparison.OrdinalIgnoreCase)) continue;
            drawn[i].SetMidiNoteState(m.Data1, m.Kind == MidiKind.NoteOn ? m.Data2 : 0);
            changed = true;
        }
        return changed;
    }

    /// <summary>The rows of a layout: the saved ones when that layout is the one kept, else carried from the rows before.</summary>
    public static MidiBinding[] GlobalRows(PlayerSettings settings, int manuals, bool pedal, MidiBinding[]? carry, bool carryPedal)
    {
        int total = manuals + (pedal ? 1 : 0);
        var saved = carry == null && settings.GlobalManualMidi.TryGetValue(PlayerSettings.GlobalKey(total, pedal), out var kept) ? kept : null;
        return Enumerable.Range(0, total).Select(i => saved is { } s && s.Length == total ? s[i] : Carried(carry, carryPedal, pedal, i)).ToArray();
    }

    /// <summary>Whether the layout shown is the one saved.</summary>
    public static bool GlobalSaved(PlayerSettings settings, int manuals, bool pedal) =>
        settings.GlobalManualMidi.ContainsKey(PlayerSettings.GlobalKey(manuals + (pedal ? 1 : 0), pedal));

    /// <summary>A row of the new layout from the rows of the old one: pedal to pedal, manuals by position from the bottom.</summary>
    public static MidiBinding Carried(MidiBinding[]? carry, bool carryPedal, bool pedal, int row)
    {
        if (carry == null) return MidiBinding.None;
        if (pedal && row == 0) return carryPedal && carry.Length > 0 ? carry[0] : MidiBinding.None;
        int manual = row - (pedal ? 1 : 0), from = manual + (carryPedal ? 1 : 0);
        return from < carry.Length ? carry[from] : MidiBinding.None;
    }

    /// <summary>15 Nov 2026, user: no Save button, every change is kept at once. Gives the status line.</summary>
    public static string SaveGlobal(OrganSession session, int manuals, bool pedal, MidiBinding[] rows)
    {
        bool now = session.ApplyGlobalManualMidi(manuals + (pedal ? 1 : 0), pedal, rows);
        return (now ? L.T("Salvato da solo: vale già per l'organo aperto e per tutti gli organi.") : L.T("Salvato da solo: vale per tutti gli organi."))
            + OpenOrganNote(session, manuals + (pedal ? 1 : 0), pedal);
    }

    /// <summary>The status line of a layout just shown.</summary>
    public static string GlobalShown(OrganSession session, int manuals, bool pedal, bool saved) =>
        (saved ? L.T("Salvato.") : L.T("Ogni modifica si salva da sola.")) + OpenOrganNote(session, manuals + (pedal ? 1 : 0), pedal);

    /// <summary>What the organ open now takes from a console that is not like it.</summary>
    public static string OpenOrganNote(OrganSession session, int total, bool pedal)
    {
        if (session.Organ is not { } organ || session.Loaded is not { } loaded
            || (organ.Manuals.Count == total && loaded.Odf.HasPedals == pedal)) return "";
        int own = organ.Manuals.Count - (loaded.Odf.HasPedals ? 1 : 0);
        return " " + (loaded.Odf.HasPedals
            ? L.F("L'organo aperto ha {0} tastiere e la pedaliera: prende le tastiere dal basso, quelle in più non fanno nulla.", own)
            : L.F("L'organo aperto ha {0} tastiere senza pedaliera: prende le tastiere dal basso, quelle in più non fanno nulla.", own));
    }

    /// <summary>«Dimentica»: no console kept.</summary>
    public static void ForgetGlobal(PlayerSettings settings)
    {
        settings.GlobalManualMidi.Clear();
        settings.Save();
    }

    // ------------------------------------------------------------------ folders

    /// <summary>The organ folders of the library, but the cache folder (shown apart).</summary>
    public static List<string> OrganFolders(PlayerSettings s) =>
        s.LibraryFolders.Where(f => !string.Equals(Path.GetFullPath(f), Path.GetFullPath(s.CacheRoot), StringComparison.OrdinalIgnoreCase)).ToList();

    public static string FolderLine(string folder) => folder + (Directory.Exists(folder) ? "" : L.T("   (non raggiungibile)"));

    /// <summary>Adds an organ folder (once); removes one.</summary>
    /// <remarks>The ONE writer of the organ folders list besides PlayerSettings' own first start (18 Dec 2026: four copies merged).</remarks>
    public static void AddOrganFolder(PlayerSettings s, string folder, bool save = true)
    {
        if (s.LibraryFolders.Contains(folder, StringComparer.OrdinalIgnoreCase)) return;
        s.LibraryFolders.Add(folder);
        if (save) s.Save();
    }

    public static void RemoveOrganFolder(PlayerSettings s, string folder)
    {
        // Capitals not minded, as when it was added (E:\Organi and e:\organi are one folder)
        s.LibraryFolders.RemoveAll(f => string.Equals(f, folder, StringComparison.OrdinalIgnoreCase));
        s.Save();
    }

    /// <summary>How many caches the folder holds and how much they take.</summary>
    public static string CacheSummary(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return L.T("Cartella non raggiungibile adesso.");
            var packages = Directory.GetFiles(folder, "*" + Engine.Loading.WholeOrganPack.Extension);
            // With the sounds several organs share (22 Dec 2026: Bureå's two organs, 1 GB of sounds, said «0,0 GB»)
            double gb = packages.Concat(Directory.GetFiles(folder, "*" + Engine.Loading.WholeOrganPack.SoundsExtension)).Sum(p => new FileInfo(p).Length) / 1e9;
            return packages.Length == 0 ? L.T("Ancora nessuna cache.") : packages.Length == 1 ? L.F("1 cache, {0:0.0} GB.", gb) : L.F("{0} cache, {1:0.0} GB.", packages.Length, gb);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    /// <summary>
    /// «Cambia…» (11 Nov 2026, user: Noordbroek filled C: while E: was nearly empty): new caches and imports go to the
    /// chosen folder; the old one stays among the organ folders, so the caches already made are still in the library.
    /// Gives the title and text to tell, or null when nothing changed.
    /// </summary>
    public static (string Title, string Text)? ChangeCacheFolder(PlayerSettings s, string folder)
    {
        string old = s.CacheRoot;
        if (string.Equals(Path.GetFullPath(folder), Path.GetFullPath(old), StringComparison.OrdinalIgnoreCase)) return null;
        try { Directory.CreateDirectory(folder); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return (L.T("Cartella non usabile"), ex.Message); }
        if (Directory.Exists(old)) AddOrganFolder(s, old, save: false);
        AddOrganFolder(s, folder, save: false);
        s.PackagesFolder = string.Equals(Path.GetFullPath(folder), Path.GetFullPath(PlayerSettings.DefaultPackagesFolder), StringComparison.OrdinalIgnoreCase) ? null : folder;
        s.DefaultCachesChosen = s.PackagesFolder == null;
        s.Save();
        OrganSession.CacheFolder = s.CacheRoot;
        string free = Engine.Loading.Import.OrganImporter.FreeBytes(folder) / 1e9 is { } gb ? L.F(" Ci sono {0:0} GB liberi.", gb) : "";
        string imports = Path.Combine(old, "Importazioni");
        string pending = Directory.Exists(imports) && Directory.GetFiles(imports, "*" + Engine.Loading.Import.OrganImporter.PartialExtension).Length > 0
            ? L.T("\nUn'importazione lasciata a metà è rimasta nella cartella di prima: rifai «Carica nuovo organo» con gli stessi file, ricomincia qui.") : "";
        return (L.T("Cartella delle cache cambiata"), L.F("Le cache nuove vanno in {0}.{1} Quelle già fatte restano dove sono e le vedi lo stesso.{2}", folder, free, pending));
    }

    /// <summary>Set by the main window: true while «Carica nuovo organo» is working (the cache folder must not change under it).</summary>
    public static Func<bool>? OrganImportRunning { get; set; }

    public static string ImportRunningTitle => L.T("Importazione in corso");
    public static string ImportRunningText => L.T("Aspetta che l'importazione finisca (o annullala) prima di cambiare la cartella delle cache.");

    public static string SongsFolderLine(PlayerSettings s) => s.SongsFolder ?? L.T("Nessuna: si apre la cartella dell'ultimo brano scelto.");

    /// <summary>
    /// What is said under the song archive: only that it cannot be reached. (Until 22 Dec 2026 it listed the moments without
    /// a folder of their own: since 19 Dec the archive is one folder and the moments are tags inside each canto.)
    /// </summary>
    public static string SongsFolderStatus(string? root) =>
        root == null || Directory.Exists(root) ? "" : L.T("Cartella non raggiungibile adesso (server spento o rete assente?).");

    /// <summary>
    /// The ONE writer of the song archive (18 Dec 2026, user: «la cartella dei canti è solo quella impostata nelle
    /// impostazioni generali»): a moment or a folder inside one is taken as the archive holding it
    /// (<see cref="CantoLibrary.ArchiveFor"/>); the notice to show when that happened, else null.
    /// </summary>
    public static (string Title, string Text)? SetSongsFolder(PlayerSettings s, string? folder)
    {
        (string, string)? notice = null;
        if (folder != null && CantoLibrary.ArchiveFor(folder) is var archive && !archive.Equals(folder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
        {
            notice = (L.T("Scelgo la cartella sopra"),
                L.F("«{0}» sta dentro un momento. La cartella dei canti è quella che contiene i momenti: uso «{1}».", Path.GetFileName(folder.TrimEnd('\\', '/')), Path.GetFileName(archive)));
            folder = archive;
        }
        s.SongsFolder = folder;
        s.Save();
        return notice;
    }

    /// <summary>
    /// The notice for a song archive on another computer, null when it is on this one (19 Dec 2026, Liturgia review #14, user:
    /// «la messa non si fa nel server … ti avvisa … e consiglia di non farlo. Poi se uno lo fa se la cerca»).
    /// </summary>
    public static (string Title, string Text)? NetworkSongsNotice(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder)) return null;
        try
        {
            string root = Path.GetPathRoot(Path.GetFullPath(folder)) ?? "";
            bool network = root.StartsWith(@"\\", StringComparison.Ordinal) || (OperatingSystem.IsWindows() && root.Length > 0 && new DriveInfo(root).DriveType == DriveType.Network);
            if (!network) return null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { return null; }
        return (L.T("Cartella dei canti in rete"),
            L.T("Questa cartella sta su un altro computer. In Liturgia ogni canto viene letto da lì nel momento in cui va sul leggio: se la rete è lenta o quel computer non risponde, Ripieno resta su «Sto leggendo il canto» anche per decine di secondi e il canto non parte, con l'assemblea che aspetta. Per suonare a Messa è meglio una cartella su questo PC; in rete va bene per preparare i canti da più postazioni."));
    }

    /// <summary>Where recordings go now (the chosen folder, or Documenti).</summary>
    public static string RecordingsFolder(PlayerSettings s) => string.IsNullOrWhiteSpace(s.Recording.Folder) ? AudioRecorder.Folder : s.Recording.Folder;

    public static void SetRecordingsFolder(PlayerSettings s, string? folder)
    {
        s.Recording.Folder = folder;
        s.Save();
    }

    // ------------------------------------------------------------------ recording, language

    public static IReadOnlyList<Choice> Bpms => [.. new[] { 60, 72, 80, 92, 100, 112, 120, 138 }.Select(b => new Choice($"{b} bpm", Tag(b)))];

    public static IReadOnlyList<Choice> Metres => [.. new[] { "4/4", "3/4", "2/4", "2/2", "6/8", "3/8", "12/8" }.Select(m => new Choice(m, m))];

    public static string RecordingHint => L.T("Cosa produce il pulsante «Registra»; il video si sceglie ogni volta, premendo «Registra» (solo audio, oppure video e audio). I file finiscono nella cartella scelta in «Cartelle», con lo stesso nome e estensioni diverse.");
    /// <summary>The audio file of «Solo audio» (1 Dec 2026: WAV, FLAC or MP3, all through FFmpeg on every system).</summary>
    public static IReadOnlyList<Choice> AudioFormats =>
    [
        new(L.T("WAV · senza perdita, il più grande (32 bit float)"), nameof(RecordingFormat.Wav)),
        new(L.T("FLAC · senza perdita, circa metà spazio (24 bit)"), nameof(RecordingFormat.Flac)),
        new(L.T("MP3 · compresso 320 kbit/s, il più piccolo"), nameof(RecordingFormat.Mp3)),
    ];

    public static string AudioFormatLabel => L.T("File audio");

    public static string AudioFormatTip => L.T("Il formato del file di «Solo audio». Il video porta il suono dentro (senza perdita). FLAC e MP3 li fa FFmpeg: se manca, Ripieno lo scarica da solo la prima volta.");
    public static string MidiFileText => L.T("File MIDI, salvato insieme alla registrazione audio o video, accanto al file (le note di ogni tastiera e i cambi di registro)");

    public static (string Bpm, string Metre) RecordingTags(PlayerSettings s) =>
        (Tag((int)Math.Round(s.Recording.ScoreBpm)), $"{s.Recording.ScoreBeats}/{s.Recording.ScoreBeatUnit}");

    public static void SaveRecording(PlayerSettings s, string? format, bool midi, string? bpm, string? metre)
    {
        var r = s.Recording;
        if (Enum.TryParse<RecordingFormat>(format, out var chosen)) r.AudioFormat = chosen;
        r.Midi = midi;
        r.ScoreBpm = IntOf(bpm, 80);
        if (metre?.Split('/') is [var b, var u] && int.TryParse(b, out int beats) && int.TryParse(u, out int unit))
        {
            r.ScoreBeats = beats;
            r.ScoreBeatUnit = unit;
        }
        s.Save();
    }

    public static string LanguageHint => L.T("La lingua di Ripieno. Cambia al prossimo avvio.");

    /// <summary>Keeps the language chosen (it applies at the next start); false when it was that already.</summary>
    public static bool ChooseLanguage(PlayerSettings s, string language)
    {
        if (s.Language == language) return false;
        s.Language = language;
        s.Save();
        return true;
    }
}
