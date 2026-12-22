using System.Numerics;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>Geometry built in code: the terrain patch and the stand-in shapes for objects.</summary>
internal static class Meshes
{
    public const int PatchSize = TerrainScene.ChunkCells + 1; // vertices per side
    public static readonly int[] LodStrides = { 1, 2, 4, 8, 16 };

    /// <summary>
    /// The terrain patch: (x, skirt, z) per vertex. The first PatchSize² vertices are the surface;
    /// the same grid again with skirt = 1 hangs below it to hide cracks between detail levels.
    /// </summary>
    public static float[] PatchVertices()
    {
        int n = PatchSize * PatchSize;
        var v = new float[n * 2 * 3];
        for (int layer = 0; layer < 2; layer++)
            for (int z = 0; z < PatchSize; z++)
                for (int x = 0; x < PatchSize; x++)
                {
                    int k = (layer * n + z * PatchSize + x) * 3;
                    v[k] = x;
                    v[k + 1] = layer;
                    v[k + 2] = z;
                }
        return v;
    }

    /// <summary>Indices of each detail level, one after the other; returns (start, count) per level.</summary>
    public static ushort[] PatchIndices(out (int Start, int Count)[] ranges)
    {
        var all = new List<ushort>();
        ranges = new (int, int)[LodStrides.Length];
        int n = PatchSize * PatchSize, last = PatchSize - 1;
        for (int l = 0; l < LodStrides.Length; l++)
        {
            int s = LodStrides[l], start = all.Count;
            for (int z = 0; z < last; z += s)
                for (int x = 0; x < last; x += s)
                {
                    ushort a = V(x, z), b = V(x + s, z), c = V(x, z + s), d = V(x + s, z + s);
                    all.AddRange(new[] { a, c, b, b, c, d });
                }
            // Skirts along the four edges.
            for (int t = 0; t < last; t += s)
            {
                Skirt(V(t, 0), V(t + s, 0));
                Skirt(V(t, last), V(t + s, last));
                Skirt(V(0, t), V(0, t + s));
                Skirt(V(last, t), V(last, t + s));
            }
            ranges[l] = (start, all.Count - start);
        }
        return all.ToArray();

        ushort V(int x, int z) => (ushort)(z * PatchSize + x);
        void Skirt(ushort p, ushort q) => all.AddRange(new[] { p, q, (ushort)(p + n), q, (ushort)(q + n), (ushort)(p + n) });
    }

    /// <summary>A unit box (0..1 on each axis) with flat normals: position, normal.</summary>
    public static (float[] Vertices, ushort[] Indices) Box()
    {
        var b = new MeshBuilder();
        Vector3 P(float x, float y, float z) => new(x, y, z);
        b.Quad(P(0, 0, 0), P(0, 1, 0), P(1, 1, 0), P(1, 0, 0)); // south
        b.Quad(P(1, 0, 1), P(1, 1, 1), P(0, 1, 1), P(0, 0, 1)); // north
        b.Quad(P(0, 0, 1), P(0, 1, 1), P(0, 1, 0), P(0, 0, 0)); // west
        b.Quad(P(1, 0, 0), P(1, 1, 0), P(1, 1, 1), P(1, 0, 1)); // east
        b.Quad(P(0, 1, 0), P(0, 1, 1), P(1, 1, 1), P(1, 1, 0)); // top
        b.Quad(P(0, 0, 1), P(0, 0, 0), P(1, 0, 0), P(1, 0, 1)); // bottom
        return b.Build();
    }

    /// <summary>
    /// A plant stand-in inside the unit box: a thin trunk and an eight-sided crown that is widest
    /// a third of the way up, so forests read as trees and not as blocks.
    /// </summary>
    public static (float[] Vertices, ushort[] Indices) Plant()
    {
        var b = new MeshBuilder();
        const int sides = 8;
        const float trunkTop = 0.22f, belly = 0.45f, trunk = 0.05f;
        var c = new Vector2(0.5f, 0.5f);

        // Trunk: a square post.
        Vector3 T(float x, float y, float z) => new(c.X + x, y, c.Y + z);
        b.Quad(T(-trunk, 0, -trunk), T(-trunk, trunkTop, -trunk), T(trunk, trunkTop, -trunk), T(trunk, 0, -trunk));
        b.Quad(T(trunk, 0, trunk), T(trunk, trunkTop, trunk), T(-trunk, trunkTop, trunk), T(-trunk, 0, trunk));
        b.Quad(T(-trunk, 0, trunk), T(-trunk, trunkTop, trunk), T(-trunk, trunkTop, -trunk), T(-trunk, 0, -trunk));
        b.Quad(T(trunk, 0, -trunk), T(trunk, trunkTop, -trunk), T(trunk, trunkTop, trunk), T(trunk, 0, trunk));

        // Crown: from a small ring at the trunk top out to the belly ring, then in to the tip.
        var low = new Vector3[sides];
        var mid = new Vector3[sides];
        for (int k = 0; k < sides; k++)
        {
            float a = k * MathF.Tau / sides;
            float cx = MathF.Cos(a) * 0.5f, cz = MathF.Sin(a) * 0.5f;
            low[k] = new Vector3(c.X + cx * 0.35f, trunkTop, c.Y + cz * 0.35f);
            mid[k] = new Vector3(c.X + cx, belly, c.Y + cz);
        }
        var tip = new Vector3(0.5f, 1f, 0.5f);
        var bottom = new Vector3(0.5f, trunkTop, 0.5f);
        for (int k = 0; k < sides; k++)
        {
            int n = (k + 1) % sides;
            b.Quad(low[k], mid[k], mid[n], low[n]);
            b.Tri(mid[k], tip, mid[n]);
            b.Tri(low[n], bottom, low[k]);
        }
        return b.Build();
    }

    /// <summary>Collects triangles with one flat normal each.</summary>
    private sealed class MeshBuilder
    {
        private readonly List<float> vertices = new();
        private readonly List<ushort> indices = new();

        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Tri(a, b, c);
            Tri(a, c, d);
        }

        public void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            // Outward normal for clockwise order seen from outside (Direct3D's default front face).
            var n = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            foreach (var p in new[] { a, b, c })
            {
                indices.Add((ushort)(vertices.Count / 6));
                vertices.AddRange(new[] { p.X, p.Y, p.Z, n.X, n.Y, n.Z });
            }
        }

        public (float[], ushort[]) Build() => (vertices.ToArray(), indices.ToArray());
    }
}
