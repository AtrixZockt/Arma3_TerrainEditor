using System.Numerics;
using System.Runtime.InteropServices;
using DiGii.TerrainStudio.Objects;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DiGii.TerrainStudio.Rendering;

internal enum AlphaMode
{
    Opaque,

    /// <summary>Cut out where the texture is transparent (leaves, wire): drawn with the opaque pass.</summary>
    Cutout,

    /// <summary>Blended over what is behind (glass): drawn after everything opaque, without writing depth.</summary>
    Blend,

    /// <summary>Solid, with holes where the texture is transparent (the far shapes of towers and containers): cut out, but lit as a wall.</summary>
    Holes,

    /// <summary>Still water (ponds): drawn with the glass, the clearer the less of it lies above the ground.</summary>
    Water,
}

/// <summary>A stage of a multi material: texture (or colour), UV transform, and in Offset.zw the UV set and whether it is textured.</summary>
internal readonly record struct GpuStage(ID3D11ShaderResourceView? Texture, Vector4 Color, Vector4 Uv, Vector4 Offset);

internal readonly record struct GpuSection(uint FirstIndex, uint IndexCount, ID3D11ShaderResourceView? Texture, Vector4 Color, AlphaMode Alpha, GpuStage[]? Layers = null);

internal sealed record GpuLod(int BaseVertex, GpuSection[] Sections, int Triangles);

/// <summary>One model on the graphics card: every visual LOD in one vertex and one index buffer.</summary>
internal sealed class GpuModel : IDisposable
{
    public GpuModel(ID3D11Buffer vertices, ID3D11Buffer indices, GpuLod[] lods, long bytes)
    {
        Vertices = vertices;
        Indices = indices;
        Lods = lods;
        Bytes = bytes;
        HasBlend = lods.Any(l => l.Sections.Any(s => s.Alpha is AlphaMode.Blend or AlphaMode.Water));
    }

    public ID3D11Buffer Vertices { get; }
    public ID3D11Buffer Indices { get; }
    public GpuLod[] Lods { get; }
    public long Bytes { get; }
    public bool HasBlend { get; }

    /// <summary>See <see cref="ModelInfo.Center"/>.</summary>
    public Vector3 Center { get; init; }

    /// <summary>Half the longest way through the model.</summary>
    public float Radius { get; init; }

    public void Dispose()
    {
        Indices.Dispose();
        Vertices.Dispose();
    }
}

/// <summary>
/// Loads the models of a terrain onto the graphics card in the background, the ones the view
/// asks for first (largest on screen first). Until a model is loaded, the view draws its box.
/// Resource creation on a Direct3D 11 device is thread-safe; only drawing stays on the render thread.
/// </summary>
public sealed class ModelCache : IDisposable
{
    /// <summary>LODs per model the view can tell apart; models with more use their finest ones.</summary>
    public const int MaxLods = 16;

    /// <summary>Models that can be added to the terrain after the cache was made.</summary>
    public const int ModelHeadroom = 4096;

    /// <summary>Models this cache can hold.</summary>
    public int Capacity => state.Length;

    private const int Idle = 0, Loading = 1, Ready = 2, Failed = 3, Empty = 4;

    private readonly GpuDevice gpu;
    private readonly ModelLibrary models;
    private readonly IModelAssets? assets;
    private readonly int maxTexture;
    private readonly GpuModel?[] ready;
    private readonly int[] state;
    private readonly float[] wanted;
    private readonly bool[] partial; // drawn, but parts of it were not on the drive
    private readonly Dictionary<string, Lazy<(ID3D11ShaderResourceView? View, bool Holes)>> textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly object sync = new();
    private readonly SemaphoreSlim work = new(0);
    private readonly CancellationTokenSource stop = new();
    private readonly Thread[] workers;
    private long meshBytes, textureBytes;
    private int loaded, failed;
    private bool newWants;

