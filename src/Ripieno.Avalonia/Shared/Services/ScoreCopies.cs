using System.IO;
using System.Text.Json;
using System.Xml.Linq;
using Ripieno.Core.Io;

namespace Ripieno.Player.Services;

/// <summary>A score left unsaved by a Ripieno that ended before it could be saved: what it was, and where its copy is.</summary>
public sealed record KeptScore
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    /// <summary>The user's file it was opened from or saved in; null = never saved.</summary>
    public string? File { get; init; }
    /// <summary>The canto whose music it was; null = a score of its own.</summary>
    public string? Canto { get; init; }
    public DateTime Saved { get; init; }
    /// <summary>The user has been told at a start that it is there: not again at every start.</summary>
    public bool Told { get; init; }
}

/// <summary>
/// The scores being written, copied by themselves beside (30 Dec 2026, user: «fai il salvataggio automatico dell'Editor»): a
/// power cut or a crash took all that was not saved. The user's own file is never touched, only «Salva» writes it; the copy
/// goes away when the score is saved or let go, so one found at a start is work that was lost. Owner of the folder; who
/// copies and who offers is ScoreWriterPage.Recovery.cs.
/// </summary>
public static class ScoreCopies
{
    /// <summary>Null = a tool run or a test: nothing is written (as <see cref="LastSession"/>).</summary>
    public static string? Folder { get; set; }

    internal static readonly Lock Gate = new();
    internal static readonly HashSet<string> Live = [];   // the ones of the scores open now

    public static void Begin() => Folder = Path.Combine(PlayerSettings.Folder, "Partiture non salvate");

    public static string MusicOf(KeptScore kept) => Path.Combine(Folder!, kept.Id + ".musicxml");
    internal static string InfoOf(string id) => Path.Combine(Folder!, id + ".json");

    /// <summary>The copies of the scores of an earlier Ripieno, newest first.</summary>
    public static IReadOnlyList<KeptScore> Left()
    {
        lock (Gate)
        {
            var found = new List<KeptScore>();
            if (Folder == null || !Directory.Exists(Folder)) return found;
            foreach (string info in Directory.GetFiles(Folder, "*.json"))
                try
                {
                    if (SafeFile.Read(info, text => JsonSerializer.Deserialize<KeptScore>(text)) is { } kept && kept.Id == Path.GetFileNameWithoutExtension(info)
                        && !Live.Contains(kept.Id) && System.IO.File.Exists(MusicOf(kept))) found.Add(kept);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { AudioLoadLog.AppendError("copia di partitura non letta " + info, ex); }
            return found.OrderByDescending(k => k.Saved).ToList();
        }
    }

    /// <summary>The ones the user has not been told of yet, told from now on.</summary>
    public static IReadOnlyList<KeptScore> TakeUntold()
    {
        var untold = Left().Where(k => !k.Told).ToList();
        foreach (var kept in untold) Try(() => Write(kept with { Told = true }));
        return untold;
    }

    public static void Delete(KeptScore kept) => Try(() => Remove(kept.Id));

    internal static void Write(KeptScore kept) => SafeFile.WriteAllText(InfoOf(kept.Id), JsonSerializer.Serialize(kept));

    internal static void Remove(string id)
    {
        // The card first: music without it is offered to nobody
        System.IO.File.Delete(InfoOf(id));
        System.IO.File.Delete(Path.Combine(Folder!, id + ".musicxml"));
    }

    internal static void Try(Action work)
    {
        lock (Gate)
            try { if (Folder != null && Directory.Exists(Folder)) work(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AudioLoadLog.AppendError("copia di partitura", ex); }
    }
}

/// <summary>The copy of the one score a page of the editor has open.</summary>
public sealed class ScoreCopy
{
    private string _id = Guid.NewGuid().ToString("N");
    private byte[]? _last;
    private int _turn;        // a copy still being written when the score is saved must not come after
    private bool _there, _failed;

    /// <summary>Writes the copy, away from the window's thread; nothing when the music is the one already copied.</summary>
    public Task Keep(XDocument music, string title, string? file, string? canto)
    {
        if (ScoreCopies.Folder is not { } folder) return Task.CompletedTask;
        int turn = ++_turn;
        _there = true;
        return Task.Run(() =>
        {
            lock (ScoreCopies.Gate)
            {
                if (turn != Volatile.Read(ref _turn)) return;
                try
                {
                    using var bytes = new MemoryStream();
                    music.Save(bytes);
                    byte[] now = bytes.ToArray();
                    if (_last != null && now.AsSpan().SequenceEqual(_last)) return;
                    Directory.CreateDirectory(folder);
                    ScoreCopies.Live.Add(_id);
                    var kept = new KeptScore { Id = _id, Title = title, File = file, Canto = canto, Saved = DateTime.Now };
                    SafeFile.WriteAllBytes(ScoreCopies.MusicOf(kept), now);
                    ScoreCopies.Write(kept);
                    _last = now;
                }
                // (ArgumentException: a character XML refuses, pasted into a title: «Salva» says it)
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Xml.XmlException)
                {
                    if (!_failed) AudioLoadLog.AppendError("copia di partitura non scritta", ex);
                    _failed = true;   // once in the log, not every five seconds
                }
            }
        });
    }

    /// <summary>The score is saved, or the user let it go: no copy any more.</summary>
    public void Drop()
    {
        if (!_there) return;
        _there = false;
        Interlocked.Increment(ref _turn);
        ScoreCopies.Try(() => ScoreCopies.Remove(_id));
        _last = null;
    }

    /// <summary>The page goes on with a score left: its copy is this page's now, there until the score is saved.</summary>
    public void Adopt(KeptScore kept)
    {
        Drop();
        lock (ScoreCopies.Gate) ScoreCopies.Live.Add(kept.Id);
        (_id, _there, _last) = (kept.Id, true, null);
    }
}
