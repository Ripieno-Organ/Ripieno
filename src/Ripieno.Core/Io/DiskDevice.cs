using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Ripieno.Core.Io;

/// <summary>How a disk is made, as far as the speed of a load goes.</summary>
public enum DiskKind { Unknown, Nvme, SataSsd, UsbSsd, Ssd, Spinning, UsbSpinning, Network }

/// <summary>
/// What the disk of a folder is: its maker's name for it and its kind, the one owner of that beside <see cref="Disk"/> (which
/// owns its name and its room). 28 Dec 2026, user on the Xeon: while an organ loads he wants to read which disk it comes from
/// and how fast, «Disco Volume · Samsung 990 EVO Plus 2 TB · SSD NVMe». Asked without any right of an administrator:
/// Linux from the kernel's files (/proc/self/mounts, /sys/class/block), Windows from the disk itself
/// (IOCTL_STORAGE_QUERY_PROPERTY); a system or a disk that does not answer gives the name alone.
/// </summary>
/// <param name="Model">"" when not known.</param>
public sealed record DiskDevice(string Model, DiskKind Kind)
{
    public static readonly DiskDevice Unknown = new("", DiskKind.Unknown);

    private static readonly ConcurrentDictionary<string, DiskDevice> Known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The disk <paramref name="path"/> is on; asked once for each disk (it does not change while Ripieno is open).</summary>
    public static DiskDevice Of(string path)
    {
        try
        {
            string root = Disk.RootOf(path);
            return Known.GetOrAdd(root, r => OperatingSystem.IsWindows() ? OfWindows(r) : OperatingSystem.IsLinux() ? OfLinux(r) : Unknown);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return Unknown; }
    }

    /// <summary>«C: · Samsung SSD 990 EVO Plus 2TB · SSD NVMe»: the disk's name, then what is known of it.</summary>
    public static string Text(string path) => Text(Disk.NameOf(path), Of(path));

    public static string Text(string name, DiskDevice device) =>
        string.Join(" · ", new[] { name, device.Model, KindText(device.Kind) }.Where(t => t.Length > 0));

    /// <summary>An NVMe disk is not always an M.2 card: said as what is sure.</summary>
    public static string KindText(DiskKind kind) => kind switch
    {
        DiskKind.Nvme => L.T("SSD NVMe"),
        DiskKind.SataSsd => L.T("SSD SATA"),
        DiskKind.UsbSsd => L.T("SSD su USB"),
        DiskKind.Ssd => L.T("SSD"),
        DiskKind.Spinning => L.T("disco meccanico"),
        DiskKind.UsbSpinning => L.T("disco meccanico su USB"),
        DiskKind.Network => L.T("cartella di rete"),
        _ => "",
    };

    /// <summary>The kind from what a system says: does it turn (null = not said), and how it is connected («nvme», «sata», «usb», else "").</summary>
    public static DiskKind KindOf(bool? spinning, string bus) => (spinning, bus) switch
    {
        (_, "nvme") => DiskKind.Nvme,
        (true, "usb") => DiskKind.UsbSpinning,
        (true, _) => DiskKind.Spinning,
        (false, "usb") => DiskKind.UsbSsd,
        (false, "sata") => DiskKind.SataSsd,
        (false, _) => DiskKind.Ssd,
        _ => DiskKind.Unknown,
    };

    // ------------------------------------------------------------------ Linux

    /// <summary>The device mounted at <paramref name="mount"/> as /proc/self/mounts names it (the last one counts), null when none.</summary>
    public static string? MountedAt(IEnumerable<string> mounts, string mount)
    {
        string? found = null;
        foreach (string line in mounts)
        {
            string[] parts = line.Split(' ');
            // spaces in a mount point are written \040
            if (parts.Length >= 2 && parts[1].Replace("\\040", " ", StringComparison.Ordinal) == mount) found = parts[0];
        }
        return found;
    }

    /// <summary>A share of another computer («//server/share» of CIFS, «server:/folder» of NFS), not a disk of this one.</summary>
    public static bool IsNetworkSource(string source) =>
        source.StartsWith("//", StringComparison.Ordinal) || (!source.StartsWith('/') && source.Contains(":/", StringComparison.Ordinal));

