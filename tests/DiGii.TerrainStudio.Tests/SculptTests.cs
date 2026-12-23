using System.Diagnostics;
using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Height brushes on layers: what each does to the ground, what they leave alone, undo, and importing the ground anew below them.</summary>
public class SculptTests
{
    private const string House = @"a3\structures_f\households\house.p3d", Pine = @"a3\plants_f\tree\t_pine.p3d";

    private static TerrainWorld World(Func<float, float, float> height, int samples = 256, float cell = 5)
    {
        var h = new float[samples * samples];
        for (int j = 0; j < samples; j++) for (int i = 0; i < samples; i++) h[i + j * samples] = height(i * cell, j * cell);
        var world = new TerrainWorld("Test", new HeightField(samples, samples, cell, h));
        world.HeightLayers.Add(new HeightLayer { Id = 1, Name = "By hand" });
        return world;
    }

    private static float Hills(float x, float z) => 40 + 12 * MathF.Sin(x / 60) + 9 * MathF.Cos(z / 47);

    private static ChangeHeights? Paint(TerrainWorld world, HeightBrush brush, double seconds, HeightProtection? protection = null, int layer = 0, ObjectIndex? index = null, params Vector2[] path)
    {
        var stroke = new HeightStroke(world, index ?? new ObjectIndex(world), brush, layer, protection);
        stroke.Begin(path[0]);
        int frames = Math.Max(1, (int)(seconds * 60));
        for (int f = 1; f <= frames; f++)
        {
            float at = path.Length > 1 ? (path.Length - 1) * f / (float)frames : 0;
            int k = Math.Min((int)at, Math.Max(0, path.Length - 2));
            stroke.Move(path.Length > 1 ? Vector2.Lerp(path[k], path[k + 1], at - k) : path[0], 1 / 60.0);
        }
        return stroke.Finish();
    }

    private static void Put(TerrainWorld world, string path, float x, float z, float half)
    {
        int m = world.Models.GetOrAdd(path);
        (world.Models[m].BoundsMin, world.Models[m].BoundsMax, world.Models[m].Center) = (new Vector3(-half), new Vector3(half), new Vector3(0, half, 0));
        world.Objects.Add(new WorldObject(world.NewObjectId(), m, Matrix4x4.CreateTranslation(x, world.Heights.SurfaceHeight(x, z) + half, z), 0));
    }

    [Fact]
    public void Raising_goes_up_at_its_speed_and_ends_at_the_edge()
    {
        var world = World((_, _) => 10);
        Paint(world, new HeightBrush { Radius = 50, Speed = 4 }, 2, path: new Vector2(600, 600));
        Assert.Equal(18, world.Heights[120, 120], 2);
        Assert.Equal(10, world.Heights[131, 120]);
        Assert.InRange(world.Heights[127, 120], 10.01f, 17.9f);
    }

    [Fact]
    public void The_limit_holds_however_often_the_brush_goes_over_it()
    {
        var world = World((_, _) => 10);
        Paint(world, new HeightBrush { Radius = 40, Speed = 20, Limit = 2 }, 6, null, 0, null, new(500, 600), new(700, 600), new(500, 600), new(700, 600));
        Assert.Equal(12, world.Heights.MaxHeight, 2);
        Assert.Equal(12, world.Heights[120, 120], 2);
    }

    [Fact]
    public void The_result_does_not_depend_on_the_frame_rate()
    {
        foreach (var tool in new[] { HeightTool.Raise, HeightTool.Flatten, HeightTool.Terrace, HeightTool.Roughen })
        {
            var (a, b) = (World(Hills), World(Hills));
            foreach (var (world, frames) in new[] { (a, 30), (b, 240) })
            {
                var s = new HeightStroke(world, new ObjectIndex(world), new HeightBrush { Tool = tool, Radius = 60 }, 0);
                s.Begin(new(600, 600));
                for (int f = 0; f < frames; f++) s.Move(new(600, 600), 1.0 / frames);
                s.Finish();
            }
            Assert.Equal(a.Heights[118, 122], b.Heights[118, 122], 1);
        }
    }

    [Fact]
    public void Flatten_reaches_the_height_where_the_stroke_began()
    {
        var world = World(Hills);
        float level = world.Heights.SurfaceHeight(600, 600);
        Paint(world, new HeightBrush { Tool = HeightTool.Flatten, Radius = 60, SoftEdge = 0.3f, Strength = 1 }, 3, path: new Vector2(600, 600));
        for (int i = 114; i <= 126; i++) Assert.Equal(level, world.Heights[i, 120], 2);

        world = World(Hills);
        Paint(world, new HeightBrush { Tool = HeightTool.Flatten, Radius = 60, SoftEdge = 0.3f, Strength = 1, Height = 45, Way = FlattenWay.OnlyFill }, 3, path: new Vector2(600, 600));
        for (int i = 114; i <= 126; i++) Assert.Equal(MathF.Max(45, Hills(i * 5, 600)), world.Heights[i, 120], 1);
    }

