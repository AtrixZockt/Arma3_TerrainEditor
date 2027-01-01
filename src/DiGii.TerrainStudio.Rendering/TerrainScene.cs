using System.Numerics;
using System.Runtime.InteropServices;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>The GPU copy of one terrain: heights, satellite tiles and objects with their models.</summary>
public sealed class TerrainScene : IDisposable
{
    public const int ChunkCells = 64;

    private readonly GpuDevice gpu;

    /// <param name="assets">Where models and textures are read from; null draws every object as a box.</param>
    public TerrainScene(GpuDevice gpu, TerrainWorld world, SatelliteTextures? satellite, IModelAssets? assets = null, GraphicsQuality? quality = null)
    {
        this.gpu = gpu;
        this.quality = quality ??= GraphicsQuality.Medium;
        World = world;
        var h = world.Heights;

        HeightTexture = gpu.Device.CreateTexture2D(h.Heights, Format.R32_Float, (uint)h.SamplesX, (uint)h.SamplesZ);
        HeightView = gpu.Device.CreateShaderResourceView(HeightTexture);

        ChunksX = (h.SamplesX + ChunkCells - 1) / ChunkCells;
        ChunksZ = (h.SamplesZ + ChunkCells - 1) / ChunkCells;
        ChunkMin = new float[ChunksX * ChunksZ];
        ChunkMax = new float[ChunksX * ChunksZ];
        ComputeChunkBounds(0, 0, ChunksX - 1, ChunksZ - 1);

        if (satellite is not null && satellite.LoadedTiles > 0)
            CreateSatellite(satellite);

        Objects = new ObjectSet(gpu, world, assets, quality.ModelTexture);
        Plants = new PlantSet(gpu, assets, Math.Min(1024, quality.ModelTexture));
    }

    private readonly GraphicsQuality quality;

    /// <summary>What it was made with: the size of its textures does not change afterwards.</summary>
    public GraphicsQuality Quality => quality;

    public TerrainWorld World { get; }

    internal ID3D11Texture2D HeightTexture { get; }
    internal ID3D11ShaderResourceView HeightView { get; }

    internal int ChunksX { get; }
    internal int ChunksZ { get; }
    internal float[] ChunkMin { get; }
    internal float[] ChunkMax { get; }

    internal ID3D11Texture2D? SatelliteArray { get; private set; }
    internal ID3D11ShaderResourceView? SatelliteView { get; private set; }
    internal ID3D11Texture2D? TileIndexTexture { get; private set; }
    internal ID3D11ShaderResourceView? TileIndexView { get; private set; }
    public SatelliteTileSet? SatelliteTiles { get; private set; }

    internal SurfaceMask? Mask { get; private set; }
    internal SurfaceTextures? SurfaceTextures { get; private set; }
    private ID3D11Texture2D? maskTexture, surfaceArray, reliefArray, tileFill;
    internal ID3D11ShaderResourceView? TileFillView { get; private set; }
    internal ID3D11ShaderResourceView? MaskView { get; private set; }
    internal ID3D11ShaderResourceView? SurfaceView { get; private set; }
    internal ID3D11ShaderResourceView? ReliefView { get; private set; }

    /// <summary>The colour of each surface in the satellite picture, which takes it on where a surface was painted by hand.</summary>
    internal IReadOnlyList<System.Numerics.Vector3?>? SatelliteColours { get; private set; }

    /// <summary>The largest mask a graphics card takes, in pixels per side.</summary>
    public const int MaxMask = 16384;

    /// <summary>Gives the scene the surfaces, for the views that show them.</summary>
    public void SetSurfaces(SurfaceMask? mask, SurfaceTextures? textures, IReadOnlyList<System.Numerics.Vector3?>? satelliteColours = null)
    {
        SatelliteColours = satelliteColours;
        foreach (var old in (IDisposable?[])[MaskView, maskTexture, SurfaceView, surfaceArray, ReliefView, reliefArray, TileFillView, tileFill]) old?.Dispose();
        (Mask, SurfaceTextures, MaskView, maskTexture, SurfaceView, surfaceArray, TileFillView, tileFill) = (mask, textures, null, null, null, null, null, null);
        (ReliefView, reliefArray) = (null, null);
        if (mask is null || mask.Size > MaxMask) { Mask = null; return; }
        maskTexture = gpu.Device.CreateTexture2D(mask.Pixels.AsSpan(), Format.R8_UInt, (uint)mask.Size, (uint)mask.Size);
        MaskView = gpu.Device.CreateShaderResourceView(maskTexture);
        tileFill = gpu.Device.CreateTexture2D(Fill(mask), Format.R8_UInt, (uint)mask.Tiles.Count, (uint)mask.Tiles.Count);
        TileFillView = gpu.Device.CreateShaderResourceView(tileFill);
        foreach (var block in mask.ColouredBlocks) Upload(mask, block);
        if (textures is null) return;
        (surfaceArray, SurfaceView) = Pictures(textures.Size, textures.MipLevels, textures.Data, Format.BC1_UNorm, new byte[8]);
        if (textures.Reliefs is { } r) (reliefArray, ReliefView) = Pictures(r.Size, r.MipLevels, r.Data, Format.BC3_UNorm, LevelGround);
    }

