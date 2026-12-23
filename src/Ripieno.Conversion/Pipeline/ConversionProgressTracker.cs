using System.Text.RegularExpressions;

namespace Ripieno.Conversion.Pipeline;

/// <summary>
/// Turns the pipeline's progress messages into a percentage and an Italian line for the user.
/// The stops step does almost all the work (every sample is looked up, some measured), so it gets
/// most of the bar and advances stop by stop.
/// </summary>
public partial class ConversionProgressTracker
{
    private const double LoadEnd = 10;     // reading the Hauptwerk XML
    private const double StopsStart = 15;  // manuals, enclosures, windchests, tremulants, switches before
    private const double StopsEnd = 90;    // couplers, combinations, panels and writing after

    private static readonly Dictionary<string, string> StepNames = new()
    {
        ["Load Hauptwerk ODF"] = "Lettura del file dell'organo Hauptwerk",
        ["Build Manuals"] = "Tastiere",
        ["Build Enclosures"] = "Casse espressive",
        ["Build Windchest Groups"] = "Somieri",
        ["Build Tremulants"] = "Tremoli",
        ["Build Switches"] = "Interruttori",
        ["Build Stops & Ranks"] = "Registri e canne",
        ["Build Couplers"] = "Unioni",
        ["Build Combinations"] = "Combinazioni",
        ["Build Panels"] = "Consolle e immagini",
        ["Finalize & Validate"] = "Controllo finale",
    };

    private int _step, _steps = 1;

    public double Percent { get; private set; }
    public string Activity { get; private set; } = L.T("Avvio della conversione...");

    public void Update(string message)
    {
        if (StepPattern().Match(message) is { Success: true } s)
        {
            _step = int.Parse(s.Groups[1].Value);
            _steps = Math.Max(1, int.Parse(s.Groups[2].Value));
            string name = s.Groups[3].Value.TrimEnd('.', ' ');
            Activity = L.T(StepNames.GetValueOrDefault(name, name)) + "...";
            Percent = Math.Max(Percent, StepStart(name));
        }
        else if (StopPattern().Match(message) is { Success: true } p)
        {
            int done = int.Parse(p.Groups[1].Value), total = Math.Max(1, int.Parse(p.Groups[2].Value));
            Activity = L.F("Registro {0} di {1}: {2}", done, total, p.Groups[3].Value.Trim());
            Percent = Math.Max(Percent, StopsStart + (StopsEnd - StopsStart) * (done - 1) / total);
        }
        else if (message.StartsWith("Writing ODF", StringComparison.OrdinalIgnoreCase))
        {
            Activity = L.T("Scrittura del file .organ...");
            Percent = Math.Max(Percent, 99);
        }
    }

    private int _stopsStep; // position of the stops step, once seen

    private double StepStart(string name)
    {
        if (name == "Build Stops & Ranks")
        {
            _stopsStep = _step;
            return StopsStart;
        }
        if (_step <= 1) return 0;
        if (_stopsStep == 0) // the short steps between reading and stops
            return Math.Min(StopsStart, LoadEnd + (StopsStart - LoadEnd) * (_step - 2) / 5.0);
        return StopsEnd + (100 - StopsEnd) * (_step - _stopsStep - 1) / Math.Max(1, _steps - _stopsStep);
    }

    public void Complete()
    {
        Percent = 100;
        Activity = L.T("Conversione completata");
    }

    [GeneratedRegex(@"^\[(\d+)/(\d+)\]\s*(.+)$")]
    private static partial Regex StepPattern();

    [GeneratedRegex(@"^Processing stop (\d+)/(\d+):\s*(.*)$")]
    private static partial Regex StopPattern();
}
