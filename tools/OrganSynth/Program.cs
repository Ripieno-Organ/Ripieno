using System.Globalization;
using System.Text.Json;
using Ripieno.Core.Building;
using Ripieno.Core.Synthesis;

namespace Ripieno.OrganSynth;

/// <summary>
/// RipienoSintesi: a synthesized organ made from the measures of a real one.
///   RipienoSintesi misura  "cartella registro" --out misure.json
///   RipienoSintesi genera  misure.json --out cartella [--nome "Principale"] [--piedi 8] [--da 36] [--tasti 56] [--organo "Organo sintetico italiano"]
///   RipienoSintesi tutto   "cartella registro" --out cartella [same options] [--solo-dati: only sintesi.json, the import makes the WAVs]
/// The measure keeps only numbers (harmonics, attack and release curves, noise bands, unsteadiness), never samples.
/// </summary>
internal static class Program
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (args.Length < 2) { Console.WriteLine("RipienoSintesi misura|genera|tutto <ingresso> --out <uscita> [opzioni]"); return 2; }
        string Opt(string name, string fallback)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
        }
        string output = Path.GetFullPath(Opt("--out", "sintesi"));
        var started = DateTime.Now;
        switch (args[0])
        {
            case "misura":
            {
                var rank = Measure.Rank(args[1]);
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                File.WriteAllText(output, JsonSerializer.Serialize(rank, Json));
                Report(rank);
                break;
            }
            case "genera":
            case "tutto":
            {
                var rank = args[0] == "tutto" ? Measure.Rank(args[1]) : JsonSerializer.Deserialize<RankMeasure>(File.ReadAllText(args[1]))!;
                if (args[0] == "tutto") Report(rank);
                Directory.CreateDirectory(output);
                File.WriteAllText(Path.Combine(output, "misure.json"), JsonSerializer.Serialize(rank, Json));
                Generate(rank, output, Opt("--nome", "Principale"), double.Parse(Opt("--piedi", "8")),
                    int.Parse(Opt("--da", "36")), int.Parse(Opt("--tasti", "56")), Opt("--organo", "Organo sintetico italiano"), args.Contains("--solo-dati"));
                break;
            }
            case "prova":
            {
                // RipienoSintesi prova "<cartella rango con sintesi.json>" 36,60,84 --out cartella: makes those keys as the import does, timed
                Directory.CreateDirectory(output);
                foreach (string k in args[2].Split(','))
                {
                    int key = int.Parse(k);
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    string wav = Path.Combine(args[1], $"{key:000}.wav");
                    byte[] a = SynthesizedSamples.Make(wav) ?? throw new InvalidDataException("non sintetizzato: " + wav);
                    byte[]? r = SynthesizedSamples.Make(Path.Combine(args[1], $"{key:000}{SynthesizedSamples.ReleaseSuffix}.wav"));
                    File.WriteAllBytes(Path.Combine(output, $"{key:000}.wav"), a);
                    if (r != null) File.WriteAllBytes(Path.Combine(output, $"{key:000}{SynthesizedSamples.ReleaseSuffix}.wav"), r);
                    var w = Dsp.ReadWav(Path.Combine(output, $"{key:000}.wav"));
                    double peak = w.Channels.Max(c => c.Max(Math.Abs));
                    Console.WriteLine($"  tasto {key}: {watch.ElapsedMilliseconds} ms, {a.Length / 1024} + {(r?.Length ?? 0) / 1024} KB, picco {20 * Math.Log10(peak + 1e-12):0.0} dBFS");
                }
                break;
            }
            case "stereoprova":
            {
                // A/B of the stereo image, listening only: the reference stop as it is (real stereo) and the same samples folded to one
                // channel (the simulated stereo of Ripieno then acts on it). RipienoSintesi stereoprova "<cartella con A0/R0>" --out cartella
                Directory.CreateDirectory(output);
                var spec = new SampleOrganSpec { RootFolder = output, OrganName = "Confronto stereo vero - simulato", CorrectDetectedPitch = true, BorrowNearestSample = true, MaxBorrowSemitones = 6 };
                spec.Manuals.Add(new SampleOrganManualSpec { Name = "Grand'Organo", FirstMidiNote = int.Parse(Opt("--da", "36")), KeyCount = int.Parse(Opt("--tasti", "50")) });
                foreach (bool mono in new[] { false, true })
                {
                    string dir = Path.Combine(output, mono ? "Mono" : "Stereo");
                    Directory.CreateDirectory(dir);
                    var rank = new ScannedRank { Name = "Principale", FootageText = "8'", Footage = 8, FolderPath = dir };
                    foreach (string src in Directory.GetFiles(Path.Combine(args[1], "A0"), "*.wav").Order())
                    {
                        int note = int.Parse(Path.GetFileName(src)[..3]);
                        string a = Path.Combine(dir, $"{note:000}.wav"), r = Path.Combine(dir, $"{note:000}-rilascio.wav");
                        string rel = Path.Combine(args[1], "R0", Path.GetFileName(src));
                        foreach (var (from, to) in new[] { (src, a), (rel, r) })
                        {
                            if (!File.Exists(from)) continue;
                            if (!mono) { File.Copy(from, to, true); continue; }
                            var w = Dsp.ReadWav(from);
                            var sum = new float[w.Frames];
                            for (int i = 0; i < sum.Length; i++) sum[i] = (float)(w.Channels.Sum(c => c[i]) / Math.Sqrt(w.Channels.Length));
                            Dsp.WriteWav24(to, [sum], w.Rate, note, null);
                        }
                        var n = new ScannedNote { MidiNote = note, AttackPath = a, Source = SampleNoteSource.PitchDetection };
                        if (File.Exists(r)) n.ReleasePaths.Add(r);
                        rank.Notes[note] = n;
                    }
                    spec.Stops.Add(new SampleOrganStopSpec { Rank = rank, ManualIndex = 0, Name = mono ? "Principale 8' mono (stereo simulato)" : "Principale 8' stereo vero" });
                }
                var built = SampleFolderOrganBuilder.Build(spec);
                built.Organ.OrganComments = "Solo per ascolto: contiene campioni originali, non distribuire.";
                Console.WriteLine("Scritto " + SampleFolderOrganBuilder.Save(built.Organ, output, spec.OrganName));
                break;
            }
            case "spettro":
            {
                // RipienoSintesi spettro <wav> [f0 Hz]: every 0.5 s, level (dB) of the first 8 harmonics and of the bands under 100 Hz and 100-1000 Hz
                var w = Dsp.ReadWav(args[1]);
                var m = w.Mono();
                double f0 = args.Length > 2 ? double.Parse(args[2]) : 130.8;
                int win = 1 << 15;
                var hann = Dsp.Hann(win);
                for (int start = 0; start + win < m.Length; start += w.Rate / 2)
                {
                    var re = new double[win]; var im = new double[win];
                    for (int i = 0; i < win; i++) re[i] = m[start + i] * hann[i];
                    Dsp.Fft(re, im);
                    double Band(double lo, double hi) { double e = 0; for (int k = (int)(lo * win / w.Rate); k <= (int)(hi * win / w.Rate) && k < win / 2; k++) e += re[k] * re[k] + im[k] * im[k]; return 10 * Math.Log10(e + 1e-9); }
                    var h = Enumerable.Range(1, 8).Select(n => Band(n * f0 * 0.97, n * f0 * 1.03));
                    Console.WriteLine($"{start / (double)w.Rate,5:0.0}s  H1-8: {string.Join(" ", h.Select(x => $"{x,5:0}"))}  | <100Hz {Band(20, 100),4:0}  100-1k {Band(100, 1000),4:0}  1-5k {Band(1000, 5000),4:0}");
                }
                break;
            }
            case "calibra":
            {
                // RipienoSintesi calibra misure.json --out misure-calibrate.json [--giri 3]: analysis by synthesis. The stop is made, measured again
                // like the real one, and each octave band of the steady harmonics is corrected by the average difference, so the made sound
                // does not come out brighter or duller than the real one.
                var target = JsonSerializer.Deserialize<RankMeasure>(File.ReadAllText(args[1]))!;
                var current = JsonSerializer.Deserialize<RankMeasure>(File.ReadAllText(args[1]))!;
                double[] edges = [20, 44, 88, 177, 354, 707, 1414, 2828, 5657, 11314, 22000];
                string work = Path.Combine(Path.GetDirectoryName(output)!, "calibra-lavoro");
                for (int round = 1; round <= int.Parse(Opt("--giri", "3")); round++)
                {
                    if (Directory.Exists(work)) Directory.Delete(work, true);
                    Directory.CreateDirectory(work);
                    var synth = new SynthRank { Name = "calibra", Measure = current };
                    Parallel.ForEach(current.Pipes, p =>
                    {
                        var v = SynthesizedSamples.Voice(synth, p.Note);
                        Dsp.WriteWav24(Path.Combine(work, $"{p.Note:000}.wav"), v.Sustain, v.Rate, p.Note, (v.LoopStart, v.LoopEnd));
                    });
                    var made = Measure.Rank(work);
                    var diff = new List<double>[edges.Length - 1];
                    for (int b = 0; b < diff.Length; b++) diff[b] = new();
                    double Band(PipeMeasure p, int b)
                    {
                        double e = 0;
                        for (int k = 0; k < p.AmpL.Length; k++)
                        {
                            double f = (k + 1) * p.F0;
                            if (f >= edges[b] && f < edges[b + 1]) e += p.AmpL[k] * p.AmpL[k] + p.AmpR[k] * p.AmpR[k];
                        }
                        return e;
                    }
                    foreach (var t in target.Pipes)
                    {
                        var m = made.Pipes.FirstOrDefault(x => x.Note == t.Note);
                        if (m == null) continue;
                        for (int b = 0; b < diff.Length; b++)
                        {
                            double x = Band(t, b), y = Band(m, b);
                            if (x > 1e-12 && y > 1e-12) diff[b].Add(10 * Math.Log10(y / x));
                        }
                    }
                    var bias = diff.Select(d => d.Count >= 3 ? d.OrderBy(x => x).ElementAt(d.Count / 2) : 0).ToArray();
                    Console.WriteLine($"giro {round}: scarto per ottava (dB, sintetico - vero): " + string.Join(" ", bias.Select(x => $"{x:+0.0;-0.0}")));
                    foreach (var p in current.Pipes)
                        for (int k = 0; k < p.AmpL.Length; k++)
                        {
                            double f = (k + 1) * p.F0;
                            int b = Array.FindLastIndex(edges, e => f >= e);
                            if (b < 0 || b >= bias.Length) continue;
                            double g = Math.Pow(10, -bias[b] / 20);
                            p.AmpL[k] *= g; p.AmpR[k] *= g;
                        }
                }
                Directory.CreateDirectory(Path.GetDirectoryName(output)!);
                File.WriteAllText(output, JsonSerializer.Serialize(current, Json));
                if (Directory.Exists(work)) Directory.Delete(work, true);
                break;
            }
            case "terzi":
            {
                // RipienoSintesi terzi a.wav b.wav: full spectrum (harmonics + noise) in third-octave bands of the sustained part, b minus a, dB
                double[] Spec(string f, out int rate)
                {
                    var w = Dsp.ReadWav(f); rate = w.Rate;
                    var m = w.Mono();
                    int win = m.Length < 4 * w.Rate ? 1 << 14 : 1 << 16; var hann = Dsp.Hann(win);
                    var acc = new double[win / 2];
                    int n = 0;
                    for (int s = m.Length < 4 * w.Rate ? 0 : w.Rate; s + win < m.Length && n < 12; s += win / 2, n++)
                    {
                        var re = new double[win]; var im = new double[win];
                        for (int i = 0; i < win; i++) re[i] = m[s + i] * hann[i];
                        Dsp.Fft(re, im);
                        for (int k = 0; k < acc.Length; k++) acc[k] += re[k] * re[k] + im[k] * im[k];
                    }
                    for (int k = 0; k < acc.Length; k++) acc[k] /= Math.Max(1, n); return acc;
                }
                var A = Spec(args[1], out int ra); var B = Spec(args[2], out int rb);
                for (double c = 62.5; c < 16000; c *= Math.Pow(2, 1 / 3.0))
                {
                    double Sum(double[] s, int rate) { double e = 0; for (int k = (int)(c / 1.122 * 2.0 * s.Length / rate); k < (int)(c * 1.122 * 2.0 * s.Length / rate) && k < s.Length; k++) e += s[k]; return e; }
                    double x = Sum(A, ra), y = Sum(B, rb);
                    Console.WriteLine($"{c,7:0} Hz  vero {10 * Math.Log10(x + 1e-9),5:0.0}  sintetico {10 * Math.Log10(y + 1e-9),5:0.0}  scarto {10 * Math.Log10((y + 1e-9) / (x + 1e-9)),+5:0.0;-0.0}");
                }
                break;
            }
            case "attacco":
            {
                // RipienoSintesi attacco a.wav b.wav: the first 0.4 s every 20 ms, level (dB) of the bands 0.5-1.5k, 1.5-4k and 4-10k, b minus a
                var wa = Dsp.ReadWav(args[1]); var wb = Dsp.ReadWav(args[2]);
                double[] Bands(Dsp.Wav w, int start)
                {
                    int win = 1024; var hann = Dsp.Hann(win);
                    var re = new double[win]; var im = new double[win]; var m = w.Mono();
                    for (int i = 0; i < win && start + i < m.Length; i++) re[i] = m[start + i] * hann[i];
                    Dsp.Fft(re, im);
                    double B(double lo, double hi) { double e = 0; for (int k = (int)(lo * win / w.Rate); k < (int)(hi * win / w.Rate); k++) e += re[k] * re[k] + im[k] * im[k]; return 10 * Math.Log10(e + 1e-9); }
                    return [B(500, 1500), B(1500, 4000), B(4000, 10000)];
                }
                Console.WriteLine("  ms    vero 0.5-1.5k/1.5-4k/4-10k      |  sintetico - vero");
                for (int ms = 0; ms <= 400; ms += 20)
                {
                    var a = Bands(wa, ms * wa.Rate / 1000); var b = Bands(wb, ms * wb.Rate / 1000);
                    Console.WriteLine($"{ms,4}  {a[0],6:0.0} {a[1],6:0.0} {a[2],6:0.0}   |  {b[0] - a[0],+5:0.0;-0.0} {b[1] - a[1],+5:0.0;-0.0} {b[2] - a[2],+5:0.0;-0.0}");
                }
                break;
            }
            case "righe":
            {
                // RipienoSintesi righe a.wav b.wav f0a f0b: how sharp each harmonic line is in the sustained part: share of the energy within
                // +-3 Hz of the peak against the whole band +-f0/2 around it (1 = a pure line, small = smeared by pitch/level movement)
                double Sharp(string file, double f0, int n)
                {
                    var w = Dsp.ReadWav(file); var m = w.Mono();
                    int win = 1 << 18, s0 = Math.Min(w.Rate, Math.Max(0, m.Length - win - 1));
                    var re = new double[win]; var im = new double[win]; var hann = Dsp.Hann(win);
                    for (int i = 0; i < win && s0 + i < m.Length; i++) re[i] = m[s0 + i] * hann[i];
                    Dsp.Fft(re, im);
                    double bin = w.Rate / (double)win;
                    int c = (int)Math.Round(n * f0 / bin), span = (int)(f0 / 2 / bin), peakAt = c;
                    for (int k = c - (int)(3 / bin) - 4; k <= c + (int)(3 / bin) + 4; k++) if (re[k] * re[k] + im[k] * im[k] > re[peakAt] * re[peakAt] + im[peakAt] * im[peakAt]) peakAt = k;
                    double near = 0, all = 0;
                    for (int k = peakAt - span; k <= peakAt + span; k++) { double e = re[k] * re[k] + im[k] * im[k]; all += e; if (Math.Abs(k - peakAt) * bin <= 3) near += e; }
                    return near / all;
                }
                double fa = double.Parse(args[3]), fb = double.Parse(args[4]);
                foreach (int n in new[] { 1, 2, 3, 4, 6, 8, 10, 12, 16 })
                    Console.WriteLine($"armonica {n,2}: vero {Sharp(args[1], fa, n):0.00}   sintetico {Sharp(args[2], fb, n):0.00}");
                break;
            }
            case "tre":
            {
                // RipienoSintesi tre "<originale con A0/R0>" "<copia sintetica: cartella con il registro>" --out cartella: listening only.
                // The synthetic stop (one channel), the original folded to one channel (same chances for the simulated stereo) and the original in true stereo.
                Directory.CreateDirectory(output);
                var spec = new SampleOrganSpec { RootFolder = output, OrganName = Opt("--organo", "Confronto sintetico - originale"), CorrectDetectedPitch = true, BorrowNearestSample = true, MaxBorrowSemitones = 6 };
                spec.Manuals.Add(new SampleOrganManualSpec { Name = "Grand'Organo", FirstMidiNote = int.Parse(Opt("--da", "36")), KeyCount = int.Parse(Opt("--tasti", "50")) });
                var measure = JsonSerializer.Deserialize<RankMeasure>(File.ReadAllText(Path.Combine(args[2], "misure.json")))!;
                string stopDir = Directory.GetDirectories(args[2])[0];
                foreach (var (label, kind) in new[] { ($"{Opt("--nome", "Principale")} {Opt("--piedi", "8")}' sintetico", 0), ($"{Opt("--nome", "Principale")} {Opt("--piedi", "8")}' Serina mono", 1), ($"{Opt("--nome", "Principale")} {Opt("--piedi", "8")}' Serina stereo", 2) }.Concat(Opt("--stereo", "") != "" ? new[] { ($"{Opt("--nome", "Principale")} {Opt("--piedi", "8")}' {Opt("--etichetta3", "sintetico stereo simulato")}", 3) } : []).Concat(Opt("--stereo2", "") != "" ? new[] { ($"{Opt("--nome", "Principale")} {Opt("--piedi", "8")}' sintetico stereo vero", 4) } : []).Where(x => !args.Contains("--breve") || x.Item2 is 0 or 2))
                {
                    string dir = Path.Combine(output, kind == 0 ? "Sintetico" : kind == 1 ? "OriginaleMono" : kind == 3 ? "SinteticoStereo" : kind == 4 ? "SinteticoStereoVero" : "OriginaleStereo"); string sd = kind == 3 ? Directory.GetDirectories(Opt("--stereo", ""))[0] : kind == 4 ? Directory.GetDirectories(Opt("--stereo2", ""))[0] : stopDir;
                    Directory.CreateDirectory(dir);
                    var rank = new ScannedRank { Name = Opt("--nome", "Principale"), FootageText = Opt("--piedi", "8") + "'", Footage = double.Parse(Opt("--piedi", "8")), FolderPath = dir };
                    foreach (var p in measure.Pipes)
                    {
                        int note = p.Note;
                        string a = Path.Combine(dir, $"{note:000}.wav"), r = Path.Combine(dir, $"{note:000}-rilascio.wav");
                        string srcA = kind is 0 or 3 or 4 ? Path.Combine(sd, $"{note:000}.wav") : Directory.GetFiles(Path.Combine(args[1], "A0"), $"{note:000}*.wav")[0];
                        string srcR = kind is 0 or 3 or 4 ? Path.Combine(sd, $"{note:000}-rilascio.wav") : Path.Combine(args[1], "R0", Path.GetFileName(srcA));
                        foreach (var (from, to) in new[] { (srcA, a), (srcR, r) })
                        {
                            if (!File.Exists(from)) continue;
                            if (kind != 1) { File.Copy(from, to, true); continue; }
                            var w = Dsp.ReadWav(from);
                            var sum = new float[w.Frames];
                            for (int i = 0; i < sum.Length; i++) sum[i] = (float)(w.Channels.Sum(c => c[i]) / Math.Sqrt(w.Channels.Length));
                            Dsp.WriteWav24(to, [sum], w.Rate, note, null);
                        }
                        var n = new ScannedNote { MidiNote = note, AttackPath = a, Source = kind is 0 or 3 or 4 ? SampleNoteSource.FileName : SampleNoteSource.PitchDetection, CentsOffset = kind is 0 or 3 or 4 ? 0 : p.Cents };
                        if (File.Exists(r)) n.ReleasePaths.Add(r);
                        rank.Notes[note] = n;
                    }
                    spec.Stops.Add(new SampleOrganStopSpec { Rank = rank, ManualIndex = 0, Name = label });
                }
                var built = SampleFolderOrganBuilder.Build(spec);
                built.Organ.OrganComments = "Solo per ascolto: contiene campioni originali, non distribuire.";
                Console.WriteLine("Scritto " + SampleFolderOrganBuilder.Save(built.Organ, output, spec.OrganName));
                break;
            }
            case "stereocopia":
                return StereoCopy.Run(args[1], Opt("--misure", "E:/Collaudo/Sintesi-da-capo/m-serina-p8.json"), output);
            case "fourier":
                return FourierOrgan.Run(output, args.Contains("--vivo"));
            case "fourier-completo":
                // --compatto fedele|ridotto (with --vivo): the stops written as copia.ripienoVivo instead of copia.json.gz, the organ named after it
                if (args.Contains("--compatto")) FourierFull.Compact = Opt("--compatto", "fedele");
                // --livelli-a-mano: Costa Serina's stops at the hand offsets used until 23 Nov 2026 instead of the level measured from the copies
                FourierFull.HandLevels = args.Contains("--livelli-a-mano");
                return FourierFull.Run(output, args.Contains("--pacchetto"), args.Contains("--vivo"));
            case "altezza":
            {
                // RipienoSintesi altezza <copia.json.gz | cartella di una copia | cartella con più copie> [--soglia 5]:
                // where each pipe of a copy sounds, read from its numbers alone (CopyPitch): attack, slow wandering, release
                var inv = CultureInfo.InvariantCulture;
                double limit = double.Parse(Opt("--soglia", "5"), inv);
                var files = File.Exists(args[1]) ? [args[1]] : Directory.GetFiles(args[1], "copia.json.gz", SearchOption.AllDirectories).Order().ToArray();
                if (files.Length == 0) { Console.Error.WriteLine("Nessuna copia.json.gz in " + args[1]); return 1; }
                int flagged = 0;
                foreach (string file in files)
                {
                    var rank = CompactCopy.ReadJson(file);
                    var read = rank.Pipes.Select(p => (p.Note, R: CopyPitch.Read(p, rank.Rate))).ToList();
                    string name = Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(file)))!;
                    var off = read.Where(r => r.R.Worst > limit).ToList();
                    flagged += off.Count;
                    Console.WriteLine($"{name}: {read.Count} canne, attacco mediano {read.Select(r => r.R.AttackCents).Order().ElementAt(read.Count / 2):+0.0;-0.0} cent, " +
                                      $"deriva lenta mediana {read.Select(r => r.R.DriftCents).Order().ElementAt(read.Count / 2):0.0}, {off.Count} oltre {limit:0.#} cent");
                    foreach (var (note, r) in off)
                        Console.WriteLine($"  nota {note}: attacco {r.AttackCents:+0.0;-0.0}, deriva lenta ±{r.DriftCents:0.0}, movimento rapido ±{r.FlutterCents:0.0}, rilascio {r.ReleaseCents:+0.0;-0.0} cent");
                }
                Console.WriteLine($"{files.Length} registri, {flagged} canne oltre {limit:0.#} cent.");
                return 0;
            }
            case "compatta":
            {
                // RipienoSintesi compatta <copia.json.gz | cartella> [--out file] [--ridotto] [--precisione dB] [--tolleranza passi] [--una-ogni N]:
                // the stop written for playing live and for shipping (CompactCopy), with how much it weighs and how far it is from the copy
                string from = Directory.Exists(args[1]) ? Path.Combine(args[1], "copia.json.gz") : args[1];
                var rank = CompactCopy.ReadJson(from);
                var start = args.Contains("--ridotto") ? CompactOptions.Reduced : CompactOptions.Faithful;
                var inv = System.Globalization.CultureInfo.InvariantCulture;
                var options = new CompactOptions(double.Parse(Opt("--precisione", start.PrecisionDb.ToString(inv)), inv),
                    double.Parse(Opt("--tolleranza", start.Tolerance.ToString(inv)), inv), int.Parse(Opt("--una-ogni", start.ShapeEvery.ToString(inv)), inv));
                string to = args.Contains("--out") ? output : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(from))!, CompactCopy.FileName);
                Console.WriteLine(Compacting.Write(rank, to, options, new FileInfo(from).Length));
                return 0;
            }
            case "pesi":
            {
                // RipienoSintesi pesi <copia.json.gz>: what weighs in a copy (JSON bytes per field, summed over its pipes), to shrink the format
                var rank = CompactCopy.ReadJson(args[1]);
                var totals = new SortedDictionary<string, long>();
                void Add(string key, object? value) { totals[key] = totals.GetValueOrDefault(key) + JsonSerializer.SerializeToUtf8Bytes(value).Length; }
                foreach (var p in rank.Pipes)
                {
                    foreach (var prop in typeof(PipeCopy).GetProperties().Where(x => x.Name != nameof(PipeCopy.Channels))) Add("pipe." + prop.Name, prop.GetValue(p));
                    foreach (var c in p.Channels) foreach (var prop in typeof(ChannelCopy).GetProperties()) Add("canale." + prop.Name, prop.GetValue(c));
                }
                long all = totals.Values.Sum();
                Console.WriteLine($"{rank.Pipes.Count} canne, {rank.Pipes[0].Channels.Count} canali, {rank.Pipes.Average(p => p.Channels[0].Amp.Length):0} armoniche in media, JSON {all / 1048576.0:0.0} MB");
                foreach (var kv in totals.OrderByDescending(k => k.Value)) Console.WriteLine($"  {kv.Key,-24} {kv.Value / 1048576.0,7:0.00} MB  {100.0 * kv.Value / all,5:0.0}%");
                return 0;
            }
            case "taglia":
            {
                // RipienoSintesi taglia "<cartella con A0>" --out cartella: one-file samples (attack + sustain + release, Hauptwerk style)
                // are split where the level starts falling for good: A0 = head, R0 = tail, so the measure sees a steady sustain
                string srcDir = Directory.Exists(Path.Combine(args[1], "A0")) ? Path.Combine(args[1], "A0") : args[1];
                Directory.CreateDirectory(Path.Combine(output, "A0")); Directory.CreateDirectory(Path.Combine(output, "R0"));
                foreach (string f in Directory.GetFiles(srcDir, "*.wav").Order())
                {
                    var w = Dsp.ReadWav(f);
                    var m = w.Mono();
                    int hop = w.Rate / 20, n = m.Length / hop;
                    var db = new double[n];
                    for (int i = 0; i < n; i++) { double acc = 0; for (int j = i * hop; j < (i + 1) * hop; j++) acc += m[j] * (double)m[j]; db[i] = 10 * Math.Log10(acc / hop + 1e-20); }
                    double steady = db.Skip(n / 4).Take(Math.Max(1, n / 4)).OrderBy(x => x).ElementAt(Math.Max(1, n / 4) / 2);
                    int cut = n;
                    while (cut > n / 3 && db[cut - 1] < steady - 1.5) cut--;
                    int frames = Math.Min(m.Length, cut * hop);
                    string name = Path.GetFileName(f);
                    float[][] Part(int a, int b) => w.Channels.Select(c => c[a..b]).ToArray();
                    Dsp.WriteWav24(Path.Combine(output, "A0", name), Part(0, frames), w.Rate, 60, null);
                    if (m.Length - frames > w.Rate / 10) Dsp.WriteWav24(Path.Combine(output, "R0", name), Part(frames, m.Length), w.Rate, 60, null);
                    Console.WriteLine($"  {name}: sostegno {frames / (double)w.Rate:0.0} s, rilascio {(m.Length - frames) / (double)w.Rate:0.0} s");
                }
                break;
            }
            case "stereosim":
            {
                CopyCommand.Shift = CopyCommand.ParseShift(Opt("--trasponi", "0"));
                // RipienoSintesi stereosim "<copia mono>" --out cartella: trial of a better simulated stereo, on WAVs, to be heard before the engine is touched
                int code = StereoSim.Run(args[1], output, double.Parse(Opt("--forza", "0.5")), double.Parse(Opt("--coda", "250")), double.Parse(Opt("--larghezza", "0.7")), Array.IndexOf(args, "--originale") >= 0 ? Opt("--originale", "") : null);
                Console.WriteLine($"Fatto in {(DateTime.Now - started).TotalSeconds:0.0} s.");
                return code;
            }
            case "copia":
            {
                // RipienoSintesi copia "<cartella registro con A0/R0>" --out cartella: the synthetic copy of a real stop, checked against it
                CopyCommand.SeedShift = int.Parse(Opt("--seme", "0"));
                CopyCommand.Shift = CopyCommand.ParseShift(Opt("--trasponi", "0"));
                CopyCommand.LifeGain = double.Parse(Opt("--vita", "1"));
                CopyCommand.Mono = args.Contains("--mono");
                int code = CopyCommand.Run(args[1], output, Opt("--nome", "Principale"), double.Parse(Opt("--piedi", "8")), Array.IndexOf(args, "--solo") >= 0 ? Opt("--solo", "") : null);
                Console.WriteLine($"Fatto in {(DateTime.Now - started).TotalSeconds:0.0} s.");
                return code;
            }
            case "vivo":
                // RipienoSintesi vivo "<cartella di una copia>" --out cartella: tables and harmonics-only pipes the live generator is checked against
                CopyCommand.SeedShift = int.Parse(Opt("--seme", "0"));
                // --leggero [dB] = the light endless movements for playing; --confronta = after the cargo test, life and image against the WAV
                if (args.Contains("--leggero")) LiveCommand.FloorDb = double.TryParse(Opt("--leggero", ""), out double floor) ? floor : 60;
                LiveCommand.Compare = args.Contains("--confronta");
                return LiveCommand.Run(args[1], output, Opt("--nome", "Principale"), Array.IndexOf(args, "--solo") >= 0 ? Opt("--solo", "") : null);
            case "ab-vivo":
                // RipienoSintesi ab-vivo "<cartella di una copia>" --out cartella: organ with the copy's WAVs and the same stop played live, to compare by ear
                return LiveOrganCommand.Run(Path.GetFullPath(args[1]), output, int.Parse(Opt("--seme", "0")), int.Parse(Opt("--da", "36")), int.Parse(Opt("--tasti", "50")));
            case "soffio":
                // RipienoSintesi soffio "<cartella di una copia>" --out cartella: the same stop with the breath made as the live engine will, to be heard
                CopyCommand.SeedShift = int.Parse(Opt("--seme", "0"));
                BreathCommand.AgainstMeasure = args.Contains("--misure");
                BreathCommand.Without = args.Contains("--senza");
                return BreathCommand.Run(args[1], output, Opt("--nome", "Principale"), double.Parse(Opt("--piedi", "8")), Array.IndexOf(args, "--solo") >= 0 ? Opt("--solo", "") : null);
            case "organo":
                return ItalianOrgan.Run(args, output);
            case "console":
                return ItalianOrgan.ConsoleOnly(output);
            case "ridisegna-registri":   // ridisegna-registri <organo.ripienoSintesi>: lit knobs into an organ already made
                return ItalianOrgan.RedrawKnobs(args[1]);
            case "intonazione":
            {
                // Pitch of every WAV of a folder by Ripieno's own detector, to check the measure (or the synthesis)
                foreach (string f in Directory.GetFiles(args[1], "*.wav").Where(f => !f.Contains("rilascio")).Order())
                {
                    int note = int.Parse(Path.GetFileName(f)[..3]);
                    double nominal = 440 * Math.Pow(2, (note - 69) / 12.0);
                    double? hz = new Ripieno.Core.Audio.SamplePitchDetector().Detect(f, nominal, 150);
                    Console.WriteLine($"  {note}: {(hz is double h ? $"{h:0.00} Hz {1200 * Math.Log2(h / nominal):+0.0;-0.0} cent" : "non misurato")}");
                }
                break;
            }
            case "livello":
            {
                // RMS every 100 ms of one WAV, to see how the sound settles after the attack
                var w = Dsp.ReadWav(args[1]);
                var m = w.Mono();
                var line = new List<string>();
                for (int i = 0; i + w.Rate / 10 <= m.Length; i += w.Rate / 10)
                {
                    double acc = 0;
                    for (int j = i; j < i + w.Rate / 10; j++) acc += m[j] * (double)m[j];
                    line.Add($"{10 * Math.Log10(acc / (w.Rate / 10) + 1e-20):0.0}");
                }
                Console.WriteLine(string.Join(" ", line));
                break;
            }
            case "paragona":
            {
                // Two measures side by side, per octave of frequency: harmonics (steady) and noise, second minus first, in dB
                var a = JsonSerializer.Deserialize<RankMeasure>(File.ReadAllText(args[1]))!;
                var b = JsonSerializer.Deserialize<RankMeasure>(File.ReadAllText(args[2]))!;
                double[] edges = [44, 88, 177, 354, 707, 1414, 2828, 5657, 11314, 22000];
                Console.WriteLine("nota  armonici per ottava (63..16k, dB B-A)                          | rumore per ottava | attacco max");
                foreach (var pa in a.Pipes)
                {
                    var pb = b.Pipes.FirstOrDefault(p => p.Note == pa.Note);
                    if (pb == null) continue;
                    double Band(PipeMeasure p, int o)
                    {
                        double e = 0;
                        for (int k = 0; k < p.AmpL.Length; k++)
                        {
                            double f = (k + 1) * p.F0;
                            if (f >= edges[o] && f < edges[o + 1]) e += p.AmpL[k] * p.AmpL[k] + p.AmpR[k] * p.AmpR[k];
                        }
                        return e;
                    }
                    double NoiseBand(PipeMeasure p, int o) => Enumerable.Range(0, p.Noise.Length)
                        .Where(i => Measure.BandCentres[i] >= edges[o] && Measure.BandCentres[i] < edges[o + 1]).Sum(i => p.Noise[i]);
                    string H = string.Join(" ", Enumerable.Range(0, 9).Select(o =>
                    {
                        double x = Band(pa, o), y = Band(pb, o);
                        return x > 1e-14 && y > 1e-14 ? $"{10 * Math.Log10(y / x),5:+0.0;-0.0}" : "    .";
                    }));
                    string N = string.Join(" ", new[] { 2, 4, 6, 8 }.Select(o => $"{10 * Math.Log10((NoiseBand(pb, o) + 1e-20) / (NoiseBand(pa, o) + 1e-20)),5:+0.0;-0.0}"));
                    double Peak(PipeMeasure p) => p.Attack.Length > 0 ? p.Attack[0].Max() : 0;
                    Console.WriteLine($"{pa.Note,4}  {H} | {N} | {Peak(pa):0.00} {Peak(pb):0.00}");
                }
                break;
            }
            case "stereo":
            {
                // Left/right correlation of the sustained part of each WAV: the synthesis must not turn the image inside out
                var all = new List<double>();
                foreach (string f in Directory.GetFiles(args[1], "*.wav").Where(f => !f.Contains("rilascio")).Order())
                {
                    var w = Dsp.ReadWav(f);
                    int a = w.Frames / 3, b = w.Frames - w.Rate / 20;
                    double lr = 0, ll = 0, rr = 0;
                    for (int i = a; i < b; i++) { double l = w.Channels[0][i], r = w.Channels[1][i]; lr += l * r; ll += l * l; rr += r * r; }
                    double c = lr / Math.Sqrt(ll * rr + 1e-30);
                    all.Add(c);
                    Console.WriteLine($"  {Path.GetFileName(f)}: {c:+0.00;-0.00}");
                }
                Console.WriteLine($"  media {all.Average():+0.00;-0.00}");
                break;
            }
            case "confronto":
            {
                // A/B organ for listening only, NEVER to ship: the synthetic stop and the original one (retuned to 440) on one keyboard
                //   RipienoSintesi confronto "cartella registro originale" "cartella organo sintetico" --out cartella
                string synthStops = args[2];
                Directory.CreateDirectory(output);
                var spec = new SampleOrganSpec { RootFolder = output, OrganName = "Confronto sintetico - originale", CorrectDetectedPitch = true };
                spec.Manuals.Add(new SampleOrganManualSpec { Name = "Grand'Organo", FirstMidiNote = int.Parse(Opt("--da", "36")), KeyCount = int.Parse(Opt("--tasti", "56")) });
                var rank = JsonSerializer.Deserialize<RankMeasure>(File.ReadAllText(Path.Combine(synthStops, "misure.json")))!;
                string orig = Path.Combine(output, "Originale");
                var original = new ScannedRank { Name = "Principale", FootageText = "8'", Footage = 8, FolderPath = orig };
                Directory.CreateDirectory(orig);
                foreach (var p in rank.Pipes)
                {
                    string name = Directory.GetFiles(Path.Combine(args[1], "A0"), $"{p.Note:000}*.wav")[0];
                    string a = Path.Combine(orig, $"{p.Note:000}.wav"), r = Path.Combine(orig, $"{p.Note:000}-rilascio.wav");
                    File.Copy(name, a, true);
                    string rel = Path.Combine(args[1], "R0", Path.GetFileName(name));
                    var note = new ScannedNote { MidiNote = p.Note, AttackPath = a, Source = SampleNoteSource.PitchDetection, CentsOffset = p.Cents };
                    if (File.Exists(rel)) { File.Copy(rel, r, true); note.ReleasePaths.Add(r); }
                    original.Notes[p.Note] = note;
                }
                string synth = Path.Combine(output, "Sintetico");
                var synthetic = new ScannedRank { Name = "Principale", FootageText = "8'", Footage = 8, FolderPath = synth };
                Directory.CreateDirectory(synth);
                string stopDir = Directory.GetDirectories(synthStops)[0];
                foreach (string f in Directory.GetFiles(stopDir, "*.wav").Where(f => !f.Contains("rilascio")))
                {
                    int note = int.Parse(Path.GetFileName(f)[..3]);
                    string a = Path.Combine(synth, Path.GetFileName(f)), r = Path.Combine(synth, $"{note:000}-rilascio.wav");
                    File.Copy(f, a, true);
                    var n = new ScannedNote { MidiNote = note, AttackPath = a, Source = SampleNoteSource.FileName };
                    string rel = Path.Combine(stopDir, $"{note:000}-rilascio.wav");
                    if (File.Exists(rel)) { File.Copy(rel, r, true); n.ReleasePaths.Add(r); }
                    synthetic.Notes[note] = n;
                }
                spec.BorrowNearestSample = true;
                spec.MaxBorrowSemitones = 6;
                spec.Stops.Add(new SampleOrganStopSpec { Rank = synthetic, ManualIndex = 0, Name = "Principale 8' sintetico" });
                spec.Stops.Add(new SampleOrganStopSpec { Rank = original, ManualIndex = 0, Name = $"Principale 8' {Opt("--riferimento", "Azzio")}" });
                var built = SampleFolderOrganBuilder.Build(spec);
                built.Organ.OrganComments = "Solo per ascolto: contiene campioni originali, non distribuire.";
                string path = SampleFolderOrganBuilder.Save(built.Organ, output, spec.OrganName);
                foreach (string w in built.Warnings) Console.WriteLine("  avviso: " + w);
                Console.WriteLine("Scritto " + path);
                break;
            }
            default: Console.Error.WriteLine("Comando sconosciuto: " + args[0]); return 2;
        }
        Console.WriteLine($"Fatto in {(DateTime.Now - started).TotalSeconds:0.0} s.");
        return 0;
    }

    private static void Report(RankMeasure rank)
    {
        Console.WriteLine($"Misurate {rank.Pipes.Count} canne di «{rank.Source}» ({rank.Rate} Hz).");
        foreach (var p in rank.Pipes.Where((_, i) => i % 6 == 0))
            Console.WriteLine($"  {p.Note}: {p.F0,8:0.00} Hz {p.Cents,7:+0.0;-0.0} cent, {p.AmpL.Length,3} armonici, " +
                              $"tremolio {p.AmpWobble * 100:0.00}% / {p.PitchWobbleCents:0.00} cent, rilascio {p.ReleaseNoise.Length * Measure.ReleaseHop / (double)rank.Rate:0.0} s");
        Console.WriteLine($"  intonazione media {rank.Pipes.Average(p => p.Cents):+0.0;-0.0} cent dal temperamento equabile a 440 Hz");
    }

    private static void Generate(RankMeasure rank, string folder, string name, double feet, int first, int keys, string organName, bool dataOnly)
    {
        string footage = feet == Math.Floor(feet) ? $"{feet:0}'" : $"{feet}'";
        string stopFolder = Path.Combine(folder, $"{name} {feet:0.##}");
        Directory.CreateDirectory(stopFolder);
        var synth = new SynthRank { Name = name, Measure = rank };
        var voices = new Synth.Voice[keys];
        for (int k = 0; k < keys; k++) voices[k] = SynthesizedSamples.Voice(synth, first + k);
        // One scale for the whole rank, only down, so the loudest pipe peaks at -1 dB
        double peak = voices.SelectMany(v => v.Sustain.Concat(v.Release)).Max(ch => ch.Length > 0 ? ch.Max(Math.Abs) : 0);
        synth.Scale = Math.Round(Math.Min(1, 0.89 / Math.Max(peak, 1e-9)), 6);
        // The description is what the organ ships: the import makes the WAVs from it (SynthesizedSamples)
        File.WriteAllText(Path.Combine(stopFolder, SynthesizedSamples.FileName), JsonSerializer.Serialize(synth, Json));
        foreach (string old in Directory.GetFiles(stopFolder, "*.wav")) File.Delete(old);

        var scanned = new ScannedRank { Name = name, FootageText = footage, Footage = feet, FolderPath = stopFolder, RelativeFolder = Path.GetFileName(stopFolder) };
        foreach (var v in voices)
        {
            string attack = Path.Combine(stopFolder, $"{v.Note:000}.wav");
            string release = Path.Combine(stopFolder, $"{v.Note:000}{SynthesizedSamples.ReleaseSuffix}.wav");
            if (!dataOnly)
            {
                foreach (var ch in v.Sustain.Concat(v.Release)) for (int i = 0; i < ch.Length; i++) ch[i] *= (float)synth.Scale;
                Dsp.WriteWav24(attack, v.Sustain, v.Rate, v.Note, (v.LoopStart, v.LoopEnd));
                if (v.Release.Length > 0) Dsp.WriteWav24(release, v.Release, v.Rate, v.Note, null);
            }
            var note = new ScannedNote { MidiNote = v.Note, AttackPath = attack, Source = SampleNoteSource.FileName };
            if (v.Release.Length > 0) note.ReleasePaths.Add(release);
            scanned.Notes[v.Note] = note;
        }

        var spec = new SampleOrganSpec { RootFolder = folder, OrganName = organName };
        spec.Manuals.Add(new SampleOrganManualSpec { Name = "Grand'Organo", FirstMidiNote = first, KeyCount = keys });
        spec.Stops.Add(new SampleOrganStopSpec { Rank = scanned, ManualIndex = 0, Name = $"{name} {footage}" });
        var built = SampleFolderOrganBuilder.Build(spec);
        built.Organ.OrganBuilder = "Ripieno (sintesi)";
        built.Organ.OrganComments = $"Suono sintetizzato da Ripieno; parametri misurati da «{rank.Source}».";
        string path = SampleFolderOrganBuilder.Save(built.Organ, folder, organName);
        foreach (string w in built.Warnings) Console.WriteLine("  avviso: " + w);
        long bytes = new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        Console.WriteLine($"Scritto {path}: {keys} canne, {(dataOnly ? "solo dati" : "con i WAV")}, {bytes / 1048576.0:0.0} MB in tutto, scala {20 * Math.Log10(synth.Scale):+0.0;-0.0} dB.");
    }
}
