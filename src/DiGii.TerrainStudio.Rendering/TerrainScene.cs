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
    public TerrainScene(GpuDevice gpu, TerrainWorld world, SatelliteTextures? satellite, IModelAssets? assets = null)
    {
        this.gpu = gpu;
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

        Objects = new ObjectSet(gpu, world, assets);
    }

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

    /// <summary>The placed objects, their models, and what of them the last frame drew.</summary>
    public ObjectSet Objects { get; }

    public bool HasSatellite => SatelliteView is not null;

    /// <summary>Re-uploads heights after an edit and refreshes the culling boxes of the touched chunks.</summary>
    public void UpdateHeights()
    {
        var h = World.Heights;
        gpu.Context.UpdateSubresource(h.Heights, HeightTexture, 0, (uint)(h.SamplesX * sizeof(float)));
        ComputeChunkBounds(0, 0, ChunksX - 1, ChunksZ - 1);
    }

    /// <summary>Uploads the heights of an area only: quick enough for every step of a brush.</summary>
    public void UpdateHeights(GridArea area)
    {
        if (area.IsEmpty) return;
        var h = World.Heights;
        var box = new Vortice.Mathematics.Box(area.X0, area.Z0, 0, area.X1 + 1, area.Z1 + 1, 1);
        gpu.Context.UpdateSubresource(h.Heights[(area.X0 + area.Z0 * h.SamplesX)..], HeightTexture, 0, (uint)(h.SamplesX * sizeof(float)), 0, box);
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

    private void CreateSatellite(SatelliteTextures sat)
    {
        var tiles = sat.Tiles;
        var format = sat.Format == BlockFormat.Bc1 ? Format.BC1_UNorm : Format.BC3_UNorm;
        int slices = sat.LoadedTiles;
        uint mips = (uint)sat.MipLevels;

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
                        var pin = GCHandle.Alloc(data[m], GCHandleType.Pinned);
                        pins.Add(pin);
                        int mipWidth = Math.Max(1, sat.Width >> m);
                        init[slice * mips + m] = new SubresourceData(pin.AddrOfPinnedObject(), (uint)sat.RowPitch(mipWidth), 0);
                    }
                    slice++;
                }
            }

            var desc = new Texture2DDescription(format, (uint)sat.Width, (uint)sat.Height, (uint)slices, mips,
                BindFlags.ShaderResource, ResourceUsage.Immutable, CpuAccessFlags.None, 1, 0, ResourceOptionFlags.None);
            SatelliteArray = gpu.Device.CreateTexture2D(desc, init);
        }
        finally
        {
            foreach (var p in pins) p.Free();
        }

        SatelliteView = gpu.Device.CreateShaderResourceView(SatelliteArray);
        TileIndexTexture = gpu.Device.CreateTexture2D(index, Format.R16_UInt, (uint)tiles.Columns, (uint)tiles.Rows);
        TileIndexView = gpu.Device.CreateShaderResourceView(TileIndexTexture);
        SatelliteTiles = tiles;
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
        TileIndexView?.Dispose();
        TileIndexTexture?.Dispose();
        SatelliteView?.Dispose();
        SatelliteArray?.Dispose();
        HeightView.Dispose();
        HeightTexture.Dispose();
    }
}
