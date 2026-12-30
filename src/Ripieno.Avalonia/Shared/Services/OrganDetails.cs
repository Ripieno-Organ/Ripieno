using System.IO;
using System.IO.Compression;
using Ripieno.Core.Models.Go;
using Ripieno.Player.Engine.Loading;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Services;

/// <summary>
/// The column of the chosen organ on the home page (keyboards, stops, ranks, memory): read once, shown by both programs
/// (WPF MainWindow, Avalonia MainWindow.Home).
/// </summary>
public sealed record OrganDetails(string? ChurchName, string Keyboards, int Stops, int Ranks, string Memory)
{
    /// <summary>What the user must know before loading it (an organ converted by an older converter: HwConversionLevel), or null.</summary>
    public string? Notice { get; init; }

    /// <summary>Reads the organ (slow: the samples are measured); call it off the UI thread.</summary>
    public static OrganDetails Read(string path, OrganLoad load)
    {
        if (Ripieno.Core.Synthesis.SynthesizedOrgan.Is(path)) return ReadSynthesized(path);
        string organ = OrganSession.OrganFileOf(path);
        var odf = OrganLoader.ReadOdf(organ);
        var plan = MicrophoneSelection.Measure(organ, odf);
        double gb = plan.Estimate(plan.Complete(load.Microphones), load.Cost) / 1073741824.0;
        return Of(odf, load.Chosen ? L.F("~{0:0.0} GB (con le impostazioni di caricamento)", gb) : L.F("~{0:0.0} GB (da scegliere al primo caricamento)", gb))
            with { Notice = HwConversionLevel.IsOld(odf.HeaderComments, File.GetLastWriteTimeUtc(path)) ? HwConversionLevel.Notice : null };
    }

    /// <summary>
    /// The ranks are counted by their owner, <see cref="OrganRanks"/>, as the load does: the [Rank] sections alone miss the
    /// stops that hold their own pipes (22 Dec 2026: Bureå Extended said 8 ranks for 68 stops, the load 72).
    /// </summary>
    internal static OrganDetails Of(GoOrgan odf, string memory) =>
        new(odf.ChurchName, KeyboardsText(odf), ConsoleStops(odf), new OrganRanks(odf).Ranks.Count, memory);

    /// <summary>
    /// A demo not prepared yet (.ripienoSintesi, «da preparare»): its .organ read from inside the file, no samples to measure
    /// (they are made by the import). 19 Nov 2026: the card was read as a .organ and the column stayed on «…».
    /// </summary>
    private static OrganDetails ReadSynthesized(string path)
    {
        string temp = Path.Combine(Path.GetTempPath(), $"ripieno-demo-{Environment.ProcessId}-{Guid.NewGuid():N}.organ");
        try
        {
            using (var zip = System.IO.Compression.ZipFile.OpenRead(path))
            {
                var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith(".organ", StringComparison.OrdinalIgnoreCase) && !e.FullName.Contains('/'))
                    ?? throw new InvalidDataException("Nessun .organ dentro " + path);
                entry.ExtractToFile(temp);
            }
            var odf = new Ripieno.Core.Parsing.Go.OdfReader().Read(temp);
            return Of(odf, L.T("da preparare: i suoni si creano al primo caricamento"));
        }
        finally { try { File.Delete(temp); } catch (IOException) { } }
    }

    /// <summary>
    /// «3 tastiere e pedaliera» (7 Nov 2026, user: the card said «1, 2, 3, 4», four keyboards, for three and a pedalboard),
    /// with the names when the organ gives real ones (Grand Orgue, Positif…) and not just numbers.
    /// </summary>
    /// <summary>The console's keyboards only (ConsoleKeyboards): helper manuals of the ODF are not counted (Norrfjärden: 3 + pedal, not 11).</summary>
    public static string KeyboardsText(Ripieno.Core.Models.Go.GoOrgan odf)
    {
        var console = Ripieno.Core.Models.Go.ConsoleKeyboards.Of(odf);
        return KeyboardsText(console.Select(i => odf.Manuals[i].Name).ToList(), odf.HasPedals && console.Count > 0 && console[0] == 0);
    }

    /// <summary>The stops of the console's keyboards (the helper manuals repeat them).</summary>
    private static int ConsoleStops(Ripieno.Core.Models.Go.GoOrgan odf) => Ripieno.Core.Models.Go.ConsoleKeyboards.Of(odf).Sum(i => odf.Manuals[i].Stops.Count);

    public static string KeyboardsText(IReadOnlyList<string> names, bool hasPedals)
    {
        int manuals = names.Count - (hasPedals && names.Count > 0 ? 1 : 0);
        string count = hasPedals
            ? (manuals == 1 ? L.T("1 tastiera e pedaliera") : L.F("{0} tastiere e pedaliera", manuals))
            : (manuals == 1 ? L.T("1 tastiera") : L.F("{0} tastiere", manuals));
        bool named = names.Any(n => n.Trim().Length > 0 && !n.Trim().All(char.IsDigit));
        return named ? $"{count}\n{string.Join(", ", names)}" : count;
    }

    /// <summary>The line under the card's name: the last time it was played.</summary>
    public static string LastUsedText(DateTime? lastUsed) =>
        lastUsed is DateTime d ? L.F("Ultimo uso: {0}", d.ToString("d MMM yyyy HH:mm")) : L.T("Mai usato");
}
