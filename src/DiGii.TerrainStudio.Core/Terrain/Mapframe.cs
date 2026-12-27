namespace DiGii.TerrainStudio.Terrain;

/// <summary>A problem with a mapframe: errors stop the terrain from being made, warnings do not.</summary>
public sealed record MapframeProblem(bool IsError, string Message);

/// <summary>
/// How the satellite image and the surface mask are cut into tiles. Tile i starts at
/// i * StepPx - Overlap / 2 pixels and is TileSizePx wide.
/// </summary>
public readonly record struct TileLayout(int TileSizePx, int OverlapPx, int StepPx, int Count, int TextureCellsPerTile)
{
    public bool IsValid => TextureCellsPerTile >= 4;
}

/// <summary>
/// The size and layout of a terrain, as Terrain Builder's mapframe holds it: the height grid, the
/// texture layer (surface cells), the satellite resolution and the tiles the image is cut into.
/// </summary>
public sealed record Mapframe
{
    /// <summary>Height grids Arma accepts: square, a power of two.</summary>
    public static readonly int[] GridSizes = [256, 512, 1024, 2048, 4096, 8192];

    /// <summary>Tile sizes of the satellite and mask layers.</summary>
    public static readonly int[] TileSizes = [512, 1024, 2048];

    /// <summary>Height samples per side.</summary>
    public int GridSize { get; init; } = 2048;

    /// <summary>Distance between height samples, in metres.</summary>
    public double CellSize { get; init; } = 5;

    /// <summary>Texture layer (surface) cells per side; one cell holds one surface in the WRP.</summary>
    public int LandRange { get; init; } = 256;

    /// <summary>Satellite image metres per pixel.</summary>
    public double SatelliteResolution { get; init; } = 1;

    public int TileSize { get; init; } = 512;

    /// <summary>Overlap asked for; the real one is usually larger, see <see cref="Tiles"/>.</summary>
    public int DesiredOverlap { get; init; } = 16;

    /// <summary>Terrain Builder's origin: its coordinates are world coordinates plus these.</summary>
    public double Easting { get; init; } = 200_000;

    public double Northing { get; init; }

    public double SizeMeters => GridSize * CellSize;

    public double TextureLayerSize => SizeMeters / LandRange;

    public int ImageSizePx => (int)Math.Ceiling(SizeMeters / SatelliteResolution - 1e-6);

    /// <summary>
    /// The tile grid Terrain Builder and GameRealisticMap cut: a tile covers a whole number of
    /// texture layer cells, in multiples of four; the real overlap is what is left of the tile.
    /// Source: GameRealisticMap's ImageryTiler and pennyworth12345/A3_MMSI "Mapframe Information";
    /// reproduces Meravos (512 px, 1 m, 40 m cells: overlap 32 px, step 480 px, 22 x 22 tiles).
    /// </summary>
    public TileLayout Tiles
    {
        get
        {
            if (SatelliteResolution <= 0 || TextureLayerSize <= 0)
                return new TileLayout(TileSize, 0, TileSize, 1, 0);
            double startMeters = (TileSize - DesiredOverlap) * SatelliteResolution;
            int cells = (int)Math.Floor(startMeters / TextureLayerSize + 1e-9);
            cells -= cells % 4;
            double coveredPx = cells * TextureLayerSize / SatelliteResolution;
            int overlap = Math.Max(0, (int)Math.Round(TileSize - coveredPx));
            int step = Math.Max(1, TileSize - overlap);
            int count = Math.Max(1, (int)Math.Ceiling(ImageSizePx / (double)step));
            return new TileLayout(TileSize, overlap, step, count, cells);
        }
    }

    /// <summary>
    /// A mapframe for a terrain of about this size, by GameRealisticMap's rules: the first grid that
    /// gives a cell between 2 and 8 m (cells in steps of 0.125 m), a texture layer cell near 40 m,
    /// 1 m satellite pixels up to 10 km.
    /// </summary>
    public static Mapframe Suggest(double sizeMeters)
    {
        float size = (float)sizeMeters;
        // Below 512 m no grid gives 2 m cells: take the smallest; above 64 km, the largest.
        int grid = size / GridSizes[0] <= 2 ? GridSizes[0] : GridSizes[^1];
        foreach (var g in GridSizes)
        {
            float c = size / g;
            if (c > 2 && c < 8) { grid = g; break; }
        }
        double cell = CellFor(sizeMeters, grid);
        double actual = grid * cell;
        int land = SuggestedLandRange(actual, grid);
        double resolution = actual switch { <= 10_240 => 1, <= 40_960 => 2, <= 81_920 => 4, _ => 8 };
        // A texture layer cell must be a whole number of pixels (98 m cells cannot take 8 m pixels).
        while (resolution > 0.25 && Math.Abs(actual / land / resolution - Math.Round(actual / land / resolution)) > 1e-6)
            resolution /= 2;
        int image = (int)Math.Ceiling(actual / resolution);
        return new Mapframe
        {
            GridSize = grid,
            CellSize = cell,
            LandRange = land,
            SatelliteResolution = resolution,
            TileSize = image > 15_000 ? 1024 : 512,
        };
    }

