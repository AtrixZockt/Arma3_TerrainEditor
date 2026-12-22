using System.Buffers.Binary;
using System.IO.Compression;

namespace DiGii.TerrainStudio.Formats.Images;

/// <summary>
/// Reads the first channel of a PNG (grey, or red of a colour image) at 8 or 16 bits, which is what
/// heightmaps are stored as. Interlaced and palette images are refused with a clear message.
/// </summary>
public static class PngReader
{
    private static ReadOnlySpan<byte> Signature => [137, 80, 78, 71, 13, 10, 26, 10];

    /// <summary>Width, height, bits per sample and the first channel of every pixel, 0..1, row 0 at the top.</summary>
    public static (int Width, int Height, int BitDepth, float[] Values) ReadFirstChannel(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        return ReadFirstChannel(fs, Path.GetFileName(path));
    }

    public static (int Width, int Height, int BitDepth, float[] Values) ReadFirstChannel(Stream stream, string name = "image")
    {
        Span<byte> sig = stackalloc byte[8];
        stream.ReadExactly(sig);
        if (!sig.SequenceEqual(Signature))
            throw new InvalidDataException($"{name} is not a PNG file.");

        int width = 0, height = 0, depth = 0, colorType = 0;
        var idat = new MemoryStream();
        Span<byte> head = stackalloc byte[8];
        while (true)
        {
            stream.ReadExactly(head);
            int length = BinaryPrimitives.ReadInt32BigEndian(head);
            uint type = BinaryPrimitives.ReadUInt32BigEndian(head[4..]);
            var data = new byte[length];
            stream.ReadExactly(data);
            stream.ReadExactly(head[..4]); // CRC, not checked: zlib checks the image data itself
            if (type == 0x49484452) // IHDR
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(4));
                depth = data[8];
                colorType = data[9];
                if (data[12] != 0)
                    throw new NotSupportedException($"{name} is interlaced; save it without interlacing.");
                if (colorType == 3)
                    throw new NotSupportedException($"{name} uses a colour palette; save it as greyscale.");
                if (depth is not (8 or 16))
                    throw new NotSupportedException($"{name} has {depth} bits per sample; 8 or 16 are supported.");
            }
            else if (type == 0x49444154) // IDAT
                idat.Write(data);
            else if (type == 0x49454E44) // IEND
                break;
        }
        if (width <= 0 || height <= 0)
            throw new InvalidDataException($"{name} has no image header.");

        int channels = colorType switch { 0 => 1, 2 => 3, 4 => 2, 6 => 4, _ => throw new NotSupportedException($"{name}: colour type {colorType} is not supported.") };
        int bpp = channels * depth / 8; // bytes per pixel
        int stride = width * bpp;
        var values = new float[(long)width * height];
        var prev = new byte[stride];
        var line = new byte[stride];
        float scale = depth == 16 ? 1f / 65535f : 1f / 255f;

        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        for (int y = 0; y < height; y++)
        {
            int filter = z.ReadByte();
            if (filter < 0) throw new InvalidDataException($"{name}: image data ends early.");
            z.ReadExactly(line);
            Unfilter(filter, line, prev, bpp);
            int row = y * width;
            if (depth == 16)
                for (int x = 0; x < width; x++)
                    values[row + x] = (line[x * bpp] << 8 | line[x * bpp + 1]) * scale;
            else
                for (int x = 0; x < width; x++)
                    values[row + x] = line[x * bpp] * scale;
            (prev, line) = (line, prev);
        }
        return (width, height, depth, values);
    }

    private static void Unfilter(int filter, byte[] line, byte[] prev, int bpp)
    {
        switch (filter)
        {
            case 0: break;
            case 1: for (int i = bpp; i < line.Length; i++) line[i] += line[i - bpp]; break;
            case 2: for (int i = 0; i < line.Length; i++) line[i] += prev[i]; break;
            case 3:
                for (int i = 0; i < line.Length; i++)
                    line[i] += (byte)(((i >= bpp ? line[i - bpp] : 0) + prev[i]) >> 1);
                break;
            case 4:
                for (int i = 0; i < line.Length; i++)
                {
                    int a = i >= bpp ? line[i - bpp] : 0, b = prev[i], c = i >= bpp ? prev[i - bpp] : 0;
                    int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
                    line[i] += (byte)(pa <= pb && pa <= pc ? a : pb <= pc ? b : c);
                }
                break;
            default: throw new InvalidDataException($"Unknown PNG filter {filter}.");
        }
    }
}
