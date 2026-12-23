namespace Ripieno.Core.Imaging;

/// <summary>
/// Reads the pixel size of an image from its header, without decoding it.
///
/// Hauptwerk ImageSet objects usually omit ImageWidthPixels/ImageHeightPixels and let the
/// bitmap itself carry the size, so the converter has to look at the file to know how big a
/// drawstop or a keyboard key really is.
/// </summary>
public static class ImageSizeReader
{
    private static readonly Dictionary<string, (int W, int H)?> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Size of the image, or null when the file is missing or not a supported format.</summary>
    public static (int Width, int Height)? TryGetSize(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;

        lock (Cache)
        {
            if (Cache.TryGetValue(path, out var cached))
                return cached;
            var size = Read(path);
            Cache[path] = size;
            return size;
        }
    }

    private static (int, int)? Read(string path)
    {
        try
        {
            if (!Ripieno.Core.Io.OrganFiles.Exists(path)) return null;
            using var s = Ripieno.Core.Io.OrganFiles.OpenRead(path);
            using var r = new BinaryReader(s);

            var magic = r.ReadBytes(2);
            if (magic.Length < 2) return null;

            // BMP: 'BM', then DIB header at offset 14 (BITMAPINFOHEADER: width/height as int32)
            if (magic[0] == 'B' && magic[1] == 'M')
            {
                s.Position = 14;
                int headerSize = r.ReadInt32();
                if (headerSize >= 40)
                {
                    int w = r.ReadInt32();
                    int h = r.ReadInt32();
                    return (Math.Abs(w), Math.Abs(h));
                }
                if (headerSize == 12) // BITMAPCOREHEADER: width/height as int16
                    return (r.ReadInt16(), r.ReadInt16());
                return null;
            }

            // PNG: 8-byte signature, then IHDR with big-endian width/height
            if (magic[0] == 0x89 && magic[1] == 'P')
            {
                s.Position = 16;
                int w = ReadBigEndianInt32(r);
                int h = ReadBigEndianInt32(r);
                return w > 0 && h > 0 ? (w, h) : null;
            }

            // GIF: 'GI', size is little-endian at offset 6
            if (magic[0] == 'G' && magic[1] == 'I')
            {
                s.Position = 6;
                return (r.ReadUInt16(), r.ReadUInt16());
            }

            // JPEG: walk the segments up to the start-of-frame marker
            if (magic[0] == 0xFF && magic[1] == 0xD8)
                return ReadJpegSize(s, r);

            return null;
        }
        catch (IOException) { return null; } // includes EndOfStreamException on a truncated file
        catch (UnauthorizedAccessException) { return null; }
    }

    private static (int, int)? ReadJpegSize(Stream s, BinaryReader r)
    {
        while (s.Position < s.Length - 1)
        {
            if (r.ReadByte() != 0xFF) continue;

            byte marker = r.ReadByte();
            while (marker == 0xFF) marker = r.ReadByte(); // padding

            // Standalone markers carry no length
            if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) continue;

            int length = (r.ReadByte() << 8) | r.ReadByte();
            if (length < 2) return null;

            // SOF0..SOF15, excluding DHT (C4), JPG (C8) and DAC (CC)
            bool isStartOfFrame = marker >= 0xC0 && marker <= 0xCF
                                  && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
            if (isStartOfFrame)
            {
                r.ReadByte(); // sample precision
                int h = (r.ReadByte() << 8) | r.ReadByte();
                int w = (r.ReadByte() << 8) | r.ReadByte();
                return w > 0 && h > 0 ? (w, h) : null;
            }

            s.Position += length - 2;
        }
        return null;
    }

    private static int ReadBigEndianInt32(BinaryReader r)
    {
        var b = r.ReadBytes(4);
        return b.Length < 4 ? 0 : (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
    }
}
