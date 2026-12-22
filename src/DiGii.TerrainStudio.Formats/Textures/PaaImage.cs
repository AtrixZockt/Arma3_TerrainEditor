using BIS.Core.Streams;
using BIS.PAA;

namespace DiGii.TerrainStudio.Formats.Textures;

public enum PaaFormat
{
    Unsupported,
    Dxt1,
    Dxt5,
}

/// <summary>
/// A PAA texture with its mip levels as raw block-compressed data, ready for a GPU upload
/// without decoding (DXT1 = BC1, DXT5 = BC3).
/// </summary>
public sealed class PaaImage
{
    private PaaImage(PaaFormat format, int width, int height, List<byte[]> mips)
    {
        Format = format;
        Width = width;
        Height = height;
        Mips = mips;
    }

    public PaaFormat Format { get; }
    public int Width { get; }
    public int Height { get; }

    /// <summary>Mip levels, largest first. Each holds 4x4 blocks: 8 bytes each for DXT1, 16 for DXT5.</summary>
    public IReadOnlyList<byte[]> Mips { get; }

    public static PaaImage Load(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        return Read(fs);
    }

    /// <summary>Reads a PAA from a stream (for example a file already read into memory).</summary>
    public static PaaImage Read(Stream stream)
    {
        var input = new BinaryReaderEx(stream);
        var paa = new PAA(input, isPac: false);
        var format = paa.Type switch
        {
            PAAType.DXT1 => PaaFormat.Dxt1,
            PAAType.DXT5 => PaaFormat.Dxt5,
            _ => PaaFormat.Unsupported,
        };
        var mips = new List<byte[]>();
        if (format != PaaFormat.Unsupported)
        {
            foreach (var mip in paa.Mipmaps)
            {
                if (mip.Width < 4 || mip.Height < 4) break; // smallest levels are not whole blocks
                mips.Add(mip.GetRawPixelData(input, paa.Type));
            }
        }
        return new PaaImage(format, paa.Width, paa.Height, mips);
    }
}