    /// <summary>A block of a relief where nothing leans: alpha and green in the middle.</summary>
    private static readonly byte[] LevelGround = [0x80, 0x80, 0, 0, 0, 0, 0, 0, 0x10, 0x84, 0x10, 0x84, 0, 0, 0, 0];

    /// <summary>Block-compressed pictures of one size under each other. <paramref name="nothing"/> is the block that fills a missing one.</summary>
    private (ID3D11Texture2D, ID3D11ShaderResourceView) Pictures(int size, int mips, IReadOnlyList<byte[][]?> data, Format format, byte[] nothing)
    {
        var pins = new List<GCHandle>();
        var init = new SubresourceData[data.Count * mips];
        try
        {
            for (int s = 0; s < data.Count; s++)
                for (int m = 0; m < mips; m++)
                {
                    int blocks = Math.Max(1, (Math.Max(1, size >> m) + 3) / 4), pitch = blocks * nothing.Length;
                    var level = data[s]?[m];
                    if (level is null)
                    {
                        level = new byte[pitch * blocks];
                        for (int i = 0; i < level.Length; i++) level[i] = nothing[i % nothing.Length];
                    }
                    var pin = GCHandle.Alloc(level, GCHandleType.Pinned);
                    pins.Add(pin);
                    init[s * mips + m] = new SubresourceData(pin.AddrOfPinnedObject(), (uint)pitch, 0);
                }
            var array = gpu.Device.CreateTexture2D(new Texture2DDescription(format, (uint)size, (uint)size, (uint)data.Count, (uint)mips,
                BindFlags.ShaderResource, ResourceUsage.Immutable, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None), init);
            return (array, gpu.Device.CreateShaderResourceView(array, new ShaderResourceViewDescription(array, ShaderResourceViewDimension.Texture2DArray)));
        }
        finally
        {
            foreach (var p in pins) p.Free();
        }
    }

    private static byte[] Fill(SurfaceMask mask)
    {
        var fill = new byte[mask.Tiles.Count * mask.Tiles.Count];
        for (int t = 0; t < fill.Length; t++) fill[t] = (byte)mask.SurfacesIn(t % mask.Tiles.Count, t / mask.Tiles.Count);
        return fill;
    }

    // The highest bit says that a pixel was painted by hand and the satellite picture does not show it yet.
    private void Upload(SurfaceMask mask, PixelArea a)
    {
        int width = a.X1 - a.X0 + 1;
        var part = new byte[width * (a.Y1 - a.Y0 + 1)];
        Parallel.For(a.Y0, a.Y1 + 1, y =>
        {
            for (int x = a.X0; x <= a.X1; x++) part[x - a.X0 + (y - a.Y0) * width] = (byte)(mask[x, y] | (mask[x, y] != mask.Shown(x, y) ? 0x80 : 0));
        });
        gpu.Context.UpdateSubresource(part.AsSpan(), maskTexture!, 0, (uint)width, 0, new Vortice.Mathematics.Box(a.X0, a.Y0, 0, a.X1 + 1, a.Y1 + 1, 1));
    }

    /// <summary>Uploads the part of the mask that was painted.</summary>
    public void UpdateMask(PixelArea a)
    {
        if (a.IsEmpty || Mask is not { } mask || maskTexture is null) return;
        Upload(mask, a);
        Plants.Forget(a.X0 * mask.Resolution, (mask.Size - 1 - a.Y1) * mask.Resolution, (a.X1 + 1) * mask.Resolution, (mask.Size - a.Y0) * mask.Resolution);
        gpu.Context.UpdateSubresource(Fill(mask), tileFill!, 0, (uint)mask.Tiles.Count);
    }

    /// <summary>The placed objects, their models, and what of them the last frame drew.</summary>
    public ObjectSet Objects { get; }

    /// <summary>The grass and other plants on the ground around the camera.</summary>
    public PlantSet Plants { get; }

    private ID3D11Texture2D? middle;
    internal ID3D11ShaderResourceView? MiddleView { get; private set; }

