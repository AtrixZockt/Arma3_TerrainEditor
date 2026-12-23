using System.Numerics;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Checks;

/// <summary>
/// Where a building really stands, from the faces of its model: a grid seen from above, set inside the walls of the
/// ground floor. A model's box, even the box of what is drawn of it, is larger than that for many buildings: a house
/// with a porch, an outside stair, a wide roof or an L-shaped plan fills half to three quarters of its box.
/// Counted are upright faces that reach from under 1 m to over 2 m above the model's zero point. Door gaps up to 2 m are closed and the
/// rooms filled; open porches and roofs are left out.
/// </summary>
public sealed class WallPlan
{
    public const float Cell = 0.25f;
    private const int Pad = 8;      // room for closing gaps at the edge
    private const int Closing = 4;  // cells: closes gaps up to 2 m
    private const int MaxSide = 2400;

    private readonly int width, height;
    private readonly float left, near;
    private readonly float[] depth; // metres to the outside, 0 outside

    private WallPlan(int width, int height, float left, float near, float[] depth, Foot[] feet, bool isEmpty)
    {
        (this.width, this.height, this.left, this.near, this.depth, Feet, IsEmpty) = (width, height, left, near, depth, feet, isEmpty);
    }

    /// <summary>A model without walls around anything: a lamp, a table, a rock.</summary>
    public static readonly WallPlan None = new(0, 0, 0, 0, [], [], true);

    public bool IsEmpty { get; }

    /// <summary>A place along the outer wall: X and Z in the model's axes, and how high its lowest point there lies over the model's zero point.</summary>
    public readonly record struct Foot(float X, float Z, float Bottom);

    public IReadOnlyList<Foot> Feet { get; }

    /// <summary>How far inside the walls a point lies (the model's axes, metres); 0 outside.</summary>
    public float Depth(float x, float z)
    {
        int c = (int)MathF.Floor((x - left) / Cell), r = (int)MathF.Floor((z - near) / Cell);
        return (uint)c < (uint)width && (uint)r < (uint)height ? depth[r * width + c] : 0;
    }

    /// <summary>The ground floor's plan. <paramref name="center"/> is the model's <see cref="ModelInfo.Center"/>.</summary>
    public static WallPlan Of(ModelMesh mesh, Vector3 center)
    {
        if (mesh.Lods.Count == 0) return None;
        var lod = mesh.Lods[0];
        var v = lod.Vertices;
        float zero = -center.Y;
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue);
        foreach (var p in v) { lo = Vector3.Min(lo, p.Position); hi = Vector3.Max(hi, p.Position); }
        if (hi.Y - zero < 2 || hi.X - lo.X < 1 || hi.Z - lo.Z < 1) return None;
        int w = (int)((hi.X - lo.X) / Cell) + 2 * Pad + 1, h = (int)((hi.Z - lo.Z) / Cell) + 2 * Pad + 1;
        if (w > MaxSide || h > MaxSide) return None;
        float left = lo.X - Pad * Cell, near = lo.Z - Pad * Cell;