    public ModelCache(GpuDevice gpu, ModelLibrary models, IModelAssets? assets, int maxTextureSize = 1024, int threads = 2)
    {
        this.gpu = gpu;
        this.models = models;
        this.assets = assets;
        maxTexture = maxTextureSize;
        // Room for models placed while editing (a template not used before) without growing arrays the
        // loader threads read.
        int capacity = models.Count + ModelHeadroom;
        ready = new GpuModel?[capacity];
        state = new int[capacity];
        wanted = new float[capacity];
        partial = new bool[capacity];
        workers = assets is null ? Array.Empty<Thread>() : Enumerable.Range(0, threads).Select(i => new Thread(Work)
        {
            IsBackground = true,
            Name = "Model loader " + (i + 1),
            Priority = ThreadPriority.BelowNormal,
        }).ToArray();
        foreach (var t in workers) t.Start();
    }

    /// <summary>Raised on a loader thread when a model has arrived (or failed); the view should draw again.</summary>
    public event Action? Changed;

    /// <summary>Whether models can be loaded at all (a project drive was found).</summary>
    public bool CanLoad => assets is not null;

    public int Loaded => Volatile.Read(ref loaded);
    public int FailedCount => Volatile.Read(ref failed);

    /// <summary>Models asked for by the view that are not loaded yet.</summary>
    public int Waiting
    {
        get
        {
            int n = 0;
            for (int m = 0; m < state.Length; m++)
                if (wanted[m] > 0 && Volatile.Read(ref state[m]) is Idle or Loading) n++;
            return n;
        }
    }

    public long GpuBytes => Interlocked.Read(ref meshBytes) + Interlocked.Read(ref textureBytes);

    /// <summary>Why models failed, by path, for the console.</summary>
    public List<string> Problems { get; } = new();

    internal GpuModel? Get(int model) => Volatile.Read(ref ready[model]);

    /// <summary>The view would draw this model at <paramref name="pixels"/> on screen; queues it if not loaded.</summary>
    internal void Want(int model, float pixels)
    {
        if (assets is null || state[model] != Idle) return;
        if (wanted[model] == 0) newWants = true;
        if (pixels > wanted[model]) wanted[model] = pixels;
    }

    /// <summary>Wakes the loaders after a frame queued new models. Called on the render thread, like <see cref="Want"/>.</summary>
    internal void Signal()
    {
        if (!newWants) return;
        newWants = false;
        if (workers.Length > 0) work.Release(workers.Length);
    }

    /// <summary>A model that failed to load is drawn as its box; one with nothing visible is not drawn.</summary>
    internal bool DrawsAsBox(int model) => Volatile.Read(ref state[model]) is Idle or Loading or Failed;

    /// <summary>
    /// Files were added to the project drive: models and textures that could not be loaded, and models that lack parts, are loaded again
    /// once the view asks for them. Called on the render thread, like <see cref="Want"/>.
    /// </summary>
    public void Retry()
    {
        lock (textures)
            foreach (var key in textures.Where(t => t.Value.IsValueCreated && t.Value.Value.View is null).Select(t => t.Key).ToList()) textures.Remove(key);
        for (int m = 0; m < state.Length; m++)
        {
            int now = Volatile.Read(ref state[m]);
            if (now == Failed) Interlocked.Decrement(ref failed);
            else if (now is Ready or Empty && partial[m])
            {
                Interlocked.Decrement(ref loaded);
                if (ready[m] is { } old)
                {
                    Volatile.Write(ref ready[m], null);
                    Interlocked.Add(ref meshBytes, -old.Bytes);
                    old.Dispose();
                }
            }
            else continue;
            wanted[m] = 0;
            Volatile.Write(ref state[m], Idle);
        }
    }

    /// <summary>Loads every model asked for so far and waits for it (for pictures from the command line).</summary>
    public void LoadWanted()
    {
        if (assets is null) return;
        var list = Enumerable.Range(0, state.Length).Where(m => wanted[m] > 0).ToList();
        Parallel.ForEach(list, new ParallelOptions { MaxDegreeOfParallelism = 4 }, m =>
        {
            if (Interlocked.CompareExchange(ref state[m], Loading, Idle) == Idle) Load(m);
        });
        while (list.Any(m => Volatile.Read(ref state[m]) == Loading)) Thread.Sleep(5);
    }

    private void Work()
    {
        var token = stop.Token;
        while (!token.IsCancellationRequested)
        {
            int next = Pick();
            if (next < 0)
            {
                try { work.Wait(token); } catch (OperationCanceledException) { return; }
                continue;
            }
            Load(next);
        }
    }

