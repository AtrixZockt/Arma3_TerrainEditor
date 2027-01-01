using System.Numerics;
using System.Runtime.InteropServices;
using DiGii.TerrainStudio.Terrain;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>What the viewport shows, set by the UI.</summary>
public sealed class ViewSettings
{
    public bool ShowSatellite { get; set; } = true;
    public bool ShowGrid { get; set; }
    public bool ShowObjects { get; set; } = true;
    public bool ShowWater { get; set; } = true;

    /// <summary>The surfaces of the roads, in 3D; a map draws them as lines.</summary>
    public bool ShowRoads { get; set; } = true;

    /// <summary>The grass and other plants on the ground, in 3D and where that is not coloured by something else.</summary>
    public bool ShowPlants { get; set; } = true;

    /// <summary>Metres up to which these are drawn, if the terrain has them that far.</summary>
    public float PlantDistance { get; set; } = 65f;

    /// <summary>Real models; off draws every object as its box (the first, cheapest view).</summary>
    public bool ShowModels { get; set; } = true;

    /// <summary>Size on screen (radius in pixels) from which an object gets its finest LOD; each halving steps one LOD down.</summary>
    public float ModelDetail { get; set; } = 200f;

    /// <summary>Objects smaller than this radius in pixels are not drawn.</summary>
    public float MinObjectPixels { get; set; } = 1f;

    /// <summary>Buildings are drawn up to this distance; plants and rocks to a share of it.</summary>
    public float ObjectDrawDistance { get; set; } = 3000f;

    /// <summary>Metres up to which the sun throws shadows, in 3D; 0 for none. From high above they reach further.</summary>
    public float ShadowDistance { get; set; }

    /// <summary>Multiplies the share plants, rocks and small things get of that distance.</summary>
    public float SmallObjects { get; set; } = 1f;

    /// <summary>How far the ground keeps its finest mesh, in widths of a chunk.</summary>
    public float GroundDetail { get; set; } = 1.25f;

    public float SeaLevel { get; set; }

    /// <summary>Direction towards the sun (Arma axes).</summary>
    public Vector3 SunDirection { get; set; } = DayLight.Usual.ToSun;

    /// <summary>The light of the sun, and that from all around; 1 is the usual.</summary>
    public Vector3 SunLight { get; set; } = Vector3.One;
    public Vector3 SkyLight { get; set; } = Vector3.One;

    /// <summary>Maps are lit from the north-west; from the south hills would look like hollows.</summary>
    public static Vector3 MapSun { get; } = Vector3.Normalize(new Vector3(-1, 1.4f, 1));

    public Vector3 SkyColor { get; set; } = DayLight.Usual.Air;

    /// <summary>Haze per metre beyond <see cref="FogStart"/>; keeps a 10 km view clear but with depth.</summary>
    public float FogDensity { get; set; } = 1f / 40000f;

    /// <summary>Distance in metres where haze begins.</summary>
    public float FogStart { get; set; } = 2000f;

    /// <summary>What the ground is coloured by.</summary>
    public GroundColour Ground { get; set; }

    /// <summary>The colours of <see cref="GroundColour.Height"/> and <see cref="GroundColour.Slope"/>.</summary>
    public IReadOnlyList<GroundStop> GroundStops { get; set; } = [];

    /// <summary>Metres from one contour line to the next, each fifth is stronger; 0 for none.</summary>
    public float ContourStep { get; set; }

    /// <summary>On a map: every object as a coloured shape, not only those too small to recognise.</summary>
    public bool MapShapes { get; set; }

    /// <summary>On a map: size on screen (radius in pixels) from which an object is drawn as its model.</summary>
    public float MapModelPixels { get; set; } = 5f;

    /// <summary>With the surfaces: the borders of the tiles, coloured by how many surfaces each holds.</summary>
    public bool ShowTiles { get; set; }

    /// <summary>The satellite picture takes on the colour of what was painted by hand.</summary>
    public bool PaintSatellite { get; set; } = true;

    /// <summary>With the satellite picture: the game's grain over it, and close to the eye the surfaces, where the scene has them.</summary>
    public bool AsInGame { get; set; } = true;

    /// <summary>The surfaces close to the eye are lit as rough as they are, in 3D.</summary>
    public bool GroundRelief { get; set; }

    /// <summary>Metres from the eye to which the surfaces show fully, and from which on only the satellite picture does. As Altis and Stratis have them.</summary>
    public (float Full, float None) SurfacesTo { get; set; } = (15, 65);

    /// <summary>On a map: no shape gets smaller than this (pixels), so single houses are still found from far out.</summary>
    public float MinShapePixels { get; set; } = 1.6f;

    /// <summary>Move, rotate or scale handles drawn over everything; null for none.</summary>
    public GizmoState? Gizmo { get; set; }

    /// <summary>How far everything that is not highlighted steps back into the dark, from 0 to 1.</summary>
    public float Dim { get; set; }

