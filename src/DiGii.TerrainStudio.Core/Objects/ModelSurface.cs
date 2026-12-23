using System.Numerics;

namespace DiGii.TerrainStudio.Objects;

/// <summary>
/// The faces of a model as things can stand on them and rays meet them, in the model's axes. See-through textures are left
/// out: nothing stands on leaves, glass or wire. Faces hang in a tree of boxes, so a ray looks at few of them.
/// </summary>
public sealed class ModelSurface
{
    private const int LeafFaces = 6;

    private readonly Vector3[] corners; // three for each face
    private readonly List<Node> nodes = new();

    /// <param name="Count">Faces of a leaf from <paramref name="First"/> on; 0 for a branch, whose halves are the next node and node <paramref name="First"/>.</param>
    private readonly record struct Node(Vector3 Min, Vector3 Max, int First, int Count);

    public ModelSurface(ModelMesh mesh)
    {
        corners = [];
        if (mesh.Lods.Count == 0) return;
        var lod = mesh.Lods[0];
        Min = new Vector3(float.MaxValue);
        Max = new Vector3(float.MinValue);
        foreach (var v in lod.Vertices) { Min = Vector3.Min(Min, v.Position); Max = Vector3.Max(Max, v.Position); }
        if (lod.Vertices.Length == 0) Min = Max = Vector3.Zero;

        corners = lod.Sections.Where(s => !s.HasAlpha).SelectMany(s => lod.Indices.AsSpan(s.FirstIndex, s.IndexCount).ToArray()).Select(i => lod.Vertices[i].Position).ToArray();
        if (corners.Length > 0) Build(0, corners.Length / 3);
        Middle = MiddleOf(lod);
    }

    public int Faces => corners.Length / 3;

    /// <summary>The box of everything drawn, see-through parts too.</summary>
    public Vector3 Min { get; }
    public Vector3 Max { get; }

    /// <summary>
    /// The middle of the model across (X and Z), going by the area of its faces: of a fence with barbed wire leaning to
    /// one side it is the fence, not the middle of the box.
    /// </summary>
    public Vector2 Middle { get; }

    /// <summary>
    /// Where a ray meets the model first: how many times <paramref name="direction"/> from its origin, up to <paramref name="most"/>;
    /// null when it does not. With <paramref name="facing"/> only faces count that lie across the ray (1: exactly, 0.5: up to 60 degrees off).
    /// </summary>
    public float? Cast(Vector3 origin, Vector3 direction, float most, out Vector3 normal, float facing = 0)
    {
        normal = default;
        if (nodes.Count == 0) return null;
        var inverse = new Vector3(1 / direction.X, 1 / direction.Y, 1 / direction.Z);
        float best = most, length = direction.Length();
        bool found = false;
        Span<int> open = stackalloc int[64];
        int n = 0;
        open[n++] = 0;
        while (n > 0)
        {
            int at = open[--n];
            var node = nodes[at];
            var a = (node.Min - origin) * inverse;
            var b = (node.Max - origin) * inverse;
            // NaN comes from a ray in the plane of a box's side; MinNumber and MaxNumber pass over it.
            float enter = float.MaxNumber(float.MaxNumber(float.MinNumber(a.X, b.X), float.MinNumber(a.Y, b.Y)), float.MaxNumber(float.MinNumber(a.Z, b.Z), 0));
            float leave = float.MinNumber(float.MinNumber(float.MaxNumber(a.X, b.X), float.MaxNumber(a.Y, b.Y)), float.MinNumber(float.MaxNumber(a.Z, b.Z), best));
            if (enter > leave) continue;
            if (node.Count == 0)
            {
                open[n++] = node.First;
                open[n++] = at + 1;
                continue;
            }
            for (int f = node.First; f < node.First + node.Count; f++)
            {
                Vector3 p = corners[f * 3], e1 = corners[f * 3 + 1] - p, e2 = corners[f * 3 + 2] - p;
                var h = Vector3.Cross(direction, e2);
                float det = Vector3.Dot(e1, h);
                if (MathF.Abs(det) < 1e-12f) continue;
                var s = origin - p;
                float u = Vector3.Dot(s, h) / det;
                if (u is < -1e-5f or > 1.00001f) continue;
                var q = Vector3.Cross(s, e1);
                float v = Vector3.Dot(direction, q) / det;
                if (v < -1e-5f || u + v > 1.00001f) continue;
                float t = Vector3.Dot(e2, q) / det;
                if (t < 0 || t > best) continue;
                var across = Vector3.Normalize(Vector3.Cross(e1, e2));
                if (facing > 0 && MathF.Abs(Vector3.Dot(across, direction)) < facing * length) continue;
                best = t;
                normal = Vector3.Dot(across, direction) > 0 ? -across : across;
                found = true;
            }
        }
        return found ? best : null;
    }

