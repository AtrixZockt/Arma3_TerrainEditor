using System.Numerics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DiGii.TerrainStudio.Rendering;

public enum GizmoMode { None, Move, Rotate, Scale }

/// <summary>The parts of a gizmo the mouse can take hold of.</summary>
public enum GizmoHandle
{
    None,
    /// <summary>Along X (east).</summary>
    AxisX,
    /// <summary>Up and down.</summary>
    AxisY,
    /// <summary>Along Z (north).</summary>
    AxisZ,
    /// <summary>Over the ground plane, in both directions.</summary>
    Plane,
    /// <summary>The middle: moves over the terrain under the mouse.</summary>
    Centre,
    /// <summary>The ring that turns about the vertical.</summary>
    Ring,
    /// <summary>Scales all axes alike.</summary>
    Uniform,
}

/// <summary>What to draw this frame: a gizmo at a point, with its hovered or dragged handle lit.</summary>
public sealed class GizmoState
{
    public GizmoMode Mode { get; set; }
    public Vector3 Origin { get; set; }
    public GizmoHandle Hot { get; set; }

    /// <summary>
    /// World length of the axes: the gizmo stays about the same size on screen. <paramref name="viewHeight"/>
    /// in pixels; the axes cover about 110 px of a 900 px view.
    /// </summary>
    public static float SizeFor(Camera camera, Vector3 origin, float viewHeight)
    {
        float pixels = 110f * MathF.Min(1.4f, MathF.Max(0.7f, viewHeight / 900f));
        return camera.MetersPerPixel(origin, viewHeight) * pixels;
    }
}

/// <summary>
/// Shapes of the gizmo in units of its size, and which handle a pointer is over. Shared by drawing and the
/// hit test, so what is seen is what can be grabbed.
/// </summary>
public static class GizmoShape
{
    public const float ShaftStart = 0.14f, ShaftEnd = 0.8f, TipEnd = 1.0f;
    public const float PlaneLo = 0.24f, PlaneHi = 0.46f;
    public const float RingRadius = 1.0f;
    public const float CubeAt = 0.92f;

    /// <summary>Pixels from a handle that still count as on it.</summary>
    public const float Reach = 8f;

    public static Vector3 Direction(GizmoHandle axis) => axis switch
    {
        GizmoHandle.AxisX => Vector3.UnitX,
        GizmoHandle.AxisY => Vector3.UnitY,
        GizmoHandle.AxisZ => Vector3.UnitZ,
        _ => Vector3.Zero,
    };

    /// <summary>The handle under a pointer (pixels from the top left of a view of the given size), or None.</summary>
    public static GizmoHandle HitTest(GizmoMode mode, Vector3 origin, Camera camera, float width, float height, Vector2 pointer)
    {
        if (mode == GizmoMode.None) return GizmoHandle.None;
        float size = GizmoState.SizeFor(camera, origin, height);
        Vector2? Screen(Vector3 p) => camera.WorldToScreen(p, width, height);
        var centre = Screen(origin);
        if (centre is null) return GizmoHandle.None;

        switch (mode)
        {
            case GizmoMode.Move:
            {
                if (Vector2.Distance(centre.Value, pointer) <= Reach + 2) return GizmoHandle.Centre;
                var corners = new[] { (PlaneLo, PlaneLo), (PlaneHi, PlaneLo), (PlaneHi, PlaneHi), (PlaneLo, PlaneHi) }
                    .Select(c => Screen(origin + new Vector3(c.Item1, 0, c.Item2) * size)).ToArray();
                if (corners.All(c => c is not null) && InsideQuad(pointer, corners.Select(c => c!.Value).ToArray())) return GizmoHandle.Plane;
                var best = GizmoHandle.None;
                float bestDistance = Reach;
                foreach (var axis in new[] { GizmoHandle.AxisX, GizmoHandle.AxisY, GizmoHandle.AxisZ })
                {
                    if (camera.IsMap && axis == GizmoHandle.AxisY) continue; // points at the eye
                    var a = Screen(origin + Direction(axis) * (ShaftStart * size));
                    var b = Screen(origin + Direction(axis) * (TipEnd * size));
                    if (a is null || b is null) continue;
                    float d = SegmentDistance(pointer, a.Value, b.Value);
                    if (d < bestDistance) { bestDistance = d; best = axis; }
                }
                return best;
            }
            case GizmoMode.Rotate:
            {
                Vector2? previous = null;
                for (int i = 0; i <= 96; i++)
                {
                    float a = i / 96f * MathF.Tau;
                    var p = Screen(origin + new Vector3(MathF.Sin(a), 0, MathF.Cos(a)) * (RingRadius * size));
                    if (p is not null && previous is not null && SegmentDistance(pointer, previous.Value, p.Value) <= Reach) return GizmoHandle.Ring;
                    previous = p;
                }
                return GizmoHandle.None;
            }
            case GizmoMode.Scale:
            {
                if (Vector2.Distance(centre.Value, pointer) <= Reach + 4) return GizmoHandle.Uniform;
                var up = ScaleArm(camera);
                var a = Screen(origin + up * (ShaftStart * size));
                var b = Screen(origin + up * ((CubeAt + 0.07f) * size));
                return a is not null && b is not null && SegmentDistance(pointer, a.Value, b.Value) <= Reach ? GizmoHandle.Uniform : GizmoHandle.None;
            }
        }
        return GizmoHandle.None;
    }