    /// <summary>Brush or cursor ring on the ground; radius 0 hides it.</summary>
    public Vector3 CursorPosition { get; set; }
    public float CursorRadius { get; set; }
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal unsafe struct FrameConstants
{
    public Matrix4x4 ViewProj;
    public Vector3 CameraPos; public float Time;
    public Vector3 SunDir; public float HeightCell;
    public Vector2 HeightTexSize; public float TerrainSize; public float SeaLevel;
    public Vector4 SatGrid;
    public Vector4 SatInfo;
    public Vector4 FogColor;
    public Vector4 Cursor;
    public Vector4 Options;
    public Vector4 Map;     // x metres per pixel (0: perspective), y smallest shape in pixels, z contour step, w ground colour
    public fixed float Ramp[4 * GroundStop.Most]; // rgb, value; unused ones repeat the last
    public Vector4 Mask;    // x pixels per side, y metres per pixel, z metres one picture covers
    public fixed float SurfaceColour[4 * SurfaceMask.MostSurfaces]; // rgb, whether it has a picture
    public fixed float SatelliteColour[4 * SurfaceMask.MostSurfaces]; // rgb, whether it is known
    public Vector4 Painted; // x: the satellite picture takes on what was painted; y: as in the game, z and w: where the surfaces fade
    public Vector4 Dim;     // x: how far what is not highlighted is darkened
    public fixed float ShadowFrom[16 * ShadowMaps.Count]; // the map to each picture of the shadows
    public Vector4 ShadowTexel, ShadowBias; // of each picture
    public Vector4 Shadows; // x: whether there are any, y: how far they reach, z: one pixel of a picture as a share of it; w: the ground shows its relief
    public Vector4 SunLight, SkyLight; // rgb
}

[StructLayout(LayoutKind.Sequential, Pack = 4)]
internal unsafe struct SectionConstants
{
    public Vector4 Color;
    public Vector4 Flags; // x textured, y alpha mode, z multi material, w a plant on the ground
    public fixed float StageColor[4 * 7];
    public fixed float StageUv[4 * 7];
    public fixed float StageOffset[4 * 7];
}

/// <summary>Draws a <see cref="TerrainScene"/> into a <see cref="RenderTarget"/>.</summary>
public sealed class SceneRenderer : IDisposable
{
    private readonly GpuDevice gpu;
    private readonly ShaderProgram terrainProgram, objectProgram, modelProgram, waterProgram, roadProgram;
    private readonly ID3D11PixelShader cutOutShadow;
    private readonly ID3D11Buffer constants, shadowConstants, sectionConstants;
    private readonly ID3D11RasterizerState rasterShadow;
    private readonly ID3D11DepthStencilState depthShadow;
    private readonly ID3D11SamplerState shadowSampler;
    private ShadowMaps? shadows;
    private readonly ID3D11Buffer patchVertices, patchIndices;
    private readonly (int Start, int Count)[] lodRanges;
    private readonly ID3D11Buffer boxVertices, boxIndices, plantVertices, plantIndices;
    private readonly int boxIndexCount, plantIndexCount;
    private readonly ID3D11Buffer waterVertices;
    private ID3D11Buffer? chunkInstances;
    private int chunkCapacity;
    private readonly ID3D11RasterizerState rasterNoCull;
    private readonly ID3D11DepthStencilState depthWrite, depthRead;
    private readonly ID3D11BlendState opaque, alphaBlend;
    private readonly ID3D11SamplerState linearClamp, satelliteSampler, modelSampler;
    private GpuSection? lastSection;
    private readonly GizmoRenderer gizmos;
    private ID3D11Buffer? singleInstance, singleId;
    private ID3D11ShaderResourceView? singleInstanceView;
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();

