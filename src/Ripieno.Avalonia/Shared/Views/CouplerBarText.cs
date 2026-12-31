using Ripieno.Player.Engine.Layout;
using Ripieno.Player.Engine.Model;

namespace Ripieno.Player.Views;

/// <summary>Every word of the couplers' bar (Controls.CouplerBar) and of its box in the organ settings: said in one place.</summary>
internal static class CouplerBarText
{
    public static string Name => L.T("Unioni");

    // ---- Impostazioni organo › Tastiere
    public static string Title => L.T("Barra delle unioni");
    public static string Choice => L.T("Mostra la barra delle unioni sopra quella delle memorie");
    public static string Explained => L.T("Tutte le unioni che l'organo può avere, anche quelle che non ha: ogni tastiera sulle altre e sul pedale, a 16', 8' e 4'. Quelle dell'organo restano le stesse: accese qui si accendono anche sulla console, e viceversa. Vale solo per questo organo.");

    // ---- The loudness of each keyboard, beside it in Impostazioni organo › Tastiere (Controls.KeyboardVolumes)
    public static string VolumesShort => L.T("Il cursore accanto a una tastiera è il suo volume, solo per questo organo. «Azzera» lo rimette a 0 dB.");
    public static string Volume => L.T("Volume");
    public static string VolumeMidi => L.T("Clic destro sul cursore: lo collega a una staffa o a una manopola MIDI.");
    public static string VolumeReset => L.T("Azzera");
    public static string VolumeZero => L.T("Rimette questa tastiera a 0 dB, come l'ha fatta il set");
    public static string VolumesTip => L.T("Il volume di ogni divisione dell'organo: tutte le sue canne insieme, anche quando suonano da un'altra tastiera con un'unione. Vale solo per questo organo e resta salvato. Doppio clic su un cursore: torna a 0 dB.");
    public static string VolumeTip(string division) => L.F("Volume di «{0}»", division);
    public static string GeneralVolume => L.T("Volume generale");

    /// <summary>The button beside a volume with no shoe yet, and what a tap on it does (Controls.ShoeMark).</summary>
    public static string ConnectShoe => L.T("Collega staffa");
    public static string VolumeMidiTap => L.T("Tocca, poi muovi la staffa o la manopola MIDI che deve regolare questo volume");
    public static string PickVolumeTip => L.T("Per i volumi tocca «Collega staffa», poi muovi la staffa vera");

    /// <summary>How far open a volume's MIDI shoe is (Controls.ShoeMark): «staffa 43 %».</summary>
    public static string Shoe(float open) => L.F("staffa {0} %", Math.Round(open * 100));

    /// <summary>«0 dB», «+2 dB», «−3,5 dB».</summary>
    public static string Db(double db) => db == 0 ? "0 dB" : (db > 0 ? "+" : "−") + Math.Abs(db).ToString("0.#", System.Globalization.CultureInfo.CurrentCulture) + " dB";

    /// <summary>16', 8' or 4'.</summary>
    public static string Pitch(int shift) => shift switch { 0 => "8'", > 0 => "4'", _ => "16'" };

    public static string PitchTip(int shift) => shift switch
    {
        0 => L.T("Unioni alla stessa altezza"),
        > 0 => L.T("Unioni un'ottava sopra; ogni tastiera anche su sé stessa"),
        _ => L.T("Unioni un'ottava sotto; ogni tastiera anche su sé stessa"),
    };

    /// <summary>What a plate does, in full, and whether the organ has it.</summary>
    public static string Tip(OrganController organ, CouplerChoice c)
    {
        string played = organ.TitleOf(c.Source), sounds = organ.TitleOf(c.Destination);
        string does = c.Source == c.Destination
            ? c.Shift > 0 ? L.F("Suonando «{0}» suona anche la sua ottava sopra", played) : L.F("Suonando «{0}» suona anche la sua ottava sotto", played)
            : c.Shift switch
            {
                0 => L.F("Suonando «{0}» suona anche «{1}»", played, sounds),
                > 0 => L.F("Suonando «{0}» suona anche «{1}» un'ottava sopra", played, sounds),
                _ => L.F("Suonando «{0}» suona anche «{1}» un'ottava sotto", played, sounds),
            };
        return does + "\n" + (c.IsOwn ? L.F("È quella dell'organo: «{0}»", organ.EngravedName(c.Knob)) : L.T("Aggiunta da Ripieno: questo organo non ce l'ha"));
    }

    /// <summary>The numeral and the name of a keyboard as the console writes it; a name that has the numeral in it («Manuale II») says it once.</summary>
    public static (string Numeral, string Name) Group(OrganController organ, ManualControl manual)
    {
        string numeral = organ.KeyboardNumeral(manual), title = organ.TitleOf(manual);
        if (numeral == OrganController.PedalNumeral) return ("", title);
        return title.Split(' ', '.').Contains(numeral) ? ("", title) : (numeral, title);
    }
}
