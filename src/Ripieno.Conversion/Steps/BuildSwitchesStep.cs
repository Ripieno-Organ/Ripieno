using Ripieno.Core.Models.Go;
using Ripieno.Core.Models.Hw;
using Ripieno.Conversion.Mapping;
using Ripieno.Conversion.Pipeline;

namespace Ripieno.Conversion.Steps;

/// <summary>
/// Creates one GrandOrgue Switch for every Hauptwerk switch that controls a converted object
/// (stop, coupler or tremulant). Like OdfEdit, the drawstop on the console is the Switch;
/// the Stop/Coupler/Tremulant is then driven with Function=And + Switch001.
/// Hauptwerk files contain hundreds of internal switches (combination logic, noises...);
/// exporting them all clutters the GO organ, so only controlling switches are converted.
/// </summary>
public class BuildSwitchesStep : IConversionStep
{
    public string Name => "Build Switches";

    public Task ExecuteAsync(ConversionContext context, IProgress<string>? progress, CancellationToken ct)
    {
        var graph = context.HwGraph;

        // Stops (ordered by division/manual so switch numbering follows the console)
        foreach (var stop in graph.GetObjectsByType("Stop").OrderBy(s => s.Id))
        {
            string name = HwDisplayResolver.S(stop, "Name", "b") ?? $"Stop {stop.Id}";
            if (BuildStopsStep.IsKeyActionNoiseStop(name)) continue;
            if (context.Levers.Of(stop) is { } lever)
            {
                // a switch for each position of the lever, not one for all (HwLevers)
                foreach (var position in lever.Positions) Register(context, position.Input, PositionName(position));
                RegisterWholeLever(context, lever);
                continue;
            }
            int controlling = HwDisplayResolver.A(stop, "ControllingSwitchID", "d");
            Register(context, controlling, NameOfEffect(context, name, controlling) ?? CleanName(name));
        }

        // Couplers (KeyAction rows with a condition switch)
        foreach (var ka in graph.GetObjectsByType("KeyAction").OrderBy(k => k.Id))
        {
            int cond = HwDisplayResolver.A(ka, "ConditionSwitchID", "f");
            if (cond <= 0) continue;
            Register(context, cond, HwDisplayResolver.S(ka, "Name", "e") ?? "Coupler");
        }

        // Tremulants
        foreach (var trem in graph.GetObjectsByType("Tremulant").OrderBy(t => t.Id))
            Register(context, HwDisplayResolver.A(trem, "ControllingSwitchID", "c"),
                HwDisplayResolver.S(trem, "Name", "b") ?? "Tremulant");

        BuildTremulantsStep.LinkSwitches(context);
        LinkExclusions(context);

        context.LogInfo($"Created {context.GoOrgan.Switches.Count} Switches");
        return Task.CompletedTask;
    }

    /// <summary>
    /// Custom Organ Design Module sets give every coupler and tremulant a stop of its own for the knock of its knob,
    /// «CouplerEffect_1421»: the knob is called by the coupler or tremulant it works (17 Dec 2026). Null for any other stop.
    /// </summary>
    private static string? NameOfEffect(ConversionContext context, string stop, int switchId)
    {
        if (switchId <= 0 || !System.Text.RegularExpressions.Regex.IsMatch(stop, @"^(Coupler|Tremulant)Effect_\d+$")) return null;
        var coupler = context.HwGraph.GetObjectsByType("KeyAction").OrderBy(k => k.Id).FirstOrDefault(k => HwDisplayResolver.A(k, "ConditionSwitchID", "f") == switchId);
        var tremulant = context.HwGraph.GetObjectsByType("Tremulant").OrderBy(t => t.Id).FirstOrDefault(t => HwDisplayResolver.A(t, "ControllingSwitchID", "c") == switchId);
        string? name = coupler != null ? HwDisplayResolver.S(coupler, "Name", "e") : tremulant != null ? HwDisplayResolver.S(tremulant, "Name", "b") : null;
        return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    }

    /// <summary>The name of a lever position, without the numbers Hauptwerk sets put before it («07. GO  Sesquialtera»).</summary>
    public static string PositionName(HwLever.Position position) =>
        System.Text.RegularExpressions.Regex.Replace(CleanName(position.Name), @"^\d+\.\s+", "");

