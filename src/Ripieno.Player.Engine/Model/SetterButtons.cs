using System.Globalization;
using Ripieno.Player.Engine.Layout;

namespace Ripieno.Player.Engine.Model;

/// <summary>
/// What GrandOrgue's setter elements (the element Type of a panel: GC, Set, Full, Prev, Next, L0..L9,
/// General01.., CrescendoA.., SequencerLabel...) do and show on the player's organ. One mapping
/// for every view that draws them (drawn panels and GO's built-in console), after GOSetter.
/// </summary>
public static class SetterButtons
{
    /// <summary>"General01".."General50" (any case): the banked setter generals, not the ODF's General elements.</summary>
    public static int? GeneralNumber(string type) =>
        type.Length == 9 && type.StartsWith("GENERAL", StringComparison.OrdinalIgnoreCase)
        && int.TryParse(type.AsSpan(7), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
        && n is >= 1 and <= SetterGenerals.PerBank ? n : null;

    /// <summary>
    /// «Setter000Divisional003» (any case): the setter's divisional of ODF manual 0, button 4 (the name is 0-based). The caption is
    /// the button's number; before 8 Nov 2026 the raw name was printed, tiny, next to each button and the button did nothing.
    /// </summary>
    public static (int OdfManual, int Number)? SetterDivisionalOf(string type)
    {
        if (type.Length != 22 || !type.StartsWith("SETTER", StringComparison.OrdinalIgnoreCase) || string.Compare(type, 9, "DIVISIONAL", 0, 10, StringComparison.OrdinalIgnoreCase) != 0) return null;
        return int.TryParse(type.AsSpan(6, 3), NumberStyles.None, CultureInfo.InvariantCulture, out int m)
            && int.TryParse(type.AsSpan(19, 3), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
            && n < CombinationMemory.SetterDivisionalsPerManual ? (m, n + 1) : null;
    }

    /// <summary>
    /// Italian captions of the setter buttons, used where GO would print its English type name (a
    /// button the ODF does not caption itself). Live values ("Current") are in <see cref="LiveCaption"/>.
    /// </summary>
    public static string Caption(string type) => type.ToUpperInvariant() switch
    {
        "PREV" => L.T("Prec."),
        "NEXT" => L.T("Succ."),
        "CURRENT" => L.T("Attuale"),
        "HOME" => "000",
        "GC" => "G.C.",
        "SET" => "Set",
        "FULL" => L.T("Tutto"),
        "M1" => "-1",
        "M10" => "-10",
        "M100" => "-100",
        "P1" => "+1",
        "P10" => "+10",
        "P100" => "+100",
        "SETTERN" => "N",
        "INSERT" => L.T("Inserisci"),
        "DELETE" => L.T("Elimina"),
        "REGULAR" => L.T("Normale"),
        "GENERALPREV" or "CRESCENDOPREV" => "<",
        "GENERALNEXT" or "CRESCENDONEXT" => ">",
        "CRESCENDOCURRENT" => L.T("Attuale"),
        "CRESCENDOOVERRIDE" => L.T("Sostituisci"),
        { Length: 2 } t when t[0] == 'L' && char.IsAsciiDigit(t[1]) => t[1..],
        { Length: 10 } t when t.StartsWith("CRESCENDO", StringComparison.Ordinal) && t[9] is >= 'A' and <= 'D' => t[9..],
        { } t when GeneralNumber(t) is int n => n.ToString(CultureInfo.InvariantCulture),
        { } t when SetterDivisionalOf(t) is { } d => d.Number.ToString(CultureInfo.InvariantCulture),
        _ => type,
    };

    /// <summary>The setter buttons that stay lit (GOSetter Display calls); null for the ones that only light while held.</summary>
    public static bool? State(OrganController organ, string type) => type.ToUpperInvariant() switch
    {
        "SET" => organ.SetMode,
        "FULL" => organ.StoreInvisible,
        "REGULAR" => organ.SetterType == SetterType.Regular,
        "SCOPE" => organ.SetterType == SetterType.Scope,
        "SCOPED" => organ.SetterType == SetterType.Scoped,
        "HOME" => organ.Sequencer.Position == 0,
        "SETTERN" => organ.Sequencer.IsEnteringNumber,
        "CRESCENDOOVERRIDE" => organ.Crescendo.OverrideMode,
        { Length: 2 } t when t[0] == 'L' && char.IsAsciiDigit(t[1]) => organ.Sequencer.Position % 10 == t[1] - '0',
        { Length: 10 } t when t.StartsWith("CRESCENDO", StringComparison.Ordinal) && t[9] is >= 'A' and <= 'D' => organ.Crescendo.Bank == t[9] - 'A',
        { } t when GeneralNumber(t) is int n => organ.SetterGenerals.IsLit(n),
        { } t when SetterDivisionalOf(t) is { } d => organ.IsSetterDivisionalLit(organ.ManualIndexByOdfNumber(d.OdfManual), d.Number),
        _ => null,
    };

    /// <summary>The text of GO's setter displays (sequencer position, general bank, crescendo step); null for other elements.</summary>
    public static string? Display(OrganController organ, string type) => type.ToUpperInvariant() switch
    {
        "SEQUENCERLABEL" => organ.Sequencer.DisplayText,
        "GENERALLABEL" => organ.SetterGenerals.BankLetter,
        "CRESCENDOLABEL" => organ.Crescendo.Step.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    /// <summary>The buttons whose caption is a live value (GO's "Current" buttons); null when the caption is fixed.</summary>
    public static string? LiveCaption(OrganController organ, string type) => type.ToUpperInvariant() switch
    {
        "CURRENT" => organ.Sequencer.DisplayText,
        "CRESCENDOCURRENT" => organ.Crescendo.Step.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };

    /// <summary>
    /// The piston a button of GO's console is, as MIDI learn names it (manual -1 = general, number 0 = GC,
    /// -2 = Set); null for drawstops and the setter buttons without a MIDI binding.
    /// </summary>
    public static (int Manual, int Number)? PistonOf(OrganController organ, GoControlRef c) => c.Kind switch
    {
        GoControlKind.General => (-1, c.Index),
        GoControlKind.Divisional => (organ.ManualIndexByOdfNumber(c.Manual), c.Index),
        GoControlKind.Setter => c.SetterName?.ToUpperInvariant() switch { "GC" => (-1, 0), "SET" => (-1, -2), _ => null },
        _ => null,
    };

    /// <summary>The lit state of a console button that is not a drawstop: setter buttons and the last general/divisional recalled; null when it only lights while held.</summary>
    public static bool? Lit(OrganController organ, GoControlRef c) => c.Kind switch
    {
        GoControlKind.General => organ.IsGeneralLit(c.Index),
        GoControlKind.Divisional => organ.IsDivisionalLit(organ.ManualIndexByOdfNumber(c.Manual), c.Index),
        GoControlKind.Setter when c.SetterName != null => State(organ, c.SetterName),
        _ => null,
    };

    /// <summary>True for the element types that are displays (drawn as labels, never clicked).</summary>
    public static bool IsDisplay(string type) =>
        type.ToUpperInvariant() is "SEQUENCERLABEL" or "GENERALLABEL" or "CRESCENDOLABEL";

    /// <summary>GOSetter::ButtonStateChanged for the setter buttons the player models; the others do nothing.</summary>
    public static void Press(OrganController o, string type)
    {
        string t = type.ToUpperInvariant();
        switch (t)
        {
            case "GC": o.GeneralCancel(); break;
            case "SET": o.SetMode = !o.SetMode; break;
            case "FULL": o.StoreInvisible = !o.StoreInvisible; break;
            case "PREV": o.Sequencer.Previous(); break;
            case "NEXT": o.Sequencer.Next(); break;
            case "CURRENT": o.Sequencer.Current(); break;
            case "HOME": o.Sequencer.Home(); break;
            case "M1": o.Sequencer.Move(-1); break;
            case "M10": o.Sequencer.Move(-10); break;
            case "M100": o.Sequencer.Move(-100); break;
            case "P1": o.Sequencer.Move(1); break;
            case "P10": o.Sequencer.Move(10); break;
            case "P100": o.Sequencer.Move(100); break;
            case "INSERT": o.Sequencer.Insert(); break;
            case "DELETE": o.Sequencer.Delete(); break;
            case "SETTERN": o.Sequencer.ToggleNumberEntry(); break;
            case "REGULAR": o.SetterType = SetterType.Regular; break;
            case "SCOPE": o.SetterType = SetterType.Scope; break;
            case "SCOPED": o.SetterType = SetterType.Scoped; break;
            case "GENERALPREV": o.SetterGenerals.PreviousBank(); break;
            case "GENERALNEXT": o.SetterGenerals.NextBank(); break;
            case "CRESCENDOPREV": o.Crescendo.Previous(); break;
            case "CRESCENDONEXT": o.Crescendo.Next(); break;
            case "CRESCENDOCURRENT": o.Crescendo.Current(); break;
            case "CRESCENDOOVERRIDE": o.Crescendo.OverrideMode = !o.Crescendo.OverrideMode; break;
            case { Length: 2 } when t[0] == 'L' && char.IsAsciiDigit(t[1]): o.Sequencer.Digit(t[1] - '0'); break;
            case { Length: 10 } when t.StartsWith("CRESCENDO", StringComparison.Ordinal) && t[9] is >= 'A' and <= 'D': o.Crescendo.SetBank(t[9] - 'A'); break;
            default:
                if (GeneralNumber(t) is int n) o.SetterGenerals.Push(n);
                else if (SetterDivisionalOf(t) is { } d) o.RecallSetterDivisional(o.ManualIndexByOdfNumber(d.OdfManual), d.Number);
                break;
        }
    }
}
