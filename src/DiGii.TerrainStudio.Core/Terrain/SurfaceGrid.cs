namespace DiGii.TerrainStudio.Terrain;

/// <summary>
/// The WRP's land grid: one material (tile RVMAT) index per land cell.
/// Cell (i, j) covers world [i, i+1) x [j, j+1) times <see cref="CellSize"/>; j = 0 is south.
/// </summary>
public sealed class SurfaceGrid
{
    public SurfaceGrid(int cellsX, int cellsZ, float cellSize, ushort[] materialIndex, string[] materialNames)
    {
        if (materialIndex.Length != cellsX * cellsZ)
            throw new ArgumentException($"Expected {cellsX * cellsZ} material indices, got {materialIndex.Length}.", nameof(materialIndex));
        CellsX = cellsX;
        CellsZ = cellsZ;
        CellSize = cellSize;
        MaterialIndex = materialIndex;
        MaterialNames = materialNames;
    }

    public int CellsX { get; }
    public int CellsZ { get; }
    public float CellSize { get; }

    /// <summary>Row-major material index per cell; 0 means "no material" (an untextured cell).</summary>
    public ushort[] MaterialIndex { get; }

    /// <summary>Material (RVMAT) paths; entry 0 is empty by WRP convention.</summary>
    public string[] MaterialNames { get; }

    /// <summary>Number of cells with no material: what Terrain Builder leaves when tiles were skipped.</summary>
    public int CellsWithoutMaterial()
    {
        int n = 0;
        foreach (var m in MaterialIndex)
            if (m == 0 || m >= MaterialNames.Length || string.IsNullOrEmpty(MaterialNames[m])) n++;
        return n;
    }
}
