using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ripieno.Player.Engine.Liturgy;

/// <summary>What a section of a hymn is for: it decides where it goes and which words it shows.</summary>
public enum CantoSectionKind { Introduzione, Strofa, Ritornello, Interludio, Coda }

/// <summary>
/// A part of a canto that may have stops of its own (26 Dec 2026, user: «la strofa con una certa registrazione, il ritornello
/// con un'altra»): the refrain, and the last round (the last stanza with the refrain that follows it). Everything else
/// plays with the canto's own sound.
/// </summary>
public enum CantoPart { Ritornello, UltimaStrofa }

/// <summary>How the organ starts a hymn: nothing, the marked introduction, the first bars of the stanza, or made up by Ripieno.</summary>
public enum CantoAttack { Nessuno, Introduzione, Battute, Inventato }

/// <summary>
/// One section of the written music, from a bar and beat to a bar and beat (both 1-based). <see cref="ToBeat"/> 0 means
/// "to the end of bar <see cref="ToBar"/>"; otherwise the section stops just before that beat, so a refrain that starts on
/// the upbeat of bar 12 is written From 12.4 and the verse before it To 12.4.
/// </summary>
public sealed class CantoSection
{
    public string Name { get; set; } = "";
    public CantoSectionKind Kind { get; set; } = CantoSectionKind.Strofa;
    public int FromBar { get; set; } = 1;
    public int FromBeat { get; set; } = 1;
    public int ToBar { get; set; } = 1;
    public int ToBeat { get; set; }

    /// <summary>What a newer Ripieno wrote here and this one does not know: kept and written back as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}

/// <summary>
/// An enum of canto.json read by name; a name this Ripieno does not know (written by a newer one) becomes
/// <paramref name="fallback"/> instead of making the whole canto unreadable (19 Dec 2026).
/// </summary>
internal sealed class KnownOrFallback<T>(T fallback) : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.TokenType switch
    {
        JsonTokenType.String => Enum.TryParse(reader.GetString(), ignoreCase: true, out T known) && Enum.IsDefined(known) ? known : fallback,
        JsonTokenType.Number => reader.TryGetInt32(out int n) && Enum.IsDefined(typeof(T), n) ? (T)Enum.ToObject(typeof(T), n) : fallback,
        _ => Skipped(ref reader),
    };

