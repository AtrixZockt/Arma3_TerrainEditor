using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Rivers;

/// <summary>A road that crosses a river.</summary>
/// <param name="FromMouth">Metres up the river.</param>
/// <param name="Bridge">A bridge stands there.</param>
public sealed record RiverCrossing(Road Road, Vector2 At, float FromMouth, bool Bridge);

/// <summary>What to look at along a river.</summary>
public static class RiverChecks
{
    /// <summary>Buildings farther away than this are not looked for.</summary>
    public const float Around = 50;

    /// <summary>The places where roads go through the bed, from the mouth up.</summary>
    public static List<RiverCrossing> Crossings(TerrainWorld world, ObjectIndex index, RiverBed bed)
    {
        var found = new List<RiverCrossing>();
        var way = bed.Way;
        foreach (var road in world.RoadList)
        {
            if (road.Line.Length < 2) continue;
            var (low, high) = (road.Line.Aggregate(Vector2.Min), road.Line.Aggregate(Vector2.Max));
            if (high.X < way.Low.X - way.MostHalf || low.X > way.High.X + way.MostHalf || high.Y < way.Low.Y - way.MostHalf || low.Y > way.High.Y + way.MostHalf) continue;
            (Vector2 At, float Off)? best = null;
            foreach (var p in RoadCurve.Every(road.Line, 1).Points)
            {
                if (way.Nearest(p) is { } n && way.FromEdge(p) < 0) { if (best is null || n.Distance < best.Value.Off) best = (p, n.Distance); }
                else if (best is { } b) { Add(b.At); best = null; }
            }
            if (best is { } last) Add(last.At);

            void Add(Vector2 at) => found.Add(new(road, at, bed.AlongFromMouth(RoadLines.Along(bed.River.Line, at)), HasBridge(world, index, at)));
        }
        return [.. found.OrderBy(c => c.FromMouth)];
    }

    private static bool HasBridge(TerrainWorld world, ObjectIndex index, Vector2 at)
    {
        bool found = false;
        index.Near(at.X, at.Y, 3, k =>
        {
            var m = world.Models[world.Objects[k].ModelIndex];
            found = m.Path.Contains("bridge", StringComparison.OrdinalIgnoreCase) && Footprint.Of(m, world.Objects[k].Transform).Covers(at.X, at.Y, 3);
            return !found;
        });
        return found;
    }

    /// <summary>The building nearest to the bed and how far from its edge it stands (0 when it reaches into it); null when none is near.</summary>
    public static (int Object, float Distance)? NearestBuilding(TerrainWorld world, ObjectIndex index, RiverBed bed)
    {
        (int, float)? found = null;
        float best = Around;
        var way = bed.Way;
        var seen = new HashSet<int>();
        const int Step = 10;
        for (int i = 0; i < way.At.Length; i += Step)
            index.Near(way.At[i].X, way.At[i].Y, way.MostHalf + Around + Step * RiverWay.Station, k =>
            {
                if (!seen.Add(k)) return true;
                var m = world.Models[world.Objects[k].ModelIndex];
                if (m.Category is not (ObjectCategory.Building or ObjectCategory.Military)) return true;
                var t = world.Objects[k].Transform;
                // The corners and the middle of its sides, seen from above.
                var (a, b) = m.HasBounds ? (m.BoundsMin!.Value, m.BoundsMax!.Value) : (new Vector3(-1), new Vector3(1));
                for (int x = 0; x <= 2; x++)
                    for (int z = 0; z <= 2; z++)
                    {
                        var p = Vector3.Transform(new Vector3(float.Lerp(a.X, b.X, x / 2f), a.Y, float.Lerp(a.Z, b.Z, z / 2f)), t);
                        float d = MathF.Max(0, way.FromEdge(new(p.X, p.Z)));
                        if (d < best) { best = d; found = (k, d); }
                    }
                return true;
            });
        return found;
    }

    /// <summary>The sea lies at the mouth or a few metres in front of it.</summary>
    /// <param name="ground">The ground without rivers and roads.</param>
    public static bool ReachesSea(RiverBed bed, HeightField ground)
    {
        var way = bed.Way;
        int k = bed.Mouth, before = bed.MouthIsLast ? Math.Max(0, k - 2) : Math.Min(way.At.Length - 1, 2);
        var ahead = way.At[k] - way.At[before];
        ahead = ahead.Length() > 1e-3f ? Vector2.Normalize(ahead) : Vector2.Zero;
        // What lies in front of the mouth is dug as far as the banks go: at least half the width of the bed.
        for (float s = -2 * ground.CellSize; s <= way.Half[k] + ground.CellSize; s += 1)
        {
            var p = way.At[k] + ahead * s;
            if (p.X < 0 || p.Y < 0 || p.X > ground.SizeX || p.Y > ground.SizeZ) return true; // the edge of the terrain: beyond it lies the sea
            if (ground.Sample(p.X, p.Y) < -0.1f) return true;
        }
        return false;
    }

    /// <summary>How far up the sea comes by itself when a river is new: to where its ground lies this high; 0 for a river in the hills.</summary>
    public static float SuggestedReach(River river, HeightField ground)
    {
        var bed = RiverBed.Of(river, ground);
        float High(float s) { var p = Lines.ObjectLine.On(river.Line, bed.AlongFromMouth(s)); return ground.Sample(Math.Clamp(p.X, 0, ground.SizeX), Math.Clamp(p.Y, 0, ground.SizeZ)); }
        if (High(0) > 2.5f) return 0;
        float s = 0;
        while (s < bed.Length && High(s) <= 2.5f) s += 5;
        return MathF.Round(MathF.Min(s, bed.Length) / 5) * 5;
    }
}
