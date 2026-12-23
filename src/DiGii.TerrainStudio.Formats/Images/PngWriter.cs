using System.Buffers.Binary;
using System.IO.Compression;

namespace DiGii.TerrainStudio.Formats.Images;

/// <summary>Writes PNG files (8-bit RGBA and RGB, 16-bit grey) with no dependency beyond the base library.</summary>
public static class PngWriter
{
    /// <summary>
    /// Writes BGRA pixels (as Direct3D reads them back), rows top to bottom. Alpha is written as opaque unless
    /// <paramref name="keepAlpha"/> (a scene picture's alpha is whatever the last draw left; a thumbnail's is real).
    /// </summary>
    public static void WriteBgra(string path, ReadOnlySpan<byte> bgra, int width, int height, bool keepAlpha = false)
    {
        var raw = new byte[(width * 4 + 1) * height];
        for (int y = 0; y < height; y++)
        {
            int dst = y * (width * 4 + 1);
            raw[dst++] = 0; // filter: none
            var row = bgra.Slice(y * width * 4, width * 4);
            for (int x = 0; x < width; x++)
            {
                raw[dst++] = row[x * 4 + 2];
                raw[dst++] = row[x * 4 + 1];
                raw[dst++] = row[x * 4];
                raw[dst++] = keepAlpha ? row[x * 4 + 3] : (byte)255;
            }
        }

        Write(path, raw, width, height, bitDepth: 8, colorType: 6);
    }

    /// <summary>Writes 16-bit greyscale, rows top to bottom: the usual heightmap image.</summary>
    public static void WriteGray16(string path, ReadOnlySpan<ushort> values, int width, int height)
    {
        var raw = new byte[(width * 2 + 1) * height];
        for (int y = 0; y < height; y++)
        {
            int dst = y * (width * 2 + 1) + 1; // filter byte stays 0
            for (int x = 0; x < width; x++, dst += 2)
                BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(dst), values[y * width + x]);
        }
        Write(path, raw, width, height, bitDepth: 16, colorType: 0);
    }

    /// <summary>Writes a colour picture row by row, so a large one need not be held whole. Similar rows (a mask) become small.</summary>
    public static void WriteRgb(string path, int width, int height, Action<int, byte[]> fillRow) => WriteRows(path, width, height, 3, fillRow);

    /// <summary>Writes RGBA pixels as they are, rows top to bottom.</summary>
    public static void WriteRgba(string path, byte[] rgba, int width, int height) =>
        WriteRows(path, width, height, 4, (y, row) => rgba.AsSpan(y * width * 4, width * 4).CopyTo(row));

    private static void WriteRows(string path, int width, int height, int channels, Action<int, byte[]> fillRow)
    {
        Write(path, z =>
        {
            byte[] row = new byte[width * channels], above = new byte[width * channels], line = new byte[width * channels + 1];
            line[0] = 2; // filter: the difference to the row above
            for (int y = 0; y < height; y++)
            {
                fillRow(y, row);
                for (int i = 0; i < row.Length; i++) line[i + 1] = (byte)(row[i] - above[i]);
                z.Write(line);
                (row, above) = (above, row);
            }
        }, width, height, bitDepth: 8, colorType: (byte)(channels == 4 ? 6 : 2));
    }

    private static void Write(string path, byte[] raw, int width, int height, byte bitDepth, byte colorType) => Write(path, z => z.Write(raw), width, height, bitDepth, colorType);

    private static void Write(string path, Action<Stream> pixels, int width, int height, byte bitDepth, byte colorType)
    {
        using var file = File.Create(path);
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        header[8] = bitDepth;
        header[9] = colorType;
        WriteChunk(file, "IHDR", header);

        using var compressed = new MemoryStream();
        using (var z = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
            pixels(z);
        WriteChunk(file, "IDAT", compressed.ToArray());
        WriteChunk(file, "IEND", Array.Empty<byte>());
    }

    private static void WriteChunk(Stream s, string type, byte[] data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        s.Write(len);
        var typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
        s.Write(typeBytes);
        s.Write(data);
        uint crc = Crc(Crc(0xFFFFFFFFu, typeBytes), data) ^ 0xFFFFFFFFu;
        Span<byte> c = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(c, crc);
        s.Write(c);
    }

    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var t = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[n] = c;
        }
        return t;
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}
