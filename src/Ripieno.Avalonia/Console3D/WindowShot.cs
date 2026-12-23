using System.Runtime.InteropServices;

namespace Ripieno.Player.Controls.Organ3D;

/// <summary>
/// What a window of the program really shows, asked of Windows itself (27 Nov 2026): the 3D drawn straight into a
/// window by the graphics card is in no picture of the program's, so the checks of <c>--temi</c> read it back this way.
/// Windows only; null elsewhere or when Windows gives nothing.
/// </summary>
internal static unsafe class WindowShot
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant;
    }

    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint window, nint dc, uint flags);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint thing);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint thing);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte* bits, BitmapInfoHeader* info, uint usage);

    /// <summary>The inside of <paramref name="window"/> as it is composed on screen (child windows and what the card drew included).</summary>
    public static Shot3D? Of(nint window)
    {
        if (!OperatingSystem.IsWindows() || !GetClientRect(window, out var rect)) return null;
        int w = rect.Right - rect.Left, h = rect.Bottom - rect.Top;
        if (w <= 0 || h <= 0) return null;
        nint screen = GetDC(window), memory = CreateCompatibleDC(screen), bitmap = CreateCompatibleBitmap(screen, w, h);
        nint before = SelectObject(memory, bitmap);
        try
        {
            const uint clientOnly = 1, fullContent = 2;
            if (!PrintWindow(window, memory, clientOnly | fullContent)) return null;
            SelectObject(memory, before);
            var pixels = new byte[w * h * 4];
            var info = new BitmapInfoHeader { Size = (uint)sizeof(BitmapInfoHeader), Width = w, Height = -h, Planes = 1, BitCount = 32 };
            fixed (byte* p = pixels)
                if (GetDIBits(memory, bitmap, 0, (uint)h, p, &info, 0) == 0) return null;
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            return new Shot3D(w, h, pixels);
        }
        finally
        {
            DeleteObject(bitmap);
            DeleteDC(memory);
            ReleaseDC(window, screen);
        }
    }
}
