using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Prefabs;

/// <summary>
/// A prefab that stands on the terrain and stays linked to it: when the prefab is changed, its objects can follow. The objects say to
/// which they belong (<see cref="WorldObject.Group"/>) and which part of it they are; where it stands is read from them
/// (<see cref="PrefabFrame.Of"/>), so whatever moves the objects moves it.
/// </summary>
/// <param name="Of">The prefab as it was when this one was placed or last updated. It is kept with the terrain, never changed.</param>
public sealed record PlacedPrefab(int Id, Prefab Of)
{
    /// <summary>What was changed or added in this one only. It stays when the rest follows the prefab.</summary>
    public IReadOnlyList<PrefabItem> Own { get; init; } = [];

    /// <summary>The version of the prefab this one was left behind for, so it is not asked again (<see cref="Prefab.Print"/>).</summary>
    public string? Left { get; init; }

    private Dictionary<int, PrefabItem>? parts;

    /// <summary>Every part as it is meant to be in this one, by its number. One without an object was taken out here.</summary>
    public IReadOnlyDictionary<int, PrefabItem> Parts
    {
        get
        {
            if (parts is not null) return parts;
            var all = new Dictionary<int, PrefabItem>();
            foreach (var i in Of.Items) all[i.Part] = i;
            foreach (var i in Own) all[i.Part] = i;
            return parts = all;
        }
    }

    private PlacedPrefab(PlacedPrefab from) => (Id, Of, Own, Left) = (from.Id, from.Of, from.Own, from.Left); // not the parts: a changed copy has others

    /// <summary>The objects of it that are there.</summary>
    public int[] Objects(TerrainWorld world)
    {
        var found = new List<int>();
        for (int k = 0; k < world.Objects.Count; k++)
            if (world.Objects[k] is { Deleted: false } o && o.Group == Id) found.Add(k);
        return [.. found];
    }

    /// <summary>What differs from the prefab here: parts changed or added, and parts taken out.</summary>
    public int Differences(TerrainWorld world, IReadOnlyCollection<int> objects)
    {
        var there = objects.Select(k => world.Objects[k].Part).ToHashSet();
        return Own.Count + Of.Items.Count(i => !there.Contains(i.Part));
    }
}

