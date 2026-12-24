using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Roads;

/// <summary>Finds what stands in the way of a road.</summary>
public static class RoadClearing
{
    /// <summary>
    /// Trees, bushes and rocks on the road or beside it. Trees and bushes count from their stem, rocks from their edge.
    /// On the game's maps trees keep 0.6 to 2.5 m from the edge of a road.
    /// </summary>
    /// <param name="beside">How far from the road's edge the ground is cleared, in metres.</param>
    public static List<int> InTheWay(TerrainWorld world, ObjectIndex index, IReadOnlyList<Vector2> line, float width, float beside)
    {
        var found = new HashSet<int>();
        for (int i = 1; i < line.Count; i++)
        {
            var (a, b) = (line[i - 1], line[i]);
            var mid = (a + b) / 2;
            index.Near(mid.X, mid.Y, Vector2.Distance(a, b) / 2 + width / 2 + beside, k =>
            {
                if (!found.Contains(k) && Reach(world, k, width, beside) is { } reach && RoadNetwork.DistanceSquared(Middle(world, k), a, b) < reach * reach) found.Add(k);
                return true;
            });
        }
        return [.. found];
    }

    /// <summary>One object, deleted or not, stands in the way.</summary>
    public static bool Blocks(TerrainWorld world, int k, IReadOnlyList<Vector2> line, float width, float beside)
    {
        if (Reach(world, k, width, beside) is not { } reach) return false;
        var p = Middle(world, k);
        for (int i = 1; i < line.Count; i++) if (RoadNetwork.DistanceSquared(p, line[i - 1], line[i]) < reach * reach) return true;
        return false;
    }

    private static Vector2 Middle(TerrainWorld world, int k) => new(world.Objects[k].Transform.M41, world.Objects[k].Transform.M43);

    /// <summary>How near to the middle line it may not stand; null for what is never cleared.</summary>
    private static float? Reach(TerrainWorld world, int k, float width, float beside)
    {
        var o = world.Objects[k];
        var m = world.Models[o.ModelIndex];
        return m.Category switch
        {
            ObjectCategory.Tree => width / 2 + beside,
            ObjectCategory.Bush => width / 2 + beside / 2,
            ObjectCategory.Rock => width / 2 + beside + Footprint.Of(m, o.Transform).Radius * 0.7f,
            _ => null,
        };
    }
}
