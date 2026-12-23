using Ripieno.Core.Models.Go;
using Ripieno.Core.Models.Hw;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

/// <summary>
/// Converts the Hauptwerk combination pistons into GrandOrgue generals and divisionals.
///
/// Hauptwerk identifies what a combination does through its CombinationTypeCode:
///     1  master capture (SET)              100  general cancel
///     2  general                           1xx  general xx
///     3  divisional                        2xx  divisional of the pedal
///     6  general cancel                    3xx  divisional of the first manual
///     7  divisional cancel                 4xx ... 7xx  the other manuals
///                                          8xx  divisional of the noise division
/// The button that fires a combination is a Switch whose DefaultInputOutputSwitchAsgnCode equals
/// that code; <see cref="BuildPanelsStep"/> uses that to draw the piston on the console.
///
/// The combinations themselves are created empty, which is the faithful conversion: Hauptwerk
/// keeps the captured registrations outside the ODF as well (no CombinationElement of this sample
/// set has InitialStoredStateIsEngaged), so the player captures them with Set exactly as in
/// Hauptwerk. Cancel pistons are marked Protected so that they cannot be overwritten.
/// </summary>
public class BuildCombinationsStep : IConversionStep
{
    public string Name => "Build Combinations";

    /// <summary>What a Hauptwerk CombinationTypeCode asks GrandOrgue to build.</summary>
    public enum CombinationKind { None, MasterCapture, GeneralCancel, General, Divisional }

    private static int A(HwObject o, string n, string c, int d = 0) => HwDisplayResolver.A(o, n, c, d);
    private static string? S(HwObject o, string n, string c) => HwDisplayResolver.S(o, n, c);

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        if (!context.Options.ConvertCombinations) return Task.CompletedTask;

        var organ = context.GoOrgan;
        AssignSwitchesToManuals(organ);
        int generals = 0, divisionals = 0, skipped = 0;

        foreach (var comb in context.HwGraph.GetObjectsByType("Combination").OrderBy(c => c.Id))
        {
            int code = A(comb, "CombinationTypeCode", "c");
            var kind = Classify(code);
            string name = S(comb, "Name", "b") ?? $"Combination {comb.Id}";

            switch (kind)
            {
                case CombinationKind.General:
                    organ.Generals.Add(new GoGeneral
                    {
                        Name = name,
                        Protected = IsCancel(code),
                    });
                    context.IdMapper.MapObject(IdMapper.MakeHwUid("Combination", comb.Id),
                        $"General{organ.Generals.Count:D3}", organ.Generals.Count);
                    generals++;
                    break;

                case CombinationKind.Divisional:
                    int manualIndex = FindManual(context, code);
                    if (manualIndex < 0)
                    {
                        // A division with no keyboard of its own (the noise division, typically)
                        skipped++;
                        break;
                    }
                    var manual = organ.Manuals[manualIndex];
                    var divisional = new GoDivisional
                    {
                        Name = name,
                        Protected = IsCancel(code),
                    };
                    if (IsCancel(code)) FillAsCancel(divisional, manual);
                    manual.Divisionals.Add(divisional);
                    context.IdMapper.MapObject(IdMapper.MakeHwUid("Combination", comb.Id),
                        $"Manual{BuildPanelsStep.OdfManualNumber(organ, manualIndex):D3}Divisional{manual.Divisionals.Count:D3}",
                        manual.Divisionals.Count);
                    divisionals++;
                    break;

                default:
                    // Master capture and general cancel are built-in GrandOrgue buttons, and a
                    // combination with no type code is a Hauptwerk template, not a piston.
                    break;
            }
        }

        context.LogInfo($"Combinations: {generals} generals, {divisionals} divisionals" +
                        (skipped > 0 ? $", {skipped} skipped (no manual)" : ""));
        return Task.CompletedTask;
    }

    /// <summary>
    /// Lists under each manual the switches that drive its stops and couplers.
    ///
    /// A combination can only act on objects the player controls: a stop converted from Hauptwerk
    /// has Function=And and is read-only for GrandOrgue (GODrawstop::SetCombinationState does
    /// nothing when IsReadOnly), so what a combination has to store is the switch behind it.
    /// Generals see every switch of the organ, but a divisional only sees the switches listed
    /// under its own manual, so without this list divisionals would have nothing to capture.
    /// </summary>
    private static void AssignSwitchesToManuals(GoOrgan organ)
    {
        var taken = new HashSet<int>(organ.Manuals.SelectMany(m => m.SwitchRefs));

        foreach (var manual in organ.Manuals)
        {
            var wanted = manual.Stops.SelectMany(s => s.SwitchRefs)
                .Concat(manual.Couplers.SelectMany(c => c.SwitchRefs));

            foreach (int switchIndex in wanted)
            {
                if (switchIndex <= 0 || switchIndex > organ.Switches.Count) continue;
                if (organ.Switches[switchIndex - 1].Function == "Not") continue; // worked out from others: nothing to store
                if (!taken.Add(switchIndex)) continue; // already owned by another manual
                manual.SwitchRefs.Add(switchIndex);
            }
        }
    }

    /// <summary>
    /// Makes a cancel piston actually cancel: an empty combination changes nothing in
    /// GrandOrgue (GOCombination::Push skips every element left at its default), so the cancel
    /// has to list each switch of its manual explicitly as disengaged.
    /// </summary>
    private static void FillAsCancel(GoDivisional divisional, GoManual manual)
    {
        for (int i = 0; i < manual.SwitchRefs.Count; i++)
            divisional.SwitchRefs.Add(new GoGeneralRef { Index = i + 1, IsOn = false });
    }

    /// <summary>The GrandOrgue object a Hauptwerk CombinationTypeCode maps to.</summary>
    public static CombinationKind Classify(int code) => code switch
    {
        1 => CombinationKind.MasterCapture,
        100 => CombinationKind.GeneralCancel,
        2 or 6 => CombinationKind.General,
        3 or 7 => CombinationKind.Divisional,
        >= 101 and <= 199 => CombinationKind.General,
        >= 200 and <= 899 => CombinationKind.Divisional,
        _ => CombinationKind.None,
    };

    /// <summary>A x00 code is the cancel button of its group, which must not be captured over.</summary>
    public static bool IsCancel(int code) => code is 6 or 7 || (code >= 200 && code % 100 == 0);

    /// <summary>
    /// Manual of a divisional: the hundreds digit selects the keyboard (2 = pedal, 3 = first
    /// manual, ...), which matches the Hauptwerk keyboard assignment code minus one.
    /// </summary>
    private static int FindManual(ConversionContext context, int code)
    {
        if (code is 3 or 7) return -1; // generic divisional, no group to read the keyboard from

        int asgnCode = code / 100 - 1;
        foreach (var kb in context.HwGraph.GetObjectsByType("Keyboard"))
        {
            if (A(kb, "DefaultInputOutputKeyboardAsgnCode", "d") != asgnCode) continue;
            int index = context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Keyboard", kb.Id));
            if (index >= 0 && index < context.GoOrgan.Manuals.Count) return index;
        }
        return -1;
    }
}