    /// <summary>The grain the game lays over the satellite picture: a square BC1 picture with its mip levels.</summary>
    public unsafe void SetMiddle(int size, IReadOnlyList<byte[]> mips)
    {
        MiddleView?.Dispose();
        middle?.Dispose();
        var pins = mips.Select(m => GCHandle.Alloc(m, GCHandleType.Pinned)).ToArray();
        try
        {
            var init = pins.Select((p, m) => new SubresourceData(p.AddrOfPinnedObject(), (uint)(Math.Max(1, ((size >> m) + 3) / 4) * 8), 0)).ToArray();
            middle = gpu.Device.CreateTexture2D(new Texture2DDescription(Format.BC1_UNorm, (uint)size, (uint)size, 1, (uint)mips.Count,
                BindFlags.ShaderResource, ResourceUsage.Immutable, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None), init);
            MiddleView = gpu.Device.CreateShaderResourceView(middle);
        }
        finally
        {
            foreach (var p in pins) p.Free();
        }
    }

    public bool HasSatellite => SatelliteView is not null;

    private RoadSurfaces? roads;

    /// <summary>The strips of the roads the world has now.</summary>
    internal RoadSurfaces? Roads
    {
        get
        {
            if (roads?.Roads == World.Roads) return roads;
            roads?.Dispose();
            return roads = World.Roads is { } now ? new RoadSurfaces(gpu, now, World.Heights.CellSize) : null;
        }
    }

    /// <summary>Re-uploads heights after an edit and refreshes the culling boxes of the touched chunks.</summary>
    public void UpdateHeights()
    {
        var h = World.Heights;
        gpu.Context.UpdateSubresource(h.Heights, HeightTexture, 0, (uint)(h.SamplesX * sizeof(float)));
        ComputeChunkBounds(0, 0, ChunksX - 1, ChunksZ - 1);
        Plants.Forget();
    }

    /// <summary>Uploads the heights of an area only: quick enough for every step of a brush.</summary>
    public void UpdateHeights(GridArea area)
    {
        if (area.IsEmpty) return;
        var h = World.Heights;
        var box = new Vortice.Mathematics.Box(area.X0, area.Z0, 0, area.X1 + 1, area.Z1 + 1, 1);
        gpu.Context.UpdateSubresource(h.Heights[(area.X0 + area.Z0 * h.SamplesX)..], HeightTexture, 0, (uint)(h.SamplesX * sizeof(float)), 0, box);
        Plants.Forget((area.X0 - 1) * h.CellSize, (area.Z0 - 1) * h.CellSize, (area.X1 + 1) * h.CellSize, (area.Z1 + 1) * h.CellSize);
        // The samples between two chunks belong to both.
        ComputeChunkBounds(Math.Max(0, area.X0 - 1) / ChunkCells, Math.Max(0, area.Z0 - 1) / ChunkCells, Math.Min(ChunksX - 1, area.X1 / ChunkCells), Math.Min(ChunksZ - 1, area.Z1 / ChunkCells));
    }

    private void ComputeChunkBounds(int c0, int r0, int c1, int r1)
    {
        var h = World.Heights;
        for (int r = r0; r <= r1; r++)
        {
            for (int c = c0; c <= c1; c++)
            {
                float min = float.MaxValue, max = float.MinValue;
                int i1 = Math.Min(h.SamplesX - 1, (c + 1) * ChunkCells), j1 = Math.Min(h.SamplesZ - 1, (r + 1) * ChunkCells);
                for (int j = r * ChunkCells; j <= j1; j++)
                {
                    var row = h.Heights.Slice(j * h.SamplesX, h.SamplesX);
                    for (int i = c * ChunkCells; i <= i1; i++)
                    {
                        float v = row[i];
                        if (v < min) min = v;
                        if (v > max) max = v;
                    }
                }
                ChunkMin[c + r * ChunksX] = min;
                ChunkMax[c + r * ChunksX] = max;
            }
        }
    }

    /// <summary>Other satellite tiles, after the layers were generated.</summary>
    public void SetSatellite(SatelliteTextures? satellite)
    {
        foreach (var old in (IDisposable?[])[TileIndexView, TileIndexTexture, SatelliteView, SatelliteArray]) old?.Dispose();
        (TileIndexView, TileIndexTexture, SatelliteView, SatelliteArray, SatelliteTiles) = (null, null, null, null, null);
        if (satellite is not null && satellite.LoadedTiles > 0) CreateSatellite(satellite);
    }

