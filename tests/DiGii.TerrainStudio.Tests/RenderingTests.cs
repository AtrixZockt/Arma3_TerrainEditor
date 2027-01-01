using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

public class RenderingTests
{
    [Fact]
    public void Camera_ray_through_a_pixel_projects_back_onto_that_pixel()
    {
        var camera = new Camera { Position = new Vector3(1000, 200, 500), Yaw = 0.7f, Pitch = -0.4f };
        foreach (var (px, py) in new[] { (100f, 50f), (640f, 360f), (1200f, 700f) })
        {
            var dir = camera.RayDirection(px, py, 1280, 720);
            var point = camera.Position + dir * 350f;
            var screen = camera.WorldToScreen(point, 1280, 720);
            Assert.NotNull(screen);
            Assert.Equal(px, screen.Value.X, 0.05f);
            Assert.Equal(py, screen.Value.Y, 0.05f);
        }
    }

    [Fact]
    public void Camera_heading_follows_the_compass_and_east_is_on_the_right()
    {
        var camera = new Camera { Yaw = 0, Pitch = 0 };
        Assert.Equal(Vector3.UnitZ, camera.Forward);           // heading 0 looks north
        Assert.Equal(Vector3.UnitX, camera.Right);             // with east to the right
        camera.Yaw = MathF.PI / 2;
        Assert.Equal(1f, camera.Forward.X, 1e-5f);             // heading 90 looks east
        Assert.Equal(90f, camera.HeadingDegrees, 1e-3f);
    }

    [Fact]
    public void Object_picker_hits_the_box_and_reads_heading_and_scale()
    {
        var world = new TerrainWorld("t", new HeightField(4, 4, 10, new float[16]));
        int model = world.Models.GetOrAdd(@"a3\structures_f\mil\cargo\cargo_house_v1_f.p3d");
        world.Models[model].BoundsMin = new Vector3(-3, -2, -4);
        world.Models[model].BoundsMax = new Vector3(3, 2, 4);
        // Turned to heading 90 (forward = east), standing at (20, 2, 20).
        var t = Matrix4x4.CreateRotationY(MathF.PI / 2) * Matrix4x4.CreateTranslation(20, 2, 20);
        world.Objects.Add(new WorldObject(7, model, t));

        var hit = ObjectPicker.Pick(world, new Vector3(20, 50, 20), -Vector3.UnitY, 1000);
        Assert.NotNull(hit);
        Assert.Equal(0, hit.Value.Index);
        Assert.Equal(46f, hit.Value.Distance, 0.01f);           // top of the box at y = 4

        Assert.Null(ObjectPicker.Pick(world, new Vector3(30, 50, 20), -Vector3.UnitY, 1000)); // 10 m east: misses
        Assert.Equal(90f, ObjectPicker.Heading(t), 0.01f);
        Assert.Equal(1f, ObjectPicker.Scale(t), 1e-4f);
        Assert.Equal(0f, ObjectPicker.Tilt(t), 0.01f);
    }

    [Fact]
    public void Renders_a_terrain_into_a_shared_texture()
    {
        GpuDevice gpu;
        try { gpu = GpuDevice.Create(); }
        catch (Exception e) { Assert.Skip("No Direct3D 11 device: " + e.Message); return; }

        using (gpu)
        {
            // A 2.56 km island: a round hill rising from 20 m deep water.
            const int n = 256;
            var h = new float[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    float dx = (i - n / 2f) / (n / 4f), dz = (j - n / 2f) / (n / 4f);
                    h[i + j * n] = 120f * MathF.Exp(-(dx * dx + dz * dz)) - 20f;
                }
            var world = new TerrainWorld("island", new HeightField(n, n, 10, h));
            int model = world.Models.GetOrAdd(@"a3\structures_f\households\house_big_01\i_house_big_01_v1_f.p3d");
            world.Models[model].BoundsMin = new Vector3(-8, -5, -8);
            world.Models[model].BoundsMax = new Vector3(8, 5, 8);
            world.Objects.Add(new WorldObject(1, model, Matrix4x4.CreateTranslation(1280, 105, 1280)));

            using var scene = new TerrainScene(gpu, world, null);
            using var renderer = new SceneRenderer(gpu);
            using var target = RenderTarget.Create(gpu, 320, 180, shared: true);
            Assert.NotEqual(IntPtr.Zero, target.SharedHandle);

            var camera = new Camera();
            camera.LookAt(new Vector3(1280, 100, 1280), 0.3f, -0.6f, 2500);
            var view = new ViewSettings();
            target.KeyedMutex!.AcquireSync(0, 5000);
            renderer.Render(target, camera, scene, view);
            var pixels = target.ReadPixels(gpu);
            target.KeyedMutex.ReleaseSync(0);

            Assert.True(renderer.LastTerrainChunks > 0);
            // The middle of the image is the hill, not the cleared sky.
            int centre = (90 * 320 + 160) * 4;
            var sky = view.SkyColor * 255f;
            float diff = MathF.Abs(pixels[centre + 2] - sky.X) + MathF.Abs(pixels[centre + 1] - sky.Y) + MathF.Abs(pixels[centre] - sky.Z);
            Assert.True(diff > 30, $"centre pixel looks like sky: {pixels[centre + 2]},{pixels[centre + 1]},{pixels[centre]}");
            var colours = new HashSet<int>();
            for (int k = 0; k < pixels.Length; k += 4)
                colours.Add(pixels[k] | pixels[k + 1] << 8 | pixels[k + 2] << 16);
            Assert.True(colours.Count > 200, $"only {colours.Count} colours: the terrain is not shaded");
        }
    }

