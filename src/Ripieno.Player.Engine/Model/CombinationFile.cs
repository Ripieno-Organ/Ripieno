using System.Globalization;
using System.Text;

namespace Ripieno.Player.Engine.Model;

/// <summary>
/// GrandOrgue's .cmb combination file: the INI-like text GOOrganController::Save writes and
/// LoadCombination reads (GOConfigFileWriter: UTF-8 with BOM, groups and keys sorted, Key=Value).
/// Only the combination groups are written: [General001] for the ODF generals, [DivisionalNNN] for
/// the ODF divisionals, [FrameGeneral001..1000] for the sequencer, [SetterGeneral001..1000] for the
/// banked generals, [SetterCrescendoB_NNN] for the crescendo steps and [SetterCrescendoN] for their
/// mode. Elements use GOGeneralCombination/GODivisionalCombination::SaveInt's keys; a negative
/// number stores the drawstop as off.
/// </summary>
public static class CombinationFile
{
    public const string Extension = ".cmb";

    private const string OrganGroup = "Organ";

    /// <summary>Writes the organ's combinations as GrandOrgue would; <paramref name="odfPath"/> fills [Organ] ODFPath.</summary>
    public static void Save(OrganController organ, string path, string? odfPath = null) =>
        File.WriteAllText(path, Format(organ, odfPath), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    /// <summary>
    /// Loads a .cmb over the organ's combinations, as GO's "Load combinations": the setter memories the
    /// file lacks become empty, ODF combinations it lacks and protected ones are left as they are.
    /// </summary>
    public static void Load(OrganController organ, string path) => Parse(organ, ReadText(path));

    /// <summary>The ChurchName the file was saved for, to warn before loading another organ's file (null when absent).</summary>
    public static string? ReadOrganName(string path) =>
        ParseGroups(ReadText(path)).TryGetValue(OrganGroup, out var organ) && organ.TryGetValue("ChurchName", out var name) ? name : null;

    public static string Format(OrganController organ, string? odfPath = null)
    {
        var memory = organ.Memory;
        var groups = new SortedDictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);

        var head = Group(groups, OrganGroup);
        head["ChurchName"] = organ.Odf.ChurchName;
        head["ChurchAddress"] = organ.Odf.ChurchAddress;
        if (odfPath != null) head["ODFPath"] = odfPath;

        for (int g = 0; g < memory.Generals.Count; g++)
            WriteGeneral(organ, Group(groups, $"General{g + 1:D3}"), memory.Generals[g]);
        foreach (var (group, c, _) in OdfDivisionals(organ))
            WriteDivisional(Group(groups, group), c);
        for (int i = 0; i < memory.Frames.Length; i++)
            if (!memory.Frames[i].IsEmpty) WriteGeneral(organ, Group(groups, $"FrameGeneral{i + 1:D3}"), memory.Frames[i]);
        for (int i = 0; i < memory.SetterGenerals.Length; i++)
            if (!memory.SetterGenerals[i].IsEmpty) WriteGeneral(organ, Group(groups, $"SetterGeneral{i + 1:D3}"), memory.SetterGenerals[i]);
        for (int b = 0; b < CrescendoControl.Banks; b++)
        {
            Group(groups, $"SetterCrescendo{b}")["OverrideMode"] = Bool(memory.CrescendoOverride[b]);
            for (int s = 0; s < CrescendoControl.Steps; s++)
            {
                var c = memory.CrescendoMemories[b * CrescendoControl.Steps + s];
                if (!c.IsEmpty) WriteGeneral(organ, Group(groups, $"SetterCrescendo{b + 1}_{s + 1:D3}"), c);
            }
        }

        var text = new StringBuilder();
        foreach (var (name, values) in groups)
        {
            text.Append('[').Append(name).Append("]\n");
            foreach (var (key, value) in values) text.Append(key).Append('=').Append(value).Append('\n');
        }
        return text.ToString();
    }

    public static void Parse(OrganController organ, string text)
    {
        var groups = ParseGroups(text);
        var memory = organ.Memory;

        for (int g = 0; g < memory.Generals.Count; g++)
            if (Find(groups, $"General{g + 1:D3}") is { } sec && !memory.Generals[g].Protected)
            {
                ReadGeneral(organ, sec, memory.Generals[g]);
                memory.MarkStored(memory.Generals[g]);
            }
        foreach (var (group, c, manual) in OdfDivisionals(organ))
            if (Find(groups, group) is { } sec && !c.Protected)
            {
                ReadDivisional(sec, c, manual);
                memory.MarkStored(c);
            }
        ReadSetter(organ, groups, memory.Frames, i => $"FrameGeneral{i + 1:D3}");
        ReadSetter(organ, groups, memory.SetterGenerals, i => $"SetterGeneral{i + 1:D3}");
        ReadSetter(organ, groups, memory.CrescendoMemories,
            i => $"SetterCrescendo{i / CrescendoControl.Steps + 1}_{i % CrescendoControl.Steps + 1:D3}");
        for (int b = 0; b < CrescendoControl.Banks; b++)
            if (groups.TryGetValue($"SetterCrescendo{b}", out var mode) && mode.TryGetValue("OverrideMode", out var v))
                memory.CrescendoOverride[b] = IsTrue(v);

        organ.NotifyMemoryChanged();
    }

