using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;
using Vortice.Direct3D11;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>
/// The grass and other plants on the ground, as many as the game strews. Only those around the camera are worked out, patch by
/// patch, and thrown away again when it moves on.
/// </summary>
public sealed class PlantSet : IDisposable
{
    private readonly GpuDevice gpu;
    private readonly ModelLibrary library = new();
    private readonly Dictionary<(int, int), List<StandingPlant>> patches = [];
    private readonly List<ModelDraw> draws = [];
    private PlantGrowth? growth;
    private int[] modelOf = []; // by kind of plant
    private ObjectInstance[] instances = [];
    private (Vector3 At, float Radius, int Model)[] standing = [];
    private List<(Vector3 Min, Vector3 Max, int Start, int End)> parts = []; // the patches among the instances
    private int count, capacity, idCapacity;
    private (int X, int Z, float Reach, int Loaded) made;
    private bool stale = true;
    private int[] keyCount = [], visibleKey = [], visiblePlant = [];
    private ID3D11Buffer? instanceBuffer;

    public PlantSet(GpuDevice gpu, IModelAssets? assets, int textureSize)
    {
        this.gpu = gpu;
        Models = new ModelCache(gpu, library, assets, textureSize, threads: 1);
    }

    public ModelCache Models { get; }
    internal ID3D11ShaderResourceView? InstanceView { get; private set; }
    internal ID3D11Buffer? IdBuffer { get; private set; }
    internal IReadOnlyList<ModelDraw> Draws => draws;

    /// <summary>Plants worked out around the camera, in view or not.</summary>
    public int Count => count;

    /// <summary>What grows on the terrain now; null for nothing.</summary>
    public void Set(PlantGrowth? now)
    {
        growth = now;
        modelOf = now is null ? [] : [.. now.Kinds.Select(k => library.GetOrAdd(k.Model))];
        Forget();
    }

    /// <summary>The ground or what is painted on it changed: the plants have to be worked out anew.</summary>
    public void Forget()
    {
        patches.Clear();
        stale = true;
    }

    /// <summary>The same for a part of the terrain.</summary>
    public void Forget(float west, float south, float east, float north)
    {
        if (growth is not { } g) return;
        foreach (var k in patches.Keys.Where(k => (k.Item1 + 1) * g.PatchSize >= west && k.Item1 * g.PatchSize <= east && (k.Item2 + 1) * g.PatchSize >= south && k.Item2 * g.PatchSize <= north).ToList())
        {
            patches.Remove(k);
            stale = true;
        }
    }

    /// <summary>Chooses what to draw from this camera, and fills the buffers.</summary>
    internal void Prepare(Vector3 camera, in Frustum frustum, float pixelsPerMeter, float reach, float detail)
    {
        draws.Clear();
        if (growth is not { Kinds.Count: > 0 } g || !Models.CanLoad) { count = 0; return; }
        reach = MathF.Min(reach, g.Distance);
        foreach (int m in modelOf) Models.Want(m, 1);
        Models.Signal();
        var here = ((int)MathF.Floor(camera.X / g.PatchSize), (int)MathF.Floor(camera.Z / g.PatchSize), reach, Models.Loaded);
        if (stale || here != made) Make(g, here);
        if (count == 0) return;

        int keys = library.Count * ModelCache.MaxLods, visible = 0;
        if (keyCount.Length < keys) keyCount = new int[keys];
        else Array.Clear(keyCount, 0, keys);
        if (visibleKey.Length < count) (visibleKey, visiblePlant) = (new int[instances.Length], new int[instances.Length]);
        foreach (var (min, max, from, to) in parts)
        {
            if (Vector3.DistanceSquared(Vector3.Clamp(camera, min, max), camera) > reach * reach || !frustum.Intersects(min, max)) continue;
            for (int i = from; i < to; i++)
            {
                var (at, radius, model) = standing[i];
                float d = Vector3.Distance(at, camera);
                if (d > reach || !frustum.IntersectsSphere(at, radius * 2)) continue;
                float px = radius * pixelsPerMeter / MathF.Max(d, radius);
                int lods = Models.Get(model)!.Lods.Length, lod = px >= detail ? 0 : Math.Min(lods - 1, (int)MathF.Log2(detail / px) + 1);
                int key = model * ModelCache.MaxLods + lod;
                keyCount[key]++;
                visibleKey[visible] = key;
                visiblePlant[visible++] = i;
            }
        }
        if (visible == 0) return;
        if (IdBuffer is null || idCapacity < visible)
        {
            IdBuffer?.Dispose();
            idCapacity = Math.Max(4096, visible + visible / 2);
            IdBuffer = gpu.Device.CreateBuffer((uint)(idCapacity * 4), BindFlags.VertexBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);
        }
        int start = 0;
        for (int key = 0; key < keys; key++)
        {
            if (keyCount[key] is not (> 0 and var n)) continue;
            draws.Add(new ModelDraw(key / ModelCache.MaxLods, key % ModelCache.MaxLods, start, n));
            keyCount[key] = start;
            start += n;
        }
        var mapped = gpu.Context.Map(IdBuffer, MapMode.WriteDiscard);
        unsafe
        {
            var ids = new Span<int>((void*)mapped.DataPointer, idCapacity);
            for (int v = 0; v < visible; v++) ids[keyCount[visibleKey[v]]++] = visiblePlant[v];
        }
        gpu.Context.Unmap(IdBuffer);
    }

