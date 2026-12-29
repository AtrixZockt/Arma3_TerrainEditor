using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Zones;

/// <summary>A closed outline on the map: what lies inside, and how far from the edge.</summary>
public sealed class Outline
{
    private readonly Vector2[] points;

    public Outline(Vector2[] points)
    {
        this.points = points;
        if (points.Length == 0) return;
        Min = Max = points[0];
        foreach (var p in points) (Min, Max) = (Vector2.Min(Min, p), Vector2.Max(Max, p));
    }

    public Vector2 Min { get; }
    public Vector2 Max { get; }
    public IReadOnlyList<Vector2> Points => points;

    /// <summary>The two rectangles around them touch, or come this close.</summary>
    public bool Meets(Outline o, float within = 0) =>
        o.Min.X <= Max.X + within && o.Max.X >= Min.X - within && o.Min.Y <= Max.Y + within && o.Max.Y >= Min.Y - within;

    /// <summary>Inside the outline; where it crosses itself, parts enclosed twice are outside.</summary>
    public bool Contains(Vector2 p)
    {
        if (points.Length < 3 || p.X < Min.X || p.Y < Min.Y || p.X > Max.X || p.Y > Max.Y) return false;
        bool inside = false;
        for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
        {
            var (a, b) = (points[i], points[j]);
            if (a.Y > p.Y != b.Y > p.Y && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    /// <summary>Metres to the nearest point of the edge, from either side.</summary>
    public float Distance(Vector2 p)
    {
        float best = float.MaxValue;
        for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
            best = MathF.Min(best, RoadNetwork.DistanceSquared(p, points[j], points[i]));
        return MathF.Sqrt(best);
    }
}

/// <summary>The part of a zone one of its layers covers: inside the outline, off the clearings, between two distances from the edge.</summary>
public sealed class ZoneArea : IScatterArea
{
    private const float Wave = 25; // metres from one bulge of an uneven edge to the next

    private readonly Outline outline;
    private readonly List<Outline> clearings;
    private readonly ZoneLayer layer;
    private readonly float uneven;
    private readonly ulong seed;
    private readonly bool needsDistance;
    private readonly ZoneEdgeStrip? strip;

    /// <param name="strip">The zone's edge, when one of its layers is that: this layer, or one it begins behind.</param>
    public ZoneArea(Zone zone, ZoneLayer layer, IEnumerable<Outline> clearings, ZoneEdgeStrip? strip = null)
    {
        this.layer = layer;
        outline = new Outline(zone.Points);
        uneven = zone.Recipe.UnevenEdge;
        seed = zone.Seed;
        // Those that reach into the zone; the edge of a clearing is an edge of the forest around it.
        this.clearings = clearings.Where(c => outline.Meets(c)).ToList();
        this.strip = strip;
        needsDistance = strip is not null || uneven > 0 || layer.EdgeFrom > 0 || layer.EdgeTo > 0;
    }

    public Vector2 Min => outline.Min;
    public Vector2 Max => outline.Max;

    public bool Contains(Vector2 p)
    {
        if (!outline.Contains(p)) return false;
        foreach (var c in clearings) if (c.Contains(p)) return false;
        if (!needsDistance) return true;
        float d = FromEdge(p);
        if (strip is not null && layer.Edge is not null) return d >= 0 && d < strip.Edge.Width;
        return d >= layer.EdgeFrom && (layer.EdgeTo <= 0 || d < layer.EdgeTo);
    }

    public float SizeAt(Vector2 p) => Rising(layer.EdgeSize, p);

    public float ChanceAt(Vector2 p) => Rising(layer.EdgeDensity, p);

    /// <summary>A value that is <paramref name="atEdge"/> at the edge and grows to 1 over the layer's edge width.</summary>
    private float Rising(float atEdge, Vector2 p) =>
        atEdge >= 1 || layer.EdgeWidth <= 0 ? 1 : atEdge + (1 - atEdge) * Math.Clamp(FromEdge(p) / layer.EdgeWidth, 0, 1);

    /// <summary>Metres from the edge of the zone or of a clearing in it, less than zero where an uneven edge leaves ground out.</summary>
    private float FromEdge(Vector2 p)
    {
        if (strip is not null) return FromStrip(p);
        float d = outline.Distance(p);
        foreach (var c in clearings) d = MathF.Min(d, c.Distance(p));
        return uneven > 0 ? d - uneven * Noise(p / Wave) : d;
    }

    /// <summary>
    /// With an edge layer: that one counts from the lines it grows along, the others from where they begin behind it.
    /// Beside another forest no line is, so there they go on to the outline.
    /// </summary>
    private float FromStrip(Vector2 p)
    {
        float wave = uneven > 0 ? uneven * Noise(p / Wave) : 0;
        float d = strip!.Distance(p) - wave;
        if (layer.Edge is not null) return d;
        d -= strip.Edge.Width - strip.Edge.Overlap;
        if (!strip.Edge.Clearings) foreach (var c in clearings) d = MathF.Min(d, c.Distance(p) - wave);
        return d;
    }

    /// <summary>Smooth random hills between 0 and 1 (value noise, one wave a unit).</summary>
    private float Noise(Vector2 p)
    {
        int x = (int)MathF.Floor(p.X), y = (int)MathF.Floor(p.Y);
        float u = p.X - x, v = p.Y - y;
        u = u * u * (3 - 2 * u);
        v = v * v * (3 - 2 * v);
        float low = Corner(x, y) + (Corner(x + 1, y) - Corner(x, y)) * u, high = Corner(x, y + 1) + (Corner(x + 1, y + 1) - Corner(x, y + 1)) * u;
        return low + (high - low) * v;
    }

    private float Corner(int x, int y) => (CellRandom.Mix(seed ^ CellRandom.Mix((uint)x | (ulong)(uint)y << 32)) >> 40) / (float)(1 << 24);
}