    // ------------------------------------------------------------------ writing

    private static void WriteGeneral(OrganController organ, SortedDictionary<string, string> sec, Combination c)
    {
        int stops = 0, couplers = 0, tremulants = 0, switches = 0;
        sec["IsFull"] = Bool(c.Full);
        sec["HasScope"] = Bool(c.HasScope);
        for (int i = 0; i < c.Template.Count; i++)
        {
            if (c.States[i] is not bool on) continue;
            var e = c.Template[i];
            if (e.Index >= OrganController.AddedCouplerIndex) continue;   // Ripieno's own couplers: GrandOrgue's organ does not have them
            string value = Int(on ? e.Index : -e.Index);
            switch (e.Kind)
            {
                case CombinationElementKind.Stop:
                    stops++;
                    sec[$"StopManual{stops:D3}"] = Int(OdfManual(organ, e.Manual));
                    sec[$"StopNumber{stops:D3}"] = value;
                    break;
                case CombinationElementKind.Coupler:
                    couplers++;
                    sec[$"CouplerManual{couplers:D3}"] = Int(OdfManual(organ, e.Manual));
                    sec[$"CouplerNumber{couplers:D3}"] = value;
                    break;
                case CombinationElementKind.Tremulant:
                    tremulants++;
                    sec[$"TremulantNumber{tremulants:D3}"] = value;
                    break;
                case CombinationElementKind.Switch:
                    // Saved as an organ switch: GO turns it into the manual's own on load
                    switches++;
                    sec[$"SwitchManual{switches:D3}"] = "-1";
                    sec[$"SwitchNumber{switches:D3}"] = value;
                    break;
            }
        }
        sec["NumberOfStops"] = Int(stops);
        sec["NumberOfCouplers"] = Int(couplers);
        sec["NumberOfTremulants"] = Int(tremulants);
        sec["NumberOfSwitches"] = Int(switches);
        sec["NumberOfDivisionalCouplers"] = "0";
    }

    private static void WriteDivisional(SortedDictionary<string, string> sec, Combination c)
    {
        var counts = new int[4];
        sec["IsFull"] = Bool(c.Full);
        sec["HasScope"] = Bool(c.HasScope);
        for (int i = 0; i < c.Template.Count; i++)
        {
            if (c.States[i] is not bool on) continue;
            var e = c.Template[i];
            if (e.Index >= OrganController.AddedCouplerIndex) continue;   // Ripieno's own couplers: GrandOrgue's organ does not have them
            int n = ++counts[(int)e.Kind];
            sec[$"{e.Kind}{n:D3}"] = Int(on ? e.Index : -e.Index);
        }
        sec["NumberOfStops"] = Int(counts[(int)CombinationElementKind.Stop]);
        sec["NumberOfCouplers"] = Int(counts[(int)CombinationElementKind.Coupler]);
        sec["NumberOfTremulants"] = Int(counts[(int)CombinationElementKind.Tremulant]);
        sec["NumberOfSwitches"] = Int(counts[(int)CombinationElementKind.Switch]);
    }

    // ------------------------------------------------------------------ reading

    private static void ReadSetter(OrganController organ, Dictionary<string, Dictionary<string, string>> groups,
        Combination[] memories, Func<int, string> groupName)
    {
        for (int i = 0; i < memories.Length; i++)
        {
            // GOCombination::LoadCombination: a memory the file does not have is cleared
            if (Find(groups, groupName(i)) is { } sec) ReadGeneral(organ, sec, memories[i]);
            else memories[i].Clear();
        }
    }

