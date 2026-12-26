using Ripieno.Player.Engine.Midi;

namespace Ripieno.Player.Views;

/// <summary>Every word of «Una tastiera» (the button of the registration bar and its box): said in one place.</summary>
internal static class OneKeyboardText
{
    public static string Button => L.T("Una tastiera");
    public static string Tip => L.T("Con una tastiera sola suoni tutto l'organo: il basso ai piedi dalla mano sinistra, la melodia in evidenza o la tastiera divisa in due");
    public static string Offer => L.T("Nessuna tastiera collegata suona la pedaliera: con «Basso ai piedi» la suona la mano sinistra.");
    public static string Title => L.T("Una tastiera sola");
    public static string Intro => L.T("Aiuti per chi ha una tastiera sola o non ha la pedaliera. Valgono per le note che suoni tu sulla tastiera collegata, non per i brani che Ripieno suona da solo. La scelta resta per questo organo.");

    public static string Bass => L.T("Basso ai piedi");
    public static string BassExplained(string feet) => L.F("La nota più bassa della mano sinistra suona anche «{0}», e resta finché non suoni un altro basso o alzi tutte le dita.", feet);
    public static string NoFeet => L.T("Questo organo non ha la pedaliera.");

    public static string Name(RightHand right) => right switch
    {
        RightHand.Melody => L.T("Melodia in evidenza"),
        RightHand.Split => L.T("Tastiera divisa"),
        _ => L.T("Mani insieme"),
    };

    public static string Explained(RightHand right, string hands, string other) => right switch
    {
        RightHand.Melody => L.F("La nota più alta della mano destra suona anche «{0}»: tira lì un registro più forte e la melodia si sente sopra tutto.", other),
        RightHand.Split => L.F("La mano destra suona «{0}», la sinistra «{1}».", other, hands),
        _ => L.F("Le due mani suonano «{0}».", hands),
    };

    public static string NoOther => L.T("Questo organo ha una sola tastiera per le mani.");

    /// <summary>The key where the right hand begins, by its name (middle C said so).</summary>
    public static string Point(int key) =>
        key == OneKeyboard.DefaultPoint ? L.F("{0} (Do centrale)", CantoEditing.NoteName(key)) : CantoEditing.NoteName(key);

    public static string PointExplained => L.T("Il primo tasto della mano destra: i tasti più bassi sono la mano sinistra.");
    public static string PointLower => L.T("Un tasto più in basso");
    public static string PointHigher => L.T("Un tasto più in alto");
}