/// <summary>Where a placed prefab stands: its middle on the map and how far it is turned.</summary>
/// <param name="OnGround">Each object keeps its height over the ground; otherwise the group is one piece.</param>
/// <param name="Level">On the ground how much higher all stand than in the prefab; as one piece the height of its middle over the sea.</param>
public readonly record struct PrefabFrame(Vector2 At, float Heading, bool OnGround, float Level)
{
    /// <summary>A place in the prefab on the map.</summary>
    public Vector2 ToMap(Vector2 p) => At + Turn(p, Heading);

    /// <summary>A place on the map in the prefab.</summary>
    public Vector2 FromMap(Vector2 p) => Turn(p - At, -Heading);

    /// <summary>Clockwise from above.</summary>
    private static Vector2 Turn(Vector2 p, float degrees)
    {
        var (s, c) = MathF.SinCos(degrees * MathF.PI / 180);
        return new(p.X * c + p.Y * s, p.Y * c - p.X * s);
    }

    /// <summary>
    /// Reads from the objects where the group stands: the place and turn that fit them best. Null when none of them is a part it knows.
    /// </summary>
    public static PrefabFrame? Of(TerrainWorld world, PlacedPrefab placed, IReadOnlyList<int> objects)
    {
        var found = new List<(PrefabItem Item, Vector3 Zero, int Object)>();
        foreach (int k in objects)
        {
            var o = world.Objects[k];
            if (placed.Parts.TryGetValue(o.Part, out var item)) found.Add((item, Placement.ZeroPoint(o.Transform, CenterOf(world, k)), k));
        }
        if (found.Count == 0) return null;

        Vector2 from = Vector2.Zero, to = Vector2.Zero;
        foreach (var (i, z, _) in found) { from += new Vector2(i.X, i.Y); to += new Vector2(z.X, z.Z); }
        from /= found.Count;
        to /= found.Count;
        double cos = 0, sin = 0, spread = 0;
        foreach (var (i, z, _) in found)
        {
            var p = new Vector2(i.X, i.Y) - from;
            var q = new Vector2(z.X, z.Z) - to;
            cos += p.X * q.X + p.Y * q.Y;
            sin += p.Y * q.X - p.X * q.Y;
            spread += p.LengthSquared();
        }
        if (spread < 0.01)
        {
            // All in one spot: how the objects themselves are turned.
            cos = sin = 0;
            foreach (var (i, _, k) in found)
            {
                var a = Matrix4x4.Transpose(Upright(ObjectRotation.Compose(Vector3.Zero, i.Heading, i.Pitch, i.Roll, 1))) * Upright(world.Objects[k].Transform);
                cos += a.M11 + a.M33;
                sin += a.M31 - a.M13;
            }
        }
        float heading = (float)(Math.Atan2(sin, cos) * 180 / Math.PI);
        if (heading < 0) heading += 360;
        if (heading >= 359.9995f) heading = 0;

        // Over the ground or in one piece: whichever describes the heights better.
        var over = found.Select(f => f.Zero.Y - world.Heights.SurfaceHeight(f.Zero.X, f.Zero.Z) - f.Item.Height).ToArray();
        var rigid = found.Select(f => f.Zero.Y - f.Item.Rise).ToArray();
        float lift = Middle(over), level = Middle(rigid);
        bool ground = over.Sum(v => MathF.Abs(v - lift)) <= rigid.Sum(v => MathF.Abs(v - level)) + 0.001f * found.Count;
        return new(to - Turn(from, heading), heading, ground, ground ? MathF.Abs(lift) < 0.0005f ? 0 : lift : level);

        static float Middle(float[] v) { var s = v.Order().ToArray(); return (s[(s.Length - 1) / 2] + s[s.Length / 2]) / 2; }

        static Matrix4x4 Upright(Matrix4x4 m)
        {
            float s = new Vector3(m.M11, m.M12, m.M13).Length();
            if (s < 1e-6f) return Matrix4x4.Identity;
            return new(m.M11 / s, m.M12 / s, m.M13 / s, 0, m.M21 / s, m.M22 / s, m.M23 / s, 0, m.M31 / s, m.M32 / s, m.M33 / s, 0, 0, 0, 0, 1);
        }
    }

    internal static Vector3 CenterOf(TerrainWorld world, int k) => world.Models[world.Objects[k].ModelIndex].Center ?? Vector3.Zero;

    /// <summary>Where an object of the prefab stands.</summary>
    /// <param name="center">The zero point offset of its model (<see cref="ModelInfo.Center"/>).</param>
    public Matrix4x4 Stand(PrefabItem item, Vector3 center, HeightField heights)
    {
        var at = ToMap(new(item.X, item.Y));
        var zero = new Vector3(at.X, OnGround ? heights.SurfaceHeight(at.X, at.Y) + item.Height + Level : Level + item.Rise, at.Y);
        var m = Placement.WithZeroPoint(ObjectRotation.Compose(Vector3.Zero, item.Heading, item.Pitch, item.Roll, item.Scale), center, zero);
        return Heading == 0 ? m : Placement.WithZeroPoint(Placement.TurnAbout(m, zero, Heading), center, zero);
    }

    /// <summary>An object as part of the prefab, from how it stands now.</summary>
    /// <param name="known">The parts there are: how the ground of the prefab rose beneath the nearest of them counts for this one too.</param>
    /// <param name="to">Where it is going to stand; null: where it is.</param>
    public PrefabItem Read(TerrainWorld world, int k, int part, IEnumerable<PrefabItem> known, Matrix4x4? to = null)
    {
        var o = world.Objects[k];
        var stands = to ?? o.Transform;
        var zero = Placement.ZeroPoint(stands, CenterOf(world, k));
        var at = FromMap(new(zero.X, zero.Z));
        var near = known.MinBy(i => i.Part == part ? -1 : Vector2.DistanceSquared(new(i.X, i.Y), at));
        float slope = near is null ? 0 : near.Rise - near.Height;
        float height = OnGround ? zero.Y - world.Heights.SurfaceHeight(zero.X, zero.Z) - Level : zero.Y - Level - slope;
        var a = ObjectRotation.Angles(Heading == 0 ? stands : Placement.TurnAbout(stands, zero, -Heading));
        return new PrefabItem
        {
            Part = part, Model = world.Models[o.ModelIndex].Path, X = at.X, Y = at.Y, Height = height, Rise = height + slope,
            Heading = (float)a.Heading, Pitch = (float)a.Pitch, Roll = (float)a.Roll, Scale = (float)a.Scale,
        };
    }
}
