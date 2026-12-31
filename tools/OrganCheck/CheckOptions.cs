using System.Globalization;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Sound;

namespace Ripieno.OrganCheck;

/// <summary>The command line: what to check, on which organ, loaded how.</summary>
internal sealed class CheckOptions
{
    public string Command = "";
    public string OrganPath = "";
    public string? OutDir;

    // Loading, as the per-organ loading page of the player
    public int Bits = 24;
    public bool Mono;
    public CompressionMode Compression = CompressionMode.Off;
    public int Kbps = 192;
    public double ReserveGb;
    public bool OnDemand;
    public bool AtOnce;   // perf: the chord at once, without waiting for the reading ahead of the drawn stops
    public bool AllMicrophones;
    // estrai: how much of the organ to copy
    public double ExtractGb = 1.5;
    public string? CacheFolder;
    public string? Temperament;
    /// <summary>The player's automatic enrichment (simulated stereo on a mono set, release extension, loop smoothing).</summary>
    public bool Enrichment;
    /// <summary>--livello: the organ is turned down by its measured level (OrganLevel), as the player does.</summary>
    public bool Level;

    // play
    public string? MidiPath;
    public bool SoloMicrophone;
    public bool FarMicrophone;
    /// <summary>--ricetta: microfoni measures every real microphone against the closest one, numbers only (the recipe for inventing the missing ones).</summary>
    public bool Recipe;
    public List<string> Wavs = [];
    public string? Stops;
    public string? Reverb;
    /// <summary>Master volume in dB as the player's slider (null = the engine's own -12 dB).</summary>
    public double? VolumeDb;

    // perf
    public int[] Frames = [256, 512];
    public int Threads;
    public double Seconds = 15;
    /// <summary>`play`: only this stretch of the piece, in seconds (--da, --fino-a); the stops drawn before it stay drawn.</summary>
    public double From, Until = double.MaxValue;
    /// <summary>The random detune of each note in cents (--scordatura): 0 in the checks so that measures repeat, 1 in the program.</summary>
    public float DetuneCents;
    public int ChordMs = 250;
    public double UiGarbageMBps;
    /// <summary>--chi-alloca: perf lists the types that allocate most while it plays.</summary>
    public bool WhoAllocates;

    /// <summary>--scheda-nativa: perf plays as the program does with the native engine - the blocks asked from native code, what decides on a thread apart.</summary>
    public bool NativeCard;

    /// <summary>--scheda-hz: with --scheda-nativa, the rate of the card when it is not the engine's (--hz): the mix is brought to it once (EngineRates).</summary>
    public int CardRate;
    public QualityMode Quality = QualityMode.Automatic;
    /// <summary>--filtro: the taps of the interpolation of every voice (64 finest, 32 fine, 16, 4 = Hermite), to weigh one against the other at a fixed level.</summary>
    public int Filter = 32;

    /// <summary>The wind model off: no pitch moves, so a sample at its own pitch is played frame for frame (27 Dec 2026).</summary>
    public bool StillWind;
    /// <summary>--corsie-vento: the wind's pitch on a lane for each windchest (SoundEngine.WindLanes).</summary>
    public bool WindLanes;
    /// <summary>--cottura: the tuning of --temperament baked into the samples at the load (Sound.Baking).</summary>
    public bool Bake;

    // pipes
    public string? RankFilter;
    public int MaxPipes = int.MaxValue;
    public double PitchToleranceCents = 10;