    /// <summary>Where two surfaces meet, their pictures run into each other without light or dark rims.</summary>
    [Fact]
    public void Borders_of_surfaces_have_no_rims()
    {
        GpuDevice gpu;
        try { gpu = GpuDevice.Create(); }
        catch (Exception e) { Assert.Skip("No Direct3D 11 device: " + e.Message); return; }
        using (gpu)
        {
            var world = new TerrainWorld("flat", new HeightField(64, 64, 10, [.. Enumerable.Repeat(5f, 64 * 64)]));
            var pixels = new byte[640 * 640];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)(i % 640 < 320 ? 0 : 1);
            var mask = new SurfaceMask(640, 1, new TileLayout(512, 32, 480, 2, 0), [new("dark", null, "a", 1, 0, 0), new("light", null, "b", 2, 0, 0)], pixels);
            // Two pictures of one colour each, one much brighter than the other.
            static byte[][] Plain(byte v) { var p = new byte[16 * 16 * 4]; Array.Fill(p, v); return [BlockEncoder.Encode(p, 16, 16, BlockFormat.Bc1)]; }
            var textures = new SurfaceTextures(16, 1, [Plain(140), Plain(250)], [new Vector3(140 / 255f), new Vector3(250 / 255f)], []);
            using var scene = new TerrainScene(gpu, world, null);
            scene.SetSurfaces(mask, textures);
            scene.SetMiddle(16, Plain(128)); // without the grain nothing looks as in the game
            using var renderer = new SceneRenderer(gpu);
            using var target = RenderTarget.Create(gpu, 400, 60);
            var camera = new Camera();
            camera.LookAt(new Vector3(320, 5, 320), 0, -1.5f, 6);
            renderer.Render(target, camera, scene, new ViewSettings { AsInGame = true });
            var shown = target.ReadPixels(gpu);
            var row = Enumerable.Range(0, 400).Select(x => (int)shown[(x + 30 * 400) * 4 + 1]).ToArray();
            Assert.InRange(row.Max() - row.Min(), 0, 12); // both as bright as the ground below them, and so is all between
        }
    }

    /// <summary>A surface whose relief leans towards the sun is brighter than a level one, and darker leaning away from it.</summary>
    [Fact]
    public void The_relief_of_a_surface_is_lit_by_the_sun()
    {
        GpuDevice gpu;
        try { gpu = GpuDevice.Create(); }
        catch (Exception e) { Assert.Skip("No Direct3D 11 device: " + e.Message); return; }
        using (gpu)
        {
            var world = new TerrainWorld("flat", new HeightField(64, 64, 10, [.. Enumerable.Repeat(5f, 64 * 64)]));
            static byte[][] Picture(byte red, byte green, byte blue, byte alpha, BlockFormat format)
            {
                var p = new byte[16 * 16 * 4];
                for (int i = 0; i < p.Length; i += 4) (p[i], p[i + 1], p[i + 2], p[i + 3]) = (red, green, blue, alpha);
                return [BlockEncoder.Encode(p, 16, 16, format)];
            }
            using var renderer = new SceneRenderer(gpu);
            using var target = RenderTarget.Create(gpu, 60, 60);
            var camera = new Camera();
            camera.LookAt(new Vector3(320, 5, 320), 0, -1.5f, 6);
            int Light(byte[][]? relief, bool shown = true)
            {
                var mask = new SurfaceMask(640, 1, new TileLayout(512, 32, 480, 2, 0), [new("ground", null, "a", 1, 0, 0)], new byte[640 * 640]);
                using var scene = new TerrainScene(gpu, world, null);
                scene.SetSurfaces(mask, new SurfaceTextures(16, 1, [Picture(150, 150, 150, 255, BlockFormat.Bc1)], [new Vector3(150 / 255f)], []) { Reliefs = new(16, 1, [relief]) });
                renderer.Render(target, camera, scene, new ViewSettings { Ground = GroundColour.Textures, GroundRelief = shown });
                return target.ReadPixels(gpu)[(30 * 60 + 30) * 4 + 1];
            }

            // The sun stands in the south-west. Alpha says how far the ground leans west, green how far north.
            int level = Light(null);
            Assert.InRange(Light(Picture(90, 128, 255, 128, BlockFormat.Bc3)), level - 3, level + 3);
            Assert.InRange(Light(Picture(90, 128, 255, 200, BlockFormat.Bc3), shown: false), level - 1, level + 1); // drawn without a graphics card it rounds otherwise
            Assert.True(Light(Picture(90, 128, 255, 170, BlockFormat.Bc3)) > level + 3);
            Assert.True(Light(Picture(90, 128, 255, 86, BlockFormat.Bc3)) < level - 15);
            Assert.True(Light(Picture(90, 86, 255, 128, BlockFormat.Bc3)) > level + 2);
            Assert.True(Light(Picture(90, 170, 255, 128, BlockFormat.Bc3)) < level - 12);
        }
    }
}
