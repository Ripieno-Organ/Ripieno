using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ripieno.OrganCheck;

/// <summary>
/// `confronta-canne`: the pipes of two reports of `pipes` (report.json) one by one, the second against the first: how far
/// the pitch, the level held and the release moved. For what should not change the sound, or change it by a known amount
/// (31 Dec 2026: the cents rounded for the wind lanes, half a step at most).
/// </summary>
internal static class PipeCompare
{
    private const int Worst = 10;

    public static int Run(IReadOnlyList<string> reports)
    {
        if (reports.Count != 2) throw new ArgumentException("confronta-canne: servono due report.json di «pipes», il riferimento e l'altro.");
        var (a, b) = (Read(reports[0]), Read(reports[1]));
        if (a.Length != b.Length || a.Zip(b).Any(p => p.First.Rank != p.Second.Rank || p.First.Pipe != p.Second.Pipe))
        {
            Console.Error.WriteLine($"I due rapporti non hanno le stesse canne ({a.Length} e {b.Length}): stesso organo e stesse opzioni di scelta delle canne?");
            return 2;
        }
        var inv = CultureInfo.InvariantCulture;
        var pairs = a.Zip(b).ToArray();
        var status = pairs.Where(p => p.First.Status != p.Second.Status).ToArray();
        var both = pairs.Where(p => p.First.Cents != null && p.Second.Cents != null).ToArray();
        Console.WriteLine($"Canne {pairs.Length}, con l'altezza misurata in tutti e due i rapporti {both.Length}; esito diverso {status.Length}; click {a.Sum(p => p.Clicks)} -> {b.Sum(p => p.Clicks)}");
        foreach (var (x, y) in status.Take(Worst)) Console.WriteLine($"  {x.Rank} canna {x.Pipe} ({x.Note}): {x.Status} -> {y.Status}");
        if (both.Length == 0) return 0;
        Say("altezza, cent", p => p.Second.Cents!.Value - p.First.Cents!.Value);
        Say("tenuta, dB", p => p.Second.SustainDb - p.First.SustainDb);
        Say("rilascio, dB", p => p.Second.ReleaseDb - p.First.ReleaseDb);
        Console.WriteLine("Le canne più spostate:");
        foreach (var (x, y) in both.OrderByDescending(p => Math.Abs(p.Second.Cents!.Value - p.First.Cents!.Value)).Take(Worst))
            Console.WriteLine(string.Create(inv, $"  {x.Rank} canna {x.Pipe} ({x.Note}): {y.Cents - x.Cents:+0.000;-0.000;0} cent"));
        return 0;

        void Say(string what, Func<(PipeResult First, PipeResult Second), double> moved)
        {
            var sizes = both.Select(p => Math.Abs(moved(p))).Order().ToArray();
            Console.WriteLine(string.Create(inv, $"{what}: scarto mediano {sizes[sizes.Length / 2]:0.0000}, 95 % entro {sizes[(int)(0.95 * (sizes.Length - 1))]:0.0000}, massimo {sizes[^1]:0.0000}; in media {both.Average(moved):+0.0000;-0.0000;0}"));
        }
    }

    private static PipeResult[] Read(string path)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        if (!json.RootElement.GetProperty("sections").TryGetProperty("pipes", out var pipes)) throw new ArgumentException($"{path}: non è il rapporto di un «pipes».");
        return pipes.GetProperty("results").Deserialize<PipeResult[]>(new JsonSerializerOptions { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals })!;
    }
}