    private void Build(int first, int count)
    {
        Vector3 lo = new(float.MaxValue), hi = new(float.MinValue), cLo = lo, cHi = hi;
        for (int f = first; f < first + count; f++)
        {
            var c = Vector3.Zero;
            for (int k = 0; k < 3; k++) { var p = corners[f * 3 + k]; lo = Vector3.Min(lo, p); hi = Vector3.Max(hi, p); c += p; }
            cLo = Vector3.Min(cLo, c); cHi = Vector3.Max(cHi, c);
        }
        int at = nodes.Count;
        var spread = cHi - cLo;
        if (count <= LeafFaces || spread == Vector3.Zero)
        {
            nodes.Add(new Node(lo, hi, first, count));
            return;
        }
        // Halved by the middle face along the longest side, so the tree stays shallow whatever the model looks like.
        int axis = spread.X >= spread.Y && spread.X >= spread.Z ? 0 : spread.Y >= spread.Z ? 1 : 2;
        var order = new (float Key, int Face)[count];
        for (int i = 0; i < count; i++) { int f = (first + i) * 3; order[i] = (corners[f][axis] + corners[f + 1][axis] + corners[f + 2][axis], first + i); }
        Array.Sort(order, static (x, y) => x.Key.CompareTo(y.Key));
        var sorted = new Vector3[count * 3];
        for (int i = 0; i < count; i++) Array.Copy(corners, order[i].Face * 3, sorted, i * 3, 3);
        Array.Copy(sorted, 0, corners, first * 3, sorted.Length);
        nodes.Add(default);
        int half = count / 2;
        Build(first, half);
        nodes[at] = new Node(lo, hi, nodes.Count, 0);
        Build(first + half, count - half);
    }

    private static Vector2 MiddleOf(MeshLod lod)
    {
        var faces = new (float X, float Z, float Area)[lod.Triangles];
        float all = 0;
        for (int i = 0; i < faces.Length; i++)
        {
            Vector3 a = lod.Vertices[lod.Indices[i * 3]].Position, b = lod.Vertices[lod.Indices[i * 3 + 1]].Position, c = lod.Vertices[lod.Indices[i * 3 + 2]].Position;
            float area = Vector3.Cross(b - a, c - a).Length();
            faces[i] = ((a.X + b.X + c.X) / 3, (a.Z + b.Z + c.Z) / 3, area);
            all += area;
        }
        return new Vector2(Between(f => f.X), Between(f => f.Z));

        // Half way between where the first and the last seventh of the area ends: thin things that stick out do not count.
        float Between(Func<(float X, float Z, float Area), float> place)
        {
            float sum = 0, low = 0, high = 0;
            bool started = false;
            foreach (var f in faces.OrderBy(place))
            {
                sum += f.Area;
                if (!started && sum >= all * 0.15f) { low = place(f); started = true; }
                high = place(f);
                if (sum >= all * 0.85f) break;
            }
            return (low + high) / 2;
        }
    }
}