    public static readonly string Usage = """
        RipienoCheck: collaudo di Ripieno senza finestre ne' scheda audio.

          RipienoCheck <comando> <organo.organ> [opzioni]

        Comandi
          load    carica l'organo e misura tempo, memoria, file mancanti o illeggibili
          pipes   suona ogni canna da sola: muta?, intonazione (cent), picco, rilascio, click
          play    suona un brano (MIDI con --midi, altrimenti scale e cadenze su ogni tastiera) e scrive il WAV
          perf    suona accordi a tutto organo a tempo di scheda: tempo per blocco, blocchi in ritardo, voci
          all     tutti e quattro (il rapporto completo)
          microfoni   il microfono vicino vero, gli altri simulati: ogni simulato confrontato col vero
                      (timbro per ottava, durata delle code) -> fedele o si discosta
                      con --lontano: i microfoni inventati (Diffuso, Distante, Posteriore) costruiti dal solo
                      microfono vicino, ognuno confrontato col microfono vero del set che sta a quel posto
                      con --ricetta: tutti i microfoni veri, ognuno misurato contro il più vicino (livello,
                      ritardo, timbro, code per ottava, sala, stereo, livello su bassi/medi/acuti) -> ricetta-microfoni.json
          cassa   per ogni tastiera nella cassa espressiva: accordo a cassa aperta e chiusa, scurimento per
                  ottava contro il filtro, click mentre si muove, WAV da ascoltare (--stops per scegliere i registri)
          surround  l'organo su una scheda surround che non c'è: accordo reso a 4, 6 e 8 canali, quali microfoni
                    vanno dietro, livello di ogni cassa, stereo registrato contro lo stereo normale
          pronte  preme «Registrazioni pronte»: i registri di ognuna delle cinque memorie, un accordo con
                  ognuna (livello, click, WAV), il crescendo passo per passo e che chiuso ridia i registri
          corsie  conta soltanto (non suona): quante canne copierebbero i loro campioni con l'altezza del vento
                  messa una volta su una corsia per somiere, e quante corsie farebbe l'organo, per accordatura;
                  poi quante ne farebbe con i cent arrotondati (0,25-2) e una corsia per valore, senza cottura
          estrai  copia in --out un organo di prova: pochi registri con tutti i microfoni (--gb, 1.5),
                  con le stesse cartelle, da portare dove non ci sono i campioni
          grandorgue  dal pacchetto .ripienoCache scrive in --out un organo per GrandOrgue con i registri di
                      --stops (come play): i loro WAV, gli altri ranghi muti, i registri gia' tirati all'avvio;
                      in GrandOrgue Ctrl+P carica il MIDI, J registra, K suona, L ferma la registrazione;
                      con --midi scrive anche quel brano su un solo canale (il lettore MIDI di GrandOrgue 3.16.3
                      ne ascolta uno) e da' a ogni tastiera suonata note MIDI sue: usare quel MIDI, non l'originale

        Caricamento
          --bits 16|24            risoluzione (24)
          --mono                  stereo caricato come mono
          --compression off|on|auto   code dei rilasci in Opus (off)
          --kbps 128|192|256|0    bitrate Opus, 0 = senza perdita (192)
          --su-richiesta          campioni su richiesta dal pacchetto (serve --cache o un .ripieno): solo l'inizio in RAM
          --solo-inizio           su richiesta, e il caricamento decodifica solo l'inizio di ogni campione
          --senza-anticipo        su richiesta: nessuna decodifica in anticipo (prova il caso peggiore)
          --subito                su richiesta, perf: l'accordo parte subito, senza aspettare la lettura dei registri tirati
          --decodificatori N      su richiesta: thread che decodificano (0 = secondo i core; 2 = come un PC piccolo)
          --decodifica-lenta N    su richiesta: ogni pezzo chiesto dalle voci costa N volte tanto (un set piu' pesante)
          --blocca-inizi          su richiesta, in prova: gli inizi dei campioni bloccati in RAM (Windows non li
                                  puo' togliere quando il PC e' pieno: il mix non aspetta il disco)
          --riserva GB            RAM che il PC deve tenere libera durante il caricamento (0 = come il player)
          --mics first|all|solo   microfoni dei set multi-microfono (first: gli altri simulati; solo: gli altri spenti)
          --cache <cartella>      cache dei campioni (come il player); senza, nessuna cache
          --rimisura              i microfoni si misurano di nuovo anche se la misura e' gia' salvata (e la sostituisce)
          --temperament <nome>    Originale (default), Equabile, ... come nel player
          --cottura               l'accordatura di --temperament messa nei campioni al caricamento: le canne
                                  reintonate copiano i loro campioni invece di essere filtrate a ogni nota
          --arricchimento         l'arricchimento automatico del player: stereo simulato se il set e' mono,
                                  rilasci estesi, loop levigati (senza, il set suona com'e' registrato)

        play
          --midi <file.mid>      brano da suonare (canale 1 = prima tastiera, l'ultimo = pedale); un .cantoRipieno
                                  «Solo musica» come lo suona Ripieno: mani sulla prima tastiera, piedi sul pedale
          --stops "a,b"|all|plenum   registri accesi (plenum di default; nomi: parte del nome)
          --reverb <tipo>         riverbero del player (es. Cattedrale)
          --volume dB             volume generale come il cursore del player (default -12)

        perf
          --frames 128,256,512    dimensioni del buffer (256,512)
          --threads N             core per il mix, 0 = auto (0)
          --seconds S             durata di ogni prova (15)
          --accordo MS            ogni quanto cambia l'accordo (250): 600 = note tenute, che chiedono anche l'attacco
          --quality auto|max|perf|massima (auto; max = mai ridurre, solo per misurare; massima = «Massima
                                  qualità»: come auto, con il filtro a 64 punti finché il PC ha margine)
          --scheda-hz N           la scheda a un'altra frequenza del motore (--hz): il suono finito è portato
                                  alla sua una volta sola; vale come --scheda-nativa
          --vento-fermo           senza il modello del vento: l'altezza non si muove
          --tremoli               tira anche tutti i tremoli (play, perf, cassa, surround): nessun registro li tira da sé
          --corsie-vento          l'altezza del vento messa una volta su una corsia per somiere: le canne all'altezza
                                  dei loro campioni li copiano anche col vento che si muove (vale per play, pipes, perf)
          --hz N                  frequenza della scheda che la prova simula (48000 se non detto)
          --filtro 64|32|16|4     interpolazione di ogni voce: 64 coefficienti con le righe sfumate (il più
                                  fine), 32 (fine), 16, 4 (Hermite); con
                                  --quality max e --threads 1 dice quanto costa il filtro a parità di voci (32)
          --rifiuti-ui MB/s      un thread alloca come i ridisegni del player (2 = 35 KB a fotogramma a 60 fps): GC realistici
          --scheda-nativa         perf suona come il programma: i blocchi li chiede codice nativo al
                                  ritmo della scheda e i tasti arrivano da un altro thread (i ritardi li conta il motore)
          --chi-alloca            elenca i tipi di oggetto che allocano di piu' mentre suona (MB/s): chi riempie il GC

        pipes
          --rank <testo>         solo i ranghi il cui nome contiene il testo
          --max-pipes N           al massimo N canne per rango
          --tolerance C           scarto di intonazione tollerato in cent (10)

        Uscita
          --out <cartella>        dove scrivere report.md, report.json e i WAV (default: collaudo\<organo>-<data>)

        Codice di uscita: 0 tutto bene, 1 problemi trovati (vedi FAIL nel rapporto), 2 errore di uso o di caricamento.
        """;

