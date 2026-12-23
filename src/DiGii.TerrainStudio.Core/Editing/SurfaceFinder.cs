using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>
/// Finds what an object would stand on: the ground, or a floor, roof, pier or table of another object. Plants and
/// objects of hidden layers do not count, and neither does what is being moved.
/// </summary>
/// <param name="surface">The faces of a model by its number; null while they are not known.</param>
public sealed class SurfaceFinder(TerrainWorld world, ObjectIndex index, Func<int, ModelSurface?> surface)
{
    /// <summary>How much higher than where it stands something may step up.</summary>
    public const float StepUp = 0.5f;

    /// <summary>Faces up to 60 degrees off level can be stood on.</summary>
    private const float Level = 0.5f;

    /// <summary>Objects reach no higher over the ground than this (the tallest masts).</summary>
    private const float Tallest = 120;

    private const float Walk = 16;

    /// <summary>What is being moved: it does not stand on itself. The larger it is, the larger what it can stand on.</summary>
    /// <param name="Area">The ground its largest object covers, in square metres.</param>
    public sealed record Mover(IReadOnlySet<int> Objects, float Area)
    {
        public static readonly Mover None = new(new HashSet<int>(), 0);

        public static Mover Of(TerrainWorld world, IReadOnlyCollection<int> objects) => new(objects as IReadOnlySet<int> ?? objects.ToHashSet(),
            objects.Count == 0 ? 0 : objects.Max(k => Cover(world.Models[world.Objects[k].ModelIndex], world.Objects[k].Transform)));
    }

    private static float Cover(ModelInfo m, in Matrix4x4 t)
    {
        if (!m.HasBounds) return 1;
        var size = m.BoundsMax!.Value - m.BoundsMin!.Value;
        float scale = ObjectPicker.Scale(t);
        return size.X * size.Z * scale * scale;
    }

    /// <summary>
    /// The place a ray points at where something can stand: on the ground, on a level face of an object, or at the foot of
    /// the wall it meets. Null in the sky.
    /// </summary>
    public Vector3? PointAt(Vector3 origin, Vector3 direction, Mover mover)
    {
        direction = Vector3.Normalize(direction);
        var ground = world.Heights.Raycast(origin, direction, 100_000f);
        float best = ground is { } g ? Vector3.Distance(g, origin) : 3000;
        Vector3? normal = null;

        // Along the ray over the map, looking only where it is low enough to meet something.
        float across = new Vector2(direction.X, direction.Z).Length();
        float step = across > 1e-3f ? Walk / across : best + 1;
        var seen = new HashSet<int>();
        for (float t = 0; t <= best; t += step)
        {
            var from = origin + direction * t;
            var to = origin + direction * MathF.Min(t + step, best);
            if (MathF.Min(from.Y, to.Y) - Tallest > MathF.Max(world.Heights.SurfaceHeight(from.X, from.Z), world.Heights.SurfaceHeight(to.X, to.Z))) continue;
            var middle = (from + to) / 2;
            index.Near(middle.X, middle.Z, Walk / 2 + 0.5f, k =>
            {
                if (seen.Add(k) && Holds(k, mover) && Cast(k, origin, direction, best, out var n) is { } hit) { best = hit; normal = n; }
                return true;
            });
        }
        if (normal is null) return ground;
        var at = origin + direction * best;
        if (normal.Value.Y >= Level) return at;
        at -= direction * 0.05f; // a wall: the place in front of it
        return at with { Y = Beneath(at.X, at.Z, at.Y, mover) };
    }

    /// <summary>The height of the highest thing to stand on at a place that is not above <paramref name="from"/>; the ground when nothing else is.</summary>
    public float Beneath(float x, float z, float from, Mover mover)
    {
        float ground = world.Heights.SurfaceHeight(x, z), best = ground;
        if (from <= ground) return ground;
        index.Near(x, z, 0.05f, k =>
        {
            if (Holds(k, mover) && Cast(k, new Vector3(x, from, z), -Vector3.UnitY, from - best, out _, Level) is { } down) best = MathF.Max(best, from - down);
            return true;
        });
        return best;
    }

    /// <summary>The models whose faces are asked for beneath some objects, so they can be read before they are needed.</summary>
    public void Prepare(IEnumerable<int> objects)
    {
        foreach (int k in objects)
        {
            var t = world.Objects[k].Transform;
            surface(world.Objects[k].ModelIndex);
            index.Near(t.M41, t.M43, 0.5f, n => { if (n != k && Holds(n, Mover.None)) surface(world.Objects[n].ModelIndex); return true; });
        }
    }

    private bool Holds(int k, Mover mover)
    {
        if (mover.Objects.Contains(k)) return false;
        var o = world.Objects[k];
        if (o.Deleted || (uint)o.Layer < (uint)world.Layers.Count && !world.Layers[o.Layer].Visible) return false;
        var m = world.Models[o.ModelIndex];
        if (!m.HasBounds || m.Category is ObjectCategory.Tree or ObjectCategory.Bush) return false;
        // A crate may stand on a smaller one, but a house dragged through a village does not climb onto its neighbours.
        return Cover(m, o.Transform) >= mover.Area * (mover.Area > 40 ? 1 : 0.25f);
    }

    private float? Cast(int k, Vector3 origin, Vector3 direction, float most, out Vector3 normal, float facing = 0)
    {
        normal = default;
        var o = world.Objects[k];
        var m = world.Models[o.ModelIndex];
        // The ray in the object's own axes; how far along it something lies stays the same.
        if (!Matrix4x4.Invert(o.Transform, out var inverse)) return null;
        var from = Vector3.Transform(origin, inverse);
        var along = Vector3.TransformNormal(direction, inverse);
        if (!MeetsBox(from, along, m.BoundsMin!.Value, m.BoundsMax!.Value, most)) return null; // most are missed, and need no faces
        if (surface(o.ModelIndex)?.Cast(from, along, most, out normal, facing) is not { } hit) return null;
        normal = Vector3.Normalize(Vector3.TransformNormal(normal, o.Transform));
        return hit;
    }

    private static bool MeetsBox(Vector3 from, Vector3 along, Vector3 min, Vector3 max, float most)
    {
        float enter = 0, leave = most;
        for (int a = 0; a < 3; a++)
        {
            if (MathF.Abs(along[a]) < 1e-9f)
            {
                if (from[a] < min[a] - 0.01f || from[a] > max[a] + 0.01f) return false;
                continue;
            }
            float t1 = (min[a] - 0.01f - from[a]) / along[a], t2 = (max[a] + 0.01f - from[a]) / along[a];
            enter = MathF.Max(enter, MathF.Min(t1, t2));
            leave = MathF.Min(leave, MathF.Max(t1, t2));
            if (enter > leave) return false;
        }
        return true;
    }
}
