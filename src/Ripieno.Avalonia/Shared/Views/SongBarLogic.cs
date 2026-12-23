using System.Globalization;
using System.IO;
using Ripieno.Player.Services;

namespace Ripieno.Player.Views;

/// <summary>
/// What the «Suona MIDI…» bar does and shows, without drawing it: one source for the WPF SongBar and the Avalonia one
/// (18 Nov 2026). A piece of the Liturgia or the Canti that has started has priority (8 Nov 2026, user): the bar's
/// controls are off and say where to stop it; a piece on the stand that has not started is not the bar's.
/// </summary>
internal static class SongBarLogic
{
    /// <summary>One press of «−» or «+», a notch of the wheel: 5%, as the Liturgia's speed.</summary>
    public const double SpeedStep = 0.05;

    /// <summary>The speed after a step, between half and one and a half of the written one (the canto's player limits).</summary>
    public static double Stepped(double now, double delta) => Math.Round(Math.Clamp(now + delta, 0.5, 1.5), 2);

    public static string SpeedText(double factor) => string.Create(CultureInfo.InvariantCulture, $"{factor * 100:0}%");

    public static string OpenText => L.T("Suona MIDI…");
    public static string OpenTip => L.T("Apri un file MIDI e ascoltalo con questo organo");
    public static string PlayTip => L.T("Avvia / pausa");
    public static string StopTip => L.T("Ferma e torna all'inizio");
    public static string SpeedLabel => L.T("Velocità");
    /// <summary>What the percentage does (6 Dec 2026, user: «non si capisce a cosa serve»).</summary>
    public static string SpeedTip => L.T("Velocità del brano: 100% = come è scritto. «−» e «+» (o la rotella del mouse) la cambiano del 5%, da 50% a 150%: più lento per studiarlo o seguirlo meglio. Tocca il numero per tornare a 100%. Si cambia anche mentre suona");
    public static string PickTitle => L.T("Scegli un brano da suonare (MIDI o MusicXML)");
    public static IReadOnlyCollection<string> Kinds { get; } = [".cantoRipieno", ".mid", ".midi", ".mxl", ".musicxml"];
    public static string NotRead => L.T("Non riesco a leggere il file MIDI");

    /// <summary>Where the picker opens: the song archive, else the MIDI folder, else the documents.</summary>
    public static string Root(PlayerSettings s) =>
        new[] { s.SongsFolder, s.MidiFolder }.FirstOrDefault(f => !string.IsNullOrWhiteSpace(f) && Directory.Exists(f))
            ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

    /// <summary>
    /// The play button: a piece on the stand that has not started is not the bar's, so the bar's own file comes back (true
    /// = played); when there is none, false: the bar asks for a file. Pauses or resumes the bar's own piece.
    /// </summary>
    public static bool PlayOrPause(OrganSession session, double speed)
    {
        if (session.StandPieceStarted) return true;   // the Liturgia has priority; the button is off anyway
        if (session.StandHasPiece || session.Song is null)
        {
            if (!session.RestoreParkedSong()) return false;
            ApplySpeed(session, speed);
            session.PlaySong();
            return true;
        }
        if (session.Song.Playing) session.PauseSong(); else session.PlaySong();
        return true;
    }

    public static void Stop(OrganSession session)
    {
        if (!session.StandHasPiece) session.StopSong();
    }

    public static void Seek(OrganSession session, double fraction)
    {
        if (!session.StandHasPiece && session.Song is { } song) session.SeekSong(fraction * song.Song.DurationSeconds);
    }

    /// <summary>
    /// The bar's speed on what it plays: a canto (Bach's chorales) through its HymnPlayer, which sets the file's speed at every
    /// step (the closing ritardando) and so overwrote a speed put on the file (6 Dec 2026, user: «da 100 a 150 … la musica va
    /// uguale»); a plain MIDI file on its player.
    /// </summary>
    private static void ApplySpeed(OrganSession session, double speed)
    {
        if (session.Hymn != null && session.HymnFromBar) session.HymnSpeed = speed;
        else if (session.Song is { } song) song.Speed = speed;
    }

    public static void SetSpeed(OrganSession session, double speed)
    {
        if (!session.StandHasPiece) ApplySpeed(session, speed);
    }

    /// <summary>A bar piece read from its file, not yet on the player: <see cref="Read"/> gives it to <see cref="Load"/>.</summary>
    public sealed record PieceRead(OrganSession.BuiltHymn? Hymn, Ripieno.Player.Engine.Midi.MidiSong? Song);

