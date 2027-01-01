using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The shadows of the sun in the scene.</summary>
public class ShadowTests
{
    private const int W = 480, H = 270;

    /// <summary>A cube 4 m wide on level ground, under the sun of the scene: its shadow lies north-east of it.</summary>
    private static TerrainWorld Cube()
    {
        var world = new TerrainWorld("flat", new HeightField(128, 128, 20, Enumerable.Repeat(5f, 128 * 128).ToArray()));
        int model = world.Models.GetOrAdd(@"a3\test\cube.p3d");
        (world.Models[model].BoundsMin, world.Models[model].BoundsMax) = (new(-2), new(2));
        world.Objects.Add(new WorldObject(1, model, Matrix4x4.CreateTranslation(1280, 7, 1280)));
        return world;
    }

    private static readonly Vector3 InShadow = new(1282.8f, 5, 1281), InSun = new(1284.5f, 5, 1276);

    [Fact]
    public void Things_throw_shadows_away_from_the_sun_and_only_where_they_are_wanted()
    {
        GpuDevice gpu;
        try { gpu = GpuDevice.Create(); }
        catch (Exception e) { Assert.Skip("No Direct3D 11 device: " + e.Message); return; }
        using (gpu)
        {
            using var scene = new TerrainScene(gpu, Cube(), null, new ModelRenderingTests.CubeAssets());
            using var renderer = new SceneRenderer(gpu);
            using var target = RenderTarget.Create(gpu, W, H);
            var camera = new Camera();
            var view = new ViewSettings();
            byte[] Draw(float distance)
            {
                view.ShadowDistance = distance;
                renderer.Render(target, camera, scene, view);
                scene.Objects.Models.LoadWanted();
                renderer.Render(target, camera, scene, view);
                return target.ReadPixels(gpu);
            }
            int Light(byte[] px, Vector3 at)
            {
                var p = camera.WorldToScreen(at, W, H)!.Value;
                int k = ((int)p.Y * W + (int)p.X) * 4;
                return px[k] + px[k + 1] + px[k + 2];
            }

            // From near and from high up, where other pictures of the shadows are used.
            foreach (var (pitch, away) in new[] { (-1.2f, 20f), (-1.0f, 60f), (-1.3f, 150f) })
            {
                camera.LookAt(new(1280, 5, 1280), 4f, pitch, away);
                var (without, with) = (Draw(0), Draw(200));
                Assert.InRange(Light(with, InShadow), 1, Light(without, InShadow) * 0.6f);
                Assert.Equal(Light(without, InSun), Light(with, InSun));
                Assert.True(renderer.LastShadowTriangles > 0);
                // Level ground throws none on itself, near or far: all that got darker is the shadow and the sides of the cube.
                int darker = Enumerable.Range(0, W * H).Count(k => with[k * 4 + 1] < without[k * 4 + 1] - 2);
                float metre = H / (2 * away * MathF.Tan(camera.FieldOfView / 2));
                Assert.InRange(darker, 1, 60 * metre * metre + 30);
            }

            // High above the middle of nowhere, and looking to the horizon: nothing changes.
            foreach (var (pitch, away) in new[] { (-0.9f, 700f), (-0.05f, 40f) })
            {
                camera.LookAt(new(700, 5, 700), 3.6f, pitch, away);
                Assert.Equal(0, Draw(0).Zip(Draw(200)).Count(p => Math.Abs(p.First - p.Second) > 2));
            }

            // Hidden with its layer, further off than they reach, and on a map: no shadow.
            camera.LookAt(new(1280, 5, 1280), 4f, -0.15f, 90);
            Assert.True(Light(Draw(200), InShadow) < Light(Draw(0), InShadow));
            Assert.Equal(Light(Draw(0), InShadow), Light(Draw(30), InShadow));
            camera.LookDown(1280, 1280, 40);
            Assert.Equal(Draw(0), Draw(200));
            Assert.Equal(0, renderer.LastShadowTriangles);
        }
    }

    [Fact]
    public void The_pictures_cover_the_view_and_move_by_whole_pixels()
    {
        var sun = new ViewSettings().SunDirection;
        var camera = new Camera { Position = new(500, 60, 700), Yaw = 0.7f, Pitch = -0.4f };
        var made = ShadowMaps.Slices(camera, 16 / 9f, sun, 300, 0);
        Assert.Equal(ShadowMaps.Count, made.Length);
        for (int i = 1; i < made.Length; i++) Assert.True(made[i].Texel > made[i - 1].Texel);

        // Everything in view up to where shadows end is in one of them, corners too.
        foreach (float far in new[] { 0.5f, 15, 60, 200, 299 })
            foreach (var (x, y) in new[] { (0f, 0f), (1599f, 899f), (800f, 450f), (1599f, 0f) })
            {
                var ray = camera.RayDirection(x, y, 1600, 900);
                var at = new Vector4(camera.Position + ray * (far / Vector3.Dot(ray, camera.Forward)), 1);
                Assert.Contains(made, s => Vector4.Transform(at, s.FromSun) is var p && MathF.Abs(p.X) < 1 && MathF.Abs(p.Y) < 1 && p.Z is > 0 and < 1);
            }

        // The camera a little further: a fixed place lands on the same spot of a pixel, so its shadow does not flicker.
        var place = new Vector4(510, 4, 712, 1);
        camera.Position += new Vector3(3.37f, 0, 1.91f);
        var moved = ShadowMaps.Slices(camera, 16 / 9f, sun, 300, 0);
        for (int i = 0; i < made.Length; i++)
        {
            Assert.Equal(made[i].Texel, moved[i].Texel);
            var step = (Vector4.Transform(place, moved[i].FromSun) - Vector4.Transform(place, made[i].FromSun)) * (ShadowMaps.Size / 2f);
            Assert.InRange(MathF.Abs(step.X - MathF.Round(step.X)), 0, 0.02f);
            Assert.InRange(MathF.Abs(step.Y - MathF.Round(step.Y)), 0, 0.02f);
        }
    }
}
