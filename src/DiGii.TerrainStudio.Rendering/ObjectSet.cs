using System.Numerics;
using System.Runtime.InteropServices;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;
using Vortice.Direct3D11;
using Vortice.Mathematics;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>Per-object data on the graphics card, as Model.hlsl and Objects.hlsl read it (96 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct ObjectInstance
{
    public Vector4 Row0, Row1, Row2; // axes X, Y, Z of the transform, translation in w
    public Vector4 Color;            // box colour of the category
    public Vector4 BoundsMin;        // model box; w = highlight (0 or 1)
    public Vector4 BoundsMax;        // w = 1 where a map keeps it large enough to be found (what was built)

    public const int Size = 96;
}

/// <summary>Objects of one model and LOD to draw this frame: instances [Start, Start + Count) of the id buffer.</summary>
internal readonly record struct ModelDraw(int Model, int Lod, int Start, int Count);

/// <summary>
/// The objects of a terrain on the graphics card, and the choice each frame of which to draw and how:
/// a grid of cells culls whole areas, then every object is tested on its own (view, distance, size on
/// screen) and drawn with the LOD that fits its size, or as a box while its model is still loading.
/// </summary>
public sealed class ObjectSet : IDisposable
{
    /// <summary>Side of a culling cell in metres.</summary>
    public const float CellSize = 256f;

    /// <summary>Objects added since the grid was built are tested one by one; past this many the grid is rebuilt.</summary>
    private const int MaxLooseObjects = 4096;

    private readonly GpuDevice gpu;
    private readonly TerrainWorld world;
    private ObjectInstance[] instances;
    private Vector4[] spheres;     // world centre and radius
    private float[] share;         // share of the draw distance
    private int[] modelOf;
    private int[] layerOf;
    private bool[] deleted;
    private int count;
    private bool[] layerHidden = Array.Empty<bool>();
    private bool[] plantModel = Array.Empty<bool>();
    private float[] modelShare = Array.Empty<float>();
    private int cellsX, cellsZ;
    private int[] cellStart = Array.Empty<int>(), cellObjects = Array.Empty<int>(), cellOf = Array.Empty<int>();
    private Vector3[] cellMin = Array.Empty<Vector3>(), cellMax = Array.Empty<Vector3>();
    private int gridCount;                       // objects [0, gridCount) are in the grid
    private readonly List<int> loose = new();    // added later, tested one by one

    // Per-frame work arrays, reused.
    private int[] keyCount = Array.Empty<int>();
    private int[] visibleKey = Array.Empty<int>(), visibleObject = Array.Empty<int>();
    private readonly List<int> boxObjects = new(), plantObjects = new();
    private readonly List<ModelDraw> draws = new();
    private ID3D11Buffer? idBuffer;
    private int idCapacity;

    public ObjectSet(GpuDevice gpu, TerrainWorld world, IModelAssets? assets, int textureSize = 1024)
    {
        this.gpu = gpu;
        this.world = world;
        int n = world.Objects.Count;
        instances = new ObjectInstance[n];
        spheres = new Vector4[n];
        share = new float[n];
        modelOf = new int[n];
        layerOf = new int[n];
        deleted = new bool[n];
        count = n;
        UpdateModels();
        for (int k = 0; k < n; k++) Fill(k);
        BuildGrid();
        CreateBuffer();
        Models = new ModelCache(gpu, world.Models, assets, textureSize);
    }

    /// <summary>Per-model drawing facts, for models added to the terrain since.</summary>
    private void UpdateModels()
    {
        var models = world.Models;
        if (plantModel.Length == models.Count) return;
        int old = plantModel.Length;
        Array.Resize(ref plantModel, models.Count);
        Array.Resize(ref modelShare, models.Count);
        for (int m = old; m < models.Count; m++)
        {
            plantModel[m] = models[m].Category is ObjectCategory.Tree or ObjectCategory.Bush;
            modelShare[m] = TerrainScene.CategoryColor(models[m].Category).W;
        }
    }

    /// <summary>Takes object <paramref name="k"/> from the world into the arrays (keeping its highlight).</summary>
    private void Fill(int k)
    {
        var o = world.Objects[k];
        var m = world.Models[o.ModelIndex];
        var min = m.BoundsMin ?? new Vector3(-0.5f);
        var max = m.BoundsMax ?? new Vector3(0.5f);
        var t = o.Transform;
        float highlight = instances[k].BoundsMin.W;
        instances[k] = new ObjectInstance
        {
            Row0 = new Vector4(t.M11, t.M12, t.M13, t.M41),
            Row1 = new Vector4(t.M21, t.M22, t.M23, t.M42),
            Row2 = new Vector4(t.M31, t.M32, t.M33, t.M43),
            Color = TerrainScene.CategoryColor(m.Category),
            BoundsMin = new Vector4(min, highlight),
            BoundsMax = new Vector4(max, m.Category is ObjectCategory.Tree or ObjectCategory.Bush or ObjectCategory.Rock ? 0 : 1),
        };
        var centre = Vector3.Transform((min + max) * 0.5f, t);
        float scale = MathF.Max(new Vector3(t.M11, t.M12, t.M13).Length(), MathF.Max(new Vector3(t.M21, t.M22, t.M23).Length(), new Vector3(t.M31, t.M32, t.M33).Length()));
        spheres[k] = new Vector4(centre, MathF.Max(0.1f, (max - min).Length() * 0.5f * scale));
        share[k] = modelShare[o.ModelIndex];
        modelOf[k] = o.ModelIndex;
        layerOf[k] = o.Layer;
        deleted[k] = o.Deleted;
    }

    /// <summary>Culling grid over the terrain for every object; objects beyond its edge go to the edge cells.</summary>
    private void BuildGrid()
    {
        int n = count;
        float size = Math.Max(world.SizeMeters, CellSize);
        cellsX = cellsZ = (int)MathF.Ceiling(size / CellSize);
        int cells = cellsX * cellsZ;
        cellOf = new int[n];
        cellStart = new int[cells + 1];
        for (int k = 0; k < n; k++)
        {
            int cx = Math.Clamp((int)(spheres[k].X / CellSize), 0, cellsX - 1);
            int cz = Math.Clamp((int)(spheres[k].Z / CellSize), 0, cellsZ - 1);
            cellOf[k] = cx + cz * cellsX;
            cellStart[cellOf[k] + 1]++;
        }
        for (int c = 0; c < cells; c++) cellStart[c + 1] += cellStart[c];
        cellObjects = new int[n];
        var fill = (int[])cellStart.Clone();
        for (int k = 0; k < n; k++) cellObjects[fill[cellOf[k]]++] = k;
        cellMin = new Vector3[cells];
        cellMax = new Vector3[cells];
        for (int c = 0; c < cells; c++)
        {
            var lo = new Vector3(float.MaxValue);
            var hi = new Vector3(float.MinValue);
            for (int i = cellStart[c]; i < cellStart[c + 1]; i++)
            {
                var s = spheres[cellObjects[i]];
                var centre = new Vector3(s.X, s.Y, s.Z);
                lo = Vector3.Min(lo, centre - new Vector3(s.W));
                hi = Vector3.Max(hi, centre + new Vector3(s.W));
            }
            cellMin[c] = lo;
            cellMax[c] = hi;
        }
        gridCount = n;
        loose.Clear();
    }

    /// <summary>The instance buffer for all objects, with room to add more.</summary>
    private void CreateBuffer()
    {
        InstanceView?.Dispose();
        InstanceBuffer?.Dispose();
        InstanceView = null;
        InstanceBuffer = null;
        if (instances.Length == 0) return;
        var bufferDesc = new BufferDescription((uint)(instances.Length * ObjectInstance.Size), BindFlags.ShaderResource, ResourceUsage.Default,
            CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, ObjectInstance.Size);
        InstanceBuffer = gpu.Device.CreateBuffer(instances, bufferDesc);
        var desc = new ShaderResourceViewDescription
        {
            Format = Vortice.DXGI.Format.Unknown,
            ViewDimension = Vortice.Direct3D.ShaderResourceViewDimension.Buffer,
            Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = (uint)instances.Length },
        };
        InstanceView = gpu.Device.CreateShaderResourceView(InstanceBuffer, desc);
    }

    /// <summary>
    /// Takes changed objects from the world: moved, turned, deleted, brought back, moved to another layer, or
    /// added at the end of the list. Call on the thread that draws.
    /// </summary>
    public void Update(IEnumerable<int> changed)
    {
        UpdateModels();
        int n = world.Objects.Count;
        bool grown = false;
        if (n > instances.Length)
        {
            int capacity = Math.Max(n, instances.Length + instances.Length / 2 + 256);
            Array.Resize(ref instances, capacity);
            Array.Resize(ref spheres, capacity);
            Array.Resize(ref share, capacity);
            Array.Resize(ref modelOf, capacity);
            Array.Resize(ref layerOf, capacity);
            Array.Resize(ref deleted, capacity);
            grown = true;
        }
        for (int k = count; k < n; k++)
        {
            Fill(k);
            loose.Add(k);
        }
        int added = n - count;
        count = n;

        var list = changed as IReadOnlyCollection<int> ?? changed.ToList();
        foreach (int k in list)
        {
            if ((uint)k >= (uint)n) continue;
            Fill(k);
            if (k < gridCount)
            {
                // The object stays in its cell; the cell grows to hold it where it is now.
                int c = cellOf[k];
                var s = spheres[k];
                var centre = new Vector3(s.X, s.Y, s.Z);
                cellMin[c] = Vector3.Min(cellMin[c], centre - new Vector3(s.W));
                cellMax[c] = Vector3.Max(cellMax[c], centre + new Vector3(s.W));
            }
        }

        if (loose.Count > MaxLooseObjects) BuildGrid();
        if (grown || InstanceBuffer is null)
        {
            CreateBuffer();
        }
        else if (list.Count + added > 2048)
        {
            gpu.Context.UpdateSubresource(new ReadOnlySpan<ObjectInstance>(instances, 0, count), InstanceBuffer);
        }
        else
        {
            foreach (int k in list) Upload(k);
            for (int k = n - added; k < n; k++) Upload(k);
        }
    }

    private void Upload(int k)
    {
        if (InstanceBuffer is null || (uint)k >= (uint)count) return;
        var box = new Box(k * ObjectInstance.Size, 0, 0, (k + 1) * ObjectInstance.Size, 1, 1);
        gpu.Context.UpdateSubresource(new ReadOnlySpan<ObjectInstance>(ref instances[k]), InstanceBuffer, 0, 0, 0, box);
    }

    public ModelCache Models { get; }

    public int Count => count;

    internal ID3D11Buffer? InstanceBuffer { get; private set; }
    internal ID3D11ShaderResourceView? InstanceView { get; private set; }

    /// <summary>Per-instance object ids of the last frame, grouped as <see cref="Draws"/> and the box lists say.</summary>
    internal ID3D11Buffer? IdBuffer => idBuffer;

    internal IReadOnlyList<ModelDraw> Draws => draws;

    /// <summary>Instanced model draws (model and LOD pairs) in the last frame.</summary>
    public int DrawCount => draws.Count;

    /// <summary>Objects drawn as boxes (still loading, or failed): plants first, then the rest.</summary>
    internal int PlantBoxStart { get; private set; }
    internal int PlantBoxCount { get; private set; }
    internal int BoxStart { get; private set; }
    internal int BoxCount { get; private set; }

    /// <summary>Objects drawn in the last frame, and of those how many as boxes.</summary>
    public int LastDrawn { get; private set; }
    public int LastBoxes => PlantBoxCount + BoxCount;

    /// <summary>Marks an object as selected (drawn tinted) or not.</summary>
    public void SetHighlight(int objectIndex, bool on)
    {
        if ((uint)objectIndex >= (uint)count) return;
        instances[objectIndex].BoundsMin.W = on ? 1 : 0;
        Upload(objectIndex);
    }

    /// <summary>Changes the highlight of many objects at once (a box selection, a whole layer).</summary>
    public void SetHighlights(IReadOnlyCollection<int> off, IReadOnlyCollection<int> on) => SetHighlights(off, on.Select(k => new KeyValuePair<int, float>(k, 1)).ToArray());

    /// <summary>The same, each with how strong it is, from 0 to 1.</summary>
    public void SetHighlights(IReadOnlyCollection<int> off, IReadOnlyCollection<KeyValuePair<int, float>> on)
    {
        foreach (int k in off)
            if ((uint)k < (uint)count) instances[k].BoundsMin.W = 0;
        foreach (var (k, strength) in on)
            if ((uint)k < (uint)count) instances[k].BoundsMin.W = strength;
        if (InstanceBuffer is null) return;
        if (off.Count + on.Count > 2048)
        {
            gpu.Context.UpdateSubresource(new ReadOnlySpan<ObjectInstance>(instances, 0, count), InstanceBuffer);
            return;
        }
        foreach (int k in off) Upload(k);
        foreach (var (k, _) in on) Upload(k);
    }

    /// <summary>
    /// Chooses what to draw from this camera and fills the id buffer. <paramref name="pixelsPerMeter"/> is how
    /// many pixels one metre covers at one metre's distance (half the view height over tan(fov / 2)); on a map
    /// (<paramref name="map"/>) how many it covers anywhere. A map draws every object: as its model where that is large enough to
    /// be recognised, else as a coloured shape.
    /// </summary>
    internal void Prepare(Vector3 camera, in Frustum frustum, float pixelsPerMeter, ViewSettings view, bool map = false)
    {
        draws.Clear();
        boxObjects.Clear();
        plantObjects.Clear();
        LastDrawn = 0;
        PlantBoxCount = BoxCount = 0;
        int n = count;
        if (n == 0) return;

        int keys = world.Models.Count * ModelCache.MaxLods;
        if (keyCount.Length < keys) keyCount = new int[keys];
        else Array.Clear(keyCount, 0, keys);
        if (visibleKey.Length < n)
        {
            visibleKey = new int[n];
            visibleObject = new int[n];
        }

        // Layer visibility is read once a frame: 38 layers, not 200,000 look-ups.
        if (layerHidden.Length != world.Layers.Count) layerHidden = new bool[world.Layers.Count];
        bool anyHidden = false;
        for (int l = 0; l < layerHidden.Length; l++) anyHidden |= layerHidden[l] = !world.Layers[l].Visible;

        bool real = view.ShowModels && Models.CanLoad;
        float far = view.ObjectDrawDistance, small = view.SmallObjects;
        float detail = MathF.Max(1f, view.ModelDetail);
        float minPixels = map ? 0 : view.MinObjectPixels;
        float modelPixels = !map ? 0 : view.MapShapes ? float.MaxValue : view.MapModelPixels;
        int visible = 0;

        for (int c = 0; c < cellMin.Length; c++)
        {
            if (cellStart[c] == cellStart[c + 1]) continue;
            var lo = cellMin[c];
            var hi = cellMax[c];
            if (!map && Vector3.DistanceSquared(Vector3.Clamp(camera, lo, hi), camera) > far * far) continue;
            if (!frustum.Intersects(lo, hi)) continue;
            for (int i = cellStart[c]; i < cellStart[c + 1]; i++)
                Consider(cellObjects[i], frustum);
        }
        foreach (int k in loose)
            Consider(k, frustum);

        void Consider(int k, in Frustum frustum)
        {
            if (deleted[k]) return;
            if (anyHidden && (uint)layerOf[k] < (uint)layerHidden.Length && layerHidden[layerOf[k]]) return;
            var s = spheres[k];
            var centre = new Vector3(s.X, s.Y, s.Z);
            float d = map ? 1 : Vector3.Distance(centre, camera);
            if (!map && d - s.W > far * MathF.Min(1, share[k] * small)) return;
            if (!frustum.IntersectsSphere(centre, s.W)) return;
            float px = s.W * pixelsPerMeter / (map ? 1 : MathF.Max(d, s.W));
            if (px < minPixels) return;

            int m = modelOf[k];
            if (px < modelPixels)
            {
                (plantModel[m] ? plantObjects : boxObjects).Add(k);
                return;
            }
            var model = real && m < Models.Capacity ? Models.Get(m) : null;
            if (model is null)
            {
                if (real && m < Models.Capacity)
                {
                    Models.Want(m, px);
                    if (!Models.DrawsAsBox(m)) return; // nothing visible in this model
                }
                (plantModel[m] ? plantObjects : boxObjects).Add(k);
                return;
            }
            int lod = px >= detail ? 0 : (int)MathF.Log2(detail / px) + 1;
            if (lod >= model.Lods.Length) lod = model.Lods.Length - 1;
            int key = m * ModelCache.MaxLods + lod;
            keyCount[key]++;
            visibleKey[visible] = key;
            visibleObject[visible] = k;
            visible++;
        }
        if (real) Models.Signal();

        int total = visible + plantObjects.Count + boxObjects.Count;
        LastDrawn = total;
        if (total == 0) return;
        if (idBuffer is null || idCapacity < total)
        {
            idBuffer?.Dispose();
            idCapacity = Math.Max(total + total / 4, Math.Min(n, 65536));
            idBuffer = gpu.Device.CreateBuffer((uint)(idCapacity * 4), BindFlags.VertexBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);
        }

        Group(keys, draws);
        var mapped = gpu.Context.Map(idBuffer, MapMode.WriteDiscard);
        unsafe
        {
            var ids = new Span<int>((void*)mapped.DataPointer, idCapacity);
            for (int v = 0; v < visible; v++)
                ids[keyCount[visibleKey[v]]++] = visibleObject[v];
            int b = visible;
            PlantBoxStart = b;
            foreach (int k in plantObjects) ids[b++] = k;
            BoxStart = b;
            foreach (int k in boxObjects) ids[b++] = k;
        }
        gpu.Context.Unmap(idBuffer);
        PlantBoxCount = plantObjects.Count;
        BoxCount = boxObjects.Count;
    }

    /// <summary>Counting sort by model and LOD: each draw's ids end up together. Afterwards <see cref="keyCount"/> says where they start.</summary>
    private void Group(int keys, List<ModelDraw> into)
    {
        int start = 0;
        for (int key = 0; key < keys; key++)
        {
            int count = keyCount[key];
            if (count == 0) continue;
            into.Add(new ModelDraw(key / ModelCache.MaxLods, key % ModelCache.MaxLods, start, count));
            keyCount[key] = start;
            start += count;
        }
    }

    /// <summary>
    /// Chooses what throws shadows into one picture of <see cref="ShadowMaps"/>: what stands in it, in the camera's view or not, as far away as
    /// it is drawn itself. Objects still drawn as boxes throw none.
    /// </summary>
    internal void ChooseCasters(ShadowCasters into, Vector3 camera, in Frustum sun, float pixelsPerMeter, ViewSettings view, float texel)
    {
        into.Draws.Clear();
        int n = count;
        if (n == 0 || !view.ShowModels || !Models.CanLoad) return;
        int keys = world.Models.Count * ModelCache.MaxLods;
        if (keyCount.Length < keys) keyCount = new int[keys];
        else Array.Clear(keyCount, 0, keys);
        if (visibleKey.Length < n) (visibleKey, visibleObject) = (new int[n], new int[n]);
        float far = view.ObjectDrawDistance, small = view.SmallObjects, detail = MathF.Max(1f, view.ModelDetail);
        int visible = 0;
        for (int c = 0; c < cellMin.Length; c++)
        {
            if (cellStart[c] == cellStart[c + 1] || !sun.Intersects(cellMin[c], cellMax[c])) continue;
            for (int i = cellStart[c]; i < cellStart[c + 1]; i++) Consider(cellObjects[i], sun);
        }
        foreach (int k in loose) Consider(k, sun);

        void Consider(int k, in Frustum sun)
        {
            if (deleted[k] || (uint)layerOf[k] < (uint)world.Layers.Count && !world.Layers[layerOf[k]].Visible) return;
            var s = spheres[k];
            if (s.W < texel) return;
            var centre = new Vector3(s.X, s.Y, s.Z);
            if (!sun.IntersectsSphere(centre, s.W)) return;
            float d = Vector3.Distance(centre, camera);
            if (d - s.W > far * MathF.Min(1, share[k] * small)) return;
            float px = s.W * pixelsPerMeter / MathF.Max(d, s.W);
            int m = modelOf[k];
            if (px < view.MinObjectPixels || m >= Models.Capacity) return;
            if (Models.Get(m) is not { } model) { Models.Want(m, px); return; }
            // Walls with the LOD they are drawn with, or they would throw shadows on themselves. Crowns only as finely as the picture shows them.
            if (plantModel[m]) px = MathF.Min(px, s.W / texel * 2);
            int lod = px >= detail ? 0 : Math.Min((int)MathF.Log2(detail / px) + 1, model.Lods.Length - 1);
            int key = m * ModelCache.MaxLods + lod;
            keyCount[key]++;
            visibleKey[visible] = key;
            visibleObject[visible++] = k;
        }
        if (visible == 0) return;
        if (into.IdBuffer is null || into.Capacity < visible)
        {
            into.IdBuffer?.Dispose();
            into.Capacity = visible + visible / 4 + 256;
            into.IdBuffer = gpu.Device.CreateBuffer((uint)(into.Capacity * 4), BindFlags.VertexBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);
        }
        Group(keys, into.Draws);
        var mapped = gpu.Context.Map(into.IdBuffer, MapMode.WriteDiscard);
        unsafe
        {
            var ids = new Span<int>((void*)mapped.DataPointer, into.Capacity);
            for (int v = 0; v < visible; v++) ids[keyCount[visibleKey[v]]++] = visibleObject[v];
        }
        gpu.Context.Unmap(into.IdBuffer);
    }

    public void Dispose()
    {
        Models.Dispose();
        idBuffer?.Dispose();
        InstanceView?.Dispose();
        InstanceBuffer?.Dispose();
    }
}