    /// <summary>The way the handle that scales points: up, or on a map, where that cannot be seen, north.</summary>
    public static Vector3 ScaleArm(Camera camera) => camera.IsMap ? Vector3.UnitZ : Vector3.UnitY;

    public static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float len = ab.LengthSquared();
        float t = len < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, ab) / len, 0, 1);
        return Vector2.Distance(p, a + ab * t);
    }

    private static bool InsideQuad(Vector2 p, Vector2[] q)
    {
        // Inside if on the same side of all four edges (either winding).
        int sign = 0;
        for (int i = 0; i < 4; i++)
        {
            var a = q[i];
            var b = q[(i + 1) % 4];
            float cross = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
            int s = Math.Sign(cross);
            if (s == 0) continue;
            if (sign == 0) sign = s;
            else if (s != sign) return false;
        }
        return true;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct HandleConstants
{
    public Matrix4x4 World;
    public Vector4 Color;
}

/// <summary>Draws a <see cref="GizmoState"/> on top of the scene.</summary>
internal sealed class GizmoRenderer : IDisposable
{
    private static readonly Vector4 Red = new(0.898f, 0.325f, 0.294f, 1), Green = new(0.498f, 0.761f, 0.259f, 1),
        Blue = new(0.294f, 0.553f, 0.941f, 1), Hot = new(1f, 0.83f, 0.30f, 1), White = new(0.92f, 0.93f, 0.95f, 1);

    private readonly GpuDevice gpu;
    private readonly ShaderProgram program;
    private readonly ID3D11Buffer constants;
    private readonly ID3D11DepthStencilState noDepth;
    private readonly ID3D11BlendState blend;
    private readonly Mesh arrow, square, cube, ring, shaft;

    private sealed record Mesh(ID3D11Buffer Vertices, ID3D11Buffer Indices, int Count) : IDisposable
    {
        public void Dispose() { Vertices.Dispose(); Indices.Dispose(); }
    }

    public GizmoRenderer(GpuDevice gpu)
    {
        this.gpu = gpu;
        var d = gpu.Device;
        program = ShaderProgram.Create(d, "Gizmo.hlsl", new[]
        {
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0, InputClassification.PerVertexData, 0),
        });
        constants = d.CreateBuffer((uint)Marshal.SizeOf<HandleConstants>(), BindFlags.ConstantBuffer);
        noDepth = d.CreateDepthStencilState(DepthStencilDescription.None);
        blend = d.CreateBlendState(BlendDescription.NonPremultiplied);

        arrow = Upload(Arrow());
        shaft = Upload(Cylinder(0.022f, GizmoShape.ShaftStart, GizmoShape.CubeAt, 12));
        square = Upload(Square());
        cube = Upload(Box(0.07f));
        ring = Upload(Torus(GizmoShape.RingRadius, 0.02f, 128, 8));
    }

    public void Draw(GizmoState gizmo, Camera camera, float viewHeight)
    {
        if (gizmo.Mode == GizmoMode.None) return;
        var ctx = gpu.Context;
        program.Bind(ctx);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        ctx.OMSetDepthStencilState(noDepth);
        ctx.OMSetBlendState(blend);
        ctx.VSSetConstantBuffer(2, constants);
        ctx.PSSetConstantBuffer(2, constants);
        float size = GizmoState.SizeFor(camera, gizmo.Origin, viewHeight);
        var place = Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(gizmo.Origin);
        Vector4 C(GizmoHandle h, Vector4 c) => gizmo.Hot == h ? Hot : c;

        // Unit meshes point along +Y; turned onto X (east) and Z (north).
        var toX = Matrix4x4.CreateRotationZ(-MathF.PI / 2);
        var toZ = Matrix4x4.CreateRotationX(MathF.PI / 2);
        switch (gizmo.Mode)
        {
            case GizmoMode.Move:
                DrawMesh(square, place, C(GizmoHandle.Plane, Blue with { W = 0.45f }));
                DrawMesh(arrow, toX * place, C(GizmoHandle.AxisX, Red));
                if (!camera.IsMap) DrawMesh(arrow, place, C(GizmoHandle.AxisY, Blue));
                DrawMesh(arrow, toZ * place, C(GizmoHandle.AxisZ, Green));
                DrawMesh(cube, place, C(GizmoHandle.Centre, White));
                break;
            case GizmoMode.Rotate:
                DrawMesh(ring, place, C(GizmoHandle.Ring, Blue));
                DrawMesh(cube, Matrix4x4.CreateScale(0.6f) * place, White);
                break;
            case GizmoMode.Scale:
                var arm = camera.IsMap ? toZ * place : place;
                DrawMesh(shaft, arm, C(GizmoHandle.Uniform, White));
                DrawMesh(cube, Matrix4x4.CreateTranslation(0, GizmoShape.CubeAt, 0) * arm, C(GizmoHandle.Uniform, White));
                DrawMesh(cube, Matrix4x4.CreateScale(1.4f) * place, C(GizmoHandle.Uniform, White));
                break;
        }
    }

    private void DrawMesh(Mesh mesh, Matrix4x4 world, Vector4 color)
    {
        var ctx = gpu.Context;
        var c = new HandleConstants { World = world, Color = color };
        ctx.UpdateSubresource(in c, constants);
        ctx.IASetVertexBuffers(0, new[] { mesh.Vertices }, new uint[] { 24 }, new uint[] { 0 });
        ctx.IASetIndexBuffer(mesh.Indices, Format.R32_UInt, 0);
        ctx.DrawIndexed((uint)mesh.Count, 0, 0);
    }

    private Mesh Upload((List<Vector3> P, List<Vector3> N, List<uint> I) m)
    {
        var data = new float[m.P.Count * 6];
        for (int i = 0; i < m.P.Count; i++)
        {
            data[i * 6] = m.P[i].X; data[i * 6 + 1] = m.P[i].Y; data[i * 6 + 2] = m.P[i].Z;
            data[i * 6 + 3] = m.N[i].X; data[i * 6 + 4] = m.N[i].Y; data[i * 6 + 5] = m.N[i].Z;
        }
        return new Mesh(gpu.Device.CreateBuffer(data, BindFlags.VertexBuffer, ResourceUsage.Immutable),
            gpu.Device.CreateBuffer(m.I.ToArray(), BindFlags.IndexBuffer, ResourceUsage.Immutable), m.I.Count);
    }

    // --- Shapes, in units of the gizmo size, along +Y. ---

    private static (List<Vector3>, List<Vector3>, List<uint>) Arrow()
    {
        var m = Cylinder(0.022f, GizmoShape.ShaftStart, GizmoShape.ShaftEnd, 12);
        Append(m, Cone(0.075f, GizmoShape.ShaftEnd, GizmoShape.TipEnd, 16));
        return m;
    }

    private static (List<Vector3>, List<Vector3>, List<uint>) Cylinder(float r, float y0, float y1, int n)
    {
        var (p, nn, idx) = (new List<Vector3>(), new List<Vector3>(), new List<uint>());
        for (int i = 0; i <= n; i++)
        {
            float a = i / (float)n * MathF.Tau;
            var dir = new Vector3(MathF.Cos(a), 0, MathF.Sin(a));
            p.Add(dir * r + new Vector3(0, y0, 0)); nn.Add(dir);
            p.Add(dir * r + new Vector3(0, y1, 0)); nn.Add(dir);
        }
        for (uint i = 0; i < n; i++)
        {
            uint b = i * 2;
            idx.AddRange(new[] { b, b + 1, b + 2, b + 1, b + 3, b + 2 });
        }
        return (p, nn, idx);
    }

    private static (List<Vector3>, List<Vector3>, List<uint>) Cone(float r, float y0, float y1, int n)
    {
        var (p, nn, idx) = (new List<Vector3>(), new List<Vector3>(), new List<uint>());
        for (int i = 0; i < n; i++)
        {
            float a0 = i / (float)n * MathF.Tau, a1 = (i + 1) / (float)n * MathF.Tau;
            var d0 = new Vector3(MathF.Cos(a0), 0, MathF.Sin(a0));
            var d1 = new Vector3(MathF.Cos(a1), 0, MathF.Sin(a1));
            uint b = (uint)p.Count;
            var side = Vector3.Normalize((d0 + d1) * (y1 - y0) + Vector3.UnitY * r);
            p.Add(d0 * r + new Vector3(0, y0, 0)); nn.Add(side);
            p.Add(d1 * r + new Vector3(0, y0, 0)); nn.Add(side);
            p.Add(new Vector3(0, y1, 0)); nn.Add(side);
            p.Add(new Vector3(0, y0, 0)); nn.Add(-Vector3.UnitY);
            idx.AddRange(new[] { b, b + 2, b + 1, b, b + 1, b + 3 });
        }
        return (p, nn, idx);
    }

    private static (List<Vector3>, List<Vector3>, List<uint>) Square()
    {
        float lo = GizmoShape.PlaneLo, hi = GizmoShape.PlaneHi;
        var p = new List<Vector3> { new(lo, 0, lo), new(hi, 0, lo), new(hi, 0, hi), new(lo, 0, hi) };
        var n = Enumerable.Repeat(Vector3.UnitY, 4).ToList();
        return (p, n, new List<uint> { 0, 1, 2, 0, 2, 3 });
    }

    private static (List<Vector3>, List<Vector3>, List<uint>) Box(float h)
    {
        var (p, nn, idx) = (new List<Vector3>(), new List<Vector3>(), new List<uint>());
        foreach (var n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
        {
            var u = MathF.Abs(n.Y) > 0.5f ? Vector3.UnitX : Vector3.UnitY;
            var v = Vector3.Cross(n, u);
            uint b = (uint)p.Count;
            foreach (var (a, c) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
            {
                p.Add((n + u * a + v * c) * h);
                nn.Add(n);
            }
            idx.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
        }
        return (p, nn, idx);
    }

    private static (List<Vector3>, List<Vector3>, List<uint>) Torus(float radius, float tube, int around, int sides)
    {
        var (p, nn, idx) = (new List<Vector3>(), new List<Vector3>(), new List<uint>());
        for (int i = 0; i <= around; i++)
        {
            float a = i / (float)around * MathF.Tau;
            var outward = new Vector3(MathF.Sin(a), 0, MathF.Cos(a));
            for (int j = 0; j <= sides; j++)
            {
                float b = j / (float)sides * MathF.Tau;
                var n = outward * MathF.Cos(b) + Vector3.UnitY * MathF.Sin(b);
                p.Add(outward * radius + n * tube);
                nn.Add(n);
            }
        }
        uint row = (uint)sides + 1;
        for (uint i = 0; i < around; i++)
            for (uint j = 0; j < sides; j++)
            {
                uint a = i * row + j, b = (i + 1) * row + j;
                idx.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
            }
        return (p, nn, idx);
    }

    private static void Append((List<Vector3> P, List<Vector3> N, List<uint> I) to, (List<Vector3> P, List<Vector3> N, List<uint> I) from)
    {
        uint b = (uint)to.P.Count;
        to.P.AddRange(from.P);
        to.N.AddRange(from.N);
        to.I.AddRange(from.I.Select(i => i + b));
    }

    public void Dispose()
    {
        ring.Dispose();
        cube.Dispose();
        square.Dispose();
        shaft.Dispose();
        arrow.Dispose();
        blend.Dispose();
        noDepth.Dispose();
        constants.Dispose();
        program.Dispose();
    }
}