    [Fact]
    public void Smoothing_calms_the_ground_and_keeps_its_mean_height()
    {
        var world = World((x, z) => 20 + HeightStroke.Bumps(x / 12, z / 12, 3) * 4);
        float Rough() { float r = 0; for (int i = 112; i < 128; i++) r += MathF.Abs(world.Heights[i, 120] - (world.Heights[i - 1, 120] + world.Heights[i + 1, 120]) / 2); return r; }
        float Mean() { float r = 0; for (int j = 112; j < 128; j++) for (int i = 112; i < 128; i++) r += world.Heights[i, j]; return r / 256; }
        var (rough, mean) = (Rough(), Mean());
        Paint(world, new HeightBrush { Tool = HeightTool.Smooth, Radius = 80 }, 1, path: new Vector2(600, 600));
        Assert.True(Rough() < rough / 5);
        Assert.Equal(mean, Mean(), 0);
    }

    [Fact]
    public void A_ramp_is_an_even_slope_and_leaves_nothing_where_the_mouse_passed()
    {
        var world = World(Hills);
        var (a, b) = (new Vector2(400, 600), new Vector2(800, 600));
        var (low, high) = (world.Heights.SurfaceHeight(a.X, a.Y), world.Heights.SurfaceHeight(b.X, b.Y));
        var s = new HeightStroke(world, new ObjectIndex(world), new HeightBrush { Tool = HeightTool.Ramp, Radius = 20, SoftEdge = 0.5f }, 0);
        s.Begin(a);
        s.Move(new(600, 900), 0.1);
        s.Move(b, 0.1);
        s.Finish();
        for (int i = 82; i <= 158; i += 4) Assert.Equal(low + (high - low) * (i * 5 - 400) / 400f, world.Heights[i, 120], 1);
        Assert.Equal(Hills(500, 750), world.Heights[100, 150]);
        Assert.Equal(Hills(600, 900), world.Heights[120, 180]);
    }

    [Fact]
    public void Terraces_are_level_and_going_over_them_again_changes_nothing()
    {
        var world = World((x, _) => x / 10);
        var brush = new HeightBrush { Tool = HeightTool.Terrace, Radius = 100, SoftEdge = 0, Step = 4, Strength = 1 };
        Paint(world, brush, 3, path: new Vector2(600, 600));
        for (int i = 113; i <= 117; i++) Assert.Equal(56, world.Heights[i, 120], 1); // 56.5 to 58.5 m before
        Assert.True(world.Heights[119, 120] > 58);
    }

    [Fact]
    public void Rain_cuts_into_a_slope_and_keeps_the_ground_sound()
    {
        var world = World((x, z) => MathF.Max(0, x - 600) / 2 + HeightStroke.Bumps(x / 30, z / 30, 5) * 2); // a slope with a level foot
        var before = world.Heights.Copy();
        Paint(world, new HeightBrush { Tool = HeightTool.Erode, Radius = 100, Strength = 1 }, 3, path: new Vector2(600, 600));
        float deepest = 0, highest = 0;
        for (int k = 0; k < before.Heights.Length; k++)
        {
            float d = world.Heights.Heights[k] - before.Heights[k];
            Assert.True(float.IsFinite(d));
            (deepest, highest) = (MathF.Min(deepest, d), MathF.Max(highest, d));
        }
        Assert.InRange(deepest, -25, -0.5f);
        Assert.InRange(highest, 0.1f, 25);
    }

    [Fact]
    public void Undo_and_redo_give_the_same_ground_to_the_last_bit()
    {
        var world = World(Hills);
        Put(world, Pine, 610, 600, 1);
        var history = new EditHistory(world);
        var first = world.Heights.Heights.ToArray();
        float stood = world.Objects[0].Transform.M42;
        var states = new List<(float[], float)>();
        foreach (var tool in Enum.GetValues<HeightTool>())
        {
            var edit = Paint(world, new HeightBrush { Tool = tool, Radius = 50 }, 0.5, null, 0, null, new(560, 600), new(640, 620));
            if (edit is not null) history.Record(edit, edit.Change);
            states.Add((world.Heights.Heights.ToArray(), world.Objects[0].Transform.M42));
        }
        while (history.CanUndo) history.Undo();
        Assert.Equal(first, world.Heights.Heights.ToArray());
        Assert.Equal(stood, world.Objects[0].Transform.M42);
        while (history.CanRedo) history.Redo();
        Assert.Equal(states[^1].Item1, world.Heights.Heights.ToArray());
        Assert.Equal(states[^1].Item2, world.Objects[0].Transform.M42);
    }

