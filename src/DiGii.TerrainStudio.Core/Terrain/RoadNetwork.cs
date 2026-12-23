using System.Numerics;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>A road's middle line on the map (X east, Y north, metres from the terrain's corner), its width and its type number.</summary>
public sealed record RoadLine(Vector2[] Points, float Width, int Type);

/// <summary>The terrain's roads, as its roads.shp has them, with a fast "how far is the nearest road" for the tools that keep off them.</summary>
public sealed class RoadNetwork
{
    private const float Cell = 32;
    private readonly List<(Vector2 A, Vector2 B, float Half, int Type)> segments = new();
    private readonly Dictionary<(int, int), List<int>> cells = new();

    public RoadNetwork(IReadOnlyList<RoadLine> roads, string? sourcePath = null)
    {
        Roads = roads;
        SourcePath = sourcePath;
        foreach (var r in roads)
            for (int i = 1; i < r.Points.Length; i++)
            {
                var (a, b, half) = (r.Points[i - 1], r.Points[i], r.Width / 2);
                int index = segments.Count;
                segments.Add((a, b, half, r.Type));
                var lo = Vector2.Min(a, b) - new Vector2(half);
                var hi = Vector2.Max(a, b) + new Vector2(half);
                for (int cz = CellOf(lo.Y); cz <= CellOf(hi.Y); cz++)
                    for (int cx = CellOf(lo.X); cx <= CellOf(hi.X); cx++)
                    {
                        if (!cells.TryGetValue((cx, cz), out var list)) cells[(cx, cz)] = list = new();
                        list.Add(index);
                    }
            }
    }

    public IReadOnlyList<RoadLine> Roads { get; }

    /// <summary>The picture on the roads of each type, where it is known.</summary>
    public IReadOnlyDictionary<int, string> Textures { get; init; } = new Dictionary<int, string>();

    /// <summary>The shapefile the roads were read from.</summary>
    public string? SourcePath { get; }

    /// <summary>True when a point lies on a road or nearer than <paramref name="clearance"/> metres to its edge.</summary>
    public bool IsNear(float x, float z, float clearance)
    {
        var p = new Vector2(x, z);
        for (int cz = CellOf(z - clearance); cz <= CellOf(z + clearance); cz++)
            for (int cx = CellOf(x - clearance); cx <= CellOf(x + clearance); cx++)
            {
                if (!cells.TryGetValue((cx, cz), out var list)) continue;
                foreach (int i in list)
                {
                    var (a, b, half, _) = segments[i];
                    float reach = half + clearance;
                    if (DistanceSquared(p, a, b) < reach * reach) return true;
                }
            }
        return false;
    }

    /// <summary>The straight pieces of road (middle line and half width) that come within <paramref name="reach"/> metres of a point.</summary>
    public List<(Vector2 A, Vector2 B, float Half)> Near(float x, float z, float reach)
    {
        var p = new Vector2(x, z);
        var seen = new HashSet<int>();
        var found = new List<(Vector2, Vector2, float)>();
        for (int cz = CellOf(z - reach); cz <= CellOf(z + reach); cz++)
            for (int cx = CellOf(x - reach); cx <= CellOf(x + reach); cx++)
                if (cells.TryGetValue((cx, cz), out var list))
                    foreach (int i in list)
                        if (seen.Add(i) && DistanceSquared(p, segments[i].A, segments[i].B) <= (reach + segments[i].Half) * (reach + segments[i].Half)) found.Add((segments[i].A, segments[i].B, segments[i].Half));
        return found;
    }

    /// <summary>The straight pieces of road that may touch a rectangle, the lowest type last, which is drawn on top.</summary>
    public List<(Vector2 A, Vector2 B, float Half, int Type)> In(float west, float south, float east, float north)
    {
        var seen = new SortedSet<int>();
        for (int cz = CellOf(south); cz <= CellOf(north); cz++)
            for (int cx = CellOf(west); cx <= CellOf(east); cx++)
                if (cells.TryGetValue((cx, cz), out var list)) seen.UnionWith(list);
        return [.. seen.Select(i => segments[i]).OrderByDescending(s => s.Type)];
    }

    private static int CellOf(float v) => (int)MathF.Floor(v / Cell);

    /// <summary>Squared distance from a point to a line segment.</summary>
    public static float DistanceSquared(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float len = ab.LengthSquared();
        float t = len > 1e-9f ? Math.Clamp(Vector2.Dot(p - a, ab) / len, 0, 1) : 0;
        return Vector2.DistanceSquared(p, a + ab * t);
    }
}