    private static bool IsCanto(string path) => path.EndsWith(Ripieno.Player.Engine.Liturgy.CantoPackage.Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Reads and lays out the file without touching the player, so it runs off the screen's thread inside the busy box
    /// (21 Dec 2026, user: «Suona MIDI…» on a file of the server held the screen still). Throws what <see cref="Load"/> throws.
    /// </summary>
    public static PieceRead Read(string path) =>
        IsCanto(path) ? new PieceRead(OrganSession.ReadHymn(path, 1, null, 1, null, []), null) : new PieceRead(null, OrganSession.ReadSong(path));

    /// <summary>
    /// Loads a file (a canto package goes to the hymn player, which gives hands and pedal their own keyboards; a plain MIDI
    /// maps channels to manuals): <see cref="Start"/> then plays it. Returns the organ piece notice to show before starting
    /// (title, text), or null. Throws IOException, InvalidDataException, UnauthorizedAccessException or FormatException
    /// when the file cannot be read; false in <c>Loaded</c> when a piece of the Liturgia/Canti is on (it has priority).
    /// </summary>
    public static (bool Loaded, bool Hymn, (string Title, string Text)? Notice) Load(OrganSession session, string path, double speed, PieceRead? read = null)
    {
        if (session.StandPieceStarted) return (false, false, null);
        if (IsCanto(path))
        {
            session.LoadHymn(path, 1, origin: HymnOrigin.Bar, read: read?.Hymn);
            ApplySpeed(session, speed);
            return (true, true, OrganPieceNotice.Text(session, Path.GetFileNameWithoutExtension(path), path));
        }
        session.LoadSong(path, read?.Song);
        ApplySpeed(session, speed);
        return (true, false, null);
    }

    /// <summary>Starts what <see cref="Load"/> loaded.</summary>
    public static void Start(OrganSession session, bool hymn)
    {
        if (hymn) session.PlayHymn(); else session.PlaySong();
    }

    /// <summary>What the bar shows now.</summary>
    public sealed record State(bool Locked, string Why, string Name, bool Playing, double? Fraction, long Second, string Time);

    public static State Read(OrganSession session)
    {
        bool locked = session.StandPieceStarted;
        var song = session.StandHasPiece ? null : session.Song;
        if (locked) song = session.Song;
        string where = session.HymnOrigin == HymnOrigin.Canti ? "Canti" : "Liturgia";
        string why = locked ? L.F("Un canto di {0} è partito: vai su {0} e ferma la musica per usare questo comando", L.T(where)) : "";
        string name = locked ? (session.HymnOrigin == HymnOrigin.Canti ? L.T("Suona un canto di Canti") : L.T("Suona un canto di Liturgia"))
            : song != null && !session.StandHasPiece ? session.BarPieceName : session.HasParkedSong ? session.BarPieceName : "";
        if (song == null) return new State(locked, why, name, false, null, -1, "—");
        double length = Math.Max(0.001, song.Song.DurationSeconds);
        return new State(locked, why, name, song.Playing, Math.Clamp(song.Position / length, 0, 1), (long)song.Position,
            string.Create(CultureInfo.InvariantCulture, $"{Mmss(song.Position)} / {Mmss(length)}"));
    }

    private static string Mmss(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"m\:ss", CultureInfo.InvariantCulture);
}

/// <summary>
/// An organ piece on an organ where its stops were never memorised (7 Nov 2026, user: in «Canti» ask what to draw, and
/// when an organ is not set up say what to draw on the keyboards and the pedal): which keyboards it plays, once per
/// piece and organ in a session. The text is shared; each program shows it in its own box.
/// </summary>
internal static partial class OrganPieceNotice
{
    private static readonly HashSet<string> Told = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The notice to show now (title, text), or null: not an organ piece, its stops are saved, or already said.</summary>
    public static (string Title, string Text)? Text(OrganSession session, string title, string path)
    {
        if (!session.HymnIsOrganPiece || session.HymnHasSavedStops) return null;
        var keyboards = session.HymnKeyboards;
        if (keyboards.Count == 0 || !Told.Add(session.OrganKey + "|" + path)) return null;
        return (L.T("Registri da accendere"),
            L.F("«{0}» su «{1}» non ha ancora i suoi registri. Suona su:\n\n{2}\n\nAccendi i registri che vuoi su queste tastiere e sulla pedaliera, poi premi «Memorizza registri»: la prossima volta si accendono da soli. Se non accendi niente, Ripieno mette una registrazione semplice.",
                title, session.OrganName, string.Join("\n", keyboards.Select(k => "•  " + k))));
    }
}
