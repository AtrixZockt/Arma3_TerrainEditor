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
        float[] values = [];
        var (width, height, depth, _) = Read(stream, name, (w, h) => values = new float[(long)w * h], (y, line, w, d, bpp) =>
        {
            int row = y * w;
            if (d == 16)
                for (int x = 0; x < w; x++)
                    values[row + x] = (line[x * bpp] << 8 | line[x * bpp + 1]) / 65535f;
            else
                for (int x = 0; x < w; x++)
                    values[row + x] = line[x * bpp] / 255f;
        });
        return (width, height, depth, values);
    }

    /// <summary>All pixels as R, G, B, A, 8 bits each.</summary>
    public static (int Width, int Height, byte[] Rgba) ReadRgba(Stream stream, string name = "image")
    {
        byte[] made = [];
        var (width, height, _, _) = Read(stream, name, (w, h) => made = new byte[(long)w * h * 4], (y, line, w, d, bpp) =>
        {
            int one = d / 8, channels = bpp / one;
            for (int x = 0; x < w; x++)
            {
                int o = (y * w + x) * 4, i = x * bpp;
                bool grey = channels < 3;
                made[o] = line[i];
                made[o + 1] = line[grey ? i : i + one];
                made[o + 2] = line[grey ? i : i + 2 * one];
                made[o + 3] = channels is 2 or 4 ? line[i + (channels - 1) * one] : (byte)255;
            }
        });
        return (width, height, made);
    }

    /// <summary>The colours row by row, three bytes a pixel, for pictures too large to hold whole; the row's array is used again.</summary>
    public static void ReadRgbRows(Stream stream, string name, Action<int, int> start, Action<int, byte[]> row)
    {
        byte[] rgb = [], palette = [];
        Read(stream, name, (w, h) => { rgb = new byte[w * 3]; start(w, h); }, (y, line, w, d, bpp) =>
        {
            int one = d / 8, step = bpp / one < 3 ? 0 : one;
            for (int x = 0; x < w; x++)
                if (palette.Length > 0) palette.AsSpan(line[x] * 3, 3).CopyTo(rgb.AsSpan(x * 3));
                else (rgb[x * 3], rgb[x * 3 + 1], rgb[x * 3 + 2]) = (line[x * bpp], line[x * bpp + step], line[x * bpp + 2 * step]);
            row(y, rgb);
        }, p => palette = p);
    }

    private delegate void Row(int y, byte[] line, int width, int depth, int bytesPerPixel);

    private static (int Width, int Height, int Depth, int Channels) Read(Stream stream, string name, Action<int, int> start, Row row, Action<byte[]>? palette = null)
    {
        Span<byte> sig = stackalloc byte[8];
        stream.ReadExactly(sig);
        if (!sig.SequenceEqual(Signature))
            throw new InvalidDataException(Tr($"{name} is not a PNG file."));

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
                    throw new NotSupportedException(Tr($"{name} is interlaced; save it without interlacing."));
                if (colorType == 3 && palette is null)
                    throw new NotSupportedException(Tr($"{name} uses a colour palette; save it as greyscale."));
                if (depth is not (8 or 16))
                    throw new NotSupportedException(Tr($"{name} has {depth} bits per sample; 8 or 16 are supported."));
            }
            else if (type == 0x504C5445 && colorType == 3) // PLTE; colours it leaves out are black
            {
                Array.Resize(ref data, 768);
                palette?.Invoke(data);
            }
            else if (type == 0x49444154) // IDAT
                idat.Write(data);
            else if (type == 0x49454E44) // IEND
                break;
        }
        if (width <= 0 || height <= 0)
            throw new InvalidDataException(Tr($"{name} has no image header."));

        int channels = colorType switch { 0 or 3 => 1, 2 => 3, 4 => 2, 6 => 4, _ => throw new NotSupportedException(Tr($"{name}: colour type {colorType} is not supported.")) };
        int bpp = channels * depth / 8; // bytes per pixel
        int stride = width * bpp;
        start(width, height);
        var prev = new byte[stride];
        var line = new byte[stride];

        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        for (int y = 0; y < height; y++)
        {
            int filter = z.ReadByte();
            if (filter < 0) throw new InvalidDataException(Tr($"{name}: image data ends early."));
            z.ReadExactly(line);
            Unfilter(filter, line, prev, bpp);
            row(y, line, width, depth, bpp);
            (prev, line) = (line, prev);
        }
        return (width, height, depth, channels);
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