    public SceneRenderer(GpuDevice gpu)
    {
        this.gpu = gpu;
        var d = gpu.Device;

        terrainProgram = ShaderProgram.Create(d, "Terrain.hlsl", new[]
        {
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("CHUNK", 0, Format.R32G32_Float, 0, 1, InputClassification.PerInstanceData, 1),
        });
        objectProgram = ShaderProgram.Create(d, "Objects.hlsl", new[]
        {
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("INSTANCE", 0, Format.R32_UInt, 0, 1, InputClassification.PerInstanceData, 1),
        });
        modelProgram = ShaderProgram.Create(d, "Model.hlsl", new[]
        {
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("NORMAL", 0, Format.R32G32B32_Float, 12, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 24, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("TEXCOORD", 1, Format.R32G32_Float, 32, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("INSTANCE", 0, Format.R32_UInt, 0, 1, InputClassification.PerInstanceData, 1),
        });
        cutOutShadow = ShaderProgram.PixelOnly(d, "Model.hlsl", "PSShadow");
        waterProgram = ShaderProgram.Create(d, "Water.hlsl", new[]
        {
            new InputElementDescription("POSITION", 0, Format.R32G32B32_Float, 0, 0, InputClassification.PerVertexData, 0),
        });

        roadProgram = ShaderProgram.Create(d, "Road.hlsl", new[]
        {
            new InputElementDescription("POSITION", 0, Format.R32G32_Float, 0, 0, InputClassification.PerVertexData, 0),
            new InputElementDescription("TEXCOORD", 0, Format.R32G32_Float, 8, 0, InputClassification.PerVertexData, 0),
        });

        constants = d.CreateBuffer((uint)Marshal.SizeOf<FrameConstants>(), BindFlags.ConstantBuffer);
        shadowConstants = d.CreateBuffer((uint)Marshal.SizeOf<FrameConstants>(), BindFlags.ConstantBuffer);
        sectionConstants = d.CreateBuffer((uint)Marshal.SizeOf<SectionConstants>(), BindFlags.ConstantBuffer);

        patchVertices = d.CreateBuffer(Meshes.PatchVertices(), BindFlags.VertexBuffer);
        patchIndices = d.CreateBuffer(Meshes.PatchIndices(out lodRanges), BindFlags.IndexBuffer);

        var (bv, bi) = Meshes.Box();
        boxVertices = d.CreateBuffer(bv, BindFlags.VertexBuffer);
        boxIndices = d.CreateBuffer(bi, BindFlags.IndexBuffer);
        boxIndexCount = bi.Length;
        var (pv, pi) = Meshes.Plant();
        plantVertices = d.CreateBuffer(pv, BindFlags.VertexBuffer);
        plantIndices = d.CreateBuffer(pi, BindFlags.IndexBuffer);
        plantIndexCount = pi.Length;

        waterVertices = d.CreateBuffer(new float[18], BindFlags.VertexBuffer, ResourceUsage.Default);

        rasterNoCull = d.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { DepthClipEnable = true, MultisampleEnable = true });
        depthWrite = d.CreateDepthStencilState(DepthStencilDescription.DepthReverseZ);
        depthRead = d.CreateDepthStencilState(DepthStencilDescription.DepthReadReverseZ);
        opaque = d.CreateBlendState(BlendDescription.Opaque);
        alphaBlend = d.CreateBlendState(Over);
        linearClamp = d.CreateSamplerState(SamplerDescription.LinearClamp);
        satelliteSampler = d.CreateSamplerState(new SamplerDescription(Filter.Anisotropic, TextureAddressMode.Clamp, 0, 8, ComparisonFunction.Never, 0, float.MaxValue));
        modelSampler = d.CreateSamplerState(new SamplerDescription(Filter.Anisotropic, TextureAddressMode.Wrap, 0, 8, ComparisonFunction.Never, 0, float.MaxValue));
        rasterShadow = d.CreateRasterizerState(new RasterizerDescription(CullMode.None, FillMode.Solid) { DepthClipEnable = false, SlopeScaledDepthBias = 1.5f });
        depthShadow = d.CreateDepthStencilState(DepthStencilDescription.Default);
        shadowSampler = d.CreateSamplerState(new SamplerDescription(Filter.ComparisonMinMagLinearMipPoint, TextureAddressMode.Clamp, 0, 1, ComparisonFunction.LessEqual, 0, float.MaxValue));
        gizmos = new GizmoRenderer(gpu);
    }

    /// <summary>
    /// Colours over what is there, by their alpha. Alpha itself adds up, so what was solid stays solid; Vortice's
    /// NonPremultiplied multiplies it by itself and leaves water, glass and road edges see-through in the finished picture.
    /// </summary>
    internal static BlendDescription Over => new(Blend.SourceAlpha, Blend.InverseSourceAlpha, Blend.One, Blend.InverseSourceAlpha);

    /// <summary>Terrain chunks drawn in the last frame, for the statistics overlay.</summary>
    public int LastTerrainChunks { get; private set; }

    /// <summary>Model triangles drawn in the last frame.</summary>
    public long LastModelTriangles { get; private set; }

    /// <summary>Model triangles drawn for the shadows of the last frame.</summary>
    public long LastShadowTriangles { get; private set; }

    public void Render(RenderTarget target, Camera camera, TerrainScene? scene, ViewSettings view)
    {
        var ctx = gpu.Context;
        ctx.ClearState();
        LastShadowTriangles = 0;
        var frame = scene is null ? default : Constants(camera, scene, view, camera.ViewProjection((float)target.Width / target.Height), target.Height);
        if (scene is not null && view.ShadowDistance > 0 && !camera.IsMap)
        {
            DrawShadows(scene, camera, view, ref frame, target.Width, target.Height);
            ctx.ClearState();
        }
        ctx.OMSetRenderTargets(target.ColorView, target.DepthView);
        ctx.RSSetViewport(0, 0, target.Width, target.Height);
        ctx.RSSetState(rasterNoCull);
        var sky = view.SkyColor * (1 - 0.66f * view.Dim);
        ctx.ClearRenderTargetView(target.ColorView, new Color4(sky.X, sky.Y, sky.Z, 1f));
        ctx.ClearDepthStencilView(target.DepthView, DepthStencilClearFlags.Depth, 0f, 0); // reverse-Z: far is 0

        if (scene is not null)
        {
            var viewProj = frame.ViewProj;
            ctx.UpdateSubresource(in frame, constants);
            ctx.VSSetConstantBuffer(0, constants);
            ctx.PSSetConstantBuffer(0, constants);
            if (frame.Shadows.X > 0)
            {
                ctx.PSSetShaderResource(20, shadows!.View);
                ctx.PSSetSampler(6, shadowSampler);
            }
            ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);

            var frustum = new Frustum(viewProj);
            DrawTerrain(scene, camera, frustum, target.Height, view);
            LastModelTriangles = 0;
            var objects = scene.Objects;
            if (view.ShowRoads && !camera.IsMap && scene.Roads is { Vertices: not null } roads) DrawRoads(scene, roads, frustum);
            bool drawObjects = view.ShowObjects && objects.InstanceView is not null;
            if (drawObjects)
            {
                float pixelsPerMeter = camera.IsMap ? target.Height / camera.MapHeight : target.Height * 0.5f / MathF.Tan(camera.FieldOfView * 0.5f);
                objects.Prepare(camera.Position, frustum, pixelsPerMeter, view, camera.IsMap);
                DrawModels(objects, blended: false);
                DrawBoxes(objects);
            }
            LastPlants = 0;
            if (view.ShowPlants && view.PlantDistance > 0 && !camera.IsMap && view.Ground is GroundColour.Satellite or GroundColour.Textures) DrawPlants(scene, camera, frustum, target.Height, view);
            if (view.ShowWater && scene.World.Heights.MinHeight < view.SeaLevel)
                DrawWater(scene, camera.IsMap);
            if (drawObjects)
            {
                ctx.PSSetShaderResource(11, scene.HeightView); // how deep ponds are
                ctx.PSSetSampler(1, linearClamp);
                DrawModels(objects, blended: true);
            }
            if (view.Gizmo is { } gizmo)
            {
                ctx.VSSetConstantBuffer(0, constants);
                ctx.PSSetConstantBuffer(0, constants);
                gizmos.Draw(gizmo, camera, target.Height);
            }
        }

        target.Resolve(ctx);
    }

