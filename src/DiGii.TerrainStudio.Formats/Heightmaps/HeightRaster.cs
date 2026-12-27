using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Formats.Heightmaps;

/// <summary>
/// Heights read from a file, before they are fitted onto a terrain. Row 0 is the southern edge, as in
/// a WRP. Image formats carry no units: their values are 0..1 and need a lowest and highest height.
/// </summary>
public sealed class HeightRaster
{
    public HeightRaster(int width, int height, float[] values, string format)
    {
        if (width < 2 || height < 2) throw new InvalidDataException(Tr("A heightmap needs at least 2 x 2 samples."));
        if (values.Length != (long)width * height) throw new ArgumentException(Tr("Value count does not match the size."));
        Width = width;
        Height = height;
        Values = values;
        Format = format;
        float min = float.MaxValue, max = float.MinValue;
        foreach (var v in values)
        {
            if (float.IsNaN(v)) continue;
            if (v < min) min = v;
            if (v > max) max = v;
        }
        Min = min;
        Max = max;
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>Row-major, index = x + y * Width, y = 0 in the south. NaN marks missing samples.</summary>
    public float[] Values { get; }

    /// <summary>"ASC", "XYZ", "PNG 16-bit", "GeoTIFF float32", "WRP 8WVR", ...</summary>
    public string Format { get; }

    public float Min { get; }
    public float Max { get; }

    /// <summary>True when values are metres; false for images (0..1 to be scaled).</summary>
    public bool HasUnits { get; init; } = true;

    /// <summary>Distance between samples in metres, when the file says.</summary>
    public double? CellSize { get; init; }

    /// <summary>Coordinates of the south-west sample in the file's system (Terrain Builder: easting 200000).</summary>
    public double? OriginX { get; init; }
    public double? OriginY { get; init; }

    public int MissingSamples { get; init; }

    public bool HasCoordinates => CellSize is > 0 && OriginX.HasValue && OriginY.HasValue;

    /// <summary>One line for the user: size, spacing, origin and height range.</summary>
    public string Describe()
    {
        var parts = new List<string> { $"{Format}, {Width:N0} × {Height:N0}" };
        if (CellSize is { } c) parts.Add(Tr($"{c:0.###} m cells ({Width * c / 1000:0.##} km)"));
        if (HasCoordinates) parts.Add(Tr($"origin {OriginX:0.##} / {OriginY:0.##}"));
        parts.Add(HasUnits ? Tr($"heights {Min:0.##} to {Max:0.##} m") : Tr("no units: give the lowest and highest height"));
        if (MissingSamples > 0) parts.Add(Tr($"{MissingSamples:N0} samples without data"));
        return string.Join(", ", parts);
    }

    /// <summary>
    /// A mapframe that takes this file one to one: its sample count and spacing when they fit a valid
    /// grid, its origin as easting and northing. Null when the file says nothing about its spacing.
    /// </summary>
    public Mapframe? SuggestMapframe()
    {
        if (CellSize is not { } cell || Width != Height) return null;
        int grid = Mapframe.GridSizes.FirstOrDefault(g => g == Width || g + 1 == Width);
        if (grid == 0) return null;
        double size = grid * cell;
        var m = Mapframe.Suggest(size) with { GridSize = grid, CellSize = cell };
        m = m with { LandRange = Mapframe.SuggestedLandRange(size, grid) };
        if (HasCoordinates) m = m with { Easting = OriginX!.Value, Northing = OriginY!.Value };
        return m;
    }
}
