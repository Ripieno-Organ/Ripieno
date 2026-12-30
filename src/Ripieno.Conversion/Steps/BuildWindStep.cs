using System.Globalization;
using Ripieno.Conversion.Pipeline;
using Ripieno.Core.Models.Go;
using Ripieno.Core.Models.Hw;

namespace Ripieno.Conversion.Steps;

/// <summary>
/// Carries the wind system of a Hauptwerk organ into the organ file (29 Dec 2026, <see cref="GoWind"/>): compartments,
/// linkages and, pipe by pipe, the compartment it draws from and the air it takes. The one reader of those Hauptwerk
/// objects. What is taken, by the reading of 46 organs at home:
/// <list type="bullet">
/// <item>a bellows with a weight holds the pressure of its weight on its board (Pekela: 457 kg on 1.732 x 1.732 m = 6.0
/// inches) for as long as air enough comes in: here a compartment whose pressure cannot go above that;</item>
/// <item>a valve on a continuous control is the regulator that shuts when its bellows is full: taken as open, the limit
/// of the bellows does its work; a valve on a switch (the blower's) is taken as the organ playing has it, the switch on;</item>
/// <item>a linkage of next to nothing (1e-9 kg/s) is a compartment the organ's module switched off;</item>
/// <item>fields a compacted file leaves out are the defaults: not infinite, valve always open, reference 1 inch, pitch
/// depth 100 %, level 0 dB, 3.3 % of a semitone at 96.8 % of the air.</item>
/// </list>
/// Bellows' springs, inertia and damping are not read: the weight alone makes the pressure in all the organs looked at.
/// </summary>
public sealed class BuildWindStep : IConversionStep
{
    public string Name => "Build wind";

    private const double Nothing = 1e-8, PascalPerInch = 249.089, Gravity = 9.80665;

    private static string? S(HwObject o, string name, string code) => o.GetString(name) ?? o.GetString(code);
    private static double D(HwObject o, string name, string code, double otherwise) =>
        double.TryParse(S(o, name, code), NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : otherwise;
    private static int I(HwObject o, string name, string code) => (int)D(o, name, code, 0);
    private static bool Y(HwObject o, string name, string code, bool otherwise) => S(o, name, code) is { } s ? s.Trim().Equals("Y", StringComparison.OrdinalIgnoreCase) : otherwise;

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        context.GoOrgan.Wind = Read(context.HwGraph);
        return Task.CompletedTask;
    }

