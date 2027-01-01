using System.Numerics;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

public class ModelReaderTests
{
    private const string Drive = @"E:\PDrive";

    [Fact]
    public void Procedural_textures_become_plain_colours_and_paths_are_normalised()
    {
        var (file, color) = ModelAssetReader.Texture("#(argb,8,8,3)color(0.5,0.25,1,0.8,CO)");
        Assert.Null(file);
        Assert.Equal(new Vector4(0.5f, 0.25f, 1f, 0.8f), color);

        var (none, grey) = ModelAssetReader.Texture("#(ai,64,64,1)fresnel(2.6,3.3)");
        Assert.Null(none);
        Assert.Equal(1f, grey.W);

        var (path, white) = ModelAssetReader.Texture("/a3/structures_f/data/roof/roof01_4x4_co.paa");
        Assert.Equal(@"a3\structures_f\data\roof\roof01_4x4_co.paa", path);
        Assert.Equal(Vector4.One, white);

        Assert.True(MeshSection.IsAlphaTexture(@"a3\plants_f\_polyplane\data\polyplane_oleaeuropaea_l1_ca.paa"));
        Assert.True(MeshSection.IsAlphaTexture(@"a3\plants_f\tree\data\t_oleae1s_f_mlod_can.paa"));
        Assert.False(MeshSection.IsAlphaTexture(@"a3\rocks_f\data\stone_small_co.paa"));
    }

