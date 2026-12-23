using System.Text;

namespace Ripieno.Core.Io;

/// <summary>
/// The one way a file that must never be lost is written (settings, repertoires, cantos, stored combinations): whole to a
/// temporary file beside it, then moved over the old one. A crash, a full disk or a closed program half-way leaves the old
/// file as it was, never a cut one.
/// </summary>
public static class SafeFile
{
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