    /// <summary>What the sun sees around the camera, one picture after the other. Leaves in the constants what the shaders need to find it.</summary>
    private unsafe void DrawShadows(TerrainScene scene, Camera camera, ViewSettings view, ref FrameConstants frame, int width, int height)
    {
        var ctx = gpu.Context;
        shadows ??= new ShadowMaps(gpu.Device);
        var at = camera.Position;
        float above = MathF.Max(0, at.Y - MathF.Max(view.SeaLevel, scene.World.Heights.Sample(at.X, at.Z)));
        float pixelsPerMeter = height * 0.5f / MathF.Tan(camera.FieldOfView * 0.5f);
        var slices = ShadowMaps.Slices(camera, (float)width / height, frame.SunDir, view.ShadowDistance, above);
        frame.Shadows = new(1, ShadowMaps.Reach(view.ShadowDistance, above), 1f / ShadowMaps.Size, frame.Shadows.W);
        var one = frame;
        for (int i = 0; i < slices.Length; i++)
        {
            var (from, texel, depth) = slices[i];
            fixed (float* to = frame.ShadowFrom) ((Matrix4x4*)to)[i] = from;
            frame.ShadowTexel[i] = texel;
            frame.ShadowBias[i] = (0.02f + texel * 0.5f) / depth;

            one.ViewProj = from;
            ctx.UpdateSubresource(in one, shadowConstants);
            ctx.OMSetRenderTargets((ID3D11RenderTargetView)null!, shadows.Targets[i]);
            ctx.ClearDepthStencilView(shadows.Targets[i], DepthStencilClearFlags.Depth, 1f, 0);
            ctx.RSSetViewport(0, 0, ShadowMaps.Size, ShadowMaps.Size);
            ctx.RSSetState(rasterShadow);
            ctx.VSSetConstantBuffer(0, shadowConstants);
            ctx.PSSetConstantBuffer(0, shadowConstants);
            ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
            var sun = new Frustum(from);
            DrawTerrain(scene, camera, sun, height, view, shadow: true);
            if (!view.ShowObjects || scene.Objects.InstanceView is null) continue;
            var casters = shadows.Casters[i];
            scene.Objects.ChooseCasters(casters, at, sun, pixelsPerMeter, view, texel);
            if (casters.Draws.Count > 0) DrawCasters(scene.Objects, casters);
        }
    }

    private void DrawCasters(ObjectSet objects, ShadowCasters casters)
    {
        var ctx = gpu.Context;
        BeginModels(objects.InstanceView!, blended: false);
        ctx.OMSetDepthStencilState(depthShadow);
        ctx.PSSetShader(null);
        bool cutting = false;
        foreach (var draw in casters.Draws)
        {
            if (objects.Models.Get(draw.Model) is not { } model) continue;
            var lod = model.Lods[draw.Lod];
            ctx.IASetVertexBuffers(0, new[] { model.Vertices, casters.IdBuffer! }, new uint[] { (uint)Objects.MeshVertex.Size, 4 }, new uint[] { 0, 0 });
            ctx.IASetIndexBuffer(model.Indices, Format.R32_UInt, 0);
            foreach (var section in lod.Sections)
            {
                if (section.Alpha is AlphaMode.Blend or AlphaMode.Water) continue; // glass and water let the sun through
                bool cut = section.Alpha != AlphaMode.Opaque;
                if (cut || lastSection is null) SetSection(section);
                if (cut != cutting) ctx.PSSetShader((cutting = cut) ? cutOutShadow : null);
                ctx.DrawIndexedInstanced(section.IndexCount, (uint)draw.Count, section.FirstIndex, lod.BaseVertex, (uint)draw.Start);
                LastShadowTriangles += section.IndexCount / 3 * (long)draw.Count;
            }
        }
    }