    /// <summary>
    /// The height cell that brings a grid nearest to a size, in steps of 0.125 m as GameRealisticMap
    /// keeps them: with such cells a texture layer cell is a whole number of 1 m satellite pixels.
    /// </summary>
    public static double CellFor(double sizeMeters, int gridSize) =>
        Math.Max(0.125, MathF.Round((float)sizeMeters / gridSize * 8) / 8);

    /// <summary>
    /// Texture layer cells per side that keep one cell near 40 m (30 m or more), never finer than the
    /// height grid. GameRealisticMap's steps from 3.84 km up; below that, the most cells of 30 m or more.
    /// </summary>
    public static int SuggestedLandRange(double sizeMeters, int gridSize)
    {
        int range = sizeMeters switch { > 30_720 => 1024, > 15_360 => 512, > 7_680 => 256, _ => 128 };
        if (sizeMeters < 3_840)
        {
            range = 32;
            while (range * 2 <= sizeMeters / 30) range *= 2;
        }
        return Math.Min(range, gridSize);
    }

    /// <summary>Everything that would make a broken or awkward terrain, with the reason.</summary>
    public IReadOnlyList<MapframeProblem> Check()
    {
        var list = new List<MapframeProblem>();
        void Error(string m) => list.Add(new MapframeProblem(true, m));
        void Warn(string m) => list.Add(new MapframeProblem(false, m));

        if (!GridSizes.Contains(GridSize))
            Error(Tr($"The height grid must be one of {string.Join(", ", GridSizes)} samples per side."));
        if (CellSize <= 0 || double.IsNaN(CellSize))
            Error(Tr("The height cell must be larger than 0 m."));
        else if (CellSize < 1)
            Warn(Tr($"A {CellSize:0.###} m height cell is very fine: the terrain is only {SizeMeters / 1000:0.##} km across."));
        else if (CellSize > 25)
            Warn(Tr($"A {CellSize:0.###} m height cell is coarse: slopes and roads will look stepped."));

        if (LandRange < 16 || (LandRange & (LandRange - 1)) != 0)
            Error(Tr("The texture layer must have a power of two of cells per side (128, 256, 512, ...)."));
        else if (LandRange > GridSize)
            Error(Tr("A texture layer cell cannot be smaller than a height cell."));
        else if (TextureLayerSize < 20 || TextureLayerSize > 80)
            Warn(Tr($"Texture layer cells of {TextureLayerSize:0.##} m are unusual; Arma's own terrains use 30 to 50 m."));

        if (SatelliteResolution <= 0 || double.IsNaN(SatelliteResolution))
        {
            Error(Tr("The satellite resolution must be larger than 0 m per pixel."));
            return list;
        }
        if (ImageSizePx > 40_960)
            Warn(Tr($"The satellite image would be {ImageSizePx:N0} px per side; that needs a lot of memory and disk."));

        if (!TileSizes.Contains(TileSize))
            Error(Tr($"The tile size must be one of {string.Join(", ", TileSizes)} px."));
        if (DesiredOverlap < 0 || DesiredOverlap >= TileSize / 4)
            Error(Tr($"The overlap must be between 0 and {TileSize / 4 - 1} px."));

        double cellPx = TextureLayerSize / SatelliteResolution;
        if (Math.Abs(cellPx - Math.Round(cellPx)) > 1e-6)
            Error(Tr($"A texture layer cell is {cellPx:0.###} px at {SatelliteResolution:0.###} m per pixel; it must be a whole number of pixels."));

        var tiles = Tiles;
        if (!tiles.IsValid)
            Error(Tr($"A {TileSize} px tile covers fewer than 4 texture layer cells of {TextureLayerSize:0.##} m; choose a larger tile or a finer satellite resolution."));
        return list;
    }
}