    /// <summary>The waiting model largest on screen, claimed for this thread; -1 when none waits.</summary>
    private int Pick()
    {
        lock (sync)
        {
            while (true)
            {
                int best = -1;
                float bestPx = 0;
                for (int m = 0; m < state.Length; m++)
                {
                    if (Volatile.Read(ref state[m]) != Idle) continue;
                    float px = wanted[m];
                    if (px > bestPx) { bestPx = px; best = m; }
                }
                if (best < 0 || Interlocked.CompareExchange(ref state[best], Loading, Idle) == Idle)
                    return best;
            }
        }
    }

    private void Load(int m)
    {
        var info = models[m];
        try
        {
            var mesh = assets!.LoadMesh(info.Path);
            if (stop.IsCancellationRequested) return;
            var model = Upload(mesh, info.Category);
            if (stop.IsCancellationRequested)
            {
                model?.Dispose(); // the cache was closed while this model loaded
                return;
            }
            Interlocked.Add(ref meshBytes, model?.Bytes ?? 0);
            partial[m] = mesh.MissingParts.Count > 0;
            if (partial[m]) lock (Problems) Problems.Add($"{info.Path} lacks parts that are not on the project drive: {string.Join(", ", mesh.MissingParts.Take(4))}{(mesh.MissingParts.Count > 4 ? $" and {mesh.MissingParts.Count - 4} more" : "")}");
            Volatile.Write(ref ready[m], model);
            Volatile.Write(ref state[m], model is null ? Empty : Ready);
            Interlocked.Increment(ref loaded);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            lock (Problems) Problems.Add($"{info.Path}: {e.Message}");
            Interlocked.Increment(ref failed);
            Volatile.Write(ref state[m], Failed);
        }
        if (stop.IsCancellationRequested) return;
        Changed?.Invoke();
    }

    /// <summary>Puts a mesh read elsewhere on the graphics card, sharing this cache's textures (for thumbnails).</summary>
    internal GpuModel? UploadMesh(ModelMesh mesh, ObjectCategory category) => Upload(mesh, category);

    private GpuModel? Upload(ModelMesh mesh, ObjectCategory category)
    {
        if (mesh.Lods.Count == 0) return null; // nothing visible (invisible helpers, road surfaces)
        bool plant = category is ObjectCategory.Tree or ObjectCategory.Bush;
        var lods = mesh.Lods.Take(MaxLods).ToList();
        int vertexCount = lods.Sum(l => l.Vertices.Length);
        int indexCount = lods.Sum(l => l.Indices.Length);
        var vertices = new MeshVertex[vertexCount];
        var indices = new uint[indexCount];
        var gpuLods = new GpuLod[lods.Count];
        int vb = 0, ib = 0;
        for (int l = 0; l < lods.Count; l++)
        {
            var lod = lods[l];
            lod.Vertices.CopyTo(vertices, vb);
            lod.Indices.CopyTo(indices, ib);
            var sections = new GpuSection[lod.Sections.Length];
            for (int s = 0; s < sections.Length; s++)
            {
                var sec = lod.Sections[s];
                if (sec.Layers is not null)
                {
                    var stages = sec.Layers.Select((st, i) =>
                    {
                        // Masks, macro and ambient shadow maps are smooth: half the size is enough.
                        var tex = st.Texture is null ? null : Texture(st.Texture, i >= 4 ? Math.Min(maxTexture, 512) : maxTexture);
                        var color = st.Texture is not null && tex is null ? new Vector4(0.6f, 0.6f, 0.6f, 1f) : st.Color;
                        return new GpuStage(tex, color, st.Uv, new Vector4(st.Offset, st.UvSet, tex is null ? 0 : 1));
                    }).ToArray();
                    sections[s] = new GpuSection((uint)(ib + sec.FirstIndex), (uint)sec.IndexCount, null, Vector4.One, AlphaMode.Opaque, stages);
                    continue;
                }
                if (sec.Water)
                {
                    sections[s] = new GpuSection((uint)(ib + sec.FirstIndex), (uint)sec.IndexCount, null, sec.Color, AlphaMode.Water);
                    continue;
                }
                var srv = sec.Texture is null ? null : Texture(sec.Texture, maxTexture);
                var alpha = srv is null ? AlphaMode.Opaque : !sec.HasAlpha ? HasHoles(sec.Texture!, maxTexture) ? AlphaMode.Holes : AlphaMode.Opaque : plant ? AlphaMode.Cutout : AlphaMode.Blend;
                // A texture that could not be read draws in a neutral grey, not white.
                var color = sec.Texture is not null && srv is null ? new Vector4(0.6f, 0.6f, 0.6f, 1f) : sec.Color;
                sections[s] = new GpuSection((uint)(ib + sec.FirstIndex), (uint)sec.IndexCount, srv, color, alpha);
            }
            gpuLods[l] = new GpuLod(vb, sections, lod.Triangles);
            vb += lod.Vertices.Length;
            ib += lod.Indices.Length;
        }
        var vbuf = gpu.Device.CreateBuffer(vertices, BindFlags.VertexBuffer, ResourceUsage.Immutable);
        var ibuf = gpu.Device.CreateBuffer(indices, BindFlags.IndexBuffer, ResourceUsage.Immutable);
        return new GpuModel(vbuf, ibuf, gpuLods, (long)vertexCount * MeshVertex.Size + indexCount * 4L)
            { Center = mesh.Center, Radius = (mesh.BoundsMax - mesh.BoundsMin).Length() / 2 };
    }

