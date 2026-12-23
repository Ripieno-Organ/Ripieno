using Ripieno.Player.Engine.Sound;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// The choices of the metronome panel and how they go into <see cref="MetronomeOptions"/>, without drawing them: one
/// source for the WPF panel (Views/MetronomeView) and the Avalonia one (Controls/MetronomeView).
/// </summary>
internal static class MetronomeChoices
{
    public const double MinBpm = 30, MaxBpm = 300;

    /// <summary>The metres offered: what the menu says and its tag («beats/unit»).</summary>
    public static IReadOnlyList<(string Text, string Tag)> Metres =>
    [
        ("2/4", "2/4"), ("3/4", "3/4"), ("4/4", "4/4"), ("5/4", "5/4"), ("6/8", "6/8"), ("9/8", "9/8"), ("12/8", "12/8"),
        (L.T("Solo battiti (1/4)"), "1/4"),
    ];

    public static IReadOnlyList<(string Text, string Tag)> Subdivisions =>
    [
        (L.T("Solo il battito"), nameof(MetronomeSubdivision.Beat)), (L.T("Ottavi"), nameof(MetronomeSubdivision.Eighths)),
        (L.T("Terzine"), nameof(MetronomeSubdivision.Triplets)), (L.T("Sedicesimi"), nameof(MetronomeSubdivision.Sixteenths)),
        (L.T("Swing"), nameof(MetronomeSubdivision.Swing)),
    ];

    public static IReadOnlyList<(string Text, string Tag)> Sounds =>
    [
        (L.T("Legno"), nameof(MetronomeSound.Wood)), (L.T("Click"), nameof(MetronomeSound.Click)), (L.T("Campanella sul 1°"), nameof(MetronomeSound.Bell)),
        (L.T("Rimshot"), nameof(MetronomeSound.Rimshot)), (L.T("Campanaccio"), nameof(MetronomeSound.Cowbell)),
    ];

    public static IReadOnlyList<(string Text, string Tag)> CountIns => [(L.T("Nessuno"), "0"), (L.T("1 battuta"), "1"), (L.T("2 battute"), "2")];

    /// <summary>The tags the options stand on now, in the order metre, subdivision, sound, count-in.</summary>
    public static (string Metre, string Subdivision, string Sound, string CountIn) TagsOf(MetronomeOptions o) =>
        ($"{o.BeatsPerBar}/{o.BeatUnit}", o.Subdivision.ToString(), o.Sound.ToString(), o.CountInBars.ToString());

    /// <summary>The menus' tags written into the options (unknown tags leave the option as it is).</summary>
    public static void Apply(MetronomeOptions o, string metre, string subdivision, string sound, string countIn)
    {
        var parts = metre.Split('/');
        if (parts.Length == 2 && int.TryParse(parts[0], out int beats) && int.TryParse(parts[1], out int unit))
        {
            o.BeatsPerBar = beats;
            o.BeatUnit = unit;
            o.SecondaryAccentEvery = unit == 8 && beats % 3 == 0 ? 3 : 0;   // 6/8, 9/8, 12/8 group in threes
        }
        if (Enum.TryParse<MetronomeSubdivision>(subdivision, out var sub)) o.Subdivision = sub;
        if (Enum.TryParse<MetronomeSound>(sound, out var s)) o.Sound = s;
        if (int.TryParse(countIn, out int bars)) o.CountInBars = bars;
    }

    /// <summary>A tempo as the metronome takes it: whole beats, inside its range.</summary>
    public static double Bpm(double bpm) => Math.Clamp(Math.Round(bpm), MinBpm, MaxBpm);

    public static string VolumeText(double volume) => L.F("Volume: {0:0}%", volume * 100);
    public static string StartText(bool running) => running ? L.T("■ Ferma") : L.T("▶ Avvia");
    public static string TapTip => L.T("Batti il tempo: la media degli ultimi battiti diventa il BPM");
    public static string RecordTip => L.T("Spento: il metronomo si sente ma non finisce nella registrazione");
    public static string NoAudio => L.T("L'audio è spento: avvialo dalle Impostazioni.");
}
