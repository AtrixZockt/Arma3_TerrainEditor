namespace DiGii.TerrainStudio.Terrain;

public enum BlockFormat
{
    /// <summary>DXT1: 8 bytes per 4 x 4 block, no alpha.</summary>
    Bc1,

    /// <summary>DXT5: 16 bytes per 4 x 4 block, with alpha.</summary>
    Bc3,
}

/// <summary>
/// The pixel data of a terrain's satellite tiles, still block-compressed as in the PAA files,
/// so it can go to the graphics card without decoding. All tiles share one size and format.
/// </summary>
public sealed class SatelliteTextures
{
    public SatelliteTextures(SatelliteTileSet tiles, BlockFormat format, int width, int height, int mipLevels, byte[][]?[,] data)
    {
        Tiles = tiles;
        Format = format;
        Width = width;
        Height = height;
        MipLevels = mipLevels;
        Data = data;
    }

    public SatelliteTileSet Tiles { get; }

    public BlockFormat Format { get; }

    /// <summary>Size of every tile texture in pixels.</summary>
    public int Width { get; }
    public int Height { get; }

    /// <summary>Mip levels every tile has (the smallest count found, levels below 4 x 4 pixels dropped).</summary>
    public int MipLevels { get; }

    /// <summary>[column, row] → mip levels, largest first; null where a tile is missing or unreadable.</summary>
    public byte[][]?[,] Data { get; }

    /// <summary>Tiles that could not be read, with the reason, for display.</summary>
    public List<string> Problems { get; } = new();

    public int LoadedTiles
    {
        get
        {
            int n = 0;
            foreach (var mips in Data)
                if (mips is not null) n++;
            return n;
        }
    }

    /// <summary>Bytes per row of 4 x 4 blocks for a mip level of the given width.</summary>
    public int RowPitch(int mipWidth) => Math.Max(1, (mipWidth + 3) / 4) * (Format == BlockFormat.Bc1 ? 8 : 16);
}