    private void CreateSatellite(SatelliteTextures sat)
    {
        var tiles = sat.Tiles;
        var format = sat.Format == BlockFormat.Bc1 ? Format.BC1_UNorm : Format.BC3_UNorm;
        int slices = sat.LoadedTiles;
        // A picture too small for it keeps its last level.
        int skip = satelliteSkip = Math.Clamp(quality.SatelliteSkip, 0, sat.MipLevels - 1);
        uint mips = (uint)(sat.MipLevels - skip);
        int width = Math.Max(4, sat.Width >> skip), height = Math.Max(4, sat.Height >> skip);

        var index = new ushort[tiles.Columns * tiles.Rows];
        Array.Fill(index, (ushort)0xFFFF);
        var init = new SubresourceData[slices * (int)mips];
        var pins = new List<GCHandle>(init.Length);
        try
        {
            int slice = 0;
            for (int r = 0; r < tiles.Rows; r++)
            {
                for (int c = 0; c < tiles.Columns; c++)
                {
                    var data = sat.Data[c, r];
                    if (data is null) continue;
                    index[c + r * tiles.Columns] = (ushort)slice;
                    for (int m = 0; m < mips; m++)
                    {
                        var pin = GCHandle.Alloc(data[m + skip], GCHandleType.Pinned);
                        pins.Add(pin);
                        int mipWidth = Math.Max(1, width >> m);
                        init[slice * mips + m] = new SubresourceData(pin.AddrOfPinnedObject(), (uint)sat.RowPitch(mipWidth), 0);
                    }
                    slice++;
                }
            }

            var desc = new Texture2DDescription(format, (uint)width, (uint)height, (uint)slices, mips,
                BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None);
            SatelliteArray = gpu.Device.CreateTexture2D(desc, init);
        }
        finally
        {
            foreach (var p in pins) p.Free();
        }

        SatelliteView = gpu.Device.CreateShaderResourceView(SatelliteArray);
        TileIndexTexture = gpu.Device.CreateTexture2D(index, Format.R16_UInt, (uint)tiles.Columns, (uint)tiles.Rows);
        TileIndexView = gpu.Device.CreateShaderResourceView(TileIndexTexture);
        (SatelliteTiles, satelliteSlices, satelliteMips) = (tiles, index, mips);
        satelliteBlock = sat.Format == BlockFormat.Bc1 ? 8 : 16;
        SatelliteBytes = Enumerable.Range(0, (int)mips).Sum(m => (long)((width >> m) + 3) / 4 * (((height >> m) + 3) / 4) * satelliteBlock) * slices;
    }

    private ushort[] satelliteSlices = [];
    private uint satelliteMips;
    private int satelliteSkip;

    /// <summary>Bytes of the satellite picture on the graphics card.</summary>
    public long SatelliteBytes { get; private set; }
    private int satelliteBlock;

    /// <summary>Puts parts of the tiles that were painted on the graphics card.</summary>
    public void UpdateSatellite(IReadOnlyList<TilePart> parts)
    {
        if (SatelliteArray is null || SatelliteTiles is not { } tiles) return;
        foreach (var p in parts)
        {
            int at = p.Column + p.Row * tiles.Columns, level = p.Level - satelliteSkip;
            if (level < 0) continue;
            if ((uint)at >= (uint)satelliteSlices.Length || satelliteSlices[at] == 0xFFFF || level >= satelliteMips) continue;
            gpu.Context.UpdateSubresource(p.Data, SatelliteArray, satelliteSlices[at] * satelliteMips + (uint)level, (uint)(p.Width / 4 * satelliteBlock), 0,
                new Vortice.Mathematics.Box(p.X, p.Y, 0, p.X + p.Width, p.Y + p.Height, 1));
        }
    }

    internal static Vector4 CategoryColor(ObjectCategory c) => c switch
    {
        ObjectCategory.Tree => new(0.22f, 0.36f, 0.17f, 0.7f),
        ObjectCategory.Bush => new(0.38f, 0.52f, 0.27f, 0.35f),
        ObjectCategory.Rock => new(0.55f, 0.53f, 0.50f, 0.45f),
        ObjectCategory.Building => new(0.88f, 0.82f, 0.70f, 1f),
        ObjectCategory.Wall => new(0.72f, 0.68f, 0.60f, 0.6f),
        ObjectCategory.Road => new(0.42f, 0.42f, 0.44f, 0.8f),
        ObjectCategory.Infrastructure => new(0.56f, 0.64f, 0.75f, 1f),
        ObjectCategory.Military => new(0.52f, 0.54f, 0.38f, 1f),
        _ => new(0.78f, 0.58f, 0.78f, 0.8f),
    };

    public void Dispose()
    {
        Objects.Dispose();
        roads?.Dispose();
        SetSurfaces(null, null);
        Plants.Dispose();
        SetSatellite(null);
        MiddleView?.Dispose();
        middle?.Dispose();
        HeightView.Dispose();
        HeightTexture.Dispose();
    }
}