    /// <summary>The wind the definition describes; null when it has no compartments.</summary>
    public static GoWind? Read(HwObjectGraph graph)
    {
        var wind = new GoWind();
        foreach (var c in graph.GetObjectsByType("WindCompartment").OrderBy(c => c.Id))
        {
            int id = c.Id != 0 ? c.Id : I(c, "WindCompartmentID", "a");
            double pressure = D(c, "DefaultAirPressureInches", "e", 0);
            if (Y(c, "InfiniteVolume", "c", false))
            {
                wind.Compartments.Add(new GoWindCompartment(id, null, pressure, false));
                continue;
            }
            double volume = D(c, "StandardVolumeMetresCubed", "d", 0);
            double mass = D(c, "Bellows_MassOfMovingBoardActedOnByGravityKg", "n", 0);
            double width = D(c, "Bellows_FrameBaseWidthMetres", "h", 0), length = D(c, "Bellows_FrameBaseLengthMetres", "i", 0);
            bool weighted = Y(c, "Bellows_HasBellows", "g", false) && mass > 0 && width > 0 && length > 0;
            if (weighted)
            {
                // A board hinged on one side (shape 2) carries its weight where its centre of mass is
                double arm = I(c, "Bellows_ShapeCode", "l") == 2 ? D(c, "Bellows_DistOfCenOfMassOfMvgBrdFromAxisIfDiagTypMetres", "q", length / 2) / (length / 2) : 1;
                pressure = mass * Gravity * (arm > 0 ? arm : 1) / (width * length) / PascalPerInch;
            }
            wind.Compartments.Add(new GoWindCompartment(id, volume, weighted ? pressure : 0, weighted));
        }
        if (wind.Compartments.Count == 0) return null;
        // Open air: what blows into it through a valve is a safety vent or an emptying, never a supply
        var air = wind.Compartments.Where(c => c.VolumeM3 == null && c.PressureInches == 0).Select(c => c.Id).ToHashSet();
        var startsOn = graph.GetObjectsByType("Switch").Where(s => Y(s, "DefaultToEngaged", "e", false)).Select(s => s.Id).ToHashSet();
        foreach (var l in graph.GetObjectsByType("WindCompartmentLinkage"))
        {
            int from = I(l, "FirstWindCompartmentID", "a"), to = I(l, "SecondWindCompartmentID", "b");
            double flow = D(l, "MassFlowRateKilogramsPerSecAtReferencePressureDiff", "h", 0);
            if (!(flow > Nothing)) continue;
            // As the organ is while it plays. 3 = on a control: a bellows' regulator is open, a vent to the open air shut.
            // 2 = on a switch: what the switch opens is open (blower, reservoirs: some come on by themselves after the
            // start); what the switch shuts (the default, and a compacted file does not write it) is shut to the open air,
            // elsewhere it is as the switch stands at the start (29 Dec 2026, over the 91 definitions at hand: Serina
            // Annunciata had its blower's stop and its safety vent open, and sagged to the bottom with every note).
            int valve = I(l, "ValveControlTypeCode", "d");
            bool vent = air.Contains(from) || air.Contains(to);
            bool open = valve switch
            {
                2 => Y(l, "ValveOpenIfControllingSwitchEngaged", "f", false) || (!vent && !startsOn.Contains(I(l, "ValveControllingSwitchID", "e"))),
                3 => !vent,
                _ => true,
            };
            double at = D(l, "ReferencePressureDifferenceInches", "i", 1);
            wind.Linkages.Add(new GoWindLinkage(from, to, flow, at > 0 ? at : 1, open));
        }
        // How the pipes go flat: the commonest figure of the layers
        var flat = graph.GetObjectsByType("Pipe_SoundEngine01_Layer")
            .Select(layer => (Cents: D(layer, "PitchLvl_PitchDecrementPctSemitonesAtThisFlowRate", "v", 3.3), Share: D(layer, "PitchLvl_PercentageOfPipeReferenceAirMassFlowRate", "u", 96.8) / 100))
            .Where(f => f.Cents > 0 && f.Share > 0 && f.Share < 1)
            .GroupBy(f => f).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault((3.3, 0.968));
        (wind.FlatCents, wind.FlatAtFlowShare) = flat;
        return wind;
    }

    /// <summary>Gives a pipe of the organ file the wind its Hauptwerk pipe and that pipe's first layer say.</summary>
    public static void Give(GoPipe pipe, HwObject hwPipe, HwObject? layer)
    {
        double flow = D(hwPipe, "WindSupply_MassFlowRateKilogramsPerSecAtReferencePressureDiff", "t", 0);
        int compartment = I(hwPipe, "WindSupply_SourceWindCompartmentID", "r");
        if (compartment <= 0 || !(flow > Nothing)) return;
        pipe.WindCompartment = compartment;
        pipe.WindFlow = flow;
        pipe.WindAtInches = Math.Max(0, D(hwPipe, "WindSupply_ReferencePressureDifferenceInches", "u", 0));
        if (layer == null) return;
        pipe.WindPitchShare = Math.Clamp(D(layer, "PitchLvl_WindModelModDepthAdjustPercent", "x", 100) / 100, 0, 4);
        pipe.WindLevelShare = Math.Clamp(Math.Pow(10, D(layer, "AmpLvl_WindModelModDepthAdjustDecibels", "n", 0) / 20), 0, 4);
    }
}
