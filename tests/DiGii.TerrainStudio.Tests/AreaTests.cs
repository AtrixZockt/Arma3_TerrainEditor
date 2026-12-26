using System.Diagnostics;
using System.Numerics;
using DiGii.TerrainStudio.Areas;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Areas filled with a height or a surface: filling, changing them later, and what lay there before.</summary>
public class AreaTests
{
    private const float Cell = 5;

    private static float Hills(float x, float z) => 40 + 12 * MathF.Sin(x / 60) + 9 * MathF.Cos(z / 47);

    private static TerrainWorld World(bool layer = true, int samples = 256)
    {
        var h = new float[samples * samples];
        for (int j = 0; j < samples; j++) for (int i = 0; i < samples; i++) h[i + j * samples] = Hills(i * Cell, j * Cell);
        var world = new TerrainWorld("Test", new HeightField(samples, samples, Cell, h));
        if (layer) world.HeightLayers.Add(new HeightLayer { Id = 1, Name = "By hand" });
        return world;
    }

    private static Vector2[] Box(float x0, float z0, float x1, float z1) => [new(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1)];

    private static FilledArea Level(int id, float height, Vector2[] points, float border = 0) =>
        new() { Id = id, Name = "Area " + id, Layer = 1, Way = AreaWay.Level, Height = height, OwnHeight = true, Border = border, Points = points };

    /// <summary>Puts areas in as they are now and fills some; what it did can be undone as one step.</summary>
    private static CompositeEdit Change(TerrainWorld w, IReadOnlyList<FilledArea> after, int[] fill, int[]? empty = null, HeightLayer? create = null)
    {
        var edits = new List<IEdit>();
        new AreaWork(w, new ObjectIndex(w), e => { e.Apply(w); edits.Add(e); }, (e, _) => edits.Add(e)).Change(after, fill.ToHashSet(), empty?.ToHashSet(), create);
        return new CompositeEdit("Fill", [.. edits]);
    }

    private static CompositeEdit Set(TerrainWorld w, FilledArea a) =>
        Change(w, w.FilledAreas.Any(o => o.Id == a.Id) ? [.. w.FilledAreas.Select(o => o.Id == a.Id ? a : o)] : [.. w.FilledAreas, a], [a.Id]);

    private static void Brush(TerrainWorld w, HeightBrush brush, float x, float z)
    {
        var s = new HeightStroke(w, new ObjectIndex(w), brush, 0);
        s.Begin(new(x, z));
        s.Move(new(x, z), 0.4);
        s.Finish();
    }

    private static float At(TerrainWorld w, float x, float z) => w.Heights.SurfaceHeight(x, z);

    private static void Same(float[] a, TerrainWorld w, float by = 0.002f)
    {
        float most = 0;
        for (int k = 0; k < a.Length; k++) most = MathF.Max(most, MathF.Abs(a[k] - w.Heights.Heights[k]));
        Assert.InRange(most, 0, by);
    }

    [Fact]
    public void A_level_area_is_level_inside_and_passes_into_the_ground_around_it()
    {
        var w = World();
        var before = w.Heights.Heights.ToArray();
        var edit = Set(w, Level(1, 50, Box(300, 300, 400, 380), border: 20));
        for (float x = 300; x <= 400; x += 5) for (float z = 300; z <= 380; z += 5) Assert.Equal(50, At(w, x, z), 3);
        Assert.InRange(At(w, 410, 340), Math.Min(50, Hills(410, 340)), Math.Max(50, Hills(410, 340)));
        Assert.NotEqual(Hills(410, 340), At(w, 410, 340), 2);
        Assert.Equal(before[84 + 68 * 256], w.Heights.Heights[84 + 68 * 256]); // 420 m: the border has ended
        Assert.True(w.FilledAreas.Single().IsFilled);

        var filled = w.Heights.Heights.ToArray();
        edit.Revert(w);
        Same(before, w, 0);
        Assert.Empty(w.FilledAreas);
        edit.Apply(w);
        Same(filled, w, 0);
    }

