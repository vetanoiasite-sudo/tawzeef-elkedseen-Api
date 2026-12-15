namespace Tawzeef.Application.Common;

/// <summary>Width × height read from a PNG or JPEG header — no imaging library needed. Used for
/// the commercial-ad minimum size (confirmed 2026-12-15, product owner: 800×250; two live ads
/// were 19px wide and showed as a dark box on the jobs page).</summary>
public static class ImageDimensions
{
    public const int MinAdWidth = 800;
    public const int MinAdHeight = 250;

    public static string AdTooSmallMessage(int width, int height) =>
        $"الصورة صغيرة ({width}×{height}). أقل مقاس للإعلان {MinAdWidth}×{MinAdHeight} بكسل عشان تبان واضحة.";

    public static bool IsBelowAdMinimum((int Width, int Height) size) =>
        size.Width < MinAdWidth || size.Height < MinAdHeight;

    /// <summary>Reads only the first bytes; returns null for anything that isn't a readable PNG/JPEG.</summary>
    public static (int Width, int Height)? TryRead(Stream stream)
    {
        var header = new byte[24];
        if (ReadFully(stream, header, 0, 24) < 24) return null;

        // PNG: signature, then the IHDR chunk — width and height are big-endian at 16 and 20.
        if (header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47)
        {
            var w = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
            var h = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
            return w > 0 && h > 0 ? (w, h) : null;
        }

        // JPEG: walk the segments until a start-of-frame marker, which holds height then width.
        if (header[0] == 0xFF && header[1] == 0xD8)
        {
            var buffer = new List<byte>(header);
            var pos = 2;
            byte[] chunk = new byte[4096];
            while (true)
            {
                while (buffer.Count < pos + 9)
                {
                    var n = stream.Read(chunk, 0, chunk.Length);
                    if (n <= 0) return null;
                    buffer.AddRange(chunk.AsSpan(0, n).ToArray());
                }
                if (buffer[pos] != 0xFF) return null;
                var marker = buffer[pos + 1];
                if (marker == 0xFF) { pos++; continue; }
                var length = (buffer[pos + 2] << 8) | buffer[pos + 3];
                var isSof = marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC);
                if (isSof)
                {
                    var h = (buffer[pos + 5] << 8) | buffer[pos + 6];
                    var w = (buffer[pos + 7] << 8) | buffer[pos + 8];
                    return w > 0 && h > 0 ? (w, h) : null;
                }
                if (length < 2) return null;
                pos += 2 + length;
                if (pos > 16 * 1024 * 1024) return null;
            }
        }

        return null;
    }

    private static int ReadFully(Stream stream, byte[] buffer, int offset, int count)
    {
        var total = 0;
        while (total < count)
        {
            var n = stream.Read(buffer, offset + total, count - total);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }
}
