using Ripieno.Player.Engine.Liturgy;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

// What the boxes of the Liturgia know and say without drawing (19 Nov 2026, port to Avalonia): ONE source for the WPF
// boxes (CantoPicker.cs, MomentsEditor.cs, CelebrationChooser.cs) and the Avalonia ones (Pages/CantoPickerBox,
// MomentsBox, CelebrationBox). Each class here is the shared half of the WPF class of the same name.

/// <summary>«Scegli canto…»: which folder opens, which folders and cantos a folder shows, and their words.</summary>
internal static partial class CantoPicker
{
    /// <summary>What the organist chose: a canto, the «Canti» page, or nothing.</summary>
    public readonly record struct Choice(string? Path, bool OpenCanti);

    /// <summary>
    /// The folder the picker opens on: the one of the current canto when it lies in the repertoire's season, else the
    /// season (a top folder whose name is in the repertoire's name: «Natale» in «Messa di Natale», the longest one
    /// winning), else the current canto's folder, else the top.
    /// </summary>
    internal static string StartFolder(IReadOnlyList<CantoEntry> cantos, string? current, string? repertoire)
    {
        string currentGroup = cantos.FirstOrDefault(c => current != null && string.Equals(c.Path, current, StringComparison.OrdinalIgnoreCase))?.Group ?? "";
        string? season = string.IsNullOrWhiteSpace(repertoire) ? null
            : FoldersIn(cantos, "").Select(f => f.Name)
                .Where(name => Names(repertoire, name) || Names(repertoire, L.T(name)))   // «Natale» inside "Christmas (day)" too
                .OrderByDescending(name => name.Length).FirstOrDefault();
        if (season == null || Under(currentGroup, season) && currentGroup.Length > 0) return currentGroup;
        return season;

        static bool Names(string repertoire, string season) => System.Text.RegularExpressions.Regex.IsMatch(repertoire, $@"(?<!\w){System.Text.RegularExpressions.Regex.Escape(season)}(?!\w)",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
    }

    private static bool Under(string group, string sub) =>
        sub.Length == 0 || string.Equals(group, sub, StringComparison.OrdinalIgnoreCase) || group.StartsWith(sub + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>The folders right inside <paramref name="sub"/> that hold some canto, with how many each.</summary>
    internal static List<(string Name, string Sub, int Count)> FoldersIn(IReadOnlyList<CantoEntry> cantos, string sub) =>
        cantos.Where(c => Under(c.Group, sub) && !string.Equals(c.Group, sub, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Group[(sub.Length == 0 ? 0 : sub.Length + 1)..].Split('\\', '/')[0])
            .GroupBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => (g.Key, sub.Length == 0 ? g.Key : sub + "\\" + g.Key, g.Count()))
            .OrderBy(f => f.Item1, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>The cantos right in <paramref name="sub"/>.</summary>
    internal static List<CantoEntry> CantosIn(IReadOnlyList<CantoEntry> cantos, string sub) =>
        cantos.Where(c => string.Equals(c.Group, sub, StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>The folder above <paramref name="sub"/> («‹ Indietro»).</summary>
    internal static string Parent(string sub) => System.IO.Path.GetDirectoryName(sub) ?? "";

    /// <summary>A folder's button: its name, how many cantos, ✓ when the current canto is inside.</summary>
    internal static string FolderText(IReadOnlyList<CantoEntry> cantos, (string Name, string Sub, int Count) folder, string? current)
    {
        bool holdsCurrent = current != null && cantos.Any(c => Under(c.Group, folder.Sub) && string.Equals(c.Path, current, StringComparison.OrdinalIgnoreCase));
        return $"📁  {L.T(folder.Name)} ({folder.Count})" + (holdsCurrent ? "  ✓" : "");
    }

    internal static bool IsCurrent(CantoEntry canto, string? current) => current != null && string.Equals(canto.Path, current, StringComparison.OrdinalIgnoreCase);

    internal static string CantoText(CantoEntry canto, string? current) =>
        (IsCurrent(canto, current) ? "✓ " : "") + canto.Title + (canto.From != null ? L.F("  · da {0}", L.T(canto.From)) : "");

    internal static string CantoTip(CantoEntry canto) =>
        canto.From != null ? L.F("Sta in «{0}» ed è segnato «Anche per» questo momento: {1}", L.T(canto.From), canto.Path) : canto.Path;

    /// <summary>Where the picker is: the moment, then the folders down to <paramref name="sub"/>.</summary>
    internal static string Crumb(string moment, string sub) =>
        string.Join(" › ", new[] { L.T(moment) }.Concat(sub.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Select(L.T)));

    internal static string Title(string moment) => L.F("Il canto per: {0}", L.T(moment));
    internal static string Hint => L.T("I canti confermati di questo momento: già sistemati in «Canti» con introduzione, strofe, ritornello e coda.");
    internal static string Empty(string moment) => L.F("Per «{0}» non c'è ancora nessun canto confermato.\n\nApri «Canti», importa il brano (PDF, scansione, MIDI o MusicXML), segna strofe e ritornello e salva: da quel momento lo trovi qui.", L.T(moment));
    internal static string UpText => L.T("‹ Indietro");
    internal static string UpTip => L.T("Torna alla cartella sopra");
    internal static string CantiText => L.T("Prepara un canto in «Canti»…");
    internal static string CantiTip => L.T("Apre la pagina «Canti» per importare e sistemare un brano");
}

/// <summary>«Momenti…»: the parts of the Mass, the moments the celebration offers, and what each touch does.</summary>
public static partial class MomentsEditor
{
    /// <summary>The parts of the Mass, in order, with their titles.</summary>
    internal static readonly (MassPart Part, string Title)[] Parts =
    [
        (MassPart.Introduzione, "Riti di introduzione"), (MassPart.Parola, "Liturgia della Parola"), (MassPart.Eucaristia, "Liturgia eucaristica"),
        (MassPart.Comunione, "Riti di comunione"), (MassPart.Conclusione, "Riti di conclusione"), (MassPart.RitiPropri, "Riti propri di questa celebrazione"),
    ];

    /// <summary>A moment offered on the right: «+ Name» when it can be added, «✓ Name» when it is there already (once only).</summary>
    internal sealed record Offer(string Moment, string Text, string Tip, bool Can);

    /// <summary>The moments <paramref name="celebration"/> may have, by part (parts with none left out).</summary>
    internal static List<(string Title, List<Offer> Offers)> Catalogue(Celebration celebration, IReadOnlyList<RepertoireItem> items)
    {
        var parts = new List<(string, List<Offer>)>();
        foreach (var (part, title) in Parts)
        {
            var offers = MassMoments.All.Where(m => m.Part == part && Celebrations.Allows(celebration, m.Name)).OrderBy(m => m.Order)
                .Select(m =>
                {
                    bool can = Celebrations.CanAdd(celebration, items, m.Name);
                    return new Offer(m.Name, (can ? "+ " : "✓ ") + L.T(m.Name), can ? L.T(m.Hint) : L.T("C'è già: una volta sola"), can);
                }).ToList();
            if (offers.Count > 0) parts.Add((L.T(title), offers));
        }
        return parts;
    }

    /// <summary>«Altro…»: a moment of the parish's own custom, named by the organist, before the end.</summary>
    internal static string OtherText => "+ " + L.T("Altro…");
    internal static string OtherTip => L.T("Un momento con un nome tuo (va prima del finale)");
    internal static string OtherTitle => L.T("Un altro momento");
    internal static string OtherMessage => L.T("Il nome, come vuoi vederlo nel repertorio");

    /// <summary>Adds the moment typed for «Altro…»; true when it went in.</summary>
    internal static bool AddOther(Celebration celebration, List<RepertoireItem> items, string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || !Celebrations.CanAdd(celebration, items, name)) return false;
        MassMoments.Insert(items, name);
        return true;
    }

    internal static string Title(Repertoire repertoire) => L.F("Momenti di «{0}»", repertoire.Name);
    internal static string Hint => L.T("A destra i momenti che questa celebrazione può avere: toccane uno e va da solo al suo posto. L'ordine è quello della liturgia; a sinistra lo togli (il file del canto resta dov'è).");
    internal static string Which(Celebration celebration) => L.F("Celebrazione: {0}", L.T(celebration.Name));
    internal static string NoneText => L.T("Nessun momento: toccane uno a destra.");
    internal static string RemoveTip => L.T("Togli questo momento");
    internal static string ChangeText => L.T("Cambia celebrazione…");

    /// <summary>The question before a moment with a canto leaves the list; null when there is nothing to ask.</summary>
    internal static (string Title, string Message, string[] Answers)? RemoveQuestion(RepertoireItem item) =>
        string.IsNullOrEmpty(item.Path) ? null
            : (L.T("Togliere il momento?"), L.F("«{0}» ha già il canto «{1}»: esce dal repertorio, il file resta dov'è.", L.T(item.Moment), item.Title), [L.T("Togli"), L.T("Annulla")]);

    internal static string ChangeTitle(Repertoire repertoire) => L.F("«{0}»: quale celebrazione?", repertoire.Name);
    internal static string ChangeHint => L.T("I momenti diventano quelli della celebrazione scelta; i canti già scelti restano al loro momento.");

    /// <summary>
    /// Turns the list into <paramref name="chosen"/>'s; the notice of the cantos that no longer fit, null when none
    /// (or when the celebration is the same: then nothing changes and <paramref name="changed"/> is false).
    /// </summary>
    internal static (string Title, string Message)? ChangeTo(Repertoire repertoire, ref Celebration celebration, Celebration chosen, out bool changed)
    {
        changed = chosen.Name != celebration.Name;
        if (!changed) return null;
        var lost = Celebrations.ChangeTo(repertoire, chosen);
        celebration = chosen;
        return lost.Count == 0 ? null
            : (L.T("Canti che non ci stanno più"),
               L.F("«{0}» non ha questi momenti, i loro canti escono dal repertorio (i file restano dove sono): {1}.", L.T(chosen.Name), string.Join(", ", lost.Select(m => L.T(m)))));
    }
}

/// <summary>«Nuovo repertorio»: the groups of celebrations and their words.</summary>
public static partial class CelebrationChooser
{
    internal static string DefaultTitle => L.T("Nuovo repertorio: per quale celebrazione?");
    internal static string DefaultHint => L.T("I momenti cantati di solito, secondo il Messale. Poi con «Momenti…» aggiungi o togli quelli della tua parrocchia; lì puoi anche cambiare celebrazione.");

    /// <summary>The celebrations of each group, in the order of the Messale.</summary>
    internal static IEnumerable<(string Group, IEnumerable<Celebration> Celebrations)> ByGroup() =>
        Celebrations.Groups.Select(g => (L.T(g), Celebrations.All.Where(c => c.Group == g)));

    /// <summary>The moments a celebration brings, for the tooltip of its button.</summary>
    internal static string MomentsOf(Celebration c) =>
        string.Join(" · ", c.Moments.Count == 0 ? new[] { L.T("nessun momento") } : c.Moments.Select(m => L.T(m)));
}
