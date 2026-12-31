using System.Diagnostics;
using System.Globalization;
using Ripieno.OrganCheck;

// RipienoCheck: carica un organo vero, lo suona senza scheda audio e scrive un rapporto (docs/COLLAUDO.md).
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length > 0 && args[0] == "importa") return ImportCheck.Run(args);
if (args.Length > 0 && args[0] == "immagini") return ImageCheck.Run(args);
if (args.Length > 0 && args[0] == "sintetico") return Synthetic.Run(args);
if (args.Length > 0 && args[0] == "componi") return ComposeCheck.Run(args);
// fourier <pacchetto .ripienoCache> [ridotto] [--tutto-vivo] [--cache <cartella>]: the Fourier cache made as «Crea…» makes it, timed;
// --tutto-vivo: a pipe that cannot be copied takes the nearest live one of its rank instead of keeping its samples
if (args.Length > 1 && args[0] == "fourier")
    return FourierMake.Run(args[1], args.Contains("ridotto") ? Ripieno.Player.Engine.Loading.Import.CacheKind.FourierReduced : Ripieno.Player.Engine.Loading.Import.CacheKind.FourierFaithful,
        Array.IndexOf(args, "--cache") is int c and >= 0 ? args[c + 1] : Path.Combine(Path.GetTempPath(), "ripieno-check-fourier-cache"), args.Contains("--tutto-vivo"));

CheckOptions o;
try
{
    if (args.Length == 0 || args[0] is "-h" or "--help" or "help") { Console.WriteLine(CheckOptions.Usage); return 2; }
    o = CheckOptions.Parse(args);
}
catch (Exception ex) when (ex is ArgumentException or FormatException)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine("RipienoCheck --help per l'elenco dei comandi.");
    return 2;
}

if (o.Command == "confronta") return PieceCompare.Run(o.Wavs);
if (o.Command == "confronta-campioni") return PieceCompare.RunSamples(o.Wavs);
if (o.Command == "confronta-canne") return PipeCompare.Run(o.Wavs);
if (o.Command == "alterna") return PieceCompare.RunAlternate(o.Wavs, o.Seconds, o.OutDir);

if (o.Command == "estrai")
{
    try { return Extract.Run(o); }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
    {
        Console.Error.WriteLine(ex.Message);
        return 2;
    }
}

string folder = o.OutDir ?? Path.Combine(Environment.CurrentDirectory, "collaudo",
    $"{Path.GetFileNameWithoutExtension(o.OrganPath)}-{DateTime.Now:yyyyMMdd-HHmmss}");
// A Ripieno package is opened as the app opens it, in a folder of its own (never the app's Aperti, which it tidies)
if (o.OrganPath.EndsWith(Ripieno.Player.Engine.Loading.WholeOrganPack.Extension, StringComparison.OrdinalIgnoreCase))
{
    string package = o.OrganPath;
    string cache = Path.Combine(Path.GetTempPath(), "ripieno-check-pacchetti");
    o.OrganPath = Ripieno.Player.Engine.Loading.WholeOrganPack.Unpack(o.OrganPath, cache);
    Console.WriteLine("Organo aperto dal pacchetto: " + o.OrganPath);
    if (o.Command == "grandorgue") return GrandOrgueExport.Run(o, package);
}
// A composition (28 Nov 2026) is opened as the app opens it: its working .organ reads the samples from the source caches
else if (Ripieno.Player.Engine.Loading.Composition.OrganComposition.Is(o.OrganPath))
{
    string cache = Path.Combine(Path.GetTempPath(), "ripieno-check-pacchetti");
    o.OrganPath = Ripieno.Player.Engine.Loading.Composition.CompositionBuilder.Unpack(o.OrganPath, cache);
    Console.WriteLine("Composizione aperta: " + o.OrganPath);
}
Directory.CreateDirectory(folder);
var report = new Report();
var clock = Stopwatch.StartNew();
try
{
    if (o.Command is "microfoni")
    {
        Ripieno.Player.Engine.Sound.PerspectiveAnalyzer.CheckPipes = 300;
        Ripieno.Player.Engine.Sound.PerspectiveAnalyzer.MixChecked = true;
        Ripieno.Player.Engine.Sound.PerspectiveAnalyzer.CheckSeeds = 3;   // the verdict is of the simulator, not of one noise
        Ripieno.Player.Engine.Sound.PerspectiveAnalyzer.CheckCached = true;   // also on an organ whose microphones were measured before
    }
    // Offline checks render faster than real time: samples read on demand are decoded at once there (perf goes in real time)
    Ripieno.Player.Engine.Loading.DemandSamples.Offline = true;
    var rig = OrganRig.Load(o, report);
    if (o.Command is "pipes" or "all") PipeCheck.Run(rig, o, report);
    if (o.Command is "play" or "all") PlayCheck.Run(rig, o, report, folder);
    if (o.Command is "perf" or "all") PerfCheck.Run(rig, o, report);
    if (o.Command is "microfoni") { if (o.Recipe) MicCheck.RunRecipe(rig, report, folder); else if (o.FarMicrophone) MicCheck.RunFar(rig, report); else MicCheck.Run(rig, report); }
    if (o.Command is "cassa") SwellCheck.Run(rig, o, report, folder);
    if (o.Command is "surround") SurroundCheck.Run(rig, o, report);
    if (o.Command is "pronte") ReadyMadeCheck.Run(rig, report, folder);
    if (o.Command is "corsie") LaneCount.Run(rig, o, report);
    if (rig.Loaded.Demand is { } demand)
    {
        // Samples read on demand: a frame played as silence because the whole sample came late is a gap in the sound
        report.Text("Campioni su richiesta", ["- " + demand]);
    }
}
catch (Exception ex)
{
    report.Add(Verdict.Fail, "errore", ex.GetType().Name + ": " + ex.Message);
    report.Section("exception", ex.ToString());
    report.Write(folder, o, clock.Elapsed);
    Console.Error.WriteLine(ex);
    return 2;
}
report.Write(folder, o, clock.Elapsed);
Console.WriteLine();
Console.WriteLine($"Esito {Report.Label(report.Worst)} in {clock.Elapsed.TotalSeconds:0} s. Rapporto: {Path.Combine(folder, "report.md")}");
return report.Worst == Verdict.Fail ? 1 : 0;
