using System.IO.Compression;
using System.Runtime.InteropServices;

namespace DiGii.TerrainStudio.Formats.TerrainBuilder;

/// <summary>
/// One of Terrain Builder's raster data files (<c>&lt;name&gt;_NNN.v4d</c>, NNN = the content id in the
/// project): the project's own heightfield, an imported heightmap, satellite image or surface mask.
/// Layout, read from a real project: an 84-byte header, then for each tile its index, its size
/// unpacked, the packing (3 = zlib) and its size packed, then the zlib data. Rows run north to south.
/// </summary>
public sealed class V4dRaster
{
    private const int HeaderInts = 21;

    private V4dRaster(int kind, int tileSize, int tilesX, int tilesZ, int width, int height)
    {
        Kind = kind;
        TileSize = tileSize;
        TilesX = tilesX;
        TilesZ = tilesZ;
        Width = width;
        Height = height;
    }

    /// <summary>2 = heights (32-bit floats), 1 = an image (4 bytes a pixel).</summary>
    public int Kind { get; }

    public int TileSize { get; }
    public int TilesX { get; }
    public int TilesZ { get; }
    public int Width { get; }
    public int Height { get; }

    public bool IsHeights => Kind == 2;

    /// <summary>Reads only the header.</summary>
    public static V4dRaster ReadHeader(string path)
    {
        using var fs = Open(path);
        return ReadHeader(new BinaryReader(fs));
    }

    /// <summary>
    /// The heights, south row first (as the editor's height fields are), or throws if the file holds
    /// no heights. Tiles the file does not hold stay 0.
    /// </summary>
    public static (V4dRaster Info, float[] Heights) ReadHeights(string path)
    {
        using var fs = Open(path);
        var r = new BinaryReader(fs);
        var info = ReadHeader(r);
        if (!info.IsHeights)
            throw new InvalidDataException(Tr($"{Path.GetFileName(path)} holds an image, not heights."));
        var heights = new float[info.Width * info.Height];
        var tile = new byte[info.TileSize * info.TileSize * 4];
        while (fs.Position < fs.Length)
        {
            int index = r.ReadInt32();
            int raw = r.ReadInt32();
            int packing = r.ReadInt32();
            int packed = r.ReadInt32();
            if (raw != tile.Length)
                throw new InvalidDataException($"Tile {index} is {raw} bytes, expected {tile.Length}.");
            if (packing != 3)
                throw new InvalidDataException($"Tile {index} is packed in an unknown way ({packing}).");
            var data = r.ReadBytes(packed);
            using (var z = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress))
                z.ReadExactly(tile);
            if (index < 0 || index >= info.TilesX * info.TilesZ)
                throw new InvalidDataException($"Tile index {index} outside the {info.TilesX} x {info.TilesZ} tiles.");
            var values = MemoryMarshal.Cast<byte, float>(tile);
            int ox = index % info.TilesX * info.TileSize, oy = index / info.TilesX * info.TileSize;
            for (int y = 0; y < info.TileSize && oy + y < info.Height; y++)
            {
                int row = info.Height - 1 - (oy + y); // file rows run north to south
                int n = Math.Min(info.TileSize, info.Width - ox);
                values.Slice(y * info.TileSize, n).CopyTo(heights.AsSpan(row * info.Width + ox, n));
            }
        }
        return (info, heights);
    }

    private static V4dRaster ReadHeader(BinaryReader r)
    {
        var h = new int[HeaderInts];
        for (int i = 0; i < h.Length; i++) h[i] = r.ReadInt32();
        if (h[0] != 2)
            throw new InvalidDataException(Tr($"Unknown Terrain Builder raster version {h[0]}."));
        var info = new V4dRaster(kind: h[7], tileSize: h[8], tilesX: h[9], tilesZ: h[10], width: h[11], height: h[12]);
        if (info.TileSize <= 0 || info.TilesX <= 0 || info.TilesZ <= 0 || info.Width <= 0 || info.Height <= 0
            || info.TileSize * info.TilesX < info.Width || info.TileSize * info.TilesZ < info.Height)
            throw new InvalidDataException(Tr("Terrain Builder raster with an impossible size."));
        return info;
    }

    private static FileStream Open(string path)
        => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
}