    private unsafe FrameConstants Constants(Camera camera, TerrainScene scene, ViewSettings view, Matrix4x4 viewProj, int viewHeight)
    {
        var h = scene.World.Heights;
        var tiles = scene.SatelliteTiles;
        var c = new FrameConstants
        {
            ViewProj = viewProj,
            // A map is looked at from everywhere above it: so far up that all of it is seen from straight above.
            CameraPos = camera.IsMap ? camera.Position with { Y = 1e7f } : camera.Position,
            Time = (float)clock.Elapsed.TotalSeconds,
            SunDir = Vector3.Normalize(view.SunDirection),
            HeightCell = h.CellSize,
            HeightTexSize = new Vector2(h.SamplesX, h.SamplesZ),
            TerrainSize = h.SizeX,
            SeaLevel = view.SeaLevel,
            SatGrid = tiles is null ? default : new Vector4(tiles.FirstTileWest, tiles.FirstTileNorth, tiles.TileStep, tiles.TileWorldSize),
            SatInfo = new Vector4(tiles?.Columns ?? 0, tiles?.Rows ?? 0, scene.HasSatellite && view.ShowSatellite ? 1 : 0, view.ShowGrid ? 1 : 0),
            FogColor = new Vector4(view.SkyColor, camera.IsMap ? 0 : view.FogDensity),
            Cursor = new Vector4(view.CursorPosition, view.CursorRadius),
            Options = new Vector4(view.ObjectDrawDistance, 0.35f, Math.Max(10f, h.CellSize * 4), view.FogStart),
            Dim = new Vector4(view.Dim, 0, 0, 0),
            SunLight = new Vector4(view.SunLight, 0),
            SkyLight = new Vector4(view.SkyLight, 0),
            Shadows = new Vector4(0, 0, 0, view.GroundRelief && !camera.IsMap && scene.ReliefView is not null ? 1 : 0),
            Map = new Vector4(camera.IsMap ? camera.MapHeight / viewHeight : 0, view.MinShapePixels, view.ContourStep, GroundOf(scene, view)),
        };
        for (int i = 0; i < GroundStop.Most && view.GroundStops.Count > 0; i++)
        {
            var stop = view.GroundStops[Math.Min(i, view.GroundStops.Count - 1)];
            (c.Ramp[i * 4], c.Ramp[i * 4 + 1], c.Ramp[i * 4 + 2], c.Ramp[i * 4 + 3]) = (stop.Colour.X, stop.Colour.Y, stop.Colour.Z, stop.Value);
        }
        if (scene is { Mask: { } painted, SatelliteColours: { } colours } && view.PaintSatellite && GroundOf(scene, view) is 0 or 3)
        {
            c.Mask = new(painted.Size, painted.Resolution, 4, 0);
            c.Painted.X = 1;
            for (int s = 0; s < Math.Min(painted.Surfaces.Count, colours.Count); s++)
                if (colours[s] is { } rgb)
                    (c.SatelliteColour[s * 4], c.SatelliteColour[s * 4 + 1], c.SatelliteColour[s * 4 + 2], c.SatelliteColour[s * 4 + 3]) = (rgb.X, rgb.Y, rgb.Z, 1);
        }
        bool game = view.AsInGame && GroundOf(scene, view) == 0 && scene is { Mask: not null, MiddleView: not null };
        if (game) (c.Painted.Y, c.Painted.Z, c.Painted.W) = (1, view.SurfacesTo.Full, view.SurfacesTo.None);
        if (game || GroundOf(scene, view) > 2)
        {
            c.Mask = new(scene.Mask!.Size, scene.Mask.Resolution, 4, !game && view.ShowTiles ? scene.Mask.Tiles.StepPx * scene.Mask.Resolution : 0);
            for (int s = 0; s < scene.Mask.Surfaces.Count; s++)
            {
                var of = scene.Mask.Surfaces[s];
                bool picture = (game || view.Ground == GroundColour.Textures) && s < scene.SurfaceTextures?.Data.Count;
                var rgb = picture ? scene.SurfaceTextures!.Mean[s] : new Vector3(of.Red, of.Green, of.Blue) / 255;
                (c.SurfaceColour[s * 4], c.SurfaceColour[s * 4 + 1], c.SurfaceColour[s * 4 + 2], c.SurfaceColour[s * 4 + 3]) = (rgb.X, rgb.Y, rgb.Z, picture && scene.SurfaceTextures!.Data[s] is not null ? 1 : 0);
            }
        }
        return c;
    }

    private static float GroundOf(TerrainScene scene, ViewSettings view) => view.Ground switch
    {
        GroundColour.Surfaces or GroundColour.Textures => scene.Mask is null ? 0 : (float)view.Ground,
        _ => view.GroundStops.Count > 0 ? (float)view.Ground : 0,
    };