    /// <summary>
    /// The internal switch of a lever («on in any position») is made only for who else hangs from it: a coupler, a
    /// tremulant, the noise of the lever.
    /// </summary>
    private static void RegisterWholeLever(ConversionContext context, HwLever lever)
    {
        int id = lever.ControllingSwitch;
        string uid = IdMapper.MakeHwUid("Switch", id);
        if (context.IdMapper.GetGoIndex(uid) > 0) return;
        bool wanted = context.HwGraph.GetObjectsByType("KeyAction").Any(k => HwDisplayResolver.A(k, "ConditionSwitchID", "f") == id)
            || context.HwGraph.GetObjectsByType("Tremulant").Any(t => HwDisplayResolver.A(t, "ControllingSwitchID", "c") == id)
            || lever.Stops.SelectMany(s => context.Pipes.StopRanksByStop[s.Id])
                .Any(r => HwDisplayResolver.A(r, "ActionTypeCode", "f", 1) != 1 || HwDisplayResolver.A(r, "ActionEffectCode", "g", 1) != 1);
        if (!wanted) return;
        int index = Computed(context, "Or", lever.Positions.Select(p => context.IdMapper.GetGoIndex(IdMapper.MakeHwUid("Switch", p.Input))).ToList());
        context.IdMapper.MapObject(uid, $"Switch{index:D3}", index);
    }

    /// <summary>
    /// A switch the organist does not touch, worked out from others (Function And, Or, Not). The one place that makes
    /// them: the same question asked twice gets the same switch. 1-based index.
    /// </summary>
    public static int Computed(ConversionContext context, string function, IReadOnlyList<int> refs, string? name = null)
    {
        string key = function + ":" + string.Join(",", refs.OrderBy(r => r));
        if (context.ComputedSwitches.TryGetValue(key, out int known)) return known;
        var switches = context.GoOrgan.Switches;
        var made = new GoSwitch
        {
            Name = name ?? function + " " + string.Join(" + ", refs.Select(r => switches[r - 1].Name)),
            Function = function,
            Displayed = false,
            StoreInDivisional = false,
            StoreInGeneral = false,
        };
        made.SwitchRefs.AddRange(refs);
        switches.Add(made);
        return context.ComputedSwitches[key] = switches.Count;
    }

    /// <summary>The switch that is on when this one is off.</summary>
    public static int NotOf(ConversionContext context, int index) => Computed(context, "Not", [index]);

    /// <summary>
    /// Buttons that push each other in (the halves of a lever, a radio group): GrandOrgue has no such thing, Ripieno
    /// reads it from a comment (<see cref="GoSwitch.Excludes"/>). A switch driven by one button only stands for it.
    /// </summary>
    private static void LinkExclusions(ConversionContext context)
    {
        var logic = context.Logic;
        var byInput = new Dictionary<int, List<int>>();
        for (int i = 1; i <= context.GoOrgan.Switches.Count; i++)
        {
            if (context.GoOrgan.Switches[i - 1].Function != "Input") continue;
            if (context.IdMapper.GetHwUid($"Switch{i:D3}") is not { } uid || !int.TryParse(uid.Split('_').Last(), out int hw)) continue;
            var inputs = logic.InputsOfSwitch(hw);
            if (inputs.Count != 1) continue;
            int input = inputs.First();
            if (!byInput.TryGetValue(input, out var list)) byInput[input] = list = new List<int>();
            list.Add(i);
        }
        foreach (var (input, own) in byInput)
            foreach (int other in logic.ExcludedBy(input))
                foreach (int target in byInput.GetValueOrDefault(other) ?? [])
                    foreach (int i in own)
                        if (!context.GoOrgan.Switches[i - 1].Excludes.Contains(target)) context.GoOrgan.Switches[i - 1].Excludes.Add(target);
    }

    /// <summary>Returns the 1-based GO switch index for a HW switch, creating it if needed (0 if none).</summary>
    public static int Register(ConversionContext context, int hwSwitchId, string name)
    {
        if (hwSwitchId <= 0) return 0;
        string uid = IdMapper.MakeHwUid("Switch", hwSwitchId);
        int existing = context.IdMapper.GetGoIndex(uid);
        if (existing > 0) return existing;

        var hwSwitch = context.HwGraph.GetObject("Switch", hwSwitchId);
        bool defaultEngaged = hwSwitch != null && HwDisplayResolver.B(hwSwitch, "DefaultToEngaged", "e");

        var goSwitch = new GoSwitch
        {
            Name = name,
            DefaultToEngaged = defaultEngaged,
            Displayed = false, // drawn through a Panel000Element with the Hauptwerk bitmaps
        };
        context.GoOrgan.Switches.Add(goSwitch);
        int index = context.GoOrgan.Switches.Count;
        context.IdMapper.MapObject(uid, $"Switch{index:D3}", index);
        return index;
    }

    /// <summary>Strips Hauptwerk numeric prefixes like "2001_Subbas 16f" -> "Subbas 16f".</summary>
    public static string CleanName(string name)
    {
        int us = name.IndexOf('_');
        if (us > 0 && us <= 5 && name[..us].All(char.IsDigit) && us + 1 < name.Length)
            return name[(us + 1)..].Trim();
        return name.Trim();
    }
}