    [Fact]
    public void Without_a_height_of_its_own_it_takes_the_average_of_its_edge()
    {
        var w = World();
        var box = Box(300, 300, 400, 380);
        Set(w, Level(1, 0, box) with { OwnHeight = false });
        double sum = 0;
        int n = 0;
        for (int i = 0; i < 4; i++) for (float t = 0; t < 1; t += 0.05f) { var p = Vector2.Lerp(box[i], box[(i + 1) % 4], t); sum += Hills(p.X, p.Y); n++; }
        Assert.Equal(sum / n, w.FilledAreas[0].Height, 0.6);
        Assert.Equal(w.FilledAreas[0].Height, At(w, 350, 340), 3);
        // Filling it again finds the same: the area itself does not count.
        float first = w.FilledAreas[0].Height;
        Set(w, w.FilledAreas[0]);
        Assert.Equal(first, w.FilledAreas[0].Height);
    }

    [Fact]
    public void Raise_keeps_the_shape_and_even_out_keeps_the_edge()
    {
        var w = World();
        Set(w, Level(1, 0, Box(300, 300, 400, 380)) with { Way = AreaWay.Raise, By = -4 });
        Assert.Equal(Hills(350, 340) - 4, At(w, 350, 340), 0.02);
        Assert.Equal(Hills(325, 360) - 4, At(w, 325, 360), 0.02);

        w = World();
        Brush(w, new HeightBrush { Radius = 30, Speed = 40 }, 350, 340); // a hill in the middle of flat enough ground
        float top = At(w, 350, 340);
        Set(w, Level(1, 0, Box(300, 300, 400, 380)) with { Way = AreaWay.Even });
        Assert.True(At(w, 350, 340) < top - 8);
        Assert.Equal(Hills(295, 340), At(w, 295, 340), 0.02);
        // Smooth ground between its edges: every sample is the mean of its neighbours.
        for (float x = 310; x <= 390; x += 10)
            for (float z = 310; z <= 370; z += 10)
                Assert.Equal((At(w, x - 5, z) + At(w, x + 5, z) + At(w, x, z - 5) + At(w, x, z + 5)) / 4, At(w, x, z), 0.02);
    }