    [Fact]
    public void Restore_takes_back_only_what_the_layer_did()
    {
        var world = World(Hills);
        world.HeightLayers.Add(new HeightLayer { Id = 2, Name = "Second" });
        Paint(world, new HeightBrush { Radius = 60, Speed = 5 }, 1, path: new Vector2(600, 600));
        float one = world.Heights[120, 120];
        Paint(world, new HeightBrush { Tool = HeightTool.Flatten, Height = 90, Radius = 60 }, 1, layer: 1, path: new Vector2(600, 600));
        Paint(world, new HeightBrush { Tool = HeightTool.Restore, Radius = 90, SoftEdge = 0.2f, Strength = 1 }, 4, layer: 1, path: new Vector2(600, 600));
        Assert.Equal(one, world.Heights[120, 120], 3);
        Assert.DoesNotContain(world.HeightLayers[1].Tiles.Values, t => !t.DoesNothing);
    }

    [Fact]
    public void New_ground_below_keeps_a_platform_level_and_carries_a_raised_hill()
    {
        var world = World((_, _) => 10);
        Paint(world, new HeightBrush { Tool = HeightTool.Flatten, Height = 14, Radius = 50, SoftEdge = 0.2f, Strength = 1 }, 3, path: new Vector2(400, 600));
        Paint(world, new HeightBrush { Radius = 50, Speed = 3 }, 1, path: new Vector2(800, 600));
        for (int k = 0; k < world.BaseHeights!.Length; k++) world.BaseHeights[k] = 12;
        HeightLayers.Compose(world, new GridArea(0, 0, 255, 255));
        Assert.Equal(14, world.Heights[80, 120], 2);
        Assert.Equal(15, world.Heights[160, 120], 2);
        Assert.Equal(12, world.Heights[10, 10]);

        world.HeightLayers[0] = world.HeightLayers[0] with { Visible = false };
        HeightLayers.Compose(world, new GridArea(0, 0, 255, 255));
        Assert.Equal(12, world.Heights.Heights.ToArray().Max());
    }

    [Fact]
    public void Ground_under_houses_and_roads_stays_and_what_stands_free_goes_along()
    {
        var world = World(Hills);
        world.Roads = new RoadNetwork([new RoadLine([new(560, 500), new(560, 700)], 8, 3)]);
        Put(world, House, 620, 600, 6);
        Put(world, Pine, 590, 640, 1);
        var before = world.Heights.Copy();
        Paint(world, new HeightBrush { Radius = 90, Speed = 6, SoftEdge = 0.3f }, 1, new HeightProtection(), path: new Vector2(600, 600));
        for (float d = -8; d <= 8; d += 1)
        {
            Assert.Equal(before.SurfaceHeight(620 + d, 600), world.Heights.SurfaceHeight(620 + d, 600));
            Assert.Equal(before.SurfaceHeight(560 + d * 0.7, 600), world.Heights.SurfaceHeight(560 + d * 0.7, 600));
        }
        Assert.True(world.Heights.SurfaceHeight(590, 640) > before.SurfaceHeight(590, 640) + 3);
        Assert.Equal(1, world.Objects[1].Transform.M42 - world.Heights.SurfaceHeight(590, 640), 3);
        Assert.Equal(before.SurfaceHeight(620, 600) + 6, world.Objects[0].Transform.M42, 3);
    }

    [Fact]
    public void A_protected_shore_keeps_the_water_line()
    {
        var world = World((x, _) => (x - 600) / 20);
        var before = world.Heights.Copy();
        Paint(world, new HeightBrush { Radius = 80, Speed = 8 }, 2, new HeightProtection { Shore = true }, path: new Vector2(600, 600));
        Paint(world, new HeightBrush { Radius = 80, Speed = 8, Lower = true }, 4, new HeightProtection { Shore = true }, path: new Vector2(600, 600));
        for (int k = 0; k < before.Heights.Length; k++) Assert.Equal(before.Heights[k] >= 0, world.Heights.Heights[k] >= 0);
    }

    [Fact]
    public void A_locked_layer_refuses_and_a_big_brush_is_quick()
    {
        var world = World(Hills, 2048);
        world.HeightLayers[0] = world.HeightLayers[0] with { Locked = true };
        Assert.Throws<InvalidOperationException>(() => new HeightStroke(world, new ObjectIndex(world), new HeightBrush(), 0));
        world.HeightLayers[0] = world.HeightLayers[0] with { Locked = false };
        var index = new ObjectIndex(world);
        foreach (var tool in Enum.GetValues<HeightTool>())
        {
            var s = new HeightStroke(world, index, new HeightBrush { Tool = tool, Radius = 200 }, 0, new HeightProtection());
            s.Begin(new(5000, 5000));
            s.Move(new(5000, 5000), 1 / 60.0);
            var sw = Stopwatch.StartNew();
            for (int f = 0; f < 20; f++) s.Move(new(5000 + f * 5, 5000), 1 / 60.0);
            double each = sw.Elapsed.TotalMilliseconds / 20;
            s.Finish();
            TestContext.Current.TestOutputHelper?.WriteLine($"{tool,-9} {each:0.00} ms a step");
            Assert.True(each < 30, $"{tool}: {each:0.0} ms");
        }
    }
}
