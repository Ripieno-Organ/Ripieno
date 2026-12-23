using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ripieno.OrganCheck;

internal enum Verdict { Ok, Warn, Fail }

internal sealed record Finding(Verdict Verdict, string Area, string Message);

/// <summary>
/// What the checks found: findings with a verdict (the exit code follows the worst one), and the measures of each
/// check by section. Written as report.md for a person and report.json for a program (Claude Code at home).
/// </summary>
internal sealed class Report
{
    private readonly List<Finding> _findings = new();
    private readonly Dictionary<string, object> _sections = new(StringComparer.Ordinal);
    private readonly List<(string Title, List<string> Lines)> _text = new();

    public IReadOnlyList<Finding> Findings => _findings;
    public Verdict Worst => _findings.Count == 0 ? Verdict.Ok : _findings.Max(f => f.Verdict);

    public void Add(Verdict verdict, string area, string message)
    {
        _findings.Add(new Finding(verdict, area, message));
        Console.WriteLine($"  [{Label(verdict)}] {area}: {message}");
    }

    /// <summary>Measures of one check, kept as they are in report.json.</summary>
    public void Section(string name, object data) => _sections[name] = data;

    /// <summary>A block of text for report.md (tables, lists), also printed as it comes.</summary>
    public void Text(string title, IEnumerable<string> lines)
    {
        var list = lines.ToList();
        _text.Add((title, list));
        Console.WriteLine();
        Console.WriteLine("## " + title);
        foreach (string l in list) Console.WriteLine(l);
    }

    public void Write(string folder, CheckOptions o, TimeSpan elapsed)
    {
        Directory.CreateDirectory(folder);
        var json = new Dictionary<string, object>
        {
            ["organ"] = o.OrganPath,
            ["command"] = o.Command,
            ["verdict"] = Label(Worst),
            ["elapsedSeconds"] = Math.Round(elapsed.TotalSeconds, 1),
            ["machine"] = $"{Environment.MachineName}, {Environment.ProcessorCount} CPU logiche, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}",
            ["findings"] = _findings.Select(f => new { verdict = Label(f.Verdict), area = f.Area, message = f.Message }),
            ["sections"] = _sections,
        };
        File.WriteAllText(Path.Combine(folder, "report.json"), JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals }));

        var md = new StringBuilder();
        md.AppendLine(CultureInfo.InvariantCulture, $"# Collaudo Ripieno: {Path.GetFileNameWithoutExtension(o.OrganPath)}");
        md.AppendLine();
        md.AppendLine(CultureInfo.InvariantCulture, $"- Organo: `{o.OrganPath}`");
        md.AppendLine(CultureInfo.InvariantCulture, $"- Comando: `{o.Command}` · esito **{Label(Worst)}** · {elapsed.TotalSeconds:0} s · {DateTime.Now:yyyy-MM-dd HH:mm}");
        md.AppendLine(CultureInfo.InvariantCulture, $"- Caricamento: {o.Bits} bit, {(o.Mono ? "mono" : "stereo")}, compressione {o.Compression}, microfoni {(o.AllMicrophones ? "tutti" : "il primo")}, temperamento {o.Temperament ?? "Originale"}");
        md.AppendLine();
        md.AppendLine("## Esito");
        foreach (var f in _findings.OrderByDescending(f => f.Verdict)) md.AppendLine(CultureInfo.InvariantCulture, $"- **{Label(f.Verdict)}** {f.Area}: {f.Message}");
        foreach (var (title, lines) in _text)
        {
            md.AppendLine();
            md.AppendLine("## " + title);
            foreach (string l in lines) md.AppendLine(l);
        }
        File.WriteAllText(Path.Combine(folder, "report.md"), md.ToString());
    }

    public static string Label(Verdict v) => v switch { Verdict.Ok => "OK", Verdict.Warn => "WARN", _ => "FAIL" };
}