    [Fact]
    public void Evening_out_a_large_area_ends_smooth_as_well()
    {
        const int n = 700;
        var (h, weight) = (new float[n * n], new float[n * n]);
        var random = new Random(3);
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                bool inside = i > 0 && j > 0 && i < n - 1 && j < n - 1;
                (h[i + j * n], weight[i + j * n]) = (i * 0.1f + (inside ? random.NextSingle() * 30 : 0), inside ? 1 : 0);
            }
        AreaWork.Stretch(h, weight, n, n);
        float most = 0;
        for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) most = MathF.Max(most, MathF.Abs(h[i + j * n] - i * 0.1f));
        Assert.InRange(most, 0, 0.6f); // an even slope over 70 m, as its edge has it
    }

    [Fact]
    public void Changing_an_area_starts_from_the_ground_before_it()
    {
        var w = World();
        var before = w.Heights.Heights.ToArray();
        Set(w, Level(1, 70, Box(300, 300, 400, 380), 15));
        Set(w, w.FilledAreas[0] with { Height = 45, Points = Box(340, 300, 460, 380) });
        Assert.Equal(45, At(w, 450, 340), 3);
        Assert.Equal(Hills(305, 340), At(w, 305, 340), 0.02); // it moved away from here
        Change(w, w.FilledAreas.ToArray(), [], [1]);
        Same(before, w);
        Assert.False(w.FilledAreas.Single().IsFilled); // taken back, but still there
        Set(w, w.FilledAreas[0]);
        Assert.Equal(45, At(w, 450, 340), 3);
        Change(w, [], []);
        Same(before, w);
        Assert.Empty(w.HeightLayers[0].Tiles);
    }

    [Fact]
    public void An_area_filled_over_another_stays_over_it()
    {
        var w = World();
        var before = w.Heights.Heights.ToArray();
        Set(w, Level(1, 60, Box(300, 300, 400, 380)));
        Set(w, Level(2, 0, Box(350, 320, 450, 360)) with { Way = AreaWay.Raise, By = 5 });
        Set(w, Level(3, 20, Box(800, 800, 900, 900)));
        Assert.Equal(65, At(w, 375, 340), 3);
        Set(w, w.FilledAreas[0] with { Height = 50 });
        Assert.Equal((55f, 50f), (MathF.Round(At(w, 375, 340), 3), MathF.Round(At(w, 325, 340), 3)));
        Assert.Equal(Hills(430, 340) + 5, At(w, 430, 340), 0.02);
        Change(w, w.FilledAreas.Where(a => a.Id != 1).ToArray(), []);
        Assert.Equal(Hills(375, 340) + 5, At(w, 375, 340), 0.02);
        Change(w, [], []);
        Same(before, w);
    }

    [Fact]
    public void What_was_done_by_hand_on_an_area_stays_on_it()
    {
        var w = World();
        var before = w.Heights.Heights.ToArray();
        Set(w, Level(1, 50, Box(300, 300, 400, 380)));
        Brush(w, new HeightBrush { Radius = 15, Speed = 10 }, 350, 340);
        float hill = At(w, 350, 340) - 50;
        Assert.InRange(hill, 3.5f, 4.5f);
        Set(w, w.FilledAreas[0] with { Height = 60 });
        Assert.Equal((60 + hill, 60f), (At(w, 350, 340), At(w, 320, 320)), (a, b) => MathF.Abs(a.Item1 - b.Item1) < 0.01f && MathF.Abs(a.Item2 - b.Item2) < 0.01f);

        // A place flattened on it goes along too, and what was restored by hand stays as it was.
        Brush(w, new HeightBrush { Tool = HeightTool.Restore, Radius = 12, SoftEdge = 0, Strength = 1 }, 320, 320);
        float restored = At(w, 320, 320);
        Assert.Equal(Hills(320, 320), restored, 1.5);
        Set(w, w.FilledAreas[0] with { Height = 45 });
        Assert.Equal(restored, At(w, 320, 320), 0.01);
        Assert.Equal(45 + hill, At(w, 350, 340), 0.02);
        Assert.Equal(45, At(w, 390, 310), 3);
        Set(w, w.FilledAreas[0] with { Height = 47 });
        Assert.Equal(restored, At(w, 320, 320), 0.01);

        // Without the area there is no trace of the hill that was made for its height.
        Change(w, [], []);
        Assert.Equal(before[70 + 68 * 256], w.Heights.Heights[70 + 68 * 256], 0.01);
    }

    [Fact]
    public void A_hill_raised_on_a_raised_area_stays_without_it()
    {
        var w = World();
        Set(w, Level(1, 0, Box(300, 300, 400, 380)) with { Way = AreaWay.Raise, By = 6 });
        Brush(w, new HeightBrush { Radius = 15, Speed = 10 }, 350, 340);
        float hill = At(w, 350, 340) - Hills(350, 340) - 6;
        Change(w, [], []);
        Assert.Equal(Hills(350, 340) + hill, At(w, 350, 340), 0.02);
    }

    [Fact]
    public void Buildings_keep_their_ground_and_other_things_go_along()
    {
        var w = World();
        int house = w.Models.GetOrAdd(@"a3\structures_f\households\house_big_01\house_big_01.p3d"), crate = w.Models.GetOrAdd(@"a3\weapons_f\ammoboxes\crate.p3d");
        foreach (int m in new[] { house, crate }) (w.Models[m].BoundsMin, w.Models[m].BoundsMax, w.Models[m].Center) = (new(m == house ? -8 : -1), new(m == house ? 8 : 1), Vector3.Zero);
        foreach (var (m, x) in new[] { (house, 330f), (crate, 380f) }) w.Objects.Add(new WorldObject(w.NewObjectId(), m, Matrix4x4.CreateTranslation(x, Hills(x, 340), 340), 0));
        Assert.True(HeightGuard.Holds(w.Models[house], 8));
        Set(w, Level(1, 80, Box(300, 300, 400, 380)));
        Assert.Equal(Hills(330, 340), At(w, 330, 340), 0.02);
        Assert.Equal(80, At(w, 380, 340), 3);
        Assert.Equal(80 - At(World(), 380, 340) + Hills(380, 340), w.Objects[1].Transform.M42, 0.05);
        Set(w, w.FilledAreas[0] with { Protection = new() { Buildings = false, Roads = false }, ObjectsFollow = false });
        Assert.Equal(80, At(w, 330, 340), 3);
        Assert.Equal(Hills(330, 340), w.Objects[0].Transform.M42, 0.05);
    }

    [Fact]
    public void Volumes_are_those_of_the_ground_it_moved()
    {
        var w = World();
        var before = w.Heights.Heights.ToArray();
        Set(w, Level(1, 48, Box(300, 300, 400, 380), 10));
        double dug = 0, banked = 0;
        float deep = 0, high = 0;
        for (int k = 0; k < before.Length; k++)
        {
            float by = w.Heights.Heights[k] - before[k];
            if (by < 0) { dug -= by * 25; deep = MathF.Max(deep, -by); } else { banked += by * 25; high = MathF.Max(high, by); }
        }
        var v = AreaWork.Volumes(w, w.FilledAreas[0]);
        Assert.Equal(dug, v.Dug, 5.0);
        Assert.Equal(banked, v.Banked, 5.0);
        Assert.Equal((deep, high), (v.Deepest, v.Highest), (a, b) => MathF.Abs(a.Item1 - b.Item1) < 0.01f && MathF.Abs(a.Item2 - b.Item2) < 0.01f);
    }

    [Fact]
    public void After_merging_its_layer_an_area_can_still_be_taken_back()
    {
        var w = World();
        w.HeightLayers.Add(new HeightLayer { Id = 2, Name = "Upper" });
        Set(w, Level(1, 60, Box(300, 300, 400, 380), 10));
        Brush(w, new HeightBrush { Radius = 25, Speed = 10 }, 600, 600);
        var bare = w.HeightLayers[0];
        Set(w, Level(2, 0, Box(350, 320, 450, 360)) with { Layer = 2, Way = AreaWay.Raise, By = 5 });
        var filled = w.Heights.Heights.ToArray();

        var (low, high) = (w.HeightLayers[0], w.HeightLayers[1]);
        var areas = AreaWork.Merged(w.FilledAreas.ToArray(), high, low);
        ChangeHeights.To(w, "", [high.MergedInto(low)], GridArea.Whole(w.Heights)).Apply(w);
        new ChangeAreas("", w.FilledAreas.ToArray(), areas).Apply(w);
        Same(filled, w);
        Assert.All(w.FilledAreas, a => Assert.Equal(1, a.Layer));

        Change(w, w.FilledAreas.Where(a => a.Id == 2).ToArray(), []);
        Assert.Equal(Hills(375, 340) + 5, At(w, 375, 340), 0.02);
        Assert.Equal(Hills(320, 340), At(w, 320, 340), 0.02);
        Change(w, [], []);
        Assert.Equal(Hills(430, 340), At(w, 430, 340), 0.02);
        Assert.True(At(w, 600, 600) > Hills(600, 600) + 2);
    }

    [Fact]
    public void The_first_area_makes_its_layer()
    {
        var w = World(layer: false);
        var before = w.Heights.Heights.ToArray();
        var edit = Change(w, [Level(1, 60, Box(300, 300, 400, 380))], [1], create: new HeightLayer { Id = 1, Name = "By hand" });
        Assert.Equal(60, At(w, 350, 340), 3);
        Assert.Equal("By hand", Assert.Single(w.HeightLayers).Name);
        edit.Revert(w);
        Assert.Empty(w.HeightLayers);
        Same(before, w, 0);
    }

    // ---- Surfaces

    private static (TerrainWorld World, SurfaceMask Mask) Ground(Func<int, int, byte>? lies = null, int surfaces = 9)
    {
        var world = ObjectBrushTests.World(0);
        var pixels = new byte[1280 * 1280];
        if (lies is not null) for (int y = 0; y < 1280; y++) for (int x = 0; x < 1280; x++) pixels[x + y * 1280] = lies(x, y);
        world.Mask = new SurfaceMask(1280, 1, new TileLayout(512, 32, 480, 3, 0), Enumerable.Range(0, surfaces).Select(i => new GroundSurface("s" + i)), pixels);
        return (world, world.Mask);
    }

    private static FilledArea Dirt(int id, Vector2[] points, int surface = 3) => new() { Id = id, Name = "Area " + id, Kind = AreaKind.Surface, Surface = "s" + surface, Points = points };

    private static byte On(SurfaceMask m, float x, float z) { var (px, py) = m.PixelAt(x, z); return m[px, py]; }

    private static void Paint(TerrainWorld w, byte surface, float x, float z, float radius = 6)
    {
        var s = new SurfaceStroke(w, w.Mask!, new SurfaceBrush { Surface = surface, Radius = radius, SoftEdge = 0 });
        s.Begin(new(x, z));
        s.Finish();
    }

    [Fact]
    public void A_surface_covers_exactly_the_outline_and_comes_off_again()
    {
        var (w, m) = Ground((x, y) => (byte)(x / 40 % 2));
        var was = (byte[])m.Pixels.Clone();
        var edit = Set(w, Dirt(1, Box(200, 700, 300, 760)));
        Assert.Equal(6000, m.Totals()[3]);
        Assert.Equal((3, 0), (On(m, 299, 701), On(m, 301, 701) / 2));
        Assert.Equal(["s0", "s1"], w.FilledAreas[0].Paint!.Was("s3").Select(x => x.Surface).Order());
        var now = (byte[])m.Pixels.Clone();
        edit.Revert(w);
        Assert.Equal(was, m.Pixels);
        edit.Apply(w);
        Assert.Equal(now, m.Pixels);

        Set(w, w.FilledAreas[0] with { Points = Box(250, 700, 350, 760), Surface = "s4" });
        Assert.Equal((0, 6000), (m.Totals()[3], m.Totals()[4]));
        Change(w, [], []);
        Assert.Equal(was, m.Pixels);
    }

    [Fact]
    public void An_uneven_edge_stays_near_the_outline_and_cover_leaves_patches()
    {
        var (w, m) = Ground();
        Set(w, Dirt(1, Box(200, 700, 300, 760)) with { Uneven = 8 });
        Assert.InRange(m.Totals()[3], 5000, 7000);
        Assert.NotEqual(6000, m.Totals()[3]);
        Assert.Equal(3, On(m, 250, 730));
        for (int y = 0; y < 1280; y++) for (int x = 0; x < 1280; x++) if (m[x, y] == 3) Assert.True(m.WorldAt(x, y) is var (a, b) && a > 191 && a < 309 && b > 691 && b < 769);
        Set(w, w.FilledAreas[0] with { Uneven = 0, Cover = 0.4f });
        Assert.InRange(m.Totals()[3], 1700, 3100);
    }

    [Fact]
    public void What_was_painted_on_an_area_since_stays()
    {
        var (w, m) = Ground();
        Set(w, Dirt(1, Box(200, 700, 300, 760)));
        Paint(w, 5, 250, 730);
        long path = m.Totals()[5];
        Set(w, w.FilledAreas[0] with { Surface = "s4" });
        Assert.Equal((0, 6000 - path, path), (m.Totals()[3], m.Totals()[4], m.Totals()[5]));
        Set(w, w.FilledAreas[0] with { Surface = "s6" });
        Assert.Equal((0, 6000 - path, path), (m.Totals()[4], m.Totals()[6], m.Totals()[5]));
        Change(w, [], []);
        Assert.Equal((path, 1280 * 1280 - path), (m.Totals()[5], m.Totals()[0]));
    }

    [Fact]
    public void Surfaces_filled_over_each_other_keep_their_order()
    {
        var (w, m) = Ground();
        Set(w, Dirt(1, Box(200, 700, 300, 760), 3));
        Set(w, Dirt(2, Box(250, 700, 350, 760), 4));
        Set(w, w.FilledAreas[0] with { Points = Box(200, 680, 300, 780) });
        Assert.Equal((4, 3, 3, 4), (On(m, 275, 730), On(m, 275, 690), On(m, 220, 730), On(m, 320, 730)));
        Change(w, w.FilledAreas.Where(a => a.Id == 2).ToArray(), []);
        Assert.Equal((4, 0, 0), (On(m, 275, 730), On(m, 275, 690), On(m, 220, 730)));
        Change(w, [], []);
        Assert.Equal(1280 * 1280, m.Totals()[0]);
    }

    [Fact]
    public void In_a_full_tile_the_rarest_gives_way_and_comes_back()
    {
        byte Lies(int x, int y) { for (int s = 1; s <= 5; s++) if (y >= 100 && y < 105 + s && x >= 50 * s && x < 50 * s + 5 + s) return (byte)s; return 0; }
        var (w, m) = Ground(Lies);
        var was = (byte[])m.Pixels.Clone();
        var points = Box(100, 1000, 200, 1050); // in the first tile, which has its six
        Set(w, Dirt(1, points, 7));
        Assert.Equal((36f, "s1"), (w.FilledAreas[0].Gone.Single().SquareMetres, w.FilledAreas[0].Gone.Single().Surface));
        Assert.Equal((5000, 0), (m.Totals()[7], m.Totals()[1]));
        Change(w, w.FilledAreas.ToArray(), [], [1]);
        Assert.Equal(was, m.Pixels);
        Set(w, w.FilledAreas[0] with { GiveWay = 0 });
        Assert.Equal(new FullTile(0, 0), Assert.Single(w.FilledAreas[0].Full));
        Assert.Equal(was, m.Pixels);
    }

    [Fact]
    public void A_tile_that_was_too_full_before_is_so_again_afterwards()
    {
        // Eight surfaces in one tile, as a terrain made elsewhere can have; the area makes it fit.
        var (w, m) = Ground((x, y) => (byte)(y is >= 100 and < 105 && x < 80 ? x / 10 : 0));
        var was = (byte[])m.Pixels.Clone();
        Assert.Equal(8, m.SurfacesIn(0, 0));
        Set(w, Dirt(1, Box(100, 1000, 200, 1100), surface: 8));
        Assert.InRange(m.SurfacesIn(0, 0), 1, SurfaceMask.MostPerTile);
        Set(w, w.FilledAreas[0] with { Points = Box(100, 1000, 220, 1100) });
        Change(w, [], []);
        Assert.Equal(was, m.Pixels);
    }

    [Fact]
    public void Only_where_its_conditions_hold()
    {
        var (w, m) = Ground((x, y) => (byte)(x < 250 ? 0 : 1));
        Set(w, Dirt(1, Box(200, 700, 300, 760)) with { Where = new() { BySurface = true, Over = ["s1"] } });
        Assert.Equal((0, 3), (On(m, 220, 730), On(m, 280, 730)));
        Set(w, w.FilledAreas[0] with { Where = new() { BySurface = true, Over = ["s0"] } }); // what lay there before it, not the area itself
        Assert.Equal((3, 1), (On(m, 220, 730), On(m, 280, 730)));
        Set(w, w.FilledAreas[0] with { Where = new() { BySlope = true, SlopeFrom = 20 } });
        Assert.Equal(0, m.Totals()[3]);
        Assert.True(w.FilledAreas[0].IsFilled);
    }

    [Fact]
    public void Another_mask_below_changes_what_an_area_gives_back()
    {
        var (w, m) = Ground();
        Paint(w, 5, 220, 730);
        Set(w, Dirt(1, Box(200, 700, 300, 760)));
        var pixels = new byte[1280 * 1280];
        Array.Fill(pixels, (byte)2);
        var next = m.Over(pixels, "new.png");
        var areas = AreaWork.OnMask(w.FilledAreas.ToArray(), m, next);
        new ReplaceMask(m, next).Apply(w);
        new ChangeAreas("", w.FilledAreas.ToArray(), areas).Apply(w);
        Assert.Equal(3, On(next, 280, 730));
        Change(w, [], []);
        Assert.Equal((2, 5), (On(next, 280, 730), On(next, 220, 730)));
    }

    // ---- The project

    [Fact]
    public void A_project_keeps_areas_and_what_lay_under_them()
    {
        var folder = Path.Combine(Path.GetTempPath(), "dts-areas-" + Guid.NewGuid().ToString("N"));
        try
        {
            var w = World();
            var before = w.Heights.Heights.ToArray();
            Set(w, Level(1, 60, Box(300, 300, 400, 380), 10) with { Name = "Yard" });
            Set(w, Level(2, 0, Box(350, 320, 450, 360)) with { Way = AreaWay.Raise, By = 5 });
            var pixels = new byte[1280 * 1280];
            w.Mask = new SurfaceMask(1280, 1, new TileLayout(512, 32, 480, 3, 0), Enumerable.Range(0, 9).Select(i => new GroundSurface("s" + i)), pixels);
            Set(w, Dirt(3, Box(200, 700, 300, 760)) with { Where = new() { BySurface = true, Over = ["s0"] } });
            Set(w, Dirt(4, Box(600, 700, 700, 760)));
            Change(w, w.FilledAreas.ToArray(), [], [4]);
            var file = Path.Combine(folder, "a.dtsproj");
            ProjectFile.Save(file, w, null);
            var back = ProjectFile.Load(file).World;
            Assert.Equal(w.FilledAreas.Select(a => (a.Id, a.Name, a.Kind, a.IsFilled)), back.FilledAreas.Select(a => (a.Id, a.Name, a.Kind, a.IsFilled)));
            Assert.All(w.FilledAreas.Zip(back.FilledAreas), p => Assert.True(p.First.FillsAs(p.Second)));

            // Its surfaces may have other numbers by then.
            var other = Enumerable.Range(0, 9).Select(i => new GroundSurface("s" + (8 - i))).ToList();
            var mine = new byte[1280 * 1280];
            for (int k = 0; k < mine.Length; k++) mine[k] = (byte)(8 - w.Mask.Pixels[k]);
            back.Mask = new SurfaceMask(1280, 1, w.Mask.Tiles, other, mine);
            Change(back, [], []);
            Assert.Equal(1280 * 1280, back.Mask.Totals()[8]);
            Same(before, back);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}

/// <summary>Filled areas on the owner's Meravos: read only, everything stays in memory.</summary>
public class MeravosAreaTests
{
    [Fact]
    public void Filling_a_place_on_a_real_terrain_is_quick_and_comes_off_again()
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        Assert.SkipUnless(File.Exists(wrp), "needs the terrain on the project drive");
        var loaded = TerrainLoader.OpenWrp(wrp, @"E:\PDrive");
        var w = loaded.World;
        var index = new ObjectIndex(w);
        var before = w.Heights.Heights.ToArray();
        w.HeightLayers.Add(new HeightLayer { Id = 1, Name = "By hand" });
        void Set(FilledArea a, bool off = false) => new AreaWork(w, index, e => e.Apply(w), (_, _) => { })
            .Change(w.FilledAreas.Any(o => o.Id == a.Id) ? [.. w.FilledAreas.Select(o => o.Id == a.Id ? a : o)] : [.. w.FilledAreas, a], off ? new HashSet<int>() : new HashSet<int> { a.Id }, off ? new HashSet<int> { a.Id } : null);
        Vector2[] Place(float by) => [new(3070, 7530), new(3112, 7515), new(3158, 7528), new(3170 + by, 7572), new(3150, 7612), new(3100, 7618), new(3064, 7580)];

        var a = new FilledArea { Id = 1, Name = "Place", Layer = 1, Border = 10, Points = Place(0) };
        var watch = Stopwatch.StartNew();
        Set(a);
        long first = watch.ElapsedMilliseconds;
        var filled = w.FilledAreas.Single();
        var (dug, deep, banked, high) = AreaWork.Volumes(w, filled);
        watch.Restart();
        Set(filled with { Points = Place(30) });
        long again = watch.ElapsedMilliseconds;
        watch.Restart();
        Set(filled with { Points = [new(2500, 7000), new(3500, 7000), new(3500, 8000), new(2500, 8000)], Way = AreaWay.Even });
        long large = watch.ElapsedMilliseconds;
        Set(w.FilledAreas.Single(), off: true);
        float most = 0;
        for (int k = 0; k < before.Length; k++) most = MathF.Max(most, MathF.Abs(before[k] - w.Heights.Heights[k]));
        TestContext.Current.TestOutputHelper?.WriteLine($"{filled.Size:0} m² at {filled.Height:0.0} m: {first} ms, corner dragged {again} ms, 100 ha evened out {large} ms; dug {dug:0} m³ to {deep:0.0} m, banked {banked:0} m³ to {high:0.0} m; left behind {most} m");
        Assert.InRange(most, 0, 0.002f);
        Assert.True(first < 1000 && again < 500 && large < 5000, $"{first}, {again}, {large} ms");
    }

    [Fact]
    public void Filling_a_place_with_a_surface_is_quick_and_comes_off_again()
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        Assert.SkipUnless(File.Exists(wrp), "needs the terrain on the project drive");
        var loaded = TerrainLoader.OpenWrp(wrp, @"E:\PDrive");
        var w = loaded.World;
        var mask = SurfaceMaskReader.Read(w, loaded.Drive!, []);
        Assert.NotNull(mask);
        w.Mask = mask;
        var before = mask.Pixels.ToArray();
        int fullBefore = (from r in Enumerable.Range(0, mask.Tiles.Count) from c in Enumerable.Range(0, mask.Tiles.Count) where mask.SurfacesIn(c, r) > SurfaceMask.MostPerTile select 1).Count();
        var index = new ObjectIndex(w);
        void Set(FilledArea a, bool off = false) => new AreaWork(w, index, e => e.Apply(w), (_, _) => { }).Change([a], off ? new HashSet<int>() : new HashSet<int> { 1 }, off ? new HashSet<int> { 1 } : null);
        var a = new FilledArea { Id = 1, Name = "Place", Kind = AreaKind.Surface, Surface = mask.Surfaces[^1].Name, Uneven = 6, Points = [new(3070, 7530), new(3158, 7528), new(3170, 7572), new(3100, 7618)] };
        var watch = Stopwatch.StartNew();
        Set(a);
        long first = watch.ElapsedMilliseconds;
        watch.Restart();
        Set(w.FilledAreas.Single() with { Points = [new(2500, 7000), new(3500, 7000), new(3500, 8000), new(2500, 8000)] });
        long large = watch.ElapsedMilliseconds;
        int changed = 0;
        for (int i = 0; i < before.Length; i++) if (before[i] != mask.Pixels[i]) changed++;
        Set(w.FilledAreas.Single(), off: true);
        TestContext.Current.TestOutputHelper?.WriteLine($"{a.Size:0} m²: {first} ms, 100 ha {large} ms, {changed} pixels");
        var left = Enumerable.Range(0, before.Length).Where(i => before[i] != mask.Pixels[i]).ToList();
        int full = (from r in Enumerable.Range(0, mask.Tiles.Count) from c in Enumerable.Range(0, mask.Tiles.Count) where mask.SurfacesIn(c, r) > SurfaceMask.MostPerTile select 1).Count();
        TestContext.Current.TestOutputHelper?.WriteLine($"{fullBefore} tiles too full before, {full} after; {left.Count} pixels differ, " + string.Join(" ", left.GroupBy(i => (before[i], mask.Pixels[i], mask.TileOf(i % mask.Size, i / mask.Size))).Take(12).Select(g => $"{g.Key}:{g.Count()}")));
        Assert.Empty(left);
        Assert.True(first < 1000 && large < 5000, $"{first}, {large} ms");
    }
}
