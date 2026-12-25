using System.Numerics;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>
/// The satellite picture as the editor has it since it was changed here: what the terrain's tiles do not hold yet, and what
/// the views draw. The steps of the undo list hold several of them; writing the tiles changes them all, for then each lacks
/// something else.
/// </summary>
public sealed class NewSatellite(PixelSheet? sheet, TileLayout tiles, float resolution, SatelliteTextures? textures)
{
    /// <summary>The new picture, in the pixels of the surface mask, where it differs from the tiles; null when they hold it all.</summary>
    public PixelSheet? Sheet { get; set; } = sheet;
    public TileLayout Tiles { get; } = tiles;

    /// <summary>Metres per pixel.</summary>
    public float Resolution { get; } = resolution;

    /// <summary>All tiles as the views draw them.</summary>
    public SatelliteTextures? Textures { get; set; } = textures;

    /// <summary>The colour of each surface in this picture; null until it is measured.</summary>
    public IReadOnlyList<Vector3?>? Colours { get; set; }

    /// <summary>What the picture was where it was painted by hand since; stays when the tiles are written, so painting can still be taken back.</summary>
    public PixelSheet? Under { get; set; }

    /// <summary>By block: how many pixels are painted by hand. Never changed, only replaced.</summary>
    public IReadOnlyDictionary<int, int> Painted { get; set; } = new Dictionary<int, int>();

    /// <summary>How often the tiles were written since the terrain was opened.</summary>
    public int Written { get; set; }

    /// <summary>As it is now, for work on another thread.</summary>
    public NewSatellite Copy() => new(Sheet, Tiles, Resolution, Textures) { Colours = Colours, Under = Under, Painted = Painted, Written = Written };

    /// <summary>The tiles of a terrain that has none yet, laid out as they will be written.</summary>
    public static SatelliteTileSet Layout(TileLayout l, float resolution, float terrainSize)
    {
        float inset = l.OverlapPx / 2 * resolution;
        return new(l.Count, l.Count, l.TileSizePx * resolution, l.StepPx * resolution, -inset, terrainSize + inset, new string?[l.Count, l.Count], new string?[l.Count, l.Count]);
    }
}