    /// <summary>Puts the plants of the patches around the camera on the graphics card.</summary>
    private void Make(PlantGrowth g, (int X, int Z, float Reach, int Loaded) here)
    {
        (made, stale, count) = (here, false, 0);
        parts.Clear();
        int around = (int)MathF.Ceiling(here.Reach / g.PatchSize);
        foreach (var far in patches.Keys.Where(k => Math.Abs(k.Item1 - here.X) > around + 1 || Math.Abs(k.Item2 - here.Z) > around + 1).ToList()) patches.Remove(far);
        for (int z = here.Z - around; z <= here.Z + around; z++)
            for (int x = here.X - around; x <= here.X + around; x++)
            {
                // From anywhere in its patch, the camera sees nothing of the corners.
                int dx = Math.Max(0, Math.Abs(x - here.X) - 1), dz = Math.Max(0, Math.Abs(z - here.Z) - 1);
                if ((dx * dx + dz * dz) * g.PatchSize * g.PatchSize > here.Reach * here.Reach) continue;
                if (!patches.TryGetValue((x, z), out var plants)) g.Grow(x, z, patches[(x, z)] = plants = []);
                int from = count;
                if (instances.Length < count + plants.Count)
                {
                    int more = Math.Max(8192, (count + plants.Count) * 3 / 2);
                    Array.Resize(ref instances, more);
                    Array.Resize(ref standing, more);
                }
                var (min, max) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
                foreach (var p in plants)
                {
                    int m = modelOf[p.Kind];
                    if (Models.Get(m) is not { } model) continue;
                    var (sin, cos) = MathF.SinCos(p.Turn);
                    float s = p.Scale, up = p.At.Y + model.Center.Y * s;
                    // Upright, but following the slope: each metre to the side it stands higher or lower with the ground.
                    ref var o = ref instances[count];
                    o.Row0 = new(cos * s, (cos * p.Slope.X + sin * p.Slope.Y) * s, sin * s, p.At.X);
                    o.Row1 = new(0, s, 0, up);
                    o.Row2 = new(-sin * s, (cos * p.Slope.Y - sin * p.Slope.X) * s, cos * s, p.At.Z);
                    o.Color = new(Vector3.Normalize(new(-p.Slope.X, 1, -p.Slope.Y)), here.Reach);
                    o.BoundsMin = new(p.At, 0);
                    o.BoundsMax = new(p.Surface, 0, 0, 0);
                    float radius = model.Radius * s;
                    standing[count++] = (p.At, radius, m);
                    min = Vector3.Min(min, p.At - new Vector3(radius * 2));
                    max = Vector3.Max(max, p.At + new Vector3(radius * 2));
                }
                if (count > from) parts.Add((min, max, from, count));
            }
        if (count == 0) return;
        if (instanceBuffer is null || capacity < count)
        {
            InstanceView?.Dispose();
            instanceBuffer?.Dispose();
            capacity = instances.Length;
            instanceBuffer = gpu.Device.CreateBuffer(new BufferDescription((uint)(capacity * ObjectInstance.Size), BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, ObjectInstance.Size));
            InstanceView = gpu.Device.CreateShaderResourceView(instanceBuffer, new ShaderResourceViewDescription
            {
                Format = Vortice.DXGI.Format.Unknown, ViewDimension = Vortice.Direct3D.ShaderResourceViewDimension.Buffer,
                Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)capacity },
            });
        }
        gpu.Context.UpdateSubresource(new ReadOnlySpan<ObjectInstance>(instances, 0, count), instanceBuffer, 0, 0, 0, new Vortice.Mathematics.Box(0, 0, 0, count * ObjectInstance.Size, 1, 1));
    }

    public void Dispose()
    {
        Models.Dispose();
        IdBuffer?.Dispose();
        InstanceView?.Dispose();
        instanceBuffer?.Dispose();
    }
}