    private void DrawTerrain(TerrainScene scene, Camera camera, Frustum frustum, int viewHeight, ViewSettings view, bool shadow = false)
    {
        var ctx = gpu.Context;
        var h = scene.World.Heights;
        float chunkWorld = TerrainScene.ChunkCells * h.CellSize;
        float skirt = Math.Max(10f, h.CellSize * 4);

        // Visible chunks, sorted into detail levels by distance.
        var perLod = new List<Vector2>[lodRanges.Length];
        for (int l = 0; l < perLod.Length; l++) perLod[l] = new List<Vector2>();
        for (int r = 0; r < scene.ChunksZ; r++)
        {
            for (int c = 0; c < scene.ChunksX; c++)
            {
                int k = c + r * scene.ChunksX;
                var min = new Vector3(c * chunkWorld, scene.ChunkMin[k] - skirt, r * chunkWorld);
                var max = new Vector3((c + 1) * chunkWorld, scene.ChunkMax[k], (r + 1) * chunkWorld);
                if (!frustum.Intersects(min, max)) continue;
                // On a map the distance at which a pixel would cover as much.
                float dist = camera.IsMap ? camera.MapHeight : Vector3.Distance(Vector3.Clamp(camera.Position, min, max), camera.Position);
                int lod = 0;
                float limit = chunkWorld * view.GroundDetail;
                while (lod < lodRanges.Length - 1 && dist > limit) { lod++; limit *= 2; }
                perLod[lod].Add(new Vector2(c * TerrainScene.ChunkCells, r * TerrainScene.ChunkCells));
            }
        }

        int total = perLod.Sum(l => l.Count);
        LastTerrainChunks = total;
        if (total == 0) return;
        if (chunkInstances is null || chunkCapacity < total)
        {
            chunkInstances?.Dispose();
            chunkCapacity = Math.Max(total, scene.ChunksX * scene.ChunksZ);
            chunkInstances = gpu.Device.CreateBuffer((uint)(chunkCapacity * 8), BindFlags.VertexBuffer, ResourceUsage.Dynamic, CpuAccessFlags.Write);
        }
        var map = ctx.Map(chunkInstances, MapMode.WriteDiscard);
        unsafe
        {
            var dst = new Span<Vector2>((void*)map.DataPointer, chunkCapacity);
            int n = 0;
            foreach (var list in perLod)
                foreach (var v in list)
                    dst[n++] = v;
        }
        ctx.Unmap(chunkInstances);

        terrainProgram.Bind(ctx);
        ctx.IASetVertexBuffers(0, new[] { patchVertices, chunkInstances }, new uint[] { 12, 8 }, new uint[] { 0, 0 });
        ctx.IASetIndexBuffer(patchIndices, Format.R16_UInt, 0);
        ctx.VSSetShaderResource(0, scene.HeightView);
        if (shadow)
        {
            ctx.PSSetShader(null);
            ctx.OMSetDepthStencilState(depthShadow);
            DrawChunks();
            return;
        }
        ctx.PSSetShaderResource(0, scene.HeightView);
        if (scene.SatelliteView is not null)
        {
            ctx.PSSetShaderResource(1, scene.SatelliteView);
            ctx.PSSetShaderResource(2, scene.TileIndexView!);
        }
        if (scene.MaskView is not null) ctx.PSSetShaderResource(3, scene.MaskView);
        if (scene.TileFillView is not null) ctx.PSSetShaderResource(5, scene.TileFillView);
        if (scene.SurfaceView is not null) ctx.PSSetShaderResource(4, scene.SurfaceView);
        if (scene.MiddleView is not null) ctx.PSSetShaderResource(6, scene.MiddleView);
        if (scene.ReliefView is not null) ctx.PSSetShaderResource(7, scene.ReliefView);
        ctx.VSSetSampler(0, linearClamp);
        ctx.PSSetSampler(0, linearClamp);
        ctx.PSSetSampler(1, satelliteSampler);
        ctx.PSSetSampler(2, modelSampler);
        ctx.OMSetDepthStencilState(depthWrite);
        ctx.OMSetBlendState(opaque);

        DrawChunks();

        void DrawChunks()
        {
            uint first = 0;
            for (int l = 0; l < perLod.Length; l++)
            {
                int count = perLod[l].Count;
                if (count == 0) continue;
                ctx.DrawIndexedInstanced((uint)lodRanges[l].Count, (uint)count, (uint)lodRanges[l].Start, 0, first);
                first += (uint)count;
            }
        }
    }

    /// <summary>Road surfaces, blended over the ground before anything stands on it.</summary>
    private void DrawRoads(TerrainScene scene, RoadSurfaces roads, Frustum frustum)
    {
        var ctx = gpu.Context;
        roadProgram.Bind(ctx);
        ctx.IASetVertexBuffers(0, new[] { roads.Vertices! }, new uint[] { 16 }, new uint[] { 0 });
        ctx.IASetIndexBuffer(roads.Indices!, Format.R32_UInt, 0);
        ctx.VSSetShaderResource(0, scene.HeightView);
        ctx.PSSetShaderResource(0, scene.HeightView);
        ctx.VSSetSampler(0, linearClamp);
        ctx.PSSetSampler(0, linearClamp);
        ctx.PSSetSampler(2, modelSampler);
        ctx.OMSetDepthStencilState(depthRead);
        ctx.OMSetBlendState(alphaBlend);
        var h = scene.World.Heights;
        foreach (var part in roads.Parts)
        {
            if (!frustum.Intersects(new(part.Min.X, h.MinHeight, part.Min.Y), new(part.Max.X, h.MaxHeight, part.Max.Y))) continue;
            if (!roads.Roads.Library.TryGetValue(part.Type, out var type) || (part.End ? type.EndTexture : type.Texture) is not { } path) continue;
            if (scene.Objects.Models.Texture(path, 2048) is not { } texture) continue;
            ctx.PSSetShaderResource(1, texture);
            ctx.DrawIndexed(part.Count, part.Start, 0);
        }
    }

    /// <summary>Real models: opaque and cut-out sections, or (after the water) the blended ones such as glass.</summary>
    private void DrawModels(ObjectSet objects, bool blended)
    {
        if (objects.Draws.Count == 0 || objects.IdBuffer is null) return;
        BeginModels(objects.InstanceView!, blended);
        foreach (var draw in objects.Draws)
        {
            var model = objects.Models.Get(draw.Model);
            if (model is null || (blended && !model.HasBlend)) continue;
            DrawModel(model, model.Lods[draw.Lod], objects.IdBuffer, draw.Count, draw.Start, blended);
        }
    }

