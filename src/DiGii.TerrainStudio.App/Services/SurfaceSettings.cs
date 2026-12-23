using System.Text.Json.Serialization;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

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

    internal SurfaceWhere Clamped() => this with
    {
        SlopeFrom = Math.Clamp(SlopeFrom, 0, 90), SlopeTo = Math.Clamp(SlopeTo, 0, 90),
        HeightFrom = Math.Clamp(HeightFrom, -2000, 9000), HeightTo = Math.Clamp(HeightTo, -2000, 9000), Over = Over ?? [],
    };
}

/// <summary>The surface brushes as they were last used, and how the ground looks while it is painted; kept between starts.</summary>
public sealed class SurfaceSettings
{
    public const float MinRadius = 0.5f, MaxRadius = 200;

    /// <summary>The tools in the order of their keys.</summary>
    public static readonly IReadOnlyList<SurfaceTool> Tools = [SurfaceTool.Paint, SurfaceTool.Blend, SurfaceTool.Fill, SurfaceTool.Roads, SurfaceTool.Everywhere, SurfaceTool.Restore];

    // By SurfaceTool: paint, blend, roads, fill, everywhere, restore.
    private static readonly float[] FirstRadii = [5, 20, 18, 5, 5, 14], FirstEdges = [50, 30, 70, 0, 0, 40], FirstCovers = [100, 100, 100, 100, 80, 100], FirstGrains = [6, 8, 6, 6, 6, 6];

    public SurfaceTool Tool { get; set; }

    /// <summary>The surface that is painted, by name: another terrain may have it in another place of its list.</summary>
    public string? Surface { get; set; }

    /// <summary>Each tool has its own size (metres), soft edge and cover (percent) and size of patches (metres).</summary>
    public float[] Radii { get; set; } = [.. FirstRadii];
    public float[] Edges { get; set; } = [.. FirstEdges];
    public float[] Covers { get; set; } = [.. FirstCovers];
    public float[] Grains { get; set; } = [.. FirstGrains];

    /// <summary>Roads: metres beside them.</summary>
    public float Beside { get; set; } = 3;

    /// <summary>Fill: the largest patch, in hectares.</summary>
    public float FillAtMost { get; set; } = 10;

    /// <summary>The conditions of the brushes, and those of the rules for the whole terrain.</summary>
    public SurfaceWhere Where { get; set; } = new();
    public SurfaceWhere Rules { get; set; } = new() { BySlope = true, SlopeFrom = 14 };

    /// <summary>In a full tile the rarest surface gives way, when it covers no more than <see cref="Room"/> square metres.</summary>
    public bool MakeRoom { get; set; } = true;
    public float Room { get; set; } = 250;

    /// <summary>The satellite picture takes on the colour of what was painted.</summary>
    public bool ColourSatellite { get; set; } = true;

    public GroundColour Ground { get; set; } = GroundColour.Surfaces;
    public bool Tiles { get; set; } = true;
    public bool Roads { get; set; }

    [JsonIgnore] public float Radius { get => Radii[(int)Tool]; set => Radii[(int)Tool] = Math.Clamp(value, MinRadius, MaxRadius); }
    [JsonIgnore] public float Edge { get => Edges[(int)Tool]; set => Edges[(int)Tool] = Math.Clamp(value, 0, 100); }
    [JsonIgnore] public float Cover { get => Covers[(int)Tool]; set => Covers[(int)Tool] = Math.Clamp(value, 1, 100); }
    [JsonIgnore] public float Grain { get => Grains[(int)Tool]; set => Grains[(int)Tool] = Math.Clamp(value, 1, 200); }
    [JsonIgnore] public SurfaceWhere Now { get => Tool == SurfaceTool.Everywhere ? Rules : Where; set { if (Tool == SurfaceTool.Everywhere) Rules = value; else Where = value; } }

    internal static readonly SurfaceSettings First = new();
    internal static float FirstEdge(SurfaceTool tool) => FirstEdges[(int)tool];
    internal static float FirstCover(SurfaceTool tool) => FirstCovers[(int)tool];
    internal static float FirstGrain(SurfaceTool tool) => FirstGrains[(int)tool];

    /// <param name="tool">Another tool of the same size (Shift restores).</param>
    public SurfaceBrush Brush(SurfaceTool tool, SurfaceMask mask, int surface)
    {
        var made = new SurfaceBrush
        {
            Tool = tool, Surface = (byte)surface, Radius = Radius, SoftEdge = Edge / 100, Cover = Cover / 100, Grain = Grain, Beside = Beside,
            GiveWay = MakeRoom ? Room : 0, FillAtMost = FillAtMost * 10_000,
        };
        if (tool is SurfaceTool.Blend or SurfaceTool.Restore) return made;
        var w = Now;
        if (w.BySlope) made = made with { Slope = (Math.Min(w.SlopeFrom, w.SlopeTo), Math.Max(w.SlopeFrom, w.SlopeTo)) };
        if (w.ByHeight) made = made with { Height = (Math.Min(w.HeightFrom, w.HeightTo), Math.Max(w.HeightFrom, w.HeightTo)) };
        if (w.BySurface && w.Over.Count > 0)
            made = made with { Over = Enumerable.Range(0, mask.Surfaces.Count).Where(s => w.Over.Contains(mask.Surfaces[s].Name, StringComparer.OrdinalIgnoreCase)).Select(s => (byte)s).ToHashSet() };
        return made;
    }

    /// <summary>Brings values from a file written by hand or by another version into their ranges.</summary>
    public void Clamp()
    {
        if (!Tools.Contains(Tool)) Tool = SurfaceTool.Paint;
        if (Ground is not (GroundColour.Satellite or GroundColour.Surfaces or GroundColour.Textures)) Ground = GroundColour.Surfaces;
        Radii = Kept(Radii, FirstRadii, MinRadius, MaxRadius);
        Edges = Kept(Edges, FirstEdges, 0, 100);
        Covers = Kept(Covers, FirstCovers, 1, 100);
        Grains = Kept(Grains, FirstGrains, 1, 200);
        Beside = Math.Clamp(Beside, 0, 100);
        FillAtMost = Math.Clamp(FillAtMost, 0.01f, 10_000);
        Room = Math.Clamp(Room, 0, 100_000);
        Where = (Where ?? new()).Clamped();
        Rules = (Rules ?? First.Rules).Clamped();
    }

    private static float[] Kept(float[]? values, float[] first, float least, float most) =>
        values?.Length == first.Length ? Array.ConvertAll(values, v => Math.Clamp(v, least, most)) : [.. first];
}