    private T Skipped(ref Utf8JsonReader reader)
    {
        reader.Skip();
        return fallback;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

/// <summary>
/// A hymn set up once by the organist, kept in a ".canto" file beside its MIDI or MusicXML (which stays as it is):
/// the sections by bar and the order they are played in, so the Mass never depends on what Ripieno guesses from
/// the notes. For every stanza the <see cref="Round"/> is played; a name in it ("Strofa") is first looked up with the
/// stanza's number ("Strofa 2"), so a file with written-out stanzas plays each one in turn.
/// </summary>
public sealed class Canto
{
    public const string Extension = ".canto";

    public int Version { get; set; } = 1;

    /// <summary>The file name of the music beside it (MIDI or MusicXML), without folder.</summary>
    public string File { get; set; } = "";

    public List<CantoSection> Sections { get; set; } = new();

    /// <summary>The section the organ plays alone before the choir comes in (instead of the intonation Ripieno makes up); null = made up.</summary>
    public string? Intro { get; set; }

    /// <summary>Sections sung once before the first stanza (often the refrain).</summary>
    public List<string> Before { get; set; } = new();

    /// <summary>Sections played for every stanza, in order (e.g. Strofa, Ritornello).</summary>
    public List<string> Round { get; set; } = new() { "Strofa" };

    /// <summary>Sections played once after the last stanza (the coda): the hymn ends with them, slowing down.</summary>
    public List<string> After { get; set; } = new();

    /// <summary>
    /// The hymn's own speed (1 = as written, 0.5..1.5), set in the canto editor (5 Nov 2026) so it travels with the file
    /// to the organ PC; null = not set, the repertoire row's speed is used.
    /// </summary>
    public double? Speed { get; set; }

    /// <summary>
    /// The stops drawn for this hymn, per organ (5 Nov 2026, user: memorise them in the canto, also from the editor). Key =
    /// the organ's file name without folder and extension ("Forcalquier v2 16 bit"), so the same organ on the organ PC
    /// finds them; value as OrganSession.CaptureRegistration ("manual|stop", "@tastiera|manual"). An organ not listed gets
    /// the automatic registration.
    /// </summary>
    public Dictionary<string, string[]> Registrations { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The sound for organs without stops memorised here (5 Nov 2026): found on any organ by stop names; null = the
    /// automatic one. Choosing it in the editor forgets the stops memorised for the organ it was chosen on.
    /// </summary>
    public HymnSound? Sound { get; set; }

    /// <summary>
    /// The sound of a part that has its own (key = <see cref="CantoPart"/> by name), for organs without stops memorised for
    /// that part: Ripieno draws it when it plays the canto by itself and comes to the part, and puts back what was drawn
    /// when the part is over. A part not listed plays as the rest of the canto.
    /// </summary>
    public Dictionary<string, HymnSound> PartSounds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The stops memorised for a part, per organ: part by name, then as <see cref="Registrations"/>. They win over <see cref="PartSounds"/>.</summary>
    public Dictionary<string, Dictionary<string, string[]>> PartRegistrations { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The staff played on the pedal, chosen in the canto editor (6 Nov 2026): null = automatic (only a staff written for
    /// the feet), -1 = no pedal, every staff on one keyboard; otherwise the track index of that staff.
    /// </summary>
    public int? PedalTrack { get; set; }

    /// <summary>Beats of silence added after a stanza before the refrain; 0 = in time, the last held notes giving up half a beat of breath (4 Dec 2026).</summary>
    public double BreathBeforeRefrain { get; set; }

    /// <summary>Beats of silence after the refrain (or between stanzas) before the next stanza; null = the usual breath (between rounds as in StanzaBreath; after the refrain in time, half a beat taken from the held notes).</summary>
    public double? BreathBeforeStanza { get; set; }

    /// <summary>
    /// Seconds of breath at a rest of every voice at a phrase end, where the chord is held over the rest (11 Nov 2026, user: «poi
    /// lo posso impostare per brano?»); in real time, the same at any speed. null = the usual 0.4 s.
    /// </summary>
    public double? PhraseBreathSeconds { get; set; }

    /// <summary>
    /// Semitones the organ plays the canto higher (+) or lower (-) than written (11 Nov 2026, user: «si potrebbe gestire il
    /// transponde all'interno del canto», «quando salvi lo tiene solo per quel canto»). The score keeps the written notes.
    /// </summary>
    public int Transpose { get; set; }

    /// <summary>
    /// The stanzas (1-based) left out by default (14 Nov 2026, user: «dentro canto possa scegliere le strofe … le può salvare,
    /// poi da liturgia se uno vuole le riattiva»): chosen in the canto editor, copied to the Liturgia when the canto is
    /// picked for a moment; the Liturgia can light them again for that moment.
    /// </summary>
    public List<int> SkipStanzas { get; set; } = new();

    /// <summary>
    /// «A risposta» (19 Dec 2026, user: the Salmo, the Preghiera dei fedeli): in the Liturgia the canto is played, then waits
    /// while a part is read; «Di nuovo» plays it again from the top, without the introduction, until «Ferma ora». null = by
    /// the moment it is sung at (<see cref="MassMoments.AnswersByDefault"/>).
    /// </summary>
    public bool? Responsorial { get; set; }

    /// <summary>Whether a canto (null = a file without one) sung at <paramref name="moment"/> is played «a risposta»; never an organ piece.</summary>
    public static bool Answers(Canto? canto, string? moment) =>
        canto?.MusicOnly != true && (canto?.Responsorial ?? MassMoments.AnswersByDefault(moment));

    /// <summary>The largest transposition offered either way.</summary>
    public const int MaxTranspose = 6;

    private static readonly string[] MajorNames = ["Do", "Reb", "Re", "Mib", "Mi", "Fa", "Fa#", "Sol", "Lab", "La", "Sib", "Si"];
    private static readonly string[] MinorNames = ["Do", "Do#", "Re", "Mib", "Mi", "Fa", "Fa#", "Sol", "Sol#", "La", "Sib", "Si"];

    /// <summary>
    /// The Italian name of the key with <paramref name="fifths"/> in the signature (-3 = three flats), moved by
    /// <paramref name="semitones"/>: «Mib», «Fa», «Do minore».
    /// </summary>
    public static string KeyName(int fifths, bool minor, int semitones)
    {
        int tonic = (((fifths * 7) % 12 + 12) % 12 + (minor ? 9 : 0) + semitones % 12 + 24) % 12;
        return minor ? L.F("{0} minore", L.T(MinorNames[tonic])) : L.T(MajorNames[tonic]);
    }

    /// <summary>
    /// How the organ starts the hymn before the choir (7 Nov 2026, user: the made-up intonation is not nice, let me
    /// choose): nothing, the marked introduction, the first bars of the stanza, or the made-up one. null = the marked
    /// introduction when there is one, else nothing. The Liturgia plays exactly this.
    /// </summary>
    public CantoAttack? Attack { get; set; }

    /// <summary>Bars of the stanza played as the introduction when <see cref="Attack"/> is <see cref="CantoAttack.Battute"/>.</summary>
    public int AttackBars { get; set; } = 2;

    /// <summary>The attack really played: an organ piece never has one, a missing introduction falls back to nothing.</summary>
    [JsonIgnore]
    public CantoAttack EffectiveAttack => MusicOnly ? CantoAttack.Nessuno : (Attack ?? (Intro != null ? CantoAttack.Introduzione : CantoAttack.Nessuno)) switch
    {
        CantoAttack.Introduzione when Intro == null => CantoAttack.Nessuno,
        var a => a,
    };

    /// <summary>
    /// «Solo musica» (7 Nov 2026, user: Bach at the Uscita or the Offertorio): an organ piece, not a hymn. One section
    /// from the first to the last bar, played once whatever the moment, no intonation, no stanzas.
    /// </summary>
    public bool MusicOnly { get; set; }

    /// <summary>
    /// For «Solo musica»: the staff the other hand plays on a second manual (a trio). null = automatic (a trio when the
    /// title says so), -1 = both hands on the main manual, otherwise the track index.
    /// </summary>
    public int? SecondManualTrack { get; set; }

    /// <summary>
    /// The choir's parts as set in «Canti» for the «Prove» page (17 Nov 2026): voice name (Soprano, Contralto, Tenore,
    /// Basso) -> the line of the score that sings it (<see cref="ChoirLine.Key"/>). Empty = Ripieno's guess
    /// (<see cref="ChoirParts.Guess"/>); a voice missing here is not in the score.
    /// </summary>
    public Dictionary<string, string> ChoirParts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The other moments this canto is good for (17 Nov 2026, user: «Anche per», a canto sung at the Offertorio and at the
    /// Comunione): catalogue names of <see cref="MassMoments"/>. The Liturgia lists it under them too, without a copy.
    /// </summary>
    public List<string> AlsoFor { get; set; } = new();

    /// <summary>
    /// The moments this canto is sung at, as tags (19 Dec 2026, user: «unica cartella canti con il tag all'interno del
    /// canto del momento»): catalogue names of <see cref="MassMoments"/>, the first = its main one. Empty = a canto of
    /// before the tags: its moments are the folder it lies in and <see cref="AlsoFor"/>. Who writes the tags uses
    /// <see cref="SetMoments"/>; who asks «which moments?» asks the archive (CantoLibrary.MomentsOf), the one reader of both.
    /// </summary>
    public List<string> Moments { get; set; } = new();

    /// <summary>
    /// The season or group the canto is listed under (Tutto l'anno, Natale, Avvento…), as a tag like <see cref="Moments"/>;
    /// null = not said: the subfolder of its moment it lies in.
    /// </summary>
    public string? Season { get; set; }

    /// <summary>The piece's card as written by hand (<see cref="PieceCard"/>, the owner): empty fields are read off the title by who lists the archive.</summary>
    public string? Composer { get; set; }
    public string? Form { get; set; }
    public string? Collection { get; set; }
    public string? Catalogue { get; set; }
    public List<string> Labels { get; set; } = new();

    /// <summary>The five fields above as one card.</summary>
    [JsonIgnore]
    public PieceCard Card
    {
        get => new(Composer?.Trim() ?? "", Form?.Trim() ?? "", Collection?.Trim() ?? "", Catalogue?.Trim() ?? "", Labels);
        set
        {
            static string? Said(string text) => text.Length > 0 ? text : null;
            (Composer, Form, Collection, Catalogue, Labels) = (Said(value.Composer), Said(value.Form), Said(value.Collection), Said(value.Catalogue), value.Labels.ToList());
        }
    }

    /// <summary>The moments written as tags: <see cref="Moments"/> is then the whole truth, so <see cref="AlsoFor"/> is emptied.</summary>
    public void SetMoments(IEnumerable<string> moments)
    {
        Moments = moments.Where(m => !string.IsNullOrWhiteSpace(m)).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
        if (Moments.Count > 0) AlsoFor = [];
    }

    /// <summary>What a newer Ripieno wrote in the canto and this one does not know: kept and written back as it is.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    /// <summary>The canto of an organ piece of <paramref name="bars"/> bars: everything, once.</summary>
    public static Canto WholePiece(string file, int bars) => new()
    {
        File = file,
        MusicOnly = true,
        Sections = [new CantoSection { Name = "Brano", Kind = CantoSectionKind.Strofa, FromBar = 1, ToBar = Math.Max(1, bars) }],
        Round = ["Brano"],
    };

    public string[]? RegistrationFor(string organName) =>
        organName.Length > 0 && Registrations.TryGetValue(organName, out var r) ? r : null;

    public HymnSound? SoundOf(CantoPart part) => PartSounds.TryGetValue(part.ToString(), out var sound) ? sound : null;

    public string[]? RegistrationFor(CantoPart part, string organName) =>
        organName.Length > 0 && PartRegistrations.TryGetValue(part.ToString(), out var organs) && organs.TryGetValue(organName, out var r) ? r : null;

    /// <summary>The part has stops of its own on this organ: memorised for it, or a sound named for any organ.</summary>
    public bool HasOwn(CantoPart part, string organName) => SoundOf(part) != null || RegistrationFor(part, organName) != null;

    /// <summary>The sound of a part for every organ; null = as the rest of the canto. The stops memorised for the part on <paramref name="organName"/> go: they would keep winning.</summary>
    public void SetSoundOf(CantoPart part, HymnSound? sound, string organName)
    {
        if (sound is { } chosen) PartSounds[part.ToString()] = chosen; else PartSounds.Remove(part.ToString());
        SetRegistration(part, organName, null);
    }

    /// <summary>The stops of a part on one organ; null = none memorised there.</summary>
    public void SetRegistration(CantoPart part, string organName, string[]? stops)
    {
        if (organName.Length == 0) return;
        string key = part.ToString();
        if (stops != null)
        {
            if (!PartRegistrations.TryGetValue(key, out var organs)) PartRegistrations[key] = organs = new(StringComparer.OrdinalIgnoreCase);
            organs[organName] = stops;
        }
        else if (PartRegistrations.TryGetValue(key, out var organs) && organs.Remove(organName) && organs.Count == 0) PartRegistrations.Remove(key);
    }

    /// <summary>
    /// The part whose own stops are drawn while a section of kind <paramref name="kind"/> plays, null = the canto's own. The
    /// ONE rule: the last round (its stanza and the refrain after it) before the refrain, and only parts that have stops of
    /// their own on this organ. Introduction, interlude and coda never change the stops.
    /// </summary>
    public CantoPart? PartAt(CantoSectionKind kind, bool lastRound, string organName)
    {
        if (MusicOnly || kind is not (CantoSectionKind.Strofa or CantoSectionKind.Ritornello)) return null;
        if (lastRound && HasOwn(CantoPart.UltimaStrofa, organName)) return CantoPart.UltimaStrofa;
        return kind == CantoSectionKind.Ritornello && HasOwn(CantoPart.Ritornello, organName) ? CantoPart.Ritornello : null;
    }

    public CantoSection? Section(string name) =>
        Sections.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The section a name stands for in stanza <paramref name="stanza"/> (1-based): "Strofa 2" when it exists, else "Strofa";
    /// with only numbered ones ("Strofa 1", "Strofa 2") a stanza past them starts again from the first.
    /// </summary>
    public CantoSection? SectionFor(string name, int stanza)
    {
        if ((Section($"{name} {stanza}") ?? Section(name)) is { } s) return s;
        var numbered = Numbered(name);
        return numbered.Count == 0 ? null : numbered[(stanza - 1) % numbered.Count];
    }

    /// <summary>Every section a name stands for, in order: "Coda" itself, or "Coda 1", "Coda 2"… when it is written in parts.</summary>
    public IReadOnlyList<CantoSection> SectionsNamed(string name) => Section(name) is { } s ? [s] : Numbered(name);

    private List<CantoSection> Numbered(string name) =>
        Sections.Select(s => (Section: s, Number: NumberAfter(s.Name, name))).Where(x => x.Number > 0)
            .OrderBy(x => x.Number).Select(x => x.Section).ToList();

    private static int NumberAfter(string full, string name) =>
        full.Length > name.Length + 1 && full.StartsWith(name + " ", StringComparison.OrdinalIgnoreCase)
        && int.TryParse(full.AsSpan(name.Length + 1), out int n) ? n : 0;

    /// <summary>
    /// How many stanzas are written out one after the other (Santo, then Benedetto): a song sung "once" plays them all.
    /// 1 when the stanza is one section repeated.
    /// </summary>
    [JsonIgnore]
    public int WrittenStanzas => Math.Max(1, Sections.Count(s => s.Kind == CantoSectionKind.Strofa));

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        // The two enums a canto cannot do without fall back to the plain choice; any other is read by name as before
        Converters = { new KnownOrFallback<CantoSectionKind>(CantoSectionKind.Strofa), new KnownOrFallback<CantoAttack>(CantoAttack.Nessuno), new JsonStringEnumConverter() },
    };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>The canto of a canto.json; what is missing or null in it is empty, never null (a file written by hand or by another Ripieno).</summary>
    public static Canto? FromJson(string json)
    {
        var canto = JsonSerializer.Deserialize<Canto>(json, Json);
        if (canto == null) return null;
        canto.File ??= "";
        canto.Sections = canto.Sections?.Where(s => s != null).ToList() ?? [];
        foreach (var s in canto.Sections) s.Name ??= "";
        canto.Before ??= [];
        canto.Round ??= [];
        canto.After ??= [];
        canto.SkipStanzas ??= [];
        canto.AlsoFor ??= [];
        canto.Moments ??= [];
        canto.Labels = canto.Labels?.Where(l => !string.IsNullOrWhiteSpace(l)).ToList() ?? [];
        // The reader makes its own dictionaries: the names of organs and voices are found whatever their capitals again
        canto.Registrations = Ordinal(canto.Registrations);
        canto.PartSounds = Ordinal(canto.PartSounds);
        canto.PartRegistrations = Ordinal(canto.PartRegistrations?.Where(p => p.Value != null).ToDictionary(p => p.Key, p => Ordinal(p.Value)));
        canto.ChoirParts = Ordinal(canto.ChoirParts);
        return canto;
    }

    private static Dictionary<string, T> Ordinal<T>(Dictionary<string, T>? read)
    {
        var known = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        if (read != null) foreach (var (key, value) in read) known[key] = value;
        return known;
    }

    /// <summary>The ".canto" file that goes with a music file (same folder, same name).</summary>
    public static string PathFor(string musicPath) => Path.ChangeExtension(musicPath, Extension);

    /// <summary>
    /// The canto beside a music file, or null when there is none, it cannot be read, or it was made for another file
    /// with the same name (Inno.mid and Inno.mxl in the same folder).
    /// </summary>
    public static Canto? Beside(string musicPath)
    {
        if (CantoPackage.IsPackage(musicPath)) return CantoPackage.LoadCanto(musicPath);   // one file: the canto is inside
        string path = PathFor(musicPath);
        if (!System.IO.File.Exists(path)) return null;
        try
        {
            var canto = FromJson(System.IO.File.ReadAllText(path));
            if (canto == null || canto.Sections.Count == 0) return null;
            string own = Path.GetFileName(musicPath);
            if (canto.File.Length > 0 && !string.Equals(canto.File, own, StringComparison.OrdinalIgnoreCase)) return null;
            return canto;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void Save(string musicPath)
    {
        if (CantoPackage.IsPackage(musicPath)) { CantoPackage.SaveCanto(musicPath, this); return; }
        File = Path.GetFileName(musicPath);
        Ripieno.Core.Io.SafeFile.WriteAllText(PathFor(musicPath), ToJson());
    }
}