    public static CheckOptions Parse(string[] args)
    {
        var o = new CheckOptions();
        var positional = new List<string>();
        var inv = CultureInfo.InvariantCulture;
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException("Manca il valore di " + args[i]);
            switch (args[i])
            {
                case "--out": o.OutDir = Next(); break;
                case "--bits": o.Bits = int.Parse(Next(), inv); break;
                case "--mono": o.Mono = true; break;
                case "--compression":
                    o.Compression = Next() switch
                    {
                        "on" => CompressionMode.On, "auto" => CompressionMode.Auto, "off" => CompressionMode.Off,
                        var v => throw new ArgumentException("--compression: off, on o auto, non " + v),
                    };
                    break;
                case "--kbps": o.Kbps = int.Parse(Next(), inv); break;
                case "--riserva": o.ReserveGb = double.Parse(Next(), inv); break;
                case "--su-richiesta": o.OnDemand = true; break;
                case "--subito": o.AtOnce = true; break;
                case "--solo-inizio": o.OnDemand = true; break;   // the same thing since 16 Nov 2026: one option
                case "--senza-anticipo": Ripieno.Player.Engine.Loading.DemandSamples.Ahead = false; break;
                case "--decodificatori": Ripieno.Player.Engine.Loading.DemandSamples.Decoders = int.Parse(Next(), inv); break;
                case "--blocca-inizi": Ripieno.Player.Engine.Loading.DemandSamples.LockStarts = true; break;
                case "--decodifica-lenta": Ripieno.Player.Engine.Loading.DemandSamples.Slowdown = double.Parse(Next(), inv); break;
                case "--mics":
                    string mics = Next();
                    o.AllMicrophones = mics == "all";
                    o.SoloMicrophone = mics == "solo";
                    break;
                case "--cache": o.CacheFolder = Next(); break;
                case "--rimisura": Ripieno.Player.Engine.Loading.PerspectiveCache.Remeasure = true; break;
                case "--gb": o.ExtractGb = double.Parse(Next(), inv); break;
                case "--temperament": o.Temperament = Next(); break;
                case "--arricchimento": o.Enrichment = true; break;
                case "--livello": o.Level = true; break;
                case "--lontano": o.FarMicrophone = true; break;
                case "--ricetta": o.Recipe = true; break;
                case "--midi": o.MidiPath = Next(); break;
                case "--stops": o.Stops = Next(); break;
                case "--reverb": o.Reverb = Next(); break;
                case "--volume": o.VolumeDb = double.Parse(Next(), inv); break;
                case "--frames": o.Frames = Next().Split(',').Select(s => int.Parse(s, inv)).ToArray(); break;
                case "--chi-alloca": o.WhoAllocates = true; break;
                case "--motore-nativo": break;   // the native engine is the only one since 21 Nov 2026: accepted for old scripts
                case "--scheda-nativa": o.NativeCard = true; break;
                case "--scheda-hz": o.CardRate = int.Parse(Next(), inv); o.NativeCard = true; break;
                case "--threads": o.Threads = int.Parse(Next(), inv); break;
                case "--seconds": o.Seconds = double.Parse(Next(), inv); break;
                case "--rifiuti-ui": o.UiGarbageMBps = double.Parse(Next(), inv); break;
                case "--accordo": o.ChordMs = Math.Max(20, int.Parse(Next(), inv)); break;
                case "--quality":
                    o.Quality = Next() switch { "max" => QualityMode.Exact, "perf" => QualityMode.Performance, "massima" => QualityMode.Maximum, _ => QualityMode.Automatic };
                    break;
                case "--filtro": o.Filter = int.Parse(Next(), inv); break;
                case "--vento-fermo": o.StillWind = true; break;
                case "--da": o.From = double.Parse(Next(), inv); break;
                case "--fino-a": o.Until = double.Parse(Next(), inv); break;
                case "--scordatura": o.DetuneCents = float.Parse(Next(), inv); break;
                case "--corsie-vento": o.WindLanes = true; break;
                case "--cottura": o.Bake = true; break;
                case "--tremoli": PlayCheck.DrawTremulants = true; break;
                case "--hz": OrganRig.Rate = int.Parse(Next(), inv); break;
                case "--rank": o.RankFilter = Next(); break;
                case "--max-pipes": o.MaxPipes = int.Parse(Next(), inv); break;
                case "--tolerance": o.PitchToleranceCents = double.Parse(Next(), inv); break;
                default:
                    if (args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Opzione sconosciuta: " + args[i]);
                    positional.Add(args[i]);
                    break;
            }
        }
        if (positional.Count > 0 && positional[0].Equals("alterna", StringComparison.OrdinalIgnoreCase))
        {
            o.Command = "alterna";
            o.Wavs = positional.Skip(1).ToList();
            return o;
        }
        if (positional.Count > 0 && positional[0].Equals("confronta-campioni", StringComparison.OrdinalIgnoreCase))
        {
            o.Command = "confronta-campioni";
            o.Wavs = positional.Skip(1).ToList();
            return o;
        }
        if (positional.Count > 0 && positional[0].Equals("confronta-canne", StringComparison.OrdinalIgnoreCase))
        {
            o.Command = "confronta-canne";
            o.Wavs = positional.Skip(1).ToList();
            return o;
        }
        if (positional.Count > 0 && positional[0].Equals("confronta", StringComparison.OrdinalIgnoreCase))
        {
            o.Command = "confronta";
            o.Wavs = positional.Skip(1).ToList();
            return o;
        }
        if (positional.Count < 2) throw new ArgumentException("Servono il comando e il file dell'organo.");
        o.Command = positional[0].ToLowerInvariant();
        o.OrganPath = Path.GetFullPath(positional[1]);
        if (o.Command is not ("load" or "pipes" or "play" or "perf" or "all" or "microfoni" or "estrai" or "cassa" or "surround" or "pronte" or "corsie" or "grandorgue")) throw new ArgumentException("Comando sconosciuto: " + positional[0]);
        if (!File.Exists(o.OrganPath)) throw new ArgumentException("File dell'organo non trovato: " + o.OrganPath);
        if (o.Command == "grandorgue" && (o.OutDir == null || !o.OrganPath.EndsWith(Ripieno.Player.Engine.Loading.WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase))) throw new ArgumentException("grandorgue: serve il pacchetto .ripienoCache dell'organo e --out <cartella>.");
        if (o.Command == "estrai" && o.OutDir == null) throw new ArgumentException("estrai: serve --out <cartella> dove copiare l'organo di prova.");
        if (o.MidiPath != null && !File.Exists(o.MidiPath)) throw new ArgumentException("File MIDI non trovato: " + o.MidiPath);
        return o;
    }
}