    /// <summary>Plants drawn on the ground in the last frame.</summary>
    public int LastPlants { get; private set; }

    private void DrawPlants(TerrainScene scene, Camera camera, in Frustum frustum, int viewHeight, ViewSettings view)
    {
        var plants = scene.Plants;
        plants.Prepare(camera.Position, frustum, viewHeight * 0.5f / MathF.Tan(camera.FieldOfView * 0.5f), view.PlantDistance, view.ModelDetail);
        if (plants.Draws.Count == 0 || plants.IdBuffer is null) return;
        BeginModels(plants.InstanceView!, blended: false, onGround: true);
        if (scene.SatelliteView is not null)
        {
            gpu.Context.VSSetShaderResource(9, scene.SatelliteView);
            gpu.Context.VSSetShaderResource(10, scene.TileIndexView!);
        }
        gpu.Context.VSSetSampler(0, linearClamp);
        foreach (var draw in plants.Draws)
        {
            var model = plants.Models.Get(draw.Model)!;
            DrawModel(model, model.Lods[draw.Lod], plants.IdBuffer, draw.Count, draw.Start, blended: false);
            LastPlants += draw.Count;
        }
    }

    private bool onGround;

    /// <param name="onGround">They are plants on the ground: lit as it is, and lower towards the end of their reach.</param>
    private void BeginModels(ID3D11ShaderResourceView instances, bool blended, bool onGround = false)
    {
        this.onGround = onGround;
        var ctx = gpu.Context;
        modelProgram.Bind(ctx);
        ctx.VSSetShaderResource(0, instances);
        ctx.VSSetConstantBuffer(1, sectionConstants);
        ctx.PSSetConstantBuffer(1, sectionConstants);
        ctx.PSSetSampler(0, modelSampler);
        ctx.OMSetDepthStencilState(blended ? depthRead : depthWrite);
        ctx.OMSetBlendState(blended ? alphaBlend : opaque);
        lastSection = null;
    }

    private void DrawModel(GpuModel model, GpuLod lod, ID3D11Buffer idBuffer, int count, int start, bool blended)
    {
        var ctx = gpu.Context;
        ctx.IASetVertexBuffers(0, new[] { model.Vertices, idBuffer }, new uint[] { (uint)Objects.MeshVertex.Size, 4 }, new uint[] { 0, 0 });
        ctx.IASetIndexBuffer(model.Indices, Format.R32_UInt, 0);
        foreach (var section in lod.Sections)
        {
            if ((section.Alpha is AlphaMode.Blend or AlphaMode.Water) != blended) continue;
            SetSection(section);
            ctx.DrawIndexedInstanced(section.IndexCount, (uint)count, section.FirstIndex, lod.BaseVertex, (uint)start);
            LastModelTriangles += section.IndexCount / 3 * (long)count;
        }
    }

    /// <summary>
    /// Draws one model alone in its own axes, for thumbnails: its finest LOD on a transparent background,
    /// no terrain, water or fog. The picture's colours are premultiplied by its alpha (edges are
    /// blended with the transparent black background by the multisampling).
    /// </summary>
    internal void RenderModels(RenderTarget target, Camera camera, IReadOnlyList<GpuModel> models, Vector3 sunDirection)
    {
        var ctx = gpu.Context;
        ctx.ClearState();
        ctx.OMSetRenderTargets(target.ColorView, target.DepthView);
        ctx.RSSetViewport(0, 0, target.Width, target.Height);
        ctx.RSSetState(rasterNoCull);
        ctx.ClearRenderTargetView(target.ColorView, new Color4(0f, 0f, 0f, 0f));
        ctx.ClearDepthStencilView(target.DepthView, DepthStencilClearFlags.Depth, 0f, 0);

        float aspect = (float)target.Width / target.Height;
        var c = new FrameConstants
        {
            ViewProj = camera.ViewProjection(aspect),
            CameraPos = camera.Position,
            SunDir = Vector3.Normalize(sunDirection),
            FogColor = Vector4.Zero, // density 0: no fog
            SunLight = Vector4.One,
            SkyLight = Vector4.One,
            Options = new Vector4(float.MaxValue, 0.35f, 0, float.MaxValue),
        };
        ctx.UpdateSubresource(in c, constants);
        ctx.VSSetConstantBuffer(0, constants);
        ctx.PSSetConstantBuffer(0, constants);
        ctx.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);

        if (singleInstanceView is null)
        {
            var one = new ObjectInstance
            {
                Row0 = new Vector4(1, 0, 0, 0),
                Row1 = new Vector4(0, 1, 0, 0),
                Row2 = new Vector4(0, 0, 1, 0),
            };
            var desc = new BufferDescription((uint)ObjectInstance.Size, BindFlags.ShaderResource, ResourceUsage.Default,
                CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, ObjectInstance.Size);
            singleInstance = gpu.Device.CreateBuffer(new[] { one }, desc);
            singleInstanceView = gpu.Device.CreateShaderResourceView(singleInstance, new ShaderResourceViewDescription
            {
                Format = Format.Unknown,
                ViewDimension = Vortice.Direct3D.ShaderResourceViewDimension.Buffer,
                Buffer = new BufferShaderResourceView { FirstElement = 0, NumElements = 1 },
            });
            singleId = gpu.Device.CreateBuffer(new uint[] { 0 }, BindFlags.VertexBuffer, ResourceUsage.Immutable);
        }

