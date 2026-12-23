using System.Numerics;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>
/// A square grid of terrain heights in metres.
/// World axes follow Arma: X east, Y up, Z north. Sample (i, j) lies at
/// world (i * CellSize, j * CellSize); j = 0 is the southern edge, as in a WRP.
/// </summary>
public sealed class HeightField
{
    private readonly float[] heights;

    public HeightField(int samplesX, int samplesZ, float cellSize, float[] heights)
    {
        if (samplesX <= 1 || samplesZ <= 1)
            throw new ArgumentOutOfRangeException(nameof(samplesX), "A height field needs at least 2 x 2 samples.");
        if (heights.Length != samplesX * samplesZ)
            throw new ArgumentException($"Expected {samplesX * samplesZ} heights, got {heights.Length}.", nameof(heights));
        if (cellSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(cellSize));

        SamplesX = samplesX;
        SamplesZ = samplesZ;
        CellSize = cellSize;
        this.heights = heights;
        RecomputeRange();
    }

    public int SamplesX { get; }
    public int SamplesZ { get; }

    /// <summary>Distance between two neighbouring samples, in metres.</summary>
    public float CellSize { get; }

    /// <summary>Extent of the terrain in metres (samples times cell size, as Arma counts it).</summary>
    public float SizeX => SamplesX * CellSize;
    public float SizeZ => SamplesZ * CellSize;

    public float MinHeight { get; private set; }
    public float MaxHeight { get; private set; }

    /// <summary>Row-major heights, index = i + j * SamplesX.</summary>
    public ReadOnlySpan<float> Heights => heights;

    /// <summary>Direct access for editing tools. Call <see cref="RecomputeRange"/> after bulk edits.</summary>
    public Span<float> HeightsMutable => heights;

    public float this[int i, int j]
    {
        get => heights[Math.Clamp(i, 0, SamplesX - 1) + Math.Clamp(j, 0, SamplesZ - 1) * SamplesX];
        set => heights[i + j * SamplesX] = value;
    }

    public HeightField Copy() => new(SamplesX, SamplesZ, CellSize, (float[])heights.Clone());

    public void RecomputeRange()
    {
        float min = float.MaxValue, max = float.MinValue;
        foreach (var h in heights)
        {
            if (h < min) min = h;
            if (h > max) max = h;
        }
        MinHeight = min;
        MaxHeight = max;
    }

    /// <summary>Widens <see cref="MinHeight"/> and <see cref="MaxHeight"/> to hold an area; quick enough for every step of a brush.</summary>
    public void WidenRange(GridArea area)
    {
        for (int j = area.Z0; j <= area.Z1; j++)
            foreach (float h in Heights.Slice(area.X0 + j * SamplesX, area.X1 - area.X0 + 1))
            {
                if (h < MinHeight) MinHeight = h;
                if (h > MaxHeight) MaxHeight = h;
            }
    }

    /// <summary>Bilinear height at a world position; clamps outside the grid.</summary>
    public float Sample(float x, float z)
    {
        float fx = x / CellSize, fz = z / CellSize;
        int i = (int)MathF.Floor(fx), j = (int)MathF.Floor(fz);
        float tx = fx - i, tz = fz - j;
        float h00 = this[i, j], h10 = this[i + 1, j], h01 = this[i, j + 1], h11 = this[i + 1, j + 1];
        return float.Lerp(float.Lerp(h00, h10, tx), float.Lerp(h01, h11, tx), tz);
    }

    /// <summary>
    /// Height of the terrain surface as Arma and Terrain Builder build it: each cell is split into two
    /// triangles along the diagonal from its south-east to its north-west corner. Placing objects
    /// with this reproduces Terrain Builder's exported heights to the millimetre; <see cref="Sample"/>
    /// (bilinear) differs by up to decimetres on slopes.
    /// </summary>
    public float SurfaceHeight(double x, double z)
    {
        double fx = x / CellSize, fz = z / CellSize;
        int i = (int)Math.Floor(fx), j = (int)Math.Floor(fz);
        return InCell(fx - i, fz - j, this[i, j], this[i + 1, j], this[i, j + 1], this[i + 1, j + 1]);
    }

    /// <summary>The surface's height in a cell with these corners (south-west, south-east, north-west, north-east), at a place from 0 to 1.</summary>
    public static float InCell(double tx, double tz, double h00, double h10, double h01, double h11) => (float)(tx + tz <= 1
        ? h00 + (h10 - h00) * tx + (h01 - h00) * tz
        : h11 + (h01 - h11) * (1 - tx) + (h10 - h11) * (1 - tz));

    /// <summary>Surface normal at a world position, from central differences.</summary>
    public Vector3 Normal(float x, float z)
    {
        float d = CellSize;
        float hl = Sample(x - d, z), hr = Sample(x + d, z);
        float hd = Sample(x, z - d), hu = Sample(x, z + d);
        return Vector3.Normalize(new Vector3(hl - hr, 2 * d, hd - hu));
    }

    /// <summary>
    /// First intersection of a ray with the terrain surface, or null.
    /// Marches at half a cell, then refines by bisection; good to a few centimetres.
    /// </summary>
    public Vector3? Raycast(Vector3 origin, Vector3 direction, float maxDistance)
    {
        direction = Vector3.Normalize(direction);

        // Clip the ray against the terrain's bounding box first.
        var boxMin = new Vector3(0, MinHeight - 1, 0);
        var boxMax = new Vector3(SizeX, MaxHeight + 1, SizeZ);
        if (!IntersectBox(origin, direction, boxMin, boxMax, out float tEnter, out float tExit))
            return null;
        tEnter = MathF.Max(tEnter, 0);
        tExit = MathF.Min(tExit, maxDistance);
        if (tEnter > tExit)
            return null;

        float step = CellSize * 0.5f;
        float prevT = tEnter;
        float prevAbove = Above(origin + direction * prevT);
        if (prevAbove < 0)
            return origin + direction * prevT; // starts under ground

        for (float t = tEnter + step; t <= tExit + step; t += step)
        {
            float tc = MathF.Min(t, tExit);
            float above = Above(origin + direction * tc);
            if (above < 0)
            {
                float lo = prevT, hi = tc;
                for (int k = 0; k < 24; k++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (Above(origin + direction * mid) < 0) hi = mid; else lo = mid;
                }
                return origin + direction * hi;
            }
            prevT = tc;
            if (tc >= tExit) break;
        }
        return null;

        float Above(Vector3 p) => p.Y - Sample(p.X, p.Z);
    }

    private static bool IntersectBox(Vector3 o, Vector3 d, Vector3 min, Vector3 max, out float tEnter, out float tExit)
    {
        tEnter = float.NegativeInfinity;
        tExit = float.PositiveInfinity;
        for (int a = 0; a < 3; a++)
        {
            float oa = a == 0 ? o.X : a == 1 ? o.Y : o.Z;
            float da = a == 0 ? d.X : a == 1 ? d.Y : d.Z;
            float mn = a == 0 ? min.X : a == 1 ? min.Y : min.Z;
            float mx = a == 0 ? max.X : a == 1 ? max.Y : max.Z;
            if (MathF.Abs(da) < 1e-9f)
            {
                if (oa < mn || oa > mx) return false;
                continue;
            }
            float t1 = (mn - oa) / da, t2 = (mx - oa) / da;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tEnter = MathF.Max(tEnter, t1);
            tExit = MathF.Min(tExit, t2);
            if (tEnter > tExit) return false;
        }
        return true;
    }
}
