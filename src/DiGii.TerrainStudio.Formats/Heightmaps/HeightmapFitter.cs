using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Formats.Heightmaps;

public enum HeightPlacement
{
    /// <summary>By the coordinates in the file when it has them and they cover the terrain, else stretched.</summary>
    Automatic,

    /// <summary>The file's corners on the terrain's corners.</summary>
    Stretch,

    /// <summary>Each sample where the file's coordinates put it, relative to the mapframe's easting and northing.</summary>
    ByCoordinates,
}

/// <summary>What to do with a heightmap's values and position.</summary>
public sealed record HeightFitOptions
{
    public HeightPlacement Placement { get; init; } = HeightPlacement.Automatic;

    /// <summary>For files without units (images): the height of black.</summary>
    public float Lowest { get; init; }

    /// <summary>For files without units (images): the height of white.</summary>
    public float Highest { get; init; } = 500;
}

/// <summary>Puts a heightmap onto a terrain's height grid, resampling when the sizes differ.</summary>
public static class HeightmapFitter
{
    public static (HeightField Heights, IReadOnlyList<string> Notes) Fit(HeightRaster raster, Mapframe frame, HeightFitOptions? options = null)
    {
        options ??= new HeightFitOptions();
        var notes = new List<string>();
        int n = frame.GridSize;
        float cell = (float)frame.CellSize;

        // Samples without data take the lowest height of the file.
        var src = raster.Values;
        if (raster.MissingSamples > 0 || src.Any(float.IsNaN))
        {
            src = (float[])src.Clone();
            float fill = raster.Min;
            for (int k = 0; k < src.Length; k++)
                if (float.IsNaN(src[k])) src[k] = fill;
            notes.Add(Tr($"{raster.MissingSamples:N0} samples without data were set to the lowest height ({fill:0.##} m)."));
        }

        float scale = 1, offset = 0;
        if (!raster.HasUnits)
        {
            scale = options.Highest - options.Lowest;
            offset = options.Lowest;
            notes.Add(Tr($"Black is {options.Lowest:0.##} m, white {options.Highest:0.##} m."));
        }

        var placement = options.Placement;
        double fileX0 = 0, fileY0 = 0, fileCell = 1;
        if (placement != HeightPlacement.Stretch && raster.HasCoordinates)
        {
            fileX0 = raster.OriginX!.Value; fileY0 = raster.OriginY!.Value; fileCell = raster.CellSize!.Value;
            double span = (n - 1) * frame.CellSize; // first to last height sample
            double coveredX = Overlap(frame.Easting, span, fileX0, (raster.Width - 1) * fileCell);
            double coveredY = Overlap(frame.Northing, span, fileY0, (raster.Height - 1) * fileCell);
            double covered = coveredX * coveredY;
            if (placement == HeightPlacement.Automatic)
                placement = covered > 0.5 ? HeightPlacement.ByCoordinates : HeightPlacement.Stretch;
            if (placement == HeightPlacement.ByCoordinates && covered < 0.999)
                notes.Add(Tr($"The file covers {covered * 100:0.#} % of the terrain; outside it the edge heights continue."));
        }
        else if (placement != HeightPlacement.Stretch)
        {
            if (placement == HeightPlacement.ByCoordinates)
                notes.Add(Tr("The file has no coordinates; it is stretched over the terrain."));
            placement = HeightPlacement.Stretch;
        }

        var heights = new float[n * n];
        int w = raster.Width, h = raster.Height;
        bool byCoordinates = placement == HeightPlacement.ByCoordinates;
        double stretchX = (w - 1) / (double)(n - 1), stretchY = (h - 1) / (double)(n - 1);
        double cx = frame.Easting, cy = frame.Northing;
        Parallel.For(0, n, j =>
        {
            for (int i = 0; i < n; i++)
            {
                double fx, fy;
                if (byCoordinates)
                {
                    fx = (cx + i * frame.CellSize - fileX0) / fileCell;
                    fy = (cy + j * frame.CellSize - fileY0) / fileCell;
                }
                else
                {
                    fx = i * stretchX;
                    fy = j * stretchY;
                }
                heights[i + j * n] = Bilinear(src, w, h, fx, fy) * scale + offset;
            }
        });

        if (byCoordinates && (w != n || h != n || Math.Abs(fileCell - frame.CellSize) > 1e-6))
            notes.Add(Tr($"Resampled from {w} × {h} at {fileCell:0.###} m to {n} × {n} at {frame.CellSize:0.###} m."));
        else if (!byCoordinates)
        {
            notes.Add(w == n && h == n ? Tr("Taken sample for sample.") : Tr($"Stretched from {w} × {h} to {n} × {n} samples."));
            if (w != h) notes.Add(Tr("The file is not square: it is distorted to fit the square terrain."));
        }
        return (new HeightField(n, n, cell, heights), notes);
    }

    /// <summary>Flat ground at one height.</summary>
    public static HeightField Flat(Mapframe frame, float height)
    {
        var heights = new float[frame.GridSize * frame.GridSize];
        Array.Fill(heights, height);
        return new HeightField(frame.GridSize, frame.GridSize, (float)frame.CellSize, heights);
    }

    private static double Overlap(double a0, double aLen, double b0, double bLen)
    {
        double lo = Math.Max(a0, b0), hi = Math.Min(a0 + aLen, b0 + bLen);
        return aLen <= 0 ? 0 : Math.Clamp((hi - lo) / aLen, 0, 1);
    }

    private static float Bilinear(float[] v, int w, int h, double fx, double fy)
    {
        fx = Math.Clamp(fx, 0, w - 1);
        fy = Math.Clamp(fy, 0, h - 1);
        int x0 = Math.Min((int)fx, w - 2), y0 = Math.Min((int)fy, h - 2);
        float tx = (float)(fx - x0), ty = (float)(fy - y0);
        long r0 = (long)y0 * w, r1 = r0 + w;
        float a = float.Lerp(v[r0 + x0], v[r0 + x0 + 1], tx);
        float b = float.Lerp(v[r1 + x0], v[r1 + x0 + 1], tx);
        return float.Lerp(a, b, ty);
    }
}
