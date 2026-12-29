using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Zones;

/// <summary>A place in a zone where something was taken out by hand: filling the zone again puts nothing there.</summary>
/// <param name="Seed">The zone's random seed then. As long as it is the same, the objects that were left beside the place come back where they stood.</param>
/// <param name="Radius">Metres around it that stay free with that seed, less than to what was left standing.</param>
public readonly record struct KeptPlace(ulong Seed, Vector2 At, float Radius)
{
    /// <summary>The metres that stay free at most, and with any other seed.</summary>
    public const float Widest = 3.5f;

    private const float Narrowest = 0.3f;

    /// <summary>
    /// The edit that keeps the places of these objects free in their zones, or null when none is a zone's. Call it
    /// before they leave their zones. Whoever takes out all a zone has at once empties it, and no place is kept.
    /// </summary>
    /// <param name="taken">Objects that are deleted or changed by hand (they may be already).</param>
    /// <param name="stood">Where they stood; null: where they are.</param>
    public static IEdit? Of(TerrainWorld world, IReadOnlyList<int> taken, IReadOnlyList<Matrix4x4>? stood = null)
    {
        if (world.Zones.Count == 0 || !taken.Any(k => world.Objects[k].Zone != 0)) return null;
        var set = taken.ToHashSet();
        var after = new List<Zone>(world.Zones);
        bool any = false;
        foreach (int id in taken.Select(k => world.Objects[k].Zone).Where(z => z != 0).Distinct().ToList())
        {
            int at = after.FindIndex(z => z.Id == id);
            if (at < 0) continue; // a line's
            var left = new Dictionary<(int, int), List<Vector2>>();
            for (int k = 0; k < world.Objects.Count; k++)
            {
                var o = world.Objects[k];
                if (o.Zone != id || o.Deleted || set.Contains(k)) continue;
                var p = Foot(world, o, o.Transform);
                var cell = Cell(p);
                if (!left.TryGetValue(cell, out var there)) left[cell] = there = [];
                there.Add(p);
            }
            if (left.Count == 0) continue;
            var places = new List<KeptPlace>();
            for (int i = 0; i < taken.Count; i++)
            {
                var o = world.Objects[taken[i]];
                if (o.Zone != id) continue;
                var p = Foot(world, o, stood?[i] ?? o.Transform);
                float nearest = Around(p).SelectMany(c => left.GetValueOrDefault(c) ?? []).Select(q => Vector2.Distance(p, q)).DefaultIfEmpty(float.MaxValue).Min();
                places.Add(new KeptPlace(after[at].Seed, p, Math.Clamp(0.9f * nearest, Narrowest, Widest)));
            }
            var zone = after[at].Copy();
            zone.Kept = [.. zone.Kept, .. places];
            after[at] = zone;
            any = true;
        }
        return any ? new ChangeZones("", world.Zones.ToArray(), after) : null;
    }

    /// <summary>Whether a place on the map stays free in a zone, quickly for many of them.</summary>
    public static Func<Vector2, bool> Check(Zone zone)
    {
        if (zone.Kept.Length == 0) return _ => false;
        var cells = zone.Kept.ToLookup(k => Cell(k.At));
        return p => Around(p).Any(c => cells[c].Any(k => Vector2.Distance(k.At, p) < (k.Seed == zone.Seed ? k.Radius : Widest)));
    }

    private static Vector2 Foot(TerrainWorld world, in WorldObject o, in Matrix4x4 transform)
    {
        var z = Placement.ZeroPoint(transform, world.Models[o.ModelIndex].Center ?? Vector3.Zero);
        return new Vector2(z.X, z.Z);
    }

    // Squares wider than the widest place (and than what 0.9 of the way to a neighbour can be asked for).
    private const float Side = Widest / 0.9f + 0.01f;
    private static (int, int) Cell(Vector2 p) => ((int)MathF.Floor(p.X / Side), (int)MathF.Floor(p.Y / Side));

    private static IEnumerable<(int, int)> Around(Vector2 p)
    {
        var (x, y) = Cell(p);
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++) yield return (x + dx, y + dy);
    }
}
