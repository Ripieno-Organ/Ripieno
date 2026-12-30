using System.Text;

namespace Ripieno.Core.Io;

/// <summary>
/// The one way a file that must never be lost is written (settings, repertoires, cantos, stored combinations): whole to a
/// temporary file beside it, then moved over the old one. A crash, a full disk or a closed program half-way leaves the old
/// file as it was, never a cut one. And the way it is read (<see cref="Read{T}"/>): a file that is there but could not be
/// read is never written over by what the program went on with (30 Dec 2026: settings and memories held for a moment by a
/// backup were taken for «none», and the next save put the defaults in their place).
/// </summary>
public static class SafeFile
{
    /// <summary>Files that are there and could not be read: kept aside before anything is written in their place.</summary>
    private static readonly HashSet<string> Unread = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How long a file held by another program (a backup, an antivirus) is waited for.</summary>
    internal static int HeldMs = 1500;

    /// <summary>
    /// What <paramref name="parse"/> makes of the text of the file; default when there is no file. A file held by another
    /// program is tried again for a moment. When it cannot be read, or not understood, the exception goes to the caller, who
    /// goes on without it: the file is remembered, and the next write here keeps a copy of it beside before replacing it.
    /// </summary>
    public static T? Read<T>(string path, Func<string, T?> parse)
    {
        if (!File.Exists(path)) return default;
        for (var started = System.Diagnostics.Stopwatch.StartNew(); ;)
        {
            try
            {
                T? read = parse(File.ReadAllText(path));
                lock (Unread) Unread.Remove(Path.GetFullPath(path));
                return read;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return default; }
            catch (IOException) when (started.ElapsedMilliseconds < HeldMs) { Thread.Sleep(100); }
            catch
            {
                lock (Unread) Unread.Add(Path.GetFullPath(path));
                throw;
            }
        }
    }

    /// <summary>
    /// A copy of a whole file with its date: under a temporary name until it is complete, so a copy cut half way (a full disk,
    /// Ripieno closed) is never taken for the file. One already there stays.
    /// </summary>
    public static void CopyMissing(string from, string to)
    {
        if (File.Exists(to)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        string temp = to + ".tmp";
        try
        {
            File.Copy(from, temp, overwrite: true);
            File.SetLastWriteTimeUtc(temp, File.GetLastWriteTimeUtc(from));
            File.Move(temp, to);
        }
        catch
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    /// <summary>Deletes the file, as <see cref="Write"/> replaces it: one that could not be read is kept aside first.</summary>
    public static void Delete(string path)
    {
        KeepUnread(path);
        File.Delete(path);
    }

    /// <summary>The copy beside of a file that could not be read; throws (nothing is written) while it still cannot be copied.</summary>
    private static void KeepUnread(string path)
    {
        string full = Path.GetFullPath(path);
        lock (Unread) if (!Unread.Contains(full)) return;
        if (File.Exists(full))
        {
            string aside = full + "." + File.GetLastWriteTime(full).ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".rotto";
            if (!File.Exists(aside)) File.Copy(full, aside);
        }
        lock (Unread) Unread.Remove(full);
    }

    public static void WriteAllText(string path, string text, Encoding? encoding = null) =>
        WriteAllBytes(path, Bytes(text, encoding ?? new UTF8Encoding(false)));

    private static byte[] Bytes(string text, Encoding encoding)
    {
        byte[] mark = encoding.GetPreamble(), body = encoding.GetBytes(text);
        return mark.Length == 0 ? body : [.. mark, .. body];
    }

    public static void WriteAllBytes(string path, byte[] bytes) => Write(path, stream => stream.Write(bytes));

    /// <summary>
    /// The file written by <paramref name="fill"/> (a zip, bytes): on the disk for real before it takes the old one's place
    /// (a power cut after the move left an empty file), and the temporary file never stays behind when the write fails.
    /// </summary>
    public static void Write(string path, Action<Stream> fill)
    {
        KeepUnread(path);
        string temp = path + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                fill(stream);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
