using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Editing;

/// <summary>The conditions under which a surface is painted.</summary>
public sealed record SurfaceWhere
{
    public bool BySlope { get; init; }
    public float SlopeFrom { get; init; }
    public float SlopeTo { get; init; } = 90;
    public bool ByHeight { get; init; }
    public float HeightFrom { get; init; }
    public float HeightTo { get; init; } = 500;
    public bool BySurface { get; init; }

    /// <summary>The surfaces painted over, by name.</summary>
    public IReadOnlyList<string> Over { get; init; } = [];

    public SurfaceWhere Clamped() => this with
    {
        SlopeFrom = Math.Clamp(SlopeFrom, 0, 90), SlopeTo = Math.Clamp(SlopeTo, 0, 90),
        HeightFrom = Math.Clamp(HeightFrom, -2000, 9000), HeightTo = Math.Clamp(HeightTo, -2000, 9000), Over = Over ?? [],
    };

    public bool Same(SurfaceWhere o) => this with { Over = o.Over } == o && Over.SequenceEqual(o.Over, StringComparer.OrdinalIgnoreCase);

    /// <summary>A brush that keeps to the conditions.</summary>
    public SurfaceBrush On(SurfaceBrush brush, SurfaceMask mask)
    {
        if (BySlope) brush = brush with { Slope = (Math.Min(SlopeFrom, SlopeTo), Math.Max(SlopeFrom, SlopeTo)) };
        if (ByHeight) brush = brush with { Height = (Math.Min(HeightFrom, HeightTo), Math.Max(HeightFrom, HeightTo)) };
        if (BySurface && Over.Count > 0)
            brush = brush with { Over = Enumerable.Range(0, mask.Surfaces.Count).Where(s => Over.Contains(mask.Surfaces[s].Name, StringComparer.OrdinalIgnoreCase)).Select(s => (byte)s).ToHashSet() };
        return brush;
    }
}
