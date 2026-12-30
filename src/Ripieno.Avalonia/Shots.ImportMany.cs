using System.IO.Compression;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Ripieno.Avalonia.Pages;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Parsing.Go;
using Ripieno.Player;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Loading.Composition;
using Ripieno.Player.Engine.Loading.Import;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

internal static partial class Shots
{
    /// <summary>
    /// Several organs really imported in one go (27 Dec 2026): two zipped organs, a file that is no archive between them and a
    /// composition put first that needs one of the two. Everything in a temporary folder; run only with a work folder of its
    /// own (RIPIENO_CARTELLA_LAVORO), or the composition would end among the user's.
    /// </summary>
    private static async Task ImportManyWorks()
    {
        if (Environment.GetEnvironmentVariable("RIPIENO_CARTELLA_LAVORO") is not { Length: > 0 })
        {
            Console.WriteLine("importa più organi: saltato (serve RIPIENO_CARTELLA_LAVORO)");
            return;
        }
        string root = Path.Combine(Path.GetTempPath(), "RipienoScatti", "PiuOrgani-" + Guid.NewGuid().ToString("N")), caches = Path.Combine(root, "cache");
        Directory.CreateDirectory(caches);
        bool settingsBefore = PlayerSettings.ReadOnly, prefsBefore = LibraryPrefs.ReadOnly;
        PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;
        try
        {
            string one = ZippedOrgan(root, "Uno"), two = ZippedOrgan(root, "Due"), broken = Path.Combine(root, "Rotto.zip");
            File.WriteAllText(broken, "non sono un archivio");
            string mix = Path.Combine(root, "Mista" + OrganComposition.Extension);
            var composition = new OrganComposition { Name = "Mista" };
            composition.Sources.Add(new CompositionSource { Id = "F01", OrganName = "Due", Cache = @"D:\Altrove\Due" + WholeOrganPack.Extension });
            composition.Write(mix);
            var organs = OrganImportFlow.InOrder(OrganImporter.SetsOf([mix, one, broken, two]));
            var window = new MainWindow(new PlayerSettings { PackagesFolder = caches });
            var work = window.ImportManyAsync(organs);
            string said = "";
            for (int i = 0; i < 300 && !work.IsCompleted; i++)
            {
                await Task.Delay(100);
                if (window.Content is not Control content) continue;
                var ok = content.GetVisualDescendants().OfType<Button>().LastOrDefault(b => Equals(b.Content, L.T("Va bene")));
                if (ok == null) continue;
                said = string.Join("\n", global::Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(content).OfType<TextBlock>().Select(t => t.Text).Where(t => t?.Contains('•') == true));
                ok.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            }
            string taken = OrganComposition.All(OrganSession.WorkFolder).FirstOrDefault(f => Path.GetFileName(f).StartsWith("Mista", StringComparison.Ordinal)) ?? "";
            bool both = File.Exists(Path.Combine(caches, "Uno" + WholeOrganPack.Extension)) && File.Exists(Path.Combine(caches, "Due" + WholeOrganPack.Extension));
            bool linked = taken.Length > 0 && OrganComposition.Read(taken).Sources[0].Cache == Path.Combine(caches, "Due" + WholeOrganPack.Extension);
            bool told = said.Contains("• Uno") && said.Contains("• Due") && said.Contains("• Mista") && said.Contains("• Rotto: ");
            Console.WriteLine($"importa più organi: finito {work.IsCompletedSuccessfully}, due cache {both}, composizione legata {linked}, riassunto {told}: {(work.IsCompletedSuccessfully && both && linked && told ? "ok" : "SBAGLIATO " + work.Exception + said)}");
        }
        finally
        {
            PlayerSettings.ReadOnly = settingsBefore;
            LibraryPrefs.ReadOnly = prefsBefore;
            try { Directory.Delete(root, recursive: true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>
    /// Real archives imported in the real window (29 Dec 2026): RIPIENO_SCATTI_IMPORTA = the files, «|» between two organs. Each
    /// question is written, drawn into the folder and answered: the tuning of the first organ «Come registrato», of the others the
    /// last answer. Then what each organ starts with is said. Settings of its own, a work folder of its own.
    /// </summary>
    private static async Task ImportRealWorks(string folder)
    {
        if (Environment.GetEnvironmentVariable("RIPIENO_SCATTI_IMPORTA") is not { Length: > 0 } given) return;
        if (Environment.GetEnvironmentVariable("RIPIENO_CARTELLA_LAVORO") is not { Length: > 0 } work) { Console.WriteLine("importazione vera: serve RIPIENO_CARTELLA_LAVORO"); return; }
        string caches = Path.Combine(work, "cache");
        Directory.CreateDirectory(caches);
        PlayerSettings.ReadOnly = LibraryPrefs.ReadOnly = true;
        var settings = new PlayerSettings { PackagesFolder = caches };
        var organs = given.Split('|').Select(f => (IReadOnlyList<string>)[f]).ToList();
        var window = new MainWindow(settings);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var job = window.ImportManyAsync(organs);
        int asked = 0, tunings = 0;
        while (!job.IsCompleted && clock.Elapsed.TotalMinutes < 12)
        {
            await Task.Delay(200);
            if (window.Content is not Control content) continue;
            var buttons = content.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Content is string).ToList();
            var recorded = buttons.FirstOrDefault(b => ((string)b.Content!).StartsWith(L.T("Come registrato"), StringComparison.Ordinal));
            var press = recorded != null ? tunings++ == 0 ? recorded : buttons.Last(b => ((string)b.Content!).StartsWith(L.T("Temperamento equabile"), StringComparison.Ordinal))
                : buttons.LastOrDefault(b => Equals(b.Content, L.T("Va bene")));
            if (press == null) continue;
            string words = string.Join(" / ", global::Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(content).OfType<TextBlock>().Select(t => t.Text).Where(t => t?.Length > 0));
            Console.WriteLine($"importazione vera, domanda {++asked} dopo {clock.Elapsed.TotalSeconds:0} s: [{string.Join("] [", buttons.Select(b => b.Content))}] premo «{press.Content}»: {(words.Length > 400 ? words[..400] : words)}");
            press.RaiseEvent(new global::Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(500);
        }
        Console.WriteLine($"importazione vera: finita {job.IsCompletedSuccessfully} in {clock.Elapsed.TotalSeconds:0} s, domande sull'accordatura {tunings}, cache {string.Join(", ", Directory.GetFiles(caches).Select(Path.GetFileName))}");
        // What the organs really start with: each loaded without a card
        foreach (string cache in Directory.GetFiles(caches, "*" + WholeOrganPack.Extension))
        {
            string organ = await Task.Run(() => OrganSession.OrganFileOf(cache));
            Console.WriteLine($"importazione vera, {Path.GetFileName(cache)}: temperamento «{settings.AudioFor(organ).Temperament}», vento dell'organo {OrganLoader.ReadOdf(organ).Wind != null}");
        }
    }

    /// <summary>An organ of one pipe (a second of a sine), zipped as a set is downloaded.</summary>
    private static string ZippedOrgan(string root, string name)
    {
        string folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        using (var wav = new NAudio.Wave.WaveFileWriter(Path.Combine(folder, "do.wav"), new NAudio.Wave.WaveFormat(48000, 16, 1)))
            for (int i = 0; i < 48000; i++) wav.WriteSample((float)(0.3 * Math.Sin(2 * Math.PI * 262 * i / 48000)));
        var organ = new GoOrgan { ChurchName = name, HasPedals = false };
        organ.WindchestGroups.Add(new GoWindchestGroup { Name = "Main" });
        var rank = new GoRank { Name = "Principale", NumberOfLogicalPipes = 1 };
        rank.Pipes.Add(new GoPipe { PipeNumber = 1, SamplePath = "do.wav" });
        organ.Ranks.Add(rank);
        var stop = new GoStop { Name = "Principale", NumberOfAccessiblePipes = 1 };
        stop.RankRefs.Add(new GoStopRankRef { RankNumber = 1 });
        var manual = new GoManual { Name = "Organo" };
        manual.Stops.Add(stop);
        organ.Manuals.Add(manual);
        new OdfWriter().Write(organ, Path.Combine(folder, name + ".organ"));
        string zip = folder + ".zip";
        ZipFile.CreateFromDirectory(folder, zip);
        return zip;
    }
}
