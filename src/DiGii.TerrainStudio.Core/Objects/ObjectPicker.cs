using System.Numerics;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Objects;

/// <summary>Finds the object a ray hits first, testing each object's oriented bounding box.</summary>
public static class ObjectPicker
{
    /// <summary>Index into <see cref="TerrainWorld.Objects"/> and distance along the ray, or null. Deleted objects and hidden layers are skipped.</summary>
    /// <param name="among">Only these objects, when it is known which can be in the way; null for all.</param>
    /// <param name="takes">Whether an object the ray hits counts; what is behind the others is found then.</param>
    public static (int Index, float Distance)? Pick(TerrainWorld world, Vector3 origin, Vector3 direction, float maxDistance, IReadOnlyList<int>? among = null, Func<int, bool>? takes = null)
    {
        direction = Vector3.Normalize(direction);
        var objects = world.Objects;
        var models = world.Models;
        int best = -1;
        float bestT = maxDistance;
        var hidden = world.Layers.Select(l => !l.Visible).ToArray();

        for (int i = 0, n = among?.Count ?? objects.Count; i < n; i++)
        {
            int k = among is null ? i : among[i];
            var o = objects[k];
            if (o.Deleted || ((uint)o.Layer < (uint)hidden.Length && hidden[o.Layer])) continue;
            var m = models[o.ModelIndex];
            var min = m.BoundsMin ?? new Vector3(-0.5f);
            var max = m.BoundsMax ?? new Vector3(0.5f);
            var t = o.Transform;

            // Cheap rejection with the bounding sphere.
            float scale = new Vector3(t.M11, t.M12, t.M13).Length();
            float radius = (max - min).Length() * 0.5f * scale;
            var centre = Vector3.Transform((min + max) * 0.5f, t);
            var v = centre - origin;
            float tc = Vector3.Dot(v, direction);
            if (tc < -radius || tc - radius > bestT) continue;
            if (v.LengthSquared() - tc * tc > radius * radius) continue;

            // Exact test in the object's own frame. The ray parameter stays the same under the transform.
            if (!Matrix4x4.Invert(t, out var inv)) continue;
            var lo = Vector3.Transform(origin, inv);
            var ld = Vector3.TransformNormal(direction, inv);
            if (IntersectBox(lo, ld, min, max, out float hit) && hit < bestT && takes?.Invoke(k) != false)
            {
                best = k;
                bestT = hit;
            }
        }
        return best >= 0 ? (best, bestT) : null;
    }

    private static bool IntersectBox(Vector3 o, Vector3 d, Vector3 min, Vector3 max, out float tHit)
    {
        float tEnter = 0, tExit = float.PositiveInfinity;
        for (int a = 0; a < 3; a++)
        {
            float oa = o[a], da = d[a], mn = min[a], mx = max[a];
            if (MathF.Abs(da) < 1e-9f)
            {
                if (oa < mn || oa > mx) { tHit = 0; return false; }
                continue;
            }
            float t1 = (mn - oa) / da, t2 = (mx - oa) / da;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tEnter = MathF.Max(tEnter, t1);
            tExit = MathF.Min(tExit, t2);
            if (tEnter > tExit) { tHit = 0; return false; }
        }
        tHit = tEnter;
        return true;
    }

    /// <summary>Compass heading of an object's forward axis in degrees (0 = north, 90 = east).</summary>
    public static float Heading(in Matrix4x4 t)
    {
        float d = MathF.Atan2(t.M31, t.M33) * 180f / MathF.PI;
        return d < 0 ? d + 360f : d;
    }

    /// <summary>Uniform scale of an object (length of its X axis).</summary>
    public static float Scale(in Matrix4x4 t) => new Vector3(t.M11, t.M12, t.M13).Length();

    /// <summary>How far the object's up axis leans from vertical, in degrees.</summary>
    public static float Tilt(in Matrix4x4 t)
    {
        var up = Vector3.Normalize(new Vector3(t.M21, t.M22, t.M23));
        return MathF.Acos(Math.Clamp(up.Y, -1f, 1f)) * 180f / MathF.PI;
    }
}