    [Fact]
    public void Reads_a_house_with_multi_materials_from_the_project_drive()
    {
        if (!Directory.Exists(Path.Combine(Drive, @"a3\structures_f\households\house_big02")))
        {
            Assert.Skip("Arma 3 data not unpacked on " + Drive);
            return;
        }
        var drive = new ProjectDrive(Drive);
        var reader = new ModelAssetReader(drive);
        const string house = @"a3\structures_f\households\house_big02\i_house_big_02_v2_f.p3d";
        var mesh = reader.LoadMesh(house);

        Assert.Equal(5, mesh.Lods.Count);
        Assert.True(mesh.Lods.Zip(mesh.Lods.Skip(1)).All(p => p.First.Resolution < p.Second.Resolution), "finest LOD first");
        Assert.Equal(15_500, mesh.Lods[0].Triangles);

        // The walls and roof: Arma's multi material, four layers blended by a mask on the second UV set.
        var multi = mesh.Lods[0].Sections.Where(s => s.Layers is not null).ToList();
        Assert.Equal(2, multi.Count);
        var roof = multi.Single(s => s.Material!.EndsWith("multi2.rvmat", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(MeshSection.LayerStages, roof.Layers!.Length);
        Assert.Equal(@"a3\structures_f\data\roof\roof01_4x4_co.paa", roof.Layers[1].Texture);
        Assert.EndsWith("_mask.paa", roof.Layers[4].Texture);
        Assert.Equal(1, roof.Layers[4].UvSet);
        Assert.Equal(0, roof.Layers[1].UvSet);
        // Windows see-through, the rest not.
        Assert.Contains(mesh.Lods[0].Sections, s => s.HasAlpha && s.Texture!.Contains("window_set_ca"));

        // The drawn vertices share the space of the box the model header gives (and the WRP places): they lie
        // inside it, touching it across the house. The header box also holds the LODs not drawn, so it can be larger.
        var info = new ModelInfo(house);
        ModelBoundsReader.Read(info, drive);
        var lo = info.BoundsMin!.Value;
        var hi = info.BoundsMax!.Value;
        Assert.True(Vector3.Min(mesh.BoundsMin, lo - new Vector3(0.05f)) == lo - new Vector3(0.05f), $"{mesh.BoundsMin} outside {lo}");
        Assert.True(Vector3.Max(mesh.BoundsMax, hi + new Vector3(0.05f)) == hi + new Vector3(0.05f), $"{mesh.BoundsMax} outside {hi}");
        Assert.Equal(lo.X, mesh.BoundsMin.X, 0.01f);
        Assert.Equal(hi.X, mesh.BoundsMax.X, 0.01f);
    }

    [Fact]
    public void Colour_textures_of_materials_are_found_and_hidden_faces_left_out()
    {
        if (!Directory.Exists(Path.Combine(Drive, @"a3\structures_f\walls")))
        {
            Assert.Skip("Arma 3 data not unpacked on " + Drive);
            return;
        }
        var reader = new ModelAssetReader(new ProjectDrive(Drive));

        // The wall's accessories keep their colour texture in the material, not on the faces.
        var wall = reader.LoadMesh(@"a3\structures_f\walls\city_8m_f.p3d");
        Assert.Contains(wall.Lods[0].Sections, s => s.Texture == @"a3\structures_f\walls\data\city_walls_accessories_co.paa");

        // The mark of a part has neither texture nor material here: no grey section is left. The part itself, the wire, is there.
        var fence = reader.LoadMesh(@"a3\structures_f\walls\new_wiredfence_10m_f.p3d");
        Assert.All(fence.Lods[0].Sections, s => Assert.True(s.Texture is not null || s.Layers is not null));
        Assert.Contains(fence.Lods[0].Sections, s => s.HasAlpha);
        Assert.Empty(fence.MissingParts);

        // Still water: its textures are bumps and noise, so none of them is its picture.
        var pond = Assert.Single(reader.LoadMesh(@"a3\structures_f_enoch\water\pond_big_01.p3d").Lods[0].Sections);
        Assert.True(pond.Water);
        Assert.Null(pond.Texture);

        // Textures: larger mip levels than asked for are left out.
        var stone = ModelAssetReader.ReadTexture(Path.Combine(Drive, @"a3\rocks_f\data\stone_small_co.paa"), 1024);
        Assert.Equal(TextureFormat.Bc1, stone.Format);
        Assert.Equal(1024, stone.Width);
        Assert.Equal(9, stone.Mips.Count); // 1024 down to 4
        Assert.Equal(1024 / 4 * 8, stone.RowPitch(0));
    }
}

public class ModelRenderingTests
{
    /// <summary>A cube per LOD, each in its own plain colour, so a picture shows which LOD was drawn.</summary>
    internal sealed class CubeAssets : IModelAssets
    {
        public static readonly Vector4[] LodColors = { new(1, 0, 0, 1), new(0, 1, 0, 1), new(0, 0, 1, 1) };
        public int MeshReads;
        public string[] Missing = [];

        public ModelMesh LoadMesh(string modelPath)
        {
            Interlocked.Increment(ref MeshReads);
            if (modelPath.Contains("broken")) throw new InvalidDataException("unreadable P3D: test");
            return new ModelMesh(modelPath, LodColors.Select((c, i) => Cube(2f, c, i + 1)).ToList()) { MissingParts = Missing };
        }

        public TextureImage LoadTexture(string texturePath, int maxSize) => throw new FileNotFoundException(texturePath);

        private static MeshLod Cube(float half, Vector4 color, float resolution)
        {
            var vertices = new List<MeshVertex>();
            var indices = new List<uint>();
            foreach (var n in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ })
            {
                var u = MathF.Abs(n.Y) > 0.5f ? Vector3.UnitX : Vector3.UnitY;
                var v = Vector3.Cross(n, u);
                uint b = (uint)vertices.Count;
                foreach (var (a, c) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                    vertices.Add(new MeshVertex((n + u * a + v * c) * half, n, Vector2.Zero, Vector2.Zero));
                indices.AddRange(new[] { b, b + 1, b + 2, b, b + 2, b + 3 });
            }
            return new MeshLod(resolution, vertices.ToArray(), indices.ToArray(),
                new[] { new MeshSection(0, indices.Count, null, color) });
        }
    }

    private static (TerrainWorld World, int Model) World(string modelPath)
    {
        var world = new TerrainWorld("flat", new HeightField(256, 256, 10, new float[256 * 256]));
        int model = world.Models.GetOrAdd(modelPath);
        world.Models[model].BoundsMin = new Vector3(-2);
        world.Models[model].BoundsMax = new Vector3(2);
        world.Objects.Add(new WorldObject(1, model, Matrix4x4.CreateTranslation(1280, 2, 1280)));
        return (world, model);
    }

    private static GpuDevice? Gpu()
    {
        try { return GpuDevice.Create(); }
        catch (Exception) { return null; }
    }

    /// <summary>Red, green and blue of the middle pixel.</summary>
    private static (int R, int G, int B) Centre(byte[] bgra, int width, int height)
    {
        int k = (height / 2 * width + width / 2) * 4;
        return (bgra[k + 2], bgra[k + 1], bgra[k]);
    }

    [Fact]
    public void Objects_are_drawn_as_their_models_with_the_LOD_that_fits_their_size()
    {
        using var gpu = Gpu();
        if (gpu is null) { Assert.Skip("No Direct3D 11 device"); return; }

        var (world, _) = World(@"a3\test\cube.p3d");
        var assets = new CubeAssets();
        using var scene = new TerrainScene(gpu, world, null, assets);
        using var renderer = new SceneRenderer(gpu);
        using var target = RenderTarget.Create(gpu, 320, 180);
        var view = new ViewSettings { ModelDetail = 20 };
        var camera = new Camera();
        var cube = new Vector3(1280, 2, 1280);

        // Before the model has loaded, the object is a box; the frame asks for the model.
        camera.LookAt(cube, 0.3f, -0.3f, 15);
        renderer.Render(target, camera, scene, view);
        Assert.Equal(1, scene.Objects.LastDrawn);
        scene.Objects.Models.LoadWanted();
        Assert.Equal(1, scene.Objects.Models.Loaded);

        renderer.Render(target, camera, scene, view);
        Assert.Equal(0, scene.Objects.LastBoxes);
        Assert.Equal(1, scene.Objects.DrawCount);
        Assert.Equal(0, scene.Objects.Draws[0].Lod);
        var (r, g, b) = Centre(target.ReadPixels(gpu), 320, 180);
        Assert.True(r > 2 * g && r > 2 * b, $"close up the finest (red) LOD should show: {r},{g},{b}");

        // Further away: coarser LODs, down to the last.
        camera.LookAt(cube, 0.3f, -0.3f, 40);
        renderer.Render(target, camera, scene, view);
        Assert.Equal(1, scene.Objects.Draws[0].Lod);
        camera.LookAt(cube, 0.3f, -0.3f, 150);
        renderer.Render(target, camera, scene, view);
        Assert.Equal(2, scene.Objects.Draws[0].Lod);

        // Smaller than a pixel: not drawn at all.
        camera.LookAt(cube, 0.3f, -0.3f, 900);
        renderer.Render(target, camera, scene, view);
        Assert.Equal(0, scene.Objects.LastDrawn);

        // Selected: tinted orange.
        scene.Objects.SetHighlight(0, true);
        camera.LookAt(cube, 0.3f, -0.3f, 15);
        renderer.Render(target, camera, scene, view);
        var (hr, hg, _) = Centre(target.ReadPixels(gpu), 320, 180);
        Assert.True(hg > g + 40, $"the selected object should be tinted: {hr},{hg} against {r},{g}");

        // Real models switched off: a box again, and nothing more is read.
        view.ShowModels = false;
        renderer.Render(target, camera, scene, view);
        Assert.Equal(1, scene.Objects.LastBoxes);
        Assert.Equal(0, scene.Objects.DrawCount);
        Assert.Equal(1, assets.MeshReads);
    }

    [Fact]
    public void A_model_that_cannot_be_read_stays_a_box_and_is_reported()
    {
        using var gpu = Gpu();
        if (gpu is null) { Assert.Skip("No Direct3D 11 device"); return; }

        var (world, _) = World(@"a3\test\broken.p3d");
        using var scene = new TerrainScene(gpu, world, null, new CubeAssets());
        using var renderer = new SceneRenderer(gpu);
        using var target = RenderTarget.Create(gpu, 320, 180);
        var camera = new Camera();
        camera.LookAt(new Vector3(1280, 2, 1280), 0.3f, -0.3f, 15);
        var view = new ViewSettings();

        renderer.Render(target, camera, scene, view);
        scene.Objects.Models.LoadWanted();
        renderer.Render(target, camera, scene, view);

        Assert.Equal(1, scene.Objects.Models.FailedCount);
        Assert.Equal(1, scene.Objects.LastBoxes);
        Assert.Contains(scene.Objects.Models.Problems, p => p.Contains("broken.p3d") && p.Contains("unreadable"));
    }

    [Fact]
    public void A_model_without_its_parts_is_drawn_and_loaded_again_when_files_came()
    {
        using var gpu = Gpu();
        if (gpu is null) { Assert.Skip("No Direct3D 11 device"); return; }

        var (world, _) = World(@"a3\test\cube.p3d");
        var assets = new CubeAssets { Missing = [@"a3\test\door.p3d"] };
        using var scene = new TerrainScene(gpu, world, null, assets);
        using var renderer = new SceneRenderer(gpu);
        using var target = RenderTarget.Create(gpu, 320, 180);
        var camera = new Camera();
        camera.LookAt(new Vector3(1280, 2, 1280), 0.3f, -0.3f, 15);
        var view = new ViewSettings();
        void Frame() { renderer.Render(target, camera, scene, view); scene.Objects.Models.LoadWanted(); renderer.Render(target, camera, scene, view); }

        Frame();
        Assert.Equal((0, 0, 1), (scene.Objects.LastBoxes, scene.Objects.Models.FailedCount, scene.Objects.Models.Loaded));
        Assert.Contains(scene.Objects.Models.Problems, p => p.Contains("cube.p3d lacks parts") && p.Contains("door.p3d"));
        long bytes = scene.Objects.Models.GpuBytes;

        assets.Missing = [];
        scene.Objects.Models.Retry();
        Frame();
        Assert.Equal((0, 1, 2, bytes), (scene.Objects.LastBoxes, scene.Objects.Models.Loaded, assets.MeshReads, scene.Objects.Models.GpuBytes));
        scene.Objects.Models.Retry(); // whole now: nothing to do again
        Frame();
        Assert.Equal(2, assets.MeshReads);
    }

    [Fact]
    public void Loader_threads_bring_in_models_without_being_waited_for()
    {
        using var gpu = Gpu();
        if (gpu is null) { Assert.Skip("No Direct3D 11 device"); return; }

        var (world, _) = World(@"a3\test\cube.p3d");
        using var scene = new TerrainScene(gpu, world, null, new CubeAssets());
        using var renderer = new SceneRenderer(gpu);
        using var target = RenderTarget.Create(gpu, 320, 180);
        var camera = new Camera();
        camera.LookAt(new Vector3(1280, 2, 1280), 0.3f, -0.3f, 15);
        var view = new ViewSettings();
        using var arrived = new ManualResetEventSlim();
        scene.Objects.Models.Changed += arrived.Set;

        renderer.Render(target, camera, scene, view); // asks for the model; the loader threads take it from here
        Assert.True(arrived.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken), "no model arrived from the loader threads");
        renderer.Render(target, camera, scene, view);
        Assert.Equal(0, scene.Objects.LastBoxes);
        Assert.Equal(0, scene.Objects.Models.Waiting);
    }

    /// <summary>One wall facing south whose texture goes from see-through on one side to solid on the other.</summary>
    private sealed class FadingAssets : IModelAssets
    {
        public ModelMesh LoadMesh(string modelPath)
        {
            MeshVertex V(float x, float y) => new(new Vector3(x, y, 0), -Vector3.UnitZ, new Vector2((x + 2) / 4, (y + 2) / 4), Vector2.Zero);
            return new ModelMesh(modelPath, [new MeshLod(1, [V(-2, -2), V(2, -2), V(2, 2), V(-2, 2)], [0, 1, 2, 0, 2, 3],
                [new MeshSection(0, 6, @"a3\test\fading_ca.paa", Vector4.One)])]);
        }

        public TextureImage LoadTexture(string texturePath, int maxSize)
        {
            var px = new byte[64 * 64 * 4];
            for (int k = 0; k < 64 * 64; k++)
                (px[k * 4], px[k * 4 + 1], px[k * 4 + 2], px[k * 4 + 3]) = (0, 200, 0, (byte)(k % 64 * 4));
            return new TextureImage(TextureFormat.Bgra8, 64, 64, [px]);
        }
    }

    /// <summary>A sheet of red water, so many metres above the middle of the model.</summary>
    private sealed class PondAssets(float above) : IModelAssets
    {
        public ModelMesh LoadMesh(string modelPath)
        {
            MeshVertex V(float x, float z) => new(new Vector3(x, above, z), Vector3.UnitY, Vector2.Zero, Vector2.Zero);
            return new ModelMesh(modelPath, [new MeshLod(1, [V(-9, -9), V(9, -9), V(9, 9), V(-9, 9)], [0, 1, 2, 0, 2, 3],
                [new MeshSection(0, 6, null, new Vector4(1, 0, 0, 4), Water: true)])]);
        }

        public TextureImage LoadTexture(string texturePath, int maxSize) => throw new InvalidOperationException("water has no picture");
    }

    [Fact]
    public void Ponds_are_clear_where_they_are_shallow()
    {
        using var gpu = Gpu();
        if (gpu is null) { Assert.Skip("No Direct3D 11 device"); return; }

        // The red of the middle of the picture, for water this far above the ground.
        (int Red, int Alpha) Middle(float above)
        {
            var (world, _) = World(@"a3\structures_f\water\test_pond_f.p3d");
            var at = world.Objects[0].Transform.Translation;
            using var scene = new TerrainScene(gpu, world, null, new PondAssets(world.Heights.Sample(at.X, at.Z) + above - at.Y));
            using var renderer = new SceneRenderer(gpu);
            using var target = RenderTarget.Create(gpu, 160, 90, samples: 4);
            var camera = new Camera();
            camera.LookAt(at, 0, -1.3f, 14);
            var view = new ViewSettings();
            renderer.Render(target, camera, scene, view);
            scene.Objects.Models.LoadWanted();
            renderer.Render(target, camera, scene, view);
            var px = target.ReadPixels(gpu);
            int k = (45 * 160 + 80) * 4;
            return (px[k + 2] - px[k + 1], px[k + 3]);
        }
        var (bare, shallow, deep) = (Middle(-1), Middle(0.3f), Middle(5));
        Assert.True(bare.Red < shallow.Red - 15 && shallow.Red < deep.Red - 15, $"{bare} {shallow} {deep}");
        Assert.All(new[] { bare, shallow, deep }, c => Assert.Equal(255, c.Alpha));
    }

    /// <summary>
    /// The window lays the finished picture over its own light background by the picture's alpha: anything below solid
    /// shows as a pale outline around leaves, or as water, glass and road edges that are too bright.
    /// </summary>
    [Theory]
    [InlineData(@"a3\plants_f\tree\t_test_f.p3d", 4)] // cut out
    [InlineData(@"a3\plants_f\tree\t_test_f.p3d", 1)]
    [InlineData(@"a3\structures_f\households\test_f.p3d", 4)] // blended
    public void The_finished_picture_is_solid_everywhere(string model, int samples)
    {
        using var gpu = Gpu();
        if (gpu is null) { Assert.Skip("No Direct3D 11 device"); return; }

        var (world, m) = World(model);
        Assert.Equal(model.Contains("plants_f"), world.Models[m].Category == ObjectCategory.Tree);
        using var scene = new TerrainScene(gpu, world, null, new FadingAssets());
        using var renderer = new SceneRenderer(gpu);
        using var target = RenderTarget.Create(gpu, 320, 180, samples: (uint)samples);
        var camera = new Camera();
        camera.LookAt(new Vector3(1280, 2, 1280), 0, -0.2f, 8);
        var view = new ViewSettings { Gizmo = new GizmoState { Mode = GizmoMode.Move, Origin = new Vector3(1280, 2, 1280) } };
        renderer.Render(target, camera, scene, view);
        scene.Objects.Models.LoadWanted();
        renderer.Render(target, camera, scene, view);
        Assert.Equal((0, 1), (scene.Objects.LastBoxes, scene.Objects.DrawCount));

        var px = target.ReadPixels(gpu);
        int green = 0, least = 255;
        for (int k = 0; k < px.Length; k += 4)
        {
            least = Math.Min(least, px[k + 3]);
            if (px[k + 1] > px[k] + 30 && px[k + 1] > px[k + 2] + 30) green++;
        }
        Assert.True(green > 1000, $"the wall is missing: {green} green pixels");
        Assert.True(least >= 254, $"alpha goes down to {least}");
    }
}