    /// <summary>GOGeneralCombination::LoadCombinationInt.</summary>
    private static void ReadGeneral(OrganController organ, Dictionary<string, string> sec, Combination c)
    {
        Begin(sec, c);
        for (int i = 1; i <= GetInt(sec, "NumberOfStops"); i++)
            Set(c, CombinationElementKind.Stop, organ.ManualIndexByOdfNumber(GetInt(sec, $"StopManual{i:D3}")), GetInt(sec, $"StopNumber{i:D3}"));
        for (int i = 1; i <= GetInt(sec, "NumberOfCouplers"); i++)
            Set(c, CombinationElementKind.Coupler, organ.ManualIndexByOdfNumber(GetInt(sec, $"CouplerManual{i:D3}")), GetInt(sec, $"CouplerNumber{i:D3}"));
        for (int i = 1; i <= GetInt(sec, "NumberOfTremulants"); i++)
            Set(c, CombinationElementKind.Tremulant, -1, GetInt(sec, $"TremulantNumber{i:D3}"));
        for (int i = 1; i <= GetInt(sec, "NumberOfSwitches"); i++)
        {
            int number = GetInt(sec, $"SwitchNumber{i:D3}");
            int manual = GetInt(sec, $"SwitchManual{i:D3}", -1);
            // A switch saved as the manual's own: back to its number among the organ's switches
            if (manual >= 0 && organ.ManualByOdfNumber(manual) is { } m && Math.Abs(number) is int local && local >= 1 && local <= m.Switches.Count)
                number = Math.Sign(number) * (organ.Switches.IndexOf(m.Switches[local - 1]) + 1);
            Set(c, CombinationElementKind.Switch, -1, number);
        }
        c.PushInAddedCouplers();
    }

    /// <summary>GODivisionalCombination::LoadCombinationInt: numbers are local to the manual.</summary>
    private static void ReadDivisional(Dictionary<string, string> sec, Combination c, int manual)
    {
        Begin(sec, c);
        foreach (var kind in Enum.GetValues<CombinationElementKind>())
        {
            string plural = kind == CombinationElementKind.Switch ? "Switches" : kind + "s";
            for (int i = 1; i <= GetInt(sec, $"NumberOf{plural}"); i++)
                Set(c, kind, manual, GetInt(sec, $"{kind}{i:D3}"));
        }
        c.PushInAddedCouplers();
    }

    private static void Begin(Dictionary<string, string> sec, Combination c)
    {
        c.Clear();
        c.Full = sec.TryGetValue("IsFull", out var full) && IsTrue(full);
        c.HasScope = sec.TryGetValue("HasScope", out var scope) && IsTrue(scope);
    }

    private static void Set(Combination c, CombinationElementKind kind, int manual, int signedIndex)
    {
        if (signedIndex != 0) c.SetLoaded(kind, manual, Math.Abs(signedIndex), signedIndex > 0);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>The ODF divisionals with their .cmb group: the [DivisionalNNN] they were read from, else numbered across the manuals.</summary>
    private static IEnumerable<(string Group, Combination Combination, int Manual)> OdfDivisionals(OrganController organ)
    {
        int running = 0;
        var divisionals = organ.Memory.Divisionals;
        for (int mi = 0; mi < divisionals.Count; mi++)
            for (int d = 0; d < divisionals[mi].Length; d++)
            {
                running++;
                int number = organ.Odf.Manuals[mi].Divisionals[d].OdfNumber;
                yield return ($"Divisional{(number > 0 ? number : running):D3}", divisionals[mi][d], mi);
            }
    }

    private static int OdfManual(OrganController organ, int manualIndex) => organ.Odf.HasPedals ? manualIndex : manualIndex + 1;

    private static SortedDictionary<string, string> Group(SortedDictionary<string, SortedDictionary<string, string>> groups, string name)
    {
        if (!groups.TryGetValue(name, out var g)) groups[name] = g = new SortedDictionary<string, string>(StringComparer.Ordinal);
        return g;
    }

    /// <summary>A combination group exists when it has NumberOfStops (GOCombination::isCmbOnFile).</summary>
    private static Dictionary<string, string>? Find(Dictionary<string, Dictionary<string, string>> groups, string name) =>
        groups.TryGetValue(name, out var g) && g.ContainsKey("NumberOfStops") ? g : null;

    private static Dictionary<string, Dictionary<string, string>> ParseGroups(string text)
    {
        var groups = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? current = null;
        foreach (var raw in text.Split('\n'))
        {
            string line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0 || line[0] == ';') continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                string name = line[1..^1];
                if (!groups.TryGetValue(name, out current))
                    groups[name] = current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                continue;
            }
            int eq = line.IndexOf('=');
            if (current != null && eq > 0) current[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return groups;
    }

    /// <summary>GOConfigFileReader: UTF-8 when the file says so or decodes cleanly, else ISO-8859-1 (old GO files).</summary>
    private static string ReadText(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private static int GetInt(Dictionary<string, string> sec, string key, int fallback = 0) =>
        sec.TryGetValue(key, out var v) && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : fallback;

    private static bool IsTrue(string v) =>
        v.Equals("Y", StringComparison.OrdinalIgnoreCase) || v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);

    private static string Bool(bool b) => b ? "Y" : "N";
    private static string Int(int n) => n.ToString(CultureInfo.InvariantCulture);
}
