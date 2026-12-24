using System.Numerics;
using System.Runtime.InteropServices;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>The strips of all roads on the graphics card, cut into pieces that can be left out when they are not in view.</summary>
internal sealed class RoadSurfaces : IDisposable
{
    /// <summary>Points across a road: enough to lie on the ground between height samples.</summary>
    private const int Across = 5;

    /// <summary>Metres of road in a piece.</summary>
    private const float Piece = 250;

    internal readonly record struct Part(int Type, bool End, uint Start, uint Count, Vector2 Min, Vector2 Max);

    public RoadNetwork Roads { get; }
    public ID3D11Buffer? Vertices { get; }
    public ID3D11Buffer? Indices { get; }

    /// <summary>In the order they are drawn: the lowest type last, on top.</summary>
    public IReadOnlyList<Part> Parts { get; }

    public RoadSurfaces(GpuDevice gpu, RoadNetwork roads, float cell)
    {
        Roads = roads;
        var vertices = new List<Vector4>();
        var indices = new List<uint>();
        var parts = new List<Part>();
        float step = Math.Clamp(cell / 2, 1, 4);
        foreach (var road in roads.Roads.OrderByDescending(r => r.Type))
        {
            if (road.Points.Length < 2) continue;
            var (at, far) = RoadCurve.Every(road.Points, step);
            float length = far[^1], cap = MathF.Min(road.Width, length / 3);
            var library = roads.Library.GetValueOrDefault(road.Type);
            // A road that just ends runs out into the ground; one that meets another goes on to its middle line.
            bool first = library?.EndTexture is not null && IsFree(roads, road, road.Points[0]), last = library?.EndTexture is not null && IsFree(roads, road, road.Points[^1]);
            float a = first ? cap : 0, b = last ? length - cap : length;
            for (float from = a; from < b - 0.01f; from += Piece) Strip(at, far, from, MathF.Min(b, from + Piece), road, end: false, t => t / road.Width);
            if (first) Strip(at, far, 0, a, road, end: true, t => t / cap);
            if (last) Strip(at, far, b, length, road, end: true, t => (length - t) / cap);
        }
        Parts = parts;
        if (indices.Count == 0) return;
        Vertices = gpu.Device.CreateBuffer(CollectionsMarshal.AsSpan(vertices), BindFlags.VertexBuffer, ResourceUsage.Immutable);
        Indices = gpu.Device.CreateBuffer(CollectionsMarshal.AsSpan(indices), BindFlags.IndexBuffer, ResourceUsage.Immutable);

        void Strip(Vector2[] at, float[] far, float from, float to, RoadLine road, bool end, Func<float, float> along)
        {
            int n = Math.Max(1, (int)MathF.Ceiling((to - from) / step)), begin = vertices.Count, start = indices.Count;
            var (min, max) = (new Vector2(float.MaxValue), new Vector2(float.MinValue));
            for (int k = 0; k <= n; k++)
            {
                float t = from + (to - from) * k / n;
                var p = Point(t);
                var way = Vector2.Normalize(Point(MathF.Min(t + 2, far[^1])) - Point(MathF.Max(t - 2, 0)));
                var side = new Vector2(way.Y, -way.X) * road.Width / 2;
                for (int i = 0; i < Across; i++)
                {
                    float u = i / (Across - 1f);
                    var v = p + side * (2 * u - 1);
                    vertices.Add(new(v, u, along(t)));
                    (min, max) = (Vector2.Min(min, v), Vector2.Max(max, v));
                }
                if (k == 0) continue;
                for (int i = 0; i + 1 < Across; i++)
                {
                    uint o = (uint)(begin + (k - 1) * Across + i);
                    indices.AddRange([o, o + 1, o + Across, o + 1, o + Across + 1, o + Across]);
                }
            }
            parts.Add(new(road.Type, end, (uint)start, (uint)(indices.Count - start), min, max));

            Vector2 Point(float t)
            {
                float f = far[^1] > 0 ? t / far[^1] * (at.Length - 1) : 0;
                int i = Math.Clamp((int)f, 0, at.Length - 2);
                return Vector2.Lerp(at[i], at[i + 1], f - i);
            }
        }
    }

    private static bool IsFree(RoadNetwork roads, RoadLine road, Vector2 end)
    {
        foreach (var (a, b, _) in roads.Near(end.X, end.Y, 0))
        {
            if (RoadNetwork.DistanceSquared(end, a, b) > 4) continue;
            bool own = false;
            for (int i = 1; i < road.Points.Length && !own; i++) own = road.Points[i - 1] == a && road.Points[i] == b;
            if (!own) return false;
        }
        return true;
    }

    public void Dispose()
    {
        Vertices?.Dispose();
        Indices?.Dispose();
    }
}
