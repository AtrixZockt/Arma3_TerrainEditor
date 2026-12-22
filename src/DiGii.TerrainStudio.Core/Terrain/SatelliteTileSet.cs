namespace DiGii.TerrainStudio.Terrain;

/// <summary>
/// Where the satellite (and surface mask) tiles of a terrain lie in the world.
/// Arma tiles overlap: a tile is <see cref="TileWorldSize"/> metres wide but tiles start
/// <see cref="TileStep"/> metres apart. Each tile is used only for its inner part.
/// Rows count from the north, as Terrain Builder names them.
/// </summary>
public sealed class SatelliteTileSet
{
    public SatelliteTileSet(int columns, int rows, float tileWorldSize, float tileStep,
        float firstTileWest, float firstTileNorth, string?[,] satellitePaths, string?[,] maskPaths)
    {
        Columns = columns;
        Rows = rows;
        TileWorldSize = tileWorldSize;
        TileStep = tileStep;
        FirstTileWest = firstTileWest;
        FirstTileNorth = firstTileNorth;
        SatellitePaths = satellitePaths;
        MaskPaths = maskPaths;
    }

    public int Columns { get; }
    public int Rows { get; }

    /// <summary>World width covered by one tile texture, overlap included (metres).</summary>
    public float TileWorldSize { get; }

    /// <summary>Distance between the starts of two neighbouring tiles (metres).</summary>
    public float TileStep { get; }

    /// <summary>World X of the western edge of column 0's texture.</summary>
    public float FirstTileWest { get; }

    /// <summary>World Z of the northern edge of row 0's texture.</summary>
    public float FirstTileNorth { get; }

    /// <summary>Game paths of the satellite (_lco) textures, [column, row]; null where a tile is missing.</summary>
    public string?[,] SatellitePaths { get; }

    /// <summary>Game paths of the surface mask (_lca) textures, [column, row].</summary>
    public string?[,] MaskPaths { get; }

    /// <summary>Half the overlap: how far the used part of a tile is inset from its texture edge.</summary>
    public float Inset => (TileWorldSize - TileStep) / 2;

    public int MissingTiles()
    {
        int n = 0;
        for (int c = 0; c < Columns; c++)
            for (int r = 0; r < Rows; r++)
                if (SatellitePaths[c, r] is null) n++;
        return n;
    }
}
