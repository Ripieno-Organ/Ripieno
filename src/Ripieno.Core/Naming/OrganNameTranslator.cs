using Ripieno.Core.Models.Go;

namespace Ripieno.Core.Naming;

/// <summary>What kind of object a rename proposal is about.</summary>
public enum NameTargetKind
{
    Stop, Rank, Manual, Coupler, Tremulant, Switch, DivisionalCoupler, Panel
}

/// <summary>
/// One proposed rename. <see cref="NewName"/> is editable by the user before applying, and
/// <see cref="Apply"/> is the only thing that touches the organ.
/// </summary>
public class NameProposal
{
    private readonly Action<string> _setter;

    public NameProposal(NameTargetKind kind, string context, string currentName,
        TranslatedName suggestion, Action<string> setter)
    {
        Kind = kind;
        Context = context;
        CurrentName = currentName;
        NewName = suggestion.Text;
        IsComplete = suggestion.IsComplete;
        UnknownWords = suggestion.UnknownWords;
        _setter = setter;
        Selected = suggestion.Changed(currentName);
    }

    public NameTargetKind Kind { get; }

    /// <summary>Where the object lives, e.g. the manual a stop belongs to.</summary>
    public string Context { get; }

    public string CurrentName { get; }
    public string NewName { get; set; }

    /// <summary>False when some word had no Italian equivalent, so the row needs a look.</summary>
    public bool IsComplete { get; }
    public IReadOnlyList<string> UnknownWords { get; }

    /// <summary>Whether the user wants this rename applied.</summary>
    public bool Selected { get; set; }

    public bool IsChange => !string.Equals(CurrentName, NewName, StringComparison.Ordinal);

    public void Apply(string name) => _setter(name);
}

/// <summary>Collects the Italian rename proposals for a whole organ.</summary>
public static class OrganNameTranslator
{
    /// <summary>
    /// Builds one proposal per stop, rank, manual, coupler, tremulant and switch. Nothing is
    /// changed here: the caller decides which proposals to apply.
    /// </summary>
    public static List<NameProposal> Propose(GoOrgan organ)
    {
        var proposals = new List<NameProposal>();

        for (int m = 0; m < organ.Manuals.Count; m++)
        {
            var manual = organ.Manuals[m];
            string manualName = manual.Name;

            proposals.Add(Make(NameTargetKind.Manual, "Keyboard", manual.Name, n => manual.Name = n));

            foreach (var stop in manual.Stops)
                proposals.Add(Make(NameTargetKind.Stop, manualName, stop.Name, n => stop.Name = n));

            foreach (var coupler in manual.Couplers)
                proposals.Add(Make(NameTargetKind.Coupler, manualName, coupler.Name, n => coupler.Name = n));
        }

        foreach (var rank in organ.Ranks)
            proposals.Add(Make(NameTargetKind.Rank, "Rank", rank.Name, n => rank.Name = n));

        foreach (var tremulant in organ.Tremulants)
            proposals.Add(Make(NameTargetKind.Tremulant, "Tremulant", tremulant.Name, n => tremulant.Name = n));

        foreach (var sw in organ.Switches)
            proposals.Add(Make(NameTargetKind.Switch, "Switch", sw.Name, n => sw.Name = n));

        foreach (var dc in organ.DivisionalCouplers)
            proposals.Add(Make(NameTargetKind.DivisionalCoupler, "Divisional coupler", dc.Name, n => dc.Name = n));

        return proposals;
    }

    /// <summary>
    /// Console labels that spell out an object's old name are rewritten too, so the drawstop
    /// engraving matches the renamed stop.
    /// </summary>
    public static int UpdatePanelLabels(GoOrgan organ, IReadOnlyDictionary<string, string> renames)
    {
        int updated = 0;
        foreach (var panel in organ.Panels)
            foreach (var element in panel.Elements)
            {
                if (string.IsNullOrEmpty(element.LabelText)) continue;
                if (!renames.TryGetValue(element.LabelText.Trim(), out string? newText)) continue;
                if (element.LabelText == newText) continue;
                element.LabelText = newText;
                updated++;
            }
        return updated;
    }

    private static NameProposal Make(NameTargetKind kind, string context, string current, Action<string> setter)
        => new(kind, context, current, ItalianOrganNames.Translate(current), setter);
}