        BeginModels(singleInstanceView, blended: false);
        foreach (var model in models) DrawModel(model, model.Lods[0], singleId!, 1, 0, blended: false);
        if (models.Any(m => m.HasBlend))
        {
            BeginModels(singleInstanceView, blended: true);
            foreach (var model in models)
                if (model.HasBlend) DrawModel(model, model.Lods[0], singleId!, 1, 0, blended: true);
        }
        target.Resolve(ctx);
    }

    private unsafe void SetSection(GpuSection section)
    {
        if (lastSection is { } last && last.Texture == section.Texture && last.Color == section.Color && last.Alpha == section.Alpha && last.Layers == section.Layers)
            return;
        lastSection = section;
        var ctx = gpu.Context;
        var c = new SectionConstants
        {
            Color = section.Color,
            Flags = new Vector4(section.Texture is null ? 0 : 1, (float)section.Alpha, section.Layers is null ? 0 : 1, onGround ? 1 : 0),
        };
        if (section.Texture is not null) ctx.PSSetShaderResource(1, section.Texture);
        if (section.Layers is { } layers)
        {
            for (int i = 0; i < layers.Length && i < 7; i++)
            {
                var st = layers[i];
                Put(c.StageColor, i, st.Color);
                Put(c.StageUv, i, st.Uv);
                Put(c.StageOffset, i, st.Offset);
                if (st.Texture is not null) ctx.PSSetShaderResource((uint)(2 + i), st.Texture);
            }
        }
        ctx.UpdateSubresource(in c, sectionConstants);

        static void Put(float* array, int i, Vector4 v)
        {
            array[i * 4] = v.X; array[i * 4 + 1] = v.Y; array[i * 4 + 2] = v.Z; array[i * 4 + 3] = v.W;
        }
    }

    /// <summary>Objects whose model is not drawn (still loading, unreadable, or real models off): boxes and plant shapes.</summary>
    private void DrawBoxes(ObjectSet objects)
    {
        if (objects.LastBoxes == 0 || objects.IdBuffer is null) return;
        var ctx = gpu.Context;
        objectProgram.Bind(ctx);
        ctx.VSSetShaderResource(0, objects.InstanceView!);
        ctx.OMSetDepthStencilState(depthWrite);
        ctx.OMSetBlendState(opaque);
        if (objects.PlantBoxCount > 0)
        {
            ctx.IASetVertexBuffers(0, new[] { plantVertices, objects.IdBuffer }, new uint[] { 24, 4 }, new uint[] { 0, 0 });
            ctx.IASetIndexBuffer(plantIndices, Format.R16_UInt, 0);
            ctx.DrawIndexedInstanced((uint)plantIndexCount, (uint)objects.PlantBoxCount, 0, 0, (uint)objects.PlantBoxStart);
        }
        if (objects.BoxCount > 0)
        {
            ctx.IASetVertexBuffers(0, new[] { boxVertices, objects.IdBuffer }, new uint[] { 24, 4 }, new uint[] { 0, 0 });
            ctx.IASetIndexBuffer(boxIndices, Format.R16_UInt, 0);
            ctx.DrawIndexedInstanced((uint)boxIndexCount, (uint)objects.BoxCount, 0, 0, (uint)objects.BoxStart);
        }
    }

    private void DrawWater(TerrainScene scene, bool map)
    {
        var ctx = gpu.Context;
        float s = scene.World.Heights.SizeX;
        float a = map ? 0 : -2 * s, b = map ? s : 3 * s; // a map ends where the terrain ends
        var quad = new float[] { a, 0, a, a, 0, b, b, 0, b, a, 0, a, b, 0, b, b, 0, a };
        ctx.UpdateSubresource(quad, waterVertices);
        waterProgram.Bind(ctx);
        ctx.IASetVertexBuffers(0, new[] { waterVertices }, new uint[] { 12 }, new uint[] { 0 });
        ctx.PSSetShaderResource(0, scene.HeightView);
        ctx.PSSetSampler(0, linearClamp);
        ctx.OMSetDepthStencilState(depthRead);
        ctx.OMSetBlendState(alphaBlend);
        ctx.Draw(6, 0);
    }

    public void Dispose()
    {
        gizmos.Dispose();
        shadows?.Dispose();
        shadowSampler.Dispose();
        depthShadow.Dispose();
        rasterShadow.Dispose();
        shadowConstants.Dispose();
        cutOutShadow.Dispose();
        singleInstanceView?.Dispose();
        singleInstance?.Dispose();
        singleId?.Dispose();
        chunkInstances?.Dispose();
        modelSampler.Dispose();
        satelliteSampler.Dispose();
        linearClamp.Dispose();
        alphaBlend.Dispose();
        opaque.Dispose();
        depthRead.Dispose();
        depthWrite.Dispose();
        rasterNoCull.Dispose();
        waterVertices.Dispose();
        plantIndices.Dispose();
        plantVertices.Dispose();
        boxIndices.Dispose();
        boxVertices.Dispose();
        patchIndices.Dispose();
        patchVertices.Dispose();
        sectionConstants.Dispose();
        constants.Dispose();
        waterProgram.Dispose();
        roadProgram.Dispose();
        modelProgram.Dispose();
        objectProgram.Dispose();
        terrainProgram.Dispose();
    }
}