    /// <summary>The texture has places that are not there, whatever its name says.</summary>
    private bool HasHoles(string path, int maxSize) => Read(path, maxSize).Holes;

    internal ID3D11ShaderResourceView? Texture(string path, int maxSize) => Read(path, maxSize).View;

    private (ID3D11ShaderResourceView? View, bool Holes) Read(string path, int maxSize)
    {
        Lazy<(ID3D11ShaderResourceView? View, bool Holes)> entry;
        var key = path + "|" + maxSize;
        lock (textures)
        {
            if (!textures.TryGetValue(key, out entry!))
            {
                entry = new Lazy<(ID3D11ShaderResourceView? View, bool Holes)>(() => LoadTexture(path, maxSize), LazyThreadSafetyMode.ExecutionAndPublication);
                textures.Add(key, entry);
            }
        }
        return entry.Value;
    }

    private (ID3D11ShaderResourceView? View, bool Holes) LoadTexture(string path, int maxSize)
    {
        try
        {
            var image = assets!.LoadTexture(path, maxSize);
            var format = image.Format switch
            {
                TextureFormat.Bc1 => Format.BC1_UNorm,
                TextureFormat.Bc3 => Format.BC3_UNorm,
                _ => Format.B8G8R8A8_UNorm,
            };
            var init = new SubresourceData[image.Mips.Count];
            var pins = new GCHandle[image.Mips.Count];
            try
            {
                for (int m = 0; m < init.Length; m++)
                {
                    pins[m] = GCHandle.Alloc(image.Mips[m], GCHandleType.Pinned);
                    init[m] = new SubresourceData(pins[m].AddrOfPinnedObject(), (uint)image.RowPitch(m), 0);
                }
                var desc = new Texture2DDescription(format, (uint)image.Width, (uint)image.Height, 1, (uint)init.Length,
                    BindFlags.ShaderResource, ResourceUsage.Immutable, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None);
                using var texture = gpu.Device.CreateTexture2D(desc, init);
                Interlocked.Add(ref textureBytes, image.Bytes);
                return (gpu.Device.CreateShaderResourceView(texture), image.HasHoles);
            }
            finally
            {
                foreach (var p in pins) if (p.IsAllocated) p.Free();
            }
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            lock (Problems) Problems.Add($"{path}: {e.Message}");
            return default;
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        foreach (var t in workers) t.Join(TimeSpan.FromSeconds(10));
        foreach (var m in ready) m?.Dispose();
        lock (textures)
        {
            foreach (var t in textures.Values)
                if (t.IsValueCreated) t.Value.View?.Dispose();
            textures.Clear();
        }
        work.Dispose();
        stop.Dispose();
    }
}
