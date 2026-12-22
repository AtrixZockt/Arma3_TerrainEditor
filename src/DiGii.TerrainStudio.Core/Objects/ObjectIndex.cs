using System.Numerics;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Objects;

/// <summary>
/// Finds the objects near a place on the map without going through all of them. Each object hangs in a cell of
/// one of three grids by its size, so a search only looks as far as the objects of that grid can reach.
/// Call <see cref="Update"/> after objects were added or moved; deleted ones are skipped by themselves.
/// </summary>
public sealed class ObjectIndex
{
    private readonly TerrainWorld world;
    private readonly Level[] levels;
    private int[] next = [];
    private int[] slot = [];        // which cell (of all levels together) an object hangs in; -1 for none
    private float[] radius = [];
    private readonly int[] heads;
    private int count;

    private readonly record struct Level(int First, int Side, float Cell);

    public ObjectIndex(TerrainWorld world)
    {
        this.world = world;
        float size = Math.Max(world.Heights.SizeX, world.Heights.SizeZ);
        var list = new List<Level>();
        int first = 0;
        foreach (float cell in new[] { 16f, 64f, MathF.Max(size, 256f) })
        {
            int side = Math.Max(1, (int)MathF.Ceiling(size / cell));
            list.Add(new Level(first, side, cell));
            first += side * side;
        }
        levels = list.ToArray();
        heads = new int[first];
        Array.Fill(heads, -1);
        Update([]);
    }

    /// <summary>Takes over objects that moved, and all that were added since the last call.</summary>
    public void Update(IEnumerable<int> changed)
    {
        int n = world.Objects.Count;
        if (n > next.Length)
        {
            int capacity = Math.Max(n, next.Length + next.Length / 2 + 256);
            Array.Resize(ref next, capacity);
            Array.Resize(ref slot, capacity);
            Array.Resize(ref radius, capacity);
        }
        int before = count;
        for (int k = before; k < n; k++) { slot[k] = -1; Link(k); }
        count = n;
        foreach (int k in changed)
        {
            if ((uint)k >= (uint)before) continue; // linked just now
            Unlink(k);
            Link(k);
        }
    }

    /// <summary>Calls <paramref name="visit"/> for each object whose footprint may come within <paramref name="reach"/> of a point; stops when it returns false.</summary>
    public void Near(float x, float z, float reach, Func<int, bool> visit)
    {
        for (int l = 0; l < levels.Length; l++)
        {
            var level = levels[l];
            float r = reach + (l < 2 ? level.Cell : 0); // objects of a grid are at most a cell in radius
            int x0 = CellOf(level, x - r), x1 = CellOf(level, x + r), z0 = CellOf(level, z - r), z1 = CellOf(level, z + r);
            for (int cz = z0; cz <= z1; cz++)
                for (int cx = x0; cx <= x1; cx++)
                    for (int k = heads[level.First + cx + cz * level.Side]; k >= 0; k = next[k])
                    {
                        var o = world.Objects[k];
                        if (o.Deleted) continue;
                        float dx = o.Transform.M41 - x, dz = o.Transform.M43 - z, d = reach + radius[k];
                        if (dx * dx + dz * dz <= d * d && !visit(k)) return;
                    }
        }
    }

    private static int CellOf(Level level, float v) => Math.Clamp((int)MathF.Floor(v / level.Cell), 0, level.Side - 1);

    private void Link(int k)
    {
        var o = world.Objects[k];
        float r = Footprint.Of(world.Models[o.ModelIndex], o.Transform).Radius;
        radius[k] = r;
        int l = r <= levels[0].Cell ? 0 : r <= levels[1].Cell ? 1 : 2;
        var level = levels[l];
        int s = level.First + CellOf(level, o.Transform.M41) + CellOf(level, o.Transform.M43) * level.Side;
        slot[k] = s;
        next[k] = heads[s];
        heads[s] = k;
    }

    private void Unlink(int k)
    {
        int s = slot[k];
        if (s < 0) return;
        if (heads[s] == k)
        {
            heads[s] = next[k];
        }
        else
        {
            int p = heads[s];
            while (next[p] != k) p = next[p];
            next[p] = next[k];
        }
        slot[k] = -1;
    }
}

/// <summary>What an object covers on the map: its model's box, seen from above.</summary>
public readonly struct Footprint
{
    /// <summary>Half the side of what a model of unknown size is taken to cover.</summary>
    private const float UnknownHalf = 0.7f;

    private readonly Vector2 centre, a, b, c; // the box's middle and three half sides on the map
    private readonly float offset;            // how far the middle lies from the object's origin

    private Footprint(Vector2 centre, Vector2 a, Vector2 b, Vector2 c, float offset = 0)
    {
        (this.centre, this.a, this.b, this.c, this.offset) = (centre, a, b, c, offset);
    }

    public static Footprint Of(ModelInfo model, in Matrix4x4 t)
    {
        if (!model.HasBounds)
            return new Footprint(new Vector2(t.M41, t.M43), new Vector2(UnknownHalf, 0), new Vector2(0, UnknownHalf), Vector2.Zero);
        var half = (model.BoundsMax!.Value - model.BoundsMin!.Value) * 0.5f;
        var middle = Vector3.Transform((model.BoundsMax.Value + model.BoundsMin.Value) * 0.5f, t);
        return new Footprint(new Vector2(middle.X, middle.Z),
            new Vector2(t.M11, t.M13) * half.X, new Vector2(t.M21, t.M23) * half.Y, new Vector2(t.M31, t.M33) * half.Z,
            Vector2.Distance(new Vector2(middle.X, middle.Z), new Vector2(t.M41, t.M43)));
    }

    /// <summary>Radius of a circle about the object's origin that holds the whole footprint.</summary>
    public float Radius => offset + a.Length() + b.Length() + c.Length();

    /// <summary>True when a point lies in the footprint or nearer than <paramref name="margin"/> to it.</summary>
    public bool Covers(float x, float z, float margin)
    {
        // The box seen from above is a six-sided shape with sides along a, b and c: outside one pair of sides is outside.
        var p = new Vector2(x, z) - centre;
        return Within(p, a, margin) && Within(p, b, margin) && Within(p, c, margin);
    }

    private bool Within(Vector2 p, Vector2 side, float margin)
    {
        float length = side.Length();
        if (length < 1e-4f) return true; // seen end on: the other two sides decide
        var n = new Vector2(-side.Y, side.X) / length;
        float reach = MathF.Abs(Vector2.Dot(n, a)) + MathF.Abs(Vector2.Dot(n, b)) + MathF.Abs(Vector2.Dot(n, c));
        return MathF.Abs(Vector2.Dot(n, p)) <= reach + margin;
    }
}
