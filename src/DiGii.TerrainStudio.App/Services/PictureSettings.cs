using System.Numerics;
using System.Text.Json.Serialization;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>A colour kept under a name, for every terrain.</summary>
public sealed record KeptColour(string Name, string Colour);

/// <summary>The brushes for the satellite picture as they were last used; kept between starts.</summary>
public sealed class PictureSettings
{
    public const float MinRadius = 1, MaxRadius = 500;

    /// <summary>The tools in the order of their keys.</summary>
    public static readonly IReadOnlyList<PictureTool> Tools = [PictureTool.Colour, PictureTool.Copy, PictureTool.Adjust, PictureTool.Soften, PictureTool.Ground, PictureTool.Restore];

    private static readonly float[] FirstRadii = [11, 17, 26, 14, 18, 14], FirstEdges = [35, 50, 70, 40, 50, 40], FirstStrengths = [100, 100, 100, 100, 100, 100];

    /// <summary>The Ground mode works on the satellite picture, not on the surfaces.</summary>
    public bool Page { get; set; }

    public PictureTool Tool { get; set; }

    /// <summary>Each tool has its own size (metres), soft edge and strength (percent).</summary>
    public float[] Radii { get; set; } = [.. FirstRadii];
    public float[] Edges { get; set; } = [.. FirstEdges];
    public float[] Strengths { get; set; } = [.. FirstStrengths];

    /// <summary>What is painted, as #RRGGBB.</summary>
    public string Colour { get; set; } = "#5C6B41";

    /// <summary>In percent: how much of the picture's own light and dark stays, and how uneven the colour is, in spots of so many metres.</summary>
    public float Detail { get; set; } = 70;
    public float Variation { get; set; } = 20;
    public float Grain { get; set; } = 6;

    /// <summary>What is brought is fitted to the colours around it: when copying, and when laying the ground's own picture.</summary>
    public bool Match { get; set; } = true;
    public bool GroundMatch { get; set; } = true;

    /// <summary>The place copied from moves along with the brush; off: every stroke begins there.</summary>
    public bool Along { get; set; } = true;

    /// <summary>In percent, -100 to 100.</summary>
    public float Brightness { get; set; }
    public float Contrast { get; set; }
    public float Saturation { get; set; }
    public float Warmth { get; set; }

    /// <summary>Metres over which edges are softened.</summary>
    public float Softness { get; set; } = 6;

    /// <summary>Only on some slopes and surfaces.</summary>
    public SurfaceWhere Where { get; set; } = new();

    /// <summary>The scene shows the picture alone, not as the game draws it.</summary>
    public bool Only { get; set; }

    /// <summary>Colours the owner keeps.</summary>
    public List<KeptColour> Own { get; set; } = [];

    [JsonIgnore] public float Radius { get => Radii[(int)Tool]; set => Radii[(int)Tool] = Math.Clamp(value, MinRadius, MaxRadius); }
    [JsonIgnore] public float Edge { get => Edges[(int)Tool]; set => Edges[(int)Tool] = Math.Clamp(value, 0, 100); }
    [JsonIgnore] public float Strength { get => Strengths[(int)Tool]; set => Strengths[(int)Tool] = Math.Clamp(value, 1, 100); }
    [JsonIgnore] public bool AdjustsNothing => Brightness == 0 && Contrast == 0 && Saturation == 0 && Warmth == 0;

    internal static readonly PictureSettings First = new();
    internal static float FirstEdge(PictureTool tool) => FirstEdges[(int)tool];
    internal static float FirstStrength(PictureTool tool) => FirstStrengths[(int)tool];

    /// <param name="tool">Another tool of the same size (Shift restores).</param>
    /// <param name="offset">Where the copied pixels lie from the brush, in metres.</param>
    public PictureBrush Brush(PictureTool tool, SurfaceMask mask, Vector2 offset, int seed)
    {
        var made = new PictureBrush
        {
            Tool = tool, Radius = Radius, SoftEdge = Edge / 100, Strength = Strength / 100, Colour = SatelliteSettings.Read(Colour) ?? default,
            Detail = Detail / 100, Variation = Variation / 100, Grain = Grain, Offset = offset, Match = tool == PictureTool.Ground ? GroundMatch : Match,
            Brightness = Brightness / 100, Contrast = Contrast / 100, Saturation = Saturation / 100, Warmth = Warmth / 100, Softness = Softness, Seed = seed,
        };
        if (tool == PictureTool.Restore) return made;
        if (Where.BySlope) made = made with { Slope = (Math.Min(Where.SlopeFrom, Where.SlopeTo), Math.Max(Where.SlopeFrom, Where.SlopeTo)) };
        if (Where.BySurface && Where.Over.Count > 0)
            made = made with { Over = Enumerable.Range(0, mask.Surfaces.Count).Where(s => Where.Over.Contains(mask.Surfaces[s].Name, StringComparer.OrdinalIgnoreCase)).Select(s => (byte)s).ToHashSet() };
        return made;
    }

    /// <summary>Brings values from a file written by hand or by another version into their ranges.</summary>
    public void Clamp()
    {
        if (!Tools.Contains(Tool)) Tool = PictureTool.Colour;
        Radii = Kept(Radii, FirstRadii, MinRadius, MaxRadius);
        Edges = Kept(Edges, FirstEdges, 0, 100);
        Strengths = Kept(Strengths, FirstStrengths, 1, 100);
        if (SatelliteSettings.Read(Colour) is not { } c) Colour = First.Colour;
        else Colour = SatelliteSettings.Text(c);
        Detail = SatelliteSettings.Limit(Detail, 0, 100, First.Detail);
        Variation = SatelliteSettings.Limit(Variation, 0, 100, First.Variation);
        Grain = SatelliteSettings.Limit(Grain, 1, 200, First.Grain);
        Brightness = SatelliteSettings.Limit(Brightness, -100, 100, 0);
        Contrast = SatelliteSettings.Limit(Contrast, -100, 100, 0);
        Saturation = SatelliteSettings.Limit(Saturation, -100, 100, 0);
        Warmth = SatelliteSettings.Limit(Warmth, -100, 100, 0);
        Softness = SatelliteSettings.Limit(Softness, 1, 60, First.Softness);
        Where = (Where ?? new()).Clamped();
        Own = [.. (Own ?? []).Where(o => o is { Name: not null } && SatelliteSettings.Read(o.Colour) is not null)];
    }

    private static float[] Kept(float[]? values, float[] first, float least, float most) =>
        values?.Length == first.Length ? [.. values.Select((v, i) => SatelliteSettings.Limit(v, least, most, first[i]))] : [.. first];
}
