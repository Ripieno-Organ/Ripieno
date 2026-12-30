using System.Globalization;

namespace Ripieno.Core.Models.Go;

/// <param name="VolumeM3">Null = without end (open air, a blower): its pressure never moves.</param>
/// <param name="PressureInches">Of one without end: its pressure. Of a <paramref name="Weighted"/> one: the pressure its
/// weight makes, which it cannot go above (0 for any other).</param>
/// <param name="Weighted">A bellows with a weight on its board.</param>
public sealed record GoWindCompartment(int Id, double? VolumeM3, double PressureInches, bool Weighted);

/// <param name="Open">False = a valve shut while the organ plays.</param>
public sealed record GoWindLinkage(int From, int To, double FlowKgPerSecond, double AtInches, bool Open);

/// <summary>
/// The wind system a Hauptwerk organ describes, carried in the organ file (29 Dec 2026). GrandOrgue has no such thing,
/// so it travels as comment lines of the [Organ] section, which GrandOrgue ignores (zero warnings is a rule); the air of
/// each pipe is a comment line of its rank (<see cref="PipesPrefix"/>). This class is the one owner of those lines; what
/// the player makes of the data is WindNetwork's (Ripieno.Player.Engine).
/// </summary>
public sealed class GoWind
{
    public const string CompartmentPrefix = ";RipienoWindCompartment=", LinkagePrefix = ";RipienoWindLinkage=", FlatPrefix = ";RipienoWindFlat=";
    /// <summary>In a rank: for each pipe «compartment,flow,at inches,pitch share,level share», pipes apart by «|», nothing for a pipe without wind.</summary>
    public const string PipesPrefix = ";RipienoWindPipes=";

    public List<GoWindCompartment> Compartments { get; } = [];
    public List<GoWindLinkage> Linkages { get; } = [];

    /// <summary>How the organ's pipes go flat: this many cents at this share of their air (the commonest of its layers).</summary>
    public double FlatCents { get; set; } = 3.3;
    public double FlatAtFlowShare { get; set; } = 0.968;

    private static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    private static bool D(string s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    /// <summary>The comment lines of the [Organ] section.</summary>
    public IEnumerable<string> Lines()
    {
        foreach (var c in Compartments)
            yield return CompartmentPrefix + string.Join(",", c.Id.ToString(CultureInfo.InvariantCulture), c.VolumeM3 is { } v ? N(v) : "inf", N(c.PressureInches), c.Weighted ? "1" : "0");
        foreach (var l in Linkages)
            yield return LinkagePrefix + string.Join(",", l.From.ToString(CultureInfo.InvariantCulture), l.To.ToString(CultureInfo.InvariantCulture), N(l.FlowKgPerSecond), N(l.AtInches), l.Open ? "1" : "0");
        yield return FlatPrefix + N(FlatCents) + "," + N(FlatAtFlowShare);
    }

    /// <summary>The wind in the comments of an [Organ] section; null when it carries none.</summary>
    public static GoWind? Read(IEnumerable<string> comments)
    {
        var wind = new GoWind();
        foreach (string raw in comments)
        {
            string line = raw.Trim();
            if (line.StartsWith(CompartmentPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string[] p = line[CompartmentPrefix.Length..].Split(',');
                if (p.Length < 4 || !int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || !D(p[2], out double pressure)) continue;
                double? volume = p[1] == "inf" ? null : D(p[1], out double v) ? v : 0;
                wind.Compartments.Add(new GoWindCompartment(id, volume, pressure, p[3] == "1"));
            }
            else if (line.StartsWith(LinkagePrefix, StringComparison.OrdinalIgnoreCase))
            {
                string[] p = line[LinkagePrefix.Length..].Split(',');
                if (p.Length < 5 || !int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int from)
                    || !int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int to) || !D(p[2], out double flow) || !D(p[3], out double at)) continue;
                wind.Linkages.Add(new GoWindLinkage(from, to, flow, at, p[4] == "1"));
            }
            else if (line.StartsWith(FlatPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string[] p = line[FlatPrefix.Length..].Split(',');
                if (p.Length >= 2 && D(p[0], out double cents) && D(p[1], out double share)) (wind.FlatCents, wind.FlatAtFlowShare) = (cents, share);
            }
        }
        return wind.Compartments.Count == 0 ? null : wind;
    }

    /// <summary>The line of a rank's pipes; null when none of them has wind of its own.</summary>
    public static string? PipesLine(IReadOnlyList<GoPipe> pipes)
    {
        if (!pipes.Any(p => p.WindCompartment > 0)) return null;
        return PipesPrefix + string.Join("|", pipes.Select(p => p.WindCompartment <= 0 ? ""
            : string.Join(",", p.WindCompartment.ToString(CultureInfo.InvariantCulture), N(p.WindFlow), N(p.WindAtInches), N(p.WindPitchShare), N(p.WindLevelShare))));
    }

    /// <summary>Gives the pipes of a rank the wind its comments say.</summary>
    public static void ReadPipes(IEnumerable<string> comments, IReadOnlyList<GoPipe> pipes)
    {
        string? line = comments.Select(c => c.Trim()).FirstOrDefault(c => c.StartsWith(PipesPrefix, StringComparison.OrdinalIgnoreCase));
        if (line == null) return;
        string[] each = line[PipesPrefix.Length..].Split('|');
        for (int i = 0; i < each.Length && i < pipes.Count; i++)
        {
            string[] p = each[i].Split(',');
            if (p.Length < 5 || !int.TryParse(p[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int compartment)
                || !D(p[1], out double flow) || !D(p[2], out double at) || !D(p[3], out double pitch) || !D(p[4], out double level)) continue;
            (pipes[i].WindCompartment, pipes[i].WindFlow, pipes[i].WindAtInches, pipes[i].WindPitchShare, pipes[i].WindLevelShare) = (compartment, flow, at, pitch, level);
        }
    }
}