    private static DiskDevice OfLinux(string mount)
    {
        if (MountedAt(File.ReadLines("/proc/self/mounts"), mount) is not { } source) return Unknown;
        if (IsNetworkSource(source)) return new DiskDevice("", DiskKind.Network);
        if (!source.StartsWith("/dev/", StringComparison.Ordinal)) return Unknown;
        // /dev/disk/by-uuid/… and /dev/mapper/… are links to the real name
        string device = new FileInfo(source).ResolveLinkTarget(true)?.FullName ?? source;
        string block = "/sys/class/block/" + Path.GetFileName(device);
        string real = new DirectoryInfo(block).ResolveLinkTarget(true)?.FullName ?? block;
        // a partition is a folder inside its disk's
        string disk = File.Exists(Path.Combine(real, "partition")) ? Path.GetDirectoryName(real)! : real;
        string model = Read(Path.Combine(disk, "device", "model"));
        string turns = Read(Path.Combine(disk, "queue", "rotational"));
        string bus = Path.GetFileName(disk).StartsWith("nvme", StringComparison.Ordinal) ? "nvme"
            : real.Contains("/usb", StringComparison.Ordinal) ? "usb"
            : real.Contains("/ata", StringComparison.Ordinal) ? "sata" : "";
        return new DiskDevice(model, KindOf(turns == "1" ? true : turns == "0" ? false : null, bus));
    }

    private static string Read(string file)
    {
        try { return File.Exists(file) ? File.ReadAllText(file).Trim() : ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    // ------------------------------------------------------------------ Windows

    private const uint QueryProperty = 0x002D1400;   // IOCTL_STORAGE_QUERY_PROPERTY
    private const int DeviceProperty = 0, SeekPenaltyProperty = 7;
    /// <summary>The fixed part of a STORAGE_DEVICE_DESCRIPTOR as far as the bus.</summary>
    private const int DescriptorHead = 32;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);

    private static DiskDevice OfWindows(string root)
    {
        if (root.StartsWith(@"\\", StringComparison.Ordinal) || new DriveInfo(root).DriveType == DriveType.Network) return new DiskDevice("", DiskKind.Network);
        // No access asked: the questions below are answered to every user
        using var volume = CreateFileW(@"\\.\" + root.TrimEnd('\\'), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (volume.IsInvalid) return Unknown;
        var described = new byte[1024];
        if (!Ask(volume, DeviceProperty, described, out int length) || length < DescriptorHead) return Unknown;
        var (model, bus) = Described(described.AsSpan(0, Math.Min(length, described.Length)));
        var penalty = new byte[12];
        bool? spinning = Ask(volume, SeekPenaltyProperty, penalty, out int n) && n >= 9 ? penalty[8] != 0 : null;
        return new DiskDevice(model, KindOf(spinning, bus));
    }

    private static bool Ask(SafeFileHandle volume, int property, byte[] answer, out int length)
    {
        var query = new byte[12];   // STORAGE_PROPERTY_QUERY: the property, «standard query», nothing more
        BitConverter.TryWriteBytes(query, property);
        return DeviceIoControl(volume, QueryProperty, query, query.Length, answer, answer.Length, out length, IntPtr.Zero);
    }

    /// <summary>
    /// The maker's name and the connection out of a STORAGE_DEVICE_DESCRIPTOR: the vendor (often empty, or «NVMe») and the
    /// product, as ASCII texts at the offsets written at bytes 12 and 16; the bus at byte 28 (after the version, the size
    /// and four single bytes; checked on a real answer, 28 Dec 2026: «SSSTC CL4-8D256-HP» at 0x39, bus 17).
    /// </summary>
    public static (string Model, string Bus) Described(ReadOnlySpan<byte> descriptor)
    {
        if (descriptor.Length < DescriptorHead) return ("", "");
        string vendor = TextAt(descriptor, 12), product = TextAt(descriptor, 16);
        // (a vendor that only repeats the bus, or that the product already begins with, adds nothing)
        string model = vendor.Length == 0 || vendor.Equals("NVMe", StringComparison.OrdinalIgnoreCase) || product.StartsWith(vendor, StringComparison.OrdinalIgnoreCase)
            ? product : vendor + " " + product;
        string bus = BitConverter.ToInt32(descriptor[28..]) switch { 17 => "nvme", 11 or 3 => "sata", 7 => "usb", _ => "" };
        return (model.Trim(), bus);
    }

    /// <summary>The ASCII text whose place in the descriptor is written at <paramref name="offsetAt"/>; "" when there is none.</summary>
    private static string TextAt(ReadOnlySpan<byte> descriptor, int offsetAt)
    {
        int at = BitConverter.ToInt32(descriptor[offsetAt..]);
        if (at <= 0 || at >= descriptor.Length) return "";
        var text = descriptor[at..];
        int end = text.IndexOf((byte)0);
        return Encoding.ASCII.GetString(end < 0 ? text : text[..end]).Trim();
    }
}
