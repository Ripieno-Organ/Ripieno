using Avalonia.Controls;
using Ripieno.Avalonia.Pages;
using Ripieno.Player;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Engine.Model;
using Ripieno.Player.Services;

namespace Ripieno.Avalonia;

/// <summary>
/// The pages of «Liturgia» and «Prove» for <c>--scatti</c> (see <see cref="Shots"/>): a sample repertoire made in memory
/// (never saved), a canto copied from the test data into the temporary folder, the boxes of the Liturgia, and the stand
/// with that canto on a silent organ made in memory.
/// </summary>
internal static class LiturgyShots
{
    /// <summary>The pages that need no organ: the empty stand, the boxes, «Prove» before a canto is chosen.</summary>
    public static (string Name, Func<Control> Make)[] Pages(OrganSession bare) =>
    [
        ("liturgia - leggio vuoto", () => new PageHost(new LiturgyPage(bare, Buttons(), Sample()).View)),
        ("liturgia - nuovo repertorio", () => Shots.Over(CelebrationBox.Create(_ => { }))),
        ("liturgia - momenti", () => Shots.Over(MomentsBox.Create(null, Sample(), () => { }, () => { }))),
        ("liturgia - scegli canto", () => Shots.Over(CantoPickerBox.Create("Comunione", Archive(), null, "Natale (giorno)", canOpenCanti: true, _ => { }))),
        ("liturgia - scegli canto, cartella", () => Shots.Over(CantoPickerBox.Create("Comunione", Archive(), Archive()[0].Path, "Domenica", canOpenCanti: false, _ => { }))),
        ("prove - vuota", () => new PageHost(new RehearsalPage(bare, RehearsalButtons()).View)),
        .. StandPages(),
    ];

    /// <summary>
    /// A canto on the stand of the Liturgia, and on «Prove», played by a silent organ made in memory (no samples, no
    /// sound card: the stand only needs the keyboards), so these pages are drawn also when the PC has no RAM to spare.
    /// </summary>
    private static (string Name, Func<Control> Make)[] StandPages()
    {
        if (Canto() is not { } canto) return [];
        return
        [
            ("liturgia - leggio", () =>
            {
                var repertoire = Sample();
                var page = new LiturgyPage(SilentSession(), Buttons(), repertoire);
                page.Stand(repertoire.Items.First(i => i.Path == canto));
                return new PageHost(page.View);
            }),
            ("prove - canto", () =>
            {
                var page = new RehearsalPage(SilentSession(), RehearsalButtons());
                _ = page.Open(canto);
                return new PageHost(page.View);
            }),
        ];
    }

    /// <summary>A session holding a small silent organ: two manuals and pedal, a few stops on one rank.</summary>
    internal static OrganSession SilentSession()
    {
        var organ = new GoOrgan { HasPedals = true, ChurchName = "Prova" };
        organ.WindchestGroups.Add(new GoWindchestGroup());
        var rank = new GoRank { Name = "R", NumberOfLogicalPipes = 61 };
        for (int i = 1; i <= 61; i++) rank.Pipes.Add(new GoPipe { PipeNumber = i, SamplePath = $"p{i}.wav" });
        organ.Ranks.Add(rank);
        foreach (var (name, keys, stops) in new[] { ("Pedale", 30, new[] { "Subbasso 16" }), ("Grand'organo", 61, new[] { "Principale 8", "Ottava 4" }), ("Espressivo", 61, new[] { "Bordone 8", "Oboe 8" }) })
        {
            var manual = new GoManual { Name = name, NumberOfLogicalKeys = keys, NumberOfAccessibleKeys = keys };
            foreach (string stopName in stops)
            {
                var stop = new GoStop { Name = stopName, NumberOfAccessiblePipes = 61 };
                stop.RankRefs.Add(new GoStopRankRef { RankNumber = 1, FirstPipeNumber = 1, FirstAccessibleKeyNumber = 1 });
                manual.Stops.Add(stop);
            }
            organ.Manuals.Add(manual);
        }
        return OrganSession.Drawing(organ, PlayerSettings.Load());
    }

    private static Button[] RehearsalButtons() => [Look.Button(L.T("Liturgia")), Look.Button(L.T("‹ Torna alla console"), primary: true)];

    internal static Button[] Buttons() => [Look.Button(L.T("Prove")), Look.Button(L.T("‹ Torna alla console"), primary: true)];

    /// <summary>A real canto of the test data (stanzas, words), copied to the temporary folder; null when the sources are not beside the program.</summary>
    private static string? Canto()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            string source = Path.Combine(dir.FullName, "tests", "Ripieno.Player.Tests", "Data", "MiraIlTuoPopolo.cantoRipieno");
            if (!File.Exists(source)) continue;
            string folder = Path.Combine(Path.GetTempPath(), "RipienoScatti", "Liturgia");
            Directory.CreateDirectory(folder);
            string copy = Path.Combine(folder, "Mira il tuo popolo" + CantoPackage.Extension);
            File.Copy(source, copy, overwrite: true);
            return copy;
        }
        return null;
    }

    /// <summary>A Sunday of Advent with its usual moments, some with a canto: one real, one played, one still to set up.</summary>
    private static Repertoire Sample()
    {
        var repertoire = Celebrations.NewRepertoire("Domenica 3 di Avvento", Celebrations.Find("Avvento") ?? Celebrations.All[0]);
        var items = repertoire.Items;
        if (Canto() is { } canto && items.Count > 2)
        {
            items[0].Path = canto;
            items[1].Path = Path.Combine(Path.GetTempPath(), "RipienoScatti", "Liturgia", "Kyrie della Missa de Angelis.mid");
            items[^1].Path = canto;
            items[^1].SetDone(true, DateTime.Today);
        }
        return repertoire;
    }

    /// <summary>The confirmed cantos of a moment, as the archive lists them (no files needed to draw the picker).</summary>
    private static IReadOnlyList<CantoEntry> Archive()
    {
        string root = Path.Combine(Path.GetTempPath(), "RipienoScatti", "Canti", "Comunione");
        CantoEntry Entry(string group, string title, string? from = null) => new(Path.Combine(root, group, title + CantoPackage.Extension), title, group, from);
        return
        [
            Entry("Tutto l'anno", "Dell'aurora tu sorgi"), Entry("Tutto l'anno", "Magnificat"), Entry("Tutto l'anno", "Pange lingua"),
            Entry("Tutto l'anno", "Iesu dulcis memoria"), Entry("Natale (giorno)", "Alma Redemptoris"), Entry("Natale (giorno)", "Tu scendi dalle stelle"),
            Entry("Quaresima", "Ubi caritas"), Entry("", "Adoro te devote"), Entry("", "Lauda Sion", "Ingresso"),
        ];
    }
}