        var walls = new bool[w * h];
        var bottom = new float[w * h];
        Array.Fill(bottom, float.MaxValue);
        bool any = false;
        for (int i = 0; i + 2 < lod.Indices.Length; i += 3)
        {
            var (a, b, c) = (v[lod.Indices[i]].Position, v[lod.Indices[i + 1]].Position, v[lod.Indices[i + 2]].Position);
            var n = Vector3.Cross(b - a, c - a);
            float twice = n.Length();
            if (twice < 1e-6f) continue;
            float low = MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) - zero, high = MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) - zero;
            bool wall = twice > 0.3f && MathF.Abs(n.Y) / twice < 0.2f && low < 1 && high > 2;
            any |= wall;
            if (low > 2) continue;
            Line(a, b, wall); Line(b, c, wall); Line(c, a, wall);
        }
        if (!any) return None;

        void Line(Vector3 a, Vector3 b, bool wall)
        {
            float length = new Vector2(b.X - a.X, b.Z - a.Z).Length();
            int steps = Math.Max(1, (int)(length / (Cell * 0.5f)));
            for (int s = 0; s <= steps; s++)
            {
                var p = Vector3.Lerp(a, b, (float)s / steps);
                int k = (int)((p.Z - near) / Cell) * w + (int)((p.X - left) / Cell);
                if (wall) walls[k] = true;
                bottom[k] = MathF.Min(bottom[k], p.Y - zero);
            }
        }

        // Close the gaps of doors, then fill what is enclosed.
        var closed = Grow(Grow(walls, w, h, true), w, h, false);
        var outside = new bool[w * h];
        var open = new Stack<int>();
        open.Push(0);
        outside[0] = true;
        while (open.Count > 0)
        {
            int k = open.Pop(), x = k % w, y = k / w;
            Visit(x - 1, y); Visit(x + 1, y); Visit(x, y - 1); Visit(x, y + 1);
        }
        void Visit(int x, int y)
        {
            if ((uint)x >= (uint)w || (uint)y >= (uint)h) return;
            int k = y * w + x;
            if (outside[k] || closed[k]) return;
            outside[k] = true;
            open.Push(k);
        }

        // Metres to the outside, in two passes over the grid.
        var depth = new float[w * h];
        const float Straight = Cell, Slanted = Cell * 1.41421356f;
        for (int k = 0; k < depth.Length; k++) depth[k] = outside[k] ? 0 : float.MaxValue;
        for (int y = 1; y < h - 1; y++)
            for (int x = 1; x < w - 1; x++)
            {
                int k = y * w + x;
                depth[k] = MathF.Min(depth[k], MathF.Min(MathF.Min(depth[k - 1], depth[k - w]) + Straight, MathF.Min(depth[k - w - 1], depth[k - w + 1]) + Slanted));
            }
        for (int y = h - 2; y > 0; y--)
            for (int x = w - 2; x > 0; x--)
            {
                int k = y * w + x;
                depth[k] = MathF.Min(depth[k], MathF.Min(MathF.Min(depth[k + 1], depth[k + w]) + Straight, MathF.Min(depth[k + w + 1], depth[k + w - 1]) + Slanted));
            }

        // The outer wall, with the lowest point of the model near each of its cells.
        var feet = new List<Foot>();
        for (int y = 2; y < h - 2; y++)
            for (int x = 2; x < w - 2; x++)
            {
                int k = y * w + x;
                if (!walls[k] || !(outside[k - 1] || outside[k + 1] || outside[k - w] || outside[k + w])) continue;
                float low = float.MaxValue;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++) low = MathF.Min(low, bottom[k + dy * w + dx]);
                if (low < 2) feet.Add(new Foot(left + (x + 0.5f) * Cell, near + (y + 0.5f) * Cell, low));
            }
        return new WallPlan(w, h, left, near, depth, feet.ToArray(), false);
    }

    /// <summary>Grows (or, for false, shrinks) the set cells by <see cref="Closing"/> cells in a square.</summary>
    private static bool[] Grow(bool[] set, int w, int h, bool grow)
    {
        // Rows, then columns: a square is both.
        var rows = new bool[set.Length];
        for (int y = 0; y < h; y++)
        {
            int last = -1 - Closing - 1;
            for (int x = 0; x < w; x++) { if (set[y * w + x] == grow) last = x; rows[y * w + x] = x - last <= Closing; }
            last = w + Closing + 1;
            for (int x = w - 1; x >= 0; x--) { if (set[y * w + x] == grow) last = x; rows[y * w + x] |= last - x <= Closing; }
        }
        var result = new bool[set.Length];
        for (int x = 0; x < w; x++)
        {
            int last = -1 - Closing - 1;
            for (int y = 0; y < h; y++) { if (rows[y * w + x]) last = y; result[y * w + x] = y - last <= Closing; }
            last = h + Closing + 1;
            for (int y = h - 1; y >= 0; y--) { if (rows[y * w + x]) last = y; result[y * w + x] |= last - y <= Closing; }
        }
        if (!grow) for (int k = 0; k < result.Length; k++) result[k] = !result[k];
        return result;
    }
}
