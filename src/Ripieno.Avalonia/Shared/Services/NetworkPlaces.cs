using System.IO;
using System.Runtime.InteropServices;

namespace Ripieno.Player.Services;

/// <summary>
/// The network folders the file picker offers beside the disks (12 Dec 2026, user: «così però non posso aprire le cartelle
/// di rete»): the shares already used or typed («\\SERVER\Organi»), remembered one per line in a small file of the
/// settings folder, and the shares of a server («\\SERVER» alone). Read by <see cref="Views.PieceFolders"/>; nothing here
/// touches the network on the screen's thread except the listing of one server's shares, asked by the user.
/// </summary>
internal static class NetworkPlaces
{
    private static string FilePath => Path.Combine(PlayerSettings.Folder, "cartelle-di-rete.txt");

    /// <summary>A network path: «\\server\…».</summary>
    public static bool IsNetwork(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) && !path.StartsWith(@"\\?\", StringComparison.Ordinal);

    /// <summary>A server alone («\\SERVER»): its shares are listed, it holds no files of its own.</summary>
    public static bool IsServer(string path) => IsNetwork(path) && path.TrimEnd('\\').IndexOf('\\', 2) < 0;

    /// <summary>The share a network path lives on («\\SERVER\Organi\Bach» -> «\\SERVER\Organi»), or null.</summary>
    public static string? ShareOf(string path)
    {
        if (!IsNetwork(path) || IsServer(path)) return null;
        try { return Path.GetPathRoot(path)?.TrimEnd('\\'); }
        catch (ArgumentException) { return null; }
    }

    /// <summary>The network folders remembered, in the order they were first used.</summary>
    public static IReadOnlyList<string> Remembered()
    {
        try
        {
            if (File.Exists(FilePath))
                return File.ReadAllLines(FilePath).Select(l => l.Trim()).Where(l => IsNetwork(l)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("cartelle di rete non lette", ex);
        }
        return [];
    }

    /// <summary>Remembers the share of every network path chosen or typed (a server alone is remembered as it is).</summary>
    public static void Remember(IEnumerable<string> paths)
    {
        var list = Remembered().ToList();
        bool changed = false;
        foreach (string p in paths)
        {
            string? keep = IsServer(p) ? p.TrimEnd('\\') : ShareOf(p);
            if (keep == null || list.Contains(keep, StringComparer.OrdinalIgnoreCase)) continue;
            list.Add(keep);
            changed = true;
        }
        if (changed) Save(list);
    }

    /// <summary>Takes a network folder off the list (the folder itself is not touched).</summary>
    public static void Forget(string path)
    {
        var list = Remembered().ToList();
        if (list.RemoveAll(p => p.Equals(path.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) > 0) Save(list);
    }

    public static bool IsRemembered(string path) => Remembered().Contains(path.TrimEnd('\\'), StringComparer.OrdinalIgnoreCase);

    private static void Save(List<string> list)
    {
        if (LibraryPrefs.ReadOnly) return;
        try
        {
            Directory.CreateDirectory(PlayerSettings.Folder);
            Ripieno.Core.Io.SafeFile.WriteAllText(FilePath, string.Join(Environment.NewLine, list));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AudioLoadLog.AppendError("cartelle di rete non salvate", ex);
        }
    }

    /// <summary>The disk shares of a server («\\SERVER» -> «\\SERVER\Organi», …), without the hidden ones ending in «$».</summary>
    public static IEnumerable<string> SharesOf(string server)
    {
        string name = server.TrimEnd('\\');
        if (!OperatingSystem.IsWindows()) throw new IOException(L.T("Su questo sistema scrivi il percorso completo della cartella condivisa."));
        int status = NetShareEnum(name, 1, out nint buffer, -1, out int read, out _, 0);
        if (status != 0 && status != 234) throw new IOException(L.F("Il server non risponde o non mostra le sue cartelle (errore {0}).", status));
        var shares = new List<string>();
        try
        {
            int size = Marshal.SizeOf<ShareInfo1>();
            for (int i = 0; i < read; i++)
            {
                var info = Marshal.PtrToStructure<ShareInfo1>(buffer + i * size);
                // Disk shares only (type 0), not printers, IPC$ or the hidden admin ones
                if ((info.Type & 0xFF) == 0 && info.Name is { Length: > 0 } n && !n.EndsWith('$'))
                    shares.Add(name + "\\" + n);
            }
        }
        finally { if (buffer != 0) NetApiBufferFree(buffer); }
        return shares.OrderBy(s => s, StringComparer.CurrentCultureIgnoreCase);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShareInfo1
    {
        public string Name;
        public uint Type;
        public string Remark;
    }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int NetShareEnum(string server, int level, out nint buffer, int maxLength, out int entriesRead, out int totalEntries, nint resumeHandle);

    [DllImport("netapi32.dll")]
    private static extern int NetApiBufferFree(nint buffer);
}
