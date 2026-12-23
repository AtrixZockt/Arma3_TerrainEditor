using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Formats.Roads;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The object brush's scattering, without the editor around it.</summary>
public class ObjectBrushTests
{
    /// <summary>1,280 m of flat ground at 10 m, or rising to the east by <paramref name="grade"/> metres a metre.</summary>
    internal static TerrainWorld World(float grade = 0)
    {
        var h = new float[256 * 256];
        for (int j = 0; j < 256; j++) for (int i = 0; i < 256; i++) h[i + j * 256] = 10 + i * 5 * grade;
        var world = new TerrainWorld("Brush", new HeightField(256, 256, 5, h));
        Model(world, @"a3\plants_f\tree\t_pine.p3d", new Vector3(8, 12, 8), new Vector3(0, 6, 0));
        Model(world, @"a3\plants_f\bush\b_ficus.p3d", new Vector3(3, 2, 3), new Vector3(0, 1, 0));
        Model(world, @"a3\structures_f\house.p3d", new Vector3(12, 5, 8), new Vector3(0, 2.5f, 0));
        return world;
    }

    internal static int Model(TerrainWorld world, string path, Vector3 size, Vector3 center)
    {
        int m = world.Models.GetOrAdd(path);
        (world.Models[m].BoundsMin, world.Models[m].BoundsMax, world.Models[m].Center) = (-size / 2, size / 2, center);
        return m;
    }

    private static BrushSettings Settings(params (string Path, float Share)[] mix) => new()
    {
        Radius = 50,
        Density = 100,
        Items = mix.Select(m => new BrushItem { Name = System.IO.Path.GetFileNameWithoutExtension(m.Path), Path = m.Path, Share = m.Share }).ToList(),
    };

    private const string Pine = @"a3\plants_f\tree\t_pine.p3d", Ficus = @"a3\plants_f\bush\b_ficus.p3d", House = @"a3\structures_f\house.p3d";

    private static List<BrushPlacement> Fill(TerrainWorld world, BrushSettings s, Vector2 from, Vector2? to = null, ulong seed = 1, HashSet<(int, int)>? done = null, ObjectIndex? index = null) =>
        new ObjectBrush(world, index ?? new ObjectIndex(world)).Fill(s, Models(world, s), from, to ?? from, seed, done);

    private static ModelInfo?[] Models(TerrainWorld world, BrushSettings s) => s.Items.Select(i => (ModelInfo?)world.Models[world.Models.GetOrAdd(i.Path)]).ToArray();

    private static void Place(TerrainWorld world, BrushSettings s, List<BrushPlacement> placed)
    {
        foreach (var p in placed) world.Objects.Add(new WorldObject(world.NewObjectId(), world.Models.GetOrAdd(s.Items[p.Item].Path), p.Transform));
    }

    /// <summary>The western half grass, the eastern half dirt.</summary>
    internal static void Halves(TerrainWorld world)
    {
        var pixels = new byte[1280 * 1280];
        for (int y = 0; y < 1280; y++) for (int x = 640; x < 1280; x++) pixels[x + y * 1280] = 1;
        world.Mask = new SurfaceMask(1280, 1, new TileLayout(512, 32, 480, 3, 0), [new GroundSurface("my_grass"), new GroundSurface("my_dirt")], pixels);
    }

    [Fact]
    public void Only_chosen_surfaces_take_objects()
    {
        var world = World();
        var s = Settings((Pine, 100));
        s.Radius = 150;
        (s.BySurface, s.Surfaces) = (true, ["MY_Dirt", "of_another_terrain"]);
        var at = new Vector2(640, 640);
        Assert.NotNull(s.SurfaceProblem(world));
        Assert.Empty(Fill(world, s, at)); // the mask is not read: nothing rather than everywhere

        Halves(world);
        Assert.Null(s.SurfaceProblem(world));
        var dirt = Fill(world, s, at);
        Assert.InRange(dirt.Count, 250, 380); // half a circle of 7 ha at 100 a hectare
        Assert.All(dirt, p => Assert.True(p.Ground.X >= 639.9f));

        s.Surfaces = ["my_grass"];
        Assert.All(Fill(world, s, at), p => Assert.True(p.Ground.X <= 640.1f));
        s.Surfaces = ["of_another_terrain"];
        Assert.NotNull(s.SurfaceProblem(world));
        Assert.Empty(Fill(world, s, at));
        s.Surfaces = []; // none chosen: all
        Assert.InRange(Fill(world, s, at).Count, 550, 740);
        (s.BySurface, s.Surfaces) = (false, ["my_grass"]);
        Assert.Contains(Fill(world, s, at), p => p.Ground.X > 660);
    }

    [Fact]
    public void The_surfaces_are_part_of_a_saved_brush()
    {
        var s = Settings((Pine, 100));
        (s.BySurface, s.Surfaces) = (true, ["my_grass", "my_dirt"]);
        var copy = s.Copy();
        Assert.True(copy.SameAs(s));
        copy.Surfaces.Reverse();
        Assert.True(copy.SameAs(s)); // the order says nothing
        copy.Surfaces.RemoveAt(0);
        Assert.False(copy.SameAs(s));
        Assert.Equal(2, s.Surfaces.Count);
        var read = System.Text.Json.JsonSerializer.Deserialize<BrushSettings>(System.Text.Json.JsonSerializer.Serialize(s))!;
        Assert.True(read.SameAs(s));
        var old = System.Text.Json.JsonSerializer.Deserialize<BrushSettings>("{\"Surfaces\":null}")!; // written by hand
        old.Clamp();
        Assert.Empty(old.Surfaces);
    }

    [Fact]
    public void The_density_and_the_shares_come_out_as_set()
    {
        var world = World();
        var s = Settings((Pine, 60), (Ficus, 30), (House, 0));
        s.Radius = 200;
        int all = 0, pines = 0;
        for (ulong seed = 1; seed <= 8; seed++)
        {
            var placed = Fill(world, s, new Vector2(640, 640), seed: seed);
            all += placed.Count;
            pines += placed.Count(p => p.Item == 0);
            Assert.All(placed, p => Assert.True(Vector2.Distance(new Vector2(p.Ground.X, p.Ground.Z), new Vector2(640, 640)) <= 200));
            Assert.DoesNotContain(placed, p => p.Item == 2); // a share of 0
        }
        double expected = 8 * Math.PI * 200 * 200 / 10_000 * 100;
        Assert.InRange(all / expected, 0.95, 1.03);
        Assert.InRange(pines / (double)all, 0.63, 0.70); // 60 of 90
    }

    [Fact]
    public void The_same_seed_gives_the_same_objects_and_another_seed_others()
    {
        var world = World();
        var s = Settings((Pine, 50), (Ficus, 50));
        var a = Fill(world, s, new Vector2(500, 500), seed: 7);
        Assert.Equal(a, Fill(world, s, new Vector2(500, 500), seed: 7));
        Assert.NotEqual(a, Fill(world, s, new Vector2(500, 500), seed: 8));
        Assert.True(a.Count > 50);
    }

    [Fact]
    public void Painting_again_adds_nothing_and_a_stroke_fills_as_one_shape()
    {
        var world = World();
        var s = Settings((Pine, 50), (Ficus, 50));
        var index = new ObjectIndex(world);
        var done = new HashSet<(int, int)>();
        // A stroke in ten short steps...
        for (int i = 0; i < 10; i++)
        {
            Place(world, s, Fill(world, s, new Vector2(400 + 20 * i, 600), new Vector2(420 + 20 * i, 600), 3, done, index));
            index.Update([]);
        }
        double area = Math.PI * 50 * 50 + 200 * 100;
        Assert.InRange(world.Objects.Count / (area / 100), 0.9, 1.05);
        // ...is about as dense at its start as at its end, and later strokes over it find little left to fill.
        int left = world.Objects.Count(o => o.Transform.M41 < 500);
        Assert.InRange(left / (double)world.Objects.Count, 0.42, 0.58);
        int again = 0;
        for (ulong seed = 10; seed < 14; seed++) again += Fill(world, s, new Vector2(400, 600), new Vector2(600, 600), seed, index: index).Count;
        Assert.InRange(again / 4.0, 0, world.Objects.Count * 0.09); // only squares whose object found no room or lay beyond the edge
        // Erased ground fills again.
        var under = new ObjectBrush(world, index).Covered(50, new Vector2(500, 600), new Vector2(500, 600), _ => true);
        Assert.InRange(under.Count, 60, 95);
        new DeleteObjects(under.ToArray()).Apply(world);
        Assert.InRange(Fill(world, s, new Vector2(500, 600), seed: 20, index: index).Count, 60, 95);
    }

    [Fact]
    public void Trunks_keep_apart_by_their_crowns()
    {
        var world = World();
        var s = Settings((Pine, 50), (Ficus, 50));
        s.Density = 400;
        var placed = Fill(world, s, new Vector2(640, 640));
        Assert.True(placed.Count > 200, $"{placed.Count} placed");
        for (int i = 0; i < placed.Count; i++)
            for (int k = i + 1; k < placed.Count; k++)
                Assert.True(Vector3.Distance(placed[i].Ground, placed[k].Ground) >= ObjectBrush.PlantSpacing * (placed[i].Radius + placed[k].Radius) - 1e-3);
        // Also from the trees that stand there already.
        var bushes = Settings((Ficus, 1));
        bushes.Density = 400;
        Place(world, s, placed);
        var more = Fill(world, bushes, new Vector2(640, 640), seed: 2);
        Assert.NotEmpty(more);
        foreach (var b in more)
            foreach (var p in placed)
                Assert.True(Vector3.Distance(b.Ground, p.Ground) >= ObjectBrush.PlantSpacing * (b.Radius + p.Radius) - 1e-3);
    }

    [Fact]
    public void Objects_stand_on_the_ground_with_the_scale_and_lean_asked_for()
    {
        var world = World(grade: 0.3f);
        var s = Settings((Pine, 1));
        s.Lean = 5;
        var placed = Fill(world, s, new Vector2(640, 640));
        var headings = new List<double>();
        foreach (var p in placed)
        {
            var center = world.Models[0].Center!.Value;
            Assert.Equal(0, Placement.HeightAboveGround(p.Transform, center, world.Heights), 3);
            var (heading, pitch, roll, scale) = ObjectRotation.Angles(p.Transform);
            Assert.InRange(scale, 0.849, 1.151);
            Assert.InRange(pitch, -5.01, 5.01);
            Assert.InRange(roll, -5.01, 5.01);
            headings.Add(heading);
        }
        Assert.True(headings.Max() > 300 && headings.Min() < 60);

        // Not random: every one as its template has it. With the slope: along the ground.
        (s.RandomTurn, s.ScaleMin, s.ScaleMax, s.Lean) = (false, 1, 1, 0);
        s.Items[0] = s.Items[0] with { Scale = 1.5f, WithSlope = true };
        var normal = world.Heights.Normal(640, 640);
        foreach (var p in Fill(world, s, new Vector2(640, 640)))
        {
            var up = Vector3.Normalize(new Vector3(p.Transform.M21, p.Transform.M22, p.Transform.M23));
            Assert.True(Vector3.Distance(up, normal) < 1e-3);
            Assert.Equal(1.5, ObjectRotation.Angles(p.Transform).Scale, 3);
        }
        // A template's own random range counts with or without the brush's.
        s.Items[0] = s.Items[0] with { WithSlope = false, YawRandMin = 40, YawRandMax = 50, ScaleRandMax = 0.5f };
        foreach (var p in Fill(world, s, new Vector2(640, 640)))
        {
            var a = ObjectRotation.Angles(p.Transform);
            Assert.InRange(a.Heading, 39.99, 50.01);
            Assert.InRange(a.Scale, 1.499, 2.001);
        }
    }

    [Fact]
    public void Slope_water_and_the_edge_of_the_map_are_kept_free()
    {
        var steep = World(grade: 0.5f); // 26.6 degrees
        var s = Settings((Pine, 1));
        s.SlopeMax = 20;
        Assert.Empty(Fill(steep, s, new Vector2(640, 640)));
        s.SlopeMax = 30;
        Assert.NotEmpty(Fill(steep, s, new Vector2(640, 640)));
        s.SlopeMin = 28;
        Assert.Empty(Fill(steep, s, new Vector2(640, 640)));

        var shore = World(grade: -0.05f); // under the sea east of x = 200, under 1 m east of 180
        s = Settings((Pine, 1));
        var placed = Fill(shore, s, new Vector2(180, 640));
        Assert.NotEmpty(placed);
        Assert.All(placed, p => Assert.True(p.Ground.Y >= 1));
        s.AvoidWater = false;
        Assert.Contains(Fill(shore, s, new Vector2(180, 640)), p => p.Ground.Y < 0);

        var corner = Fill(World(), s, new Vector2(5, 1275));
        Assert.NotEmpty(corner);
        Assert.All(corner, p => Assert.True(p.Ground.X >= 0 && p.Ground.Z < 1280));
    }

    [Fact]
    public void Houses_and_roads_are_kept_free()
    {
        var world = World();
        var turned = ObjectRotation.Compose(new Vector3(640, 12.5f, 640), 30, 0, 0, 1);
        world.Objects.Add(new WorldObject(1, 2, turned));
        world.Roads = new RoadNetwork([new RoadLine([new Vector2(600, 500), new Vector2(620, 800)], 6, 3)]);
        var s = Settings((Pine, 1), (Ficus, 2));
        s.Density = 800;
        Matrix4x4.Invert(turned, out var inside);
        double Gap(BrushPlacement p)
        {
            var q = Vector3.Transform(p.Ground, inside);
            return Math.Max(Math.Abs(q.X) - 6, Math.Abs(q.Z) - 4);
        }
        double Road(BrushPlacement p) => Math.Sqrt(RoadNetwork.DistanceSquared(new Vector2(p.Ground.X, p.Ground.Z), new Vector2(600, 500), new Vector2(620, 800))) - 3;

        var placed = Fill(world, s, new Vector2(630, 640));
        Assert.InRange(placed.Min(Gap), 0.999, 2.5);  // right up to the metre, not farther
        Assert.InRange(placed.Min(Road), 2.999, 4);
        s.AvoidObjects = s.AvoidRoads = false;
        placed = Fill(world, s, new Vector2(630, 640));
        Assert.Contains(placed, p => Gap(p) < 0);
        Assert.Contains(placed, p => Road(p) < 0);

        // A house in the mix keeps its own half width away too, and houses do not stand in each other.
        s = Settings((House, 1));
        s.Density = 100;
        placed = Fill(world, s, new Vector2(640, 640));
        Assert.InRange(placed.Count, 5, 78);
        Assert.All(placed, p => Assert.True(Gap(p) >= 1 + p.Radius - 1e-3));
        for (int i = 0; i < placed.Count; i++)
            for (int k = i + 1; k < placed.Count; k++)
                Assert.True(Vector3.Distance(placed[i].Ground, placed[k].Ground) >= placed[i].Radius + placed[k].Radius - 1e-3);
    }

    [Fact]
    public void The_index_finds_what_going_through_every_object_finds()
    {
        var world = World();
        int pier = Model(world, @"a3\structures_f\pier.p3d", new Vector3(180, 6, 20), Vector3.Zero);
        var random = new Random(5);
        void Add(int n) { for (int k = 0; k < n; k++) world.Objects.Add(new WorldObject(world.NewObjectId(), random.Next(20) == 0 ? pier : random.Next(3), Somewhere())); }
        Matrix4x4 Somewhere() => ObjectRotation.Compose(new Vector3(random.NextSingle() * 1400 - 60, 10, random.NextSingle() * 1400 - 60), random.Next(360), random.Next(-40, 40), random.Next(-40, 40), 0.5 + random.NextDouble());
        Add(600);
        var index = new ObjectIndex(world);
        for (int round = 0; round < 3; round++)
        {
            for (int t = 0; t < 40; t++)
            {
                float x = random.NextSingle() * 1280, z = random.NextSingle() * 1280, margin = random.Next(4);
                bool Hit(int k) => !world.Objects[k].Deleted && Footprint.Of(world.Models[world.Objects[k].ModelIndex], world.Objects[k].Transform).Covers(x, z, margin);
                var found = new List<int>();
                // Covers rounds no corners off: a corner reaches up to 1.42 times the margin (more on six-sided ones).
                index.Near(x, z, margin * 2 + 0.01f, k => { if (Hit(k)) found.Add(k); return true; });
                Assert.Equal(Enumerable.Range(0, world.Objects.Count).Where(Hit), found.Order());
            }
            // Move some, delete some, add some.
            var moved = Enumerable.Range(0, 100).Select(_ => random.Next(world.Objects.Count)).Distinct().ToArray();
            foreach (int k in moved)
            {
                var o = world.Objects[k];
                o.Transform = Somewhere();
                o.Deleted = random.Next(3) == 0;
                world.Objects[k] = o;
            }
            Add(200);
            index.Update(moved);
        }
    }
}

/// <summary>The brush and the roads on real terrains (the owner's Meravos and Bohemia's Stratis), read only.</summary>
public class MeravosBrushTests
{
    private const string Meravos = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp", Stratis = @"E:\PDrive\a3\map_stratis\Stratis.wrp";

    [Theory]
    [InlineData(Meravos, @"z\arm\addons\Meravos")]
    [InlineData(Stratis, @"a3\map_stratis")]
    public void Roads_lie_where_no_plants_stand(string wrp, string addon)
    {
        Assert.SkipUnless(File.Exists(wrp), "needs the terrain on the project drive");
        var world = WrpImporter.Load(wrp);
        world.AddonPath = addon;
        var roads = RoadShapes.Find(world, new ProjectDrive(@"E:\PDrive"));
        Assert.NotNull(roads);
        Assert.True(roads.Roads.Count > 20);
        Assert.All(roads.Roads, r => Assert.InRange(r.Width, 1, 30));
        Assert.All(roads.Roads, r => Assert.InRange(r.Type, 1, 99));
        var shifted = new RoadNetwork(roads.Roads.Select(r => r with { Points = r.Points.Select(p => p + new Vector2(20, 20)).ToArray() }).ToList());
        int on = 0, onShifted = 0;
        foreach (var o in world.Objects)
        {
            if (!ObjectBrush.IsPlant(world.Models[o.ModelIndex])) continue;
            if (roads.IsNear(o.Transform.M41, o.Transform.M43, 0)) on++;
            if (shifted.IsNear(o.Transform.M41, o.Transform.M43, 0)) onShifted++;
        }
        TestContext.Current.TestOutputHelper?.WriteLine($"{Path.GetFileName(wrp)}: {roads.Roads.Count} roads, plants on them {on}, on roads shifted by 20 m {onShifted}");
        Assert.True(onShifted > 100 && on * 10 < onShifted, $"{on} plants on roads, {onShifted} on shifted ones");
    }

    [Fact]
    public void A_big_brush_stays_quick_among_200_000_objects()
    {
        Assert.SkipUnless(File.Exists(Meravos), "needs Meravos");
        var world = WrpImporter.Load(Meravos);
        var drive = new ProjectDrive(@"E:\PDrive");
        ModelBoundsReader.ReadAll(world.Models, drive, Path.Combine(TerrainLoader.CacheFolder, "model-bounds.tsv"));
        world.AddonPath = @"z\arm\addons\Meravos";
        world.Roads = RoadShapes.Find(world, drive);
        var sw = Stopwatch.StartNew();
        var index = new ObjectIndex(world);
        long built = sw.ElapsedMilliseconds;
        var s = new BrushSettings
        {
            Radius = 100,
            Density = 200,
            Items = [new BrushItem { Name = "pine", Path = @"a3\plants_f\tree\t_pinuss2s_f.p3d" }, new BrushItem { Name = "ficus", Path = @"a3\plants_f\bush\b_ficusc1s_f.p3d" }],
        };
        var models = s.Items.Select(i => world.Models.TryGetIndex(i.Path, out int m) ? world.Models[m] : null).ToArray();
        Assert.DoesNotContain(null, models);
        var brush = new ObjectBrush(world, index);
        // Chora: streets, houses and walls; the forest; open ground.
        var town = world.Objects.Where(o => world.Models[o.ModelIndex].Category == ObjectCategory.Building).GroupBy(o => ((int)(o.Transform.M41 / 100), (int)(o.Transform.M43 / 100))).MaxBy(g => g.Count())!.Key;
        var at = new Vector2(town.Item1 * 100 + 50, town.Item2 * 100 + 50);
        brush.Fill(s, models, at, at, 1);
        sw.Restart();
        for (ulong k = 0; k < 10; k++) brush.Fill(s, models, at, at, k);
        double each = sw.Elapsed.TotalMilliseconds / 10;
        var placed = brush.Fill(s, models, at, at, 1);
        TestContext.Current.TestOutputHelper?.WriteLine($"index {built} ms, 100 m brush at 200/ha over the town {each:0.0} ms, {placed.Count} placed of {Math.PI * 200:0}");
        Assert.True(built < 1500 && each < 100, $"index {built} ms, brush {each} ms");
        // Nothing in a house or wall, nothing on a street.
        foreach (var p in placed)
        {
            Assert.False(world.Roads!.IsNear(p.Ground.X, p.Ground.Z, 2.99f));
            index.Near(p.Ground.X, p.Ground.Z, 2, k =>
            {
                var o = world.Objects[k];
                var m = world.Models[o.ModelIndex];
                Assert.False(!ObjectBrush.IsPlant(m) && Footprint.Of(m, o.Transform).Covers(p.Ground.X, p.Ground.Z, 0.99f), $"{m.Name} at {p.Ground}");
                return true;
            });
        }
    }
}

/// <summary>Brush strokes in the editor: undo, layers, erasing, saved brushes, and the whole window with mouse and keys.</summary>
public class BrushEditingTests
{
    private const string Pine = @"a3\plants_f\tree\t_pine.p3d", Ficus = @"a3\plants_f\bush\b_ficus.p3d";

    /// <summary>The flat test terrain with a house at (640, 640), layers "default", "trees" and "bushes", and a brush of pines and ficus.</summary>
    private static (EditorSession Session, TerrainWorld World) Open(TempFolder t)
    {
        var world = ObjectBrushTests.World();
        world.Layers.Add(new ObjectLayer("trees"));
        world.Layers.Add(new ObjectLayer("bushes"));
        world.Objects.Add(new WorldObject(1, 2, Matrix4x4.CreateTranslation(640, 12.5f, 640)));
        world.Roads = new RoadNetwork([new RoadLine([new Vector2(560, 720), new Vector2(600, 640), new Vector2(720, 590)], 7, 3)]);
        var s = new EditorSession(HeadlessUi.Settings(t)) { BrushSeed = 1 };
        s.Terrain = new LoadedTerrain(world, null, null, []);
        s.AddToBrush(Pine, "t_pine", null);
        s.AddToBrush(Ficus, "b_ficus", null);
        s.Brush.Radius = 40;
        s.Brush.Density = 100;
        s.BrushEdited();
        s.ActiveLayer = 1;
        return (s, world);
    }

    [Fact]
    public Task A_click_places_exactly_the_preview_as_one_undo_step() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var at = new Vector3(600, 10, 600);
        var preview = s.PreviewBrush(at, BrushMode.Paint);
        Assert.InRange(preview.Count, 35, 60);
        Assert.Contains($"{preview.Count} objects", s.BrushText);
        Assert.Contains("trees", s.BrushText);
        Assert.Equal(1, world.LiveObjectCount); // a preview changes nothing

        Assert.True(s.BeginStroke(at, BrushMode.Paint));
        s.EndStroke();
        Assert.Equal(preview.Select(p => p.Transform), world.Objects.Skip(1).Select(o => o.Transform));
        Assert.All(world.Objects.Skip(1), o => Assert.Equal(1, o.Layer));
        Assert.Equal(world.Objects.Count, world.Objects.Select(o => o.Id).Distinct().Count());
        Assert.Equal($"Paint {preview.Count} objects", s.History!.UndoName);
        Assert.True(s.IsDirty);

        s.Undo();
        Assert.Equal(1, world.LiveObjectCount);
        Assert.False(s.CanUndo);
        s.Redo();
        Assert.Equal(1 + preview.Count, world.LiveObjectCount);
        Assert.True(s.PreviewBrush(at, BrushMode.Paint).Count < preview.Count / 4); // painted already
    });

    [Fact]
    public Task Undo_in_the_middle_of_a_stroke_ends_and_undoes_it() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        s.BeginStroke(new Vector3(300, 10, 300), BrushMode.Paint);
        s.StrokeTo(new Vector3(400, 10, 300));
        int painted = world.LiveObjectCount - 1;
        Assert.InRange(painted, 80, 145);
        s.Undo(); // Ctrl+Z with the button still down
        Assert.False(s.IsStroking);
        Assert.Equal(1, world.LiveObjectCount);
        Assert.Equal($"Paint {painted} objects", s.History!.RedoName);

        // Escape instead: nothing stays, and nothing is left to undo.
        s.BeginStroke(new Vector3(300, 10, 300), BrushMode.Paint);
        Assert.True(world.LiveObjectCount > 20);
        s.CancelStroke();
        Assert.Equal(1, world.LiveObjectCount);
        Assert.False(s.CanUndo);

        // An edit made in the middle of a stroke comes after it, and both are undone in order.
        s.Select([0]);
        s.BeginStroke(new Vector3(300, 10, 300), BrushMode.Paint);
        int now = world.LiveObjectCount;
        s.DeleteSelection();
        s.StrokeTo(new Vector3(900, 10, 300)); // the stroke is over: this does nothing
        Assert.Equal(now - 1, world.LiveObjectCount);
        s.Undo();
        Assert.Equal(now, world.LiveObjectCount);
        s.Undo();
        Assert.Equal(1, world.LiveObjectCount);
    });

    [Fact]
    public Task Erasing_takes_the_mix_or_the_layer_and_leaves_locked_layers() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var at = new Vector3(300, 10, 300);
        void Paint(int layer, Vector3 where)
        {
            s.ActiveLayer = layer;
            s.BeginStroke(where, BrushMode.Paint);
            s.EndStroke();
        }
        Paint(1, at);
        Paint(2, new Vector3(340, 10, 300));
        int trees = world.Objects.Count(o => o.Layer == 1), bushes = world.Objects.Count(o => o.Layer == 2);
        Assert.True(trees > 20 && bushes > 5);

        // Shift: only the brush's layer, whatever stands in it.
        s.ActiveLayer = 2;
        s.BeginStroke(at, BrushMode.EraseLayer);
        s.StrokeTo(new Vector3(340, 10, 300));
        s.EndStroke();
        Assert.Equal(1 + trees, world.LiveObjectCount);
        Assert.Equal($"Erase {bushes} objects", s.History!.UndoName);
        s.Undo();
        Assert.Equal(1 + trees + bushes, world.LiveObjectCount);

        // Ctrl: the mix, from every open layer; a locked one keeps its own.
        s.SetLayerLocked(1, true);
        s.BeginStroke(at, BrushMode.EraseMix);
        s.StrokeTo(new Vector3(340, 10, 300));
        s.EndStroke();
        Assert.Equal(1 + trees, world.LiveObjectCount);
        s.SetLayerLocked(1, false);
        s.Brush.Items.RemoveAt(1); // pines only
        s.BrushEdited();
        s.BeginStroke(at, BrushMode.EraseMix);
        s.EndStroke();
        Assert.All(world.Objects.Where(o => !o.Deleted && o.Layer == 1), o => Assert.Equal(1, o.ModelIndex));
        // The house is not in the mix.
        s.BeginStroke(new Vector3(640, 10, 640), BrushMode.EraseMix);
        s.EndStroke();
        Assert.False(world.Objects[0].Deleted);
    });

    [Fact]
    public Task The_brush_refuses_a_locked_or_hidden_layer_and_an_empty_mix() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var at = new Vector3(300, 10, 300);
        s.SetLayerLocked(1, true);
        Assert.False(s.BeginStroke(at, BrushMode.Paint));
        Assert.Empty(s.PreviewBrush(at, BrushMode.Paint));
        Assert.Contains("locked", s.BrushText);
        s.SetLayerLocked(1, false);
        s.SetLayerVisible(1, false);
        Assert.False(s.BeginStroke(at, BrushMode.Paint));
        s.SetLayerVisible(1, true);
        s.Brush.Items.Clear();
        s.BrushEdited();
        Assert.False(s.BeginStroke(at, BrushMode.Paint));
        Assert.Contains("empty", s.BrushProblem());
        Assert.Equal(1, world.LiveObjectCount);

        // The target layer stays the same one when another before it goes, and falls back when it goes itself.
        s.ActiveLayer = 2;
        s.DeleteLayer(1);
        Assert.Equal("bushes", world.Layers[s.ActiveLayer].Name);
        s.Undo();
        Assert.Equal(2, s.ActiveLayer);
        s.DeleteLayer(2);
        Assert.Equal(0, s.ActiveLayer);
    });

    [Fact]
    public Task Brushes_are_kept_between_starts_and_under_names() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        s.Brush.Items[0].Share = 80;
        s.SaveBrushAs("Pine forest");
        s.Brush.Radius = 7;
        s.Brush.Items[0].Share = 10; // the saved one keeps its 80
        s.BrushEdited();
        s.SaveBrushAs("Garden");
        s.LoadBrush("pine forest");
        Assert.Equal(40, s.Brush.Radius);
        s.Brush.Density = 333;
        s.BrushEdited();
        s.SaveBrush();

        var again = new EditorSession(AppSettings.Load(t.File("settings.json")));
        Assert.Equal(333, again.Brush.Density);
        Assert.Equal(new[] { "Garden", "Pine forest" }, again.Settings.Brushes.Select(b => b.Name));
        Assert.Equal(80, again.Settings.Brushes[1].Items[0].Share);
        Assert.Equal(100, again.Settings.Brushes[1].Density);
        Assert.Equal(Ficus, again.Brush.Items[1].Path);
        again.DeleteBrush("Garden");
        Assert.Single(AppSettings.Load(t.File("settings.json")).Brushes);

        // The mix of a selection: one house, and pines and ficus as painted.
        s.LoadBrush("Pine forest");
        s.BeginStroke(new Vector3(640, 10, 600), BrushMode.Paint);
        s.EndStroke();
        s.Select(Enumerable.Range(0, world.Objects.Count));
        int pines = world.Objects.Count(o => o.ModelIndex == 0), ficus = world.Objects.Count(o => o.ModelIndex == 1);
        s.NewBrush();
        s.BrushFromSelection();
        Assert.Equal(new[] { "t_pine", "b_ficus", "house" }, s.Brush.Items.Select(i => i.Name));
        Assert.Equal((float)ficus / pines, s.Brush.Items[1].Share / s.Brush.Items[0].Share, 0.01f);

        // Into a mix that has models already, only the new ones come, and the others keep their proportions.
        s.LoadBrush("Pine forest");
        float before = s.Brush.Items[0].Share / s.Brush.Items[1].Share;
        s.BrushFromSelection();
        Assert.Equal(new[] { "t_pine", "b_ficus", "house" }, s.Brush.Items.Select(i => i.Name));
        Assert.Equal(before, s.Brush.Items[0].Share / s.Brush.Items[1].Share, 0.001f);
    });

    [Fact]
    public Task Shares_are_percent_of_the_whole_and_changed_values_go_back() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, _) = Open(t);
        s.AddToBrush(@"a3\structures_f\house.p3d", "house", null);
        (s.Brush.Items[0].Share, s.Brush.Items[1].Share, s.Brush.Items[2].Share) = (60, 30, 10);
        s.SaveBrushAs("Mix");
        var vm = new ObjectBrushViewModel(s);
        var mix = vm.Scatter;
        Assert.DoesNotContain(mix.Items, i => i.IsChanged);

        // One share up: the others share the rest as before.
        mix.Items[2].Percent = "55";
        Assert.Equal(new[] { "30", "15", "55" }, mix.Items.Select(i => i.Percent));
        Assert.All(mix.Items, i => Assert.True(i.IsChanged));
        Assert.Equal("Mix*", vm.Saved.ShownName);
        mix.Items[2].Percent = "10 %";
        Assert.DoesNotContain(mix.Items, i => i.IsChanged);
        Assert.Equal("Mix", vm.Saved.ShownName);

        // To the top and back again without losing the proportions of the others.
        mix.Items[2].Share = 100;
        Assert.Equal("99", mix.Items[2].Percent);
        mix.Items[2].Share = 10;
        Assert.Equal(new[] { "60", "30", "10" }, mix.Items.Select(i => i.Percent));
        mix.EvenSharesCommand.Execute(null);
        Assert.Equal(new[] { "33", "33", "33" }, mix.Items.Select(i => i.Percent));

        // Each value knows it changed, and its arrow puts back only itself.
        s.LoadBrush("Mix");
        Assert.False(mix.DensityChanged || mix.SlopeChanged || mix.TurnChanged || mix.SizeChanged || mix.LeanChanged || mix.WhereChanged);
        mix.Density = "300";
        mix.SlopeMax = "20";
        mix.RandomTurn = false;
        Assert.True(mix.DensityChanged && mix.SlopeChanged && mix.TurnChanged && mix.WhereChanged && !mix.RoadsChanged && !mix.LeanChanged);
        mix.ResetCommand.Execute("slope");
        Assert.True(mix.DensityChanged && !mix.SlopeChanged && mix.TurnChanged);
        mix.ResetCommand.Execute("density");
        mix.ResetCommand.Execute("turn");
        Assert.False(s.BrushHasChanges);
        Assert.Equal("Slope 0–35°, roads 3 m, 2 more", mix.WhereText);

        // A settings file from before: one switch, off, for turn, size and lean.
        var old = System.Text.Json.JsonSerializer.Deserialize<BrushSettings>("""{ "Randomize": false, "ScaleMin": 0.5, "Lean": 9 }""")!;
        old.Clamp();
        Assert.Equal((false, 1f, 1f, 0f), (old.RandomTurn, old.ScaleMin, old.ScaleMax, old.Lean));
        Assert.DoesNotContain("Randomize", System.Text.Json.JsonSerializer.Serialize(old));
    });

    [Fact]
    public void Everything_but_the_name_and_the_size_makes_another_brush()
    {
        var a = new BrushSettings { Items = [new BrushItem { Name = "t_pine", Path = Pine, Share = 30 }, new BrushItem { Name = "b_ficus", Path = Ficus, Share = 60 }] };
        foreach (var p in typeof(BrushSettings).GetProperties().Where(p => p.CanWrite && p.Name != nameof(BrushSettings.RandomizeAll)))
        {
            var b = a.Copy();
            Assert.True(a.SameAs(b) && b.SameAs(a));
            object? v = p.GetValue(b);
            p.SetValue(b, v switch
            {
                float f => f + 0.5f,
                bool on => !on,
                string text => text + "x",
                List<string> names => new List<string>(names) { "my_grass" },
                List<BrushItem> items => new List<BrushItem> { items[0] with { Share = 12 }, items[1] },
                _ => throw new InvalidOperationException($"{p.Name}: the test does not know its type"),
            });
            Assert.True(a.SameAs(b) == p.Name is nameof(BrushSettings.Name) or nameof(BrushSettings.Radius), p.Name);
        }

        // Shares count by what they are of the whole.
        var scaled = a.Copy();
        foreach (var i in scaled.Items) i.Share *= 100f / 90;
        Assert.True(a.SameAs(scaled));

    }

    [Fact]
    public Task A_saved_brush_changes_only_when_it_is_saved_again() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, _) = Open(t);
        var dialogs = new FakeDialogs();
        s.Dialogs = dialogs;
        var vm = new ObjectBrushViewModel(s);
        var w = new Window { Width = 330, Height = 700, Content = new ObjectBrushView { DataContext = vm } };
        w.Show();
        HeadlessUi.Pump(5);
        T Find<T>(string name) where T : Control => w.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        var list = Find<ComboBox>("SavedList");
        // What the list shows closed: the name, bold and with a star while there are changes.
        string State() => list.GetVisualDescendants().OfType<TextBlock>().First(b => b.IsEffectivelyVisible && b.Text is { Length: > 0 }).Text!;
        void Click(string name)
        {
            if (name == "SaveButton") Assert.True(Find<Button>(name).IsEffectivelyEnabled, name);
            if (name == "RevertButton") Assert.True(vm.Saved.CanRevert);
            (name switch { "SaveButton" => (System.Windows.Input.ICommand)vm.Saved.SaveCommand, "RevertButton" => vm.Saved.RevertCommand, _ => vm.Saved.NewCommand }).Execute(null);
            HeadlessUi.Pump(3);
        }
        int Saved(string name) => AppSettings.Load(t.File("settings.json")).Brushes.Single(b => b.Name == name).Items.Count;

        // A new brush gets its name at the first save.
        Assert.Equal("New brush*", State());
        dialogs.TextAnswers.Enqueue("Forest");
        Click("SaveButton");
        Assert.Equal("Forest", list.SelectedItem);
        Assert.Equal("Forest", State());
        Assert.False(Find<Button>("SaveButton").IsEffectivelyEnabled || vm.Saved.CanRevert);

        // Taking a model out shows as a change, and Revert brings it back.
        vm.Scatter.Items[1].RemoveCommand.Execute(null);
        HeadlessUi.Pump(3);
        Assert.Equal("Forest*", State());
        Assert.Equal(2, Saved("Forest"));
        if (Environment.GetEnvironmentVariable("DTS_TEST_SHOTS") is { Length: > 0 } shots)
            w.CaptureRenderedFrame()?.Save(System.IO.Path.Combine(shots, "brush-changed.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        Click("RevertButton");
        Assert.Equal(2, vm.Scatter.Items.Count);
        Assert.Equal("Forest", State());

        // The size is not a change, a share is; its slider keeps its row.
        s.Brush.Radius = 77;
        s.BrushEdited();
        Assert.Equal("Forest", State());
        var row = vm.Scatter.Items[0];
        row.Share = 20;
        HeadlessUi.Pump(3);
        Assert.Same(row, vm.Scatter.Items[0]);
        Assert.Equal("Forest*", State());

        // New asks first. Cancel keeps everything, Save writes the change, and the new brush is empty.
        dialogs.SaveAnswers.Enqueue(SaveChoice.Cancel);
        Click("NewButton");
        Assert.Equal(2, vm.Scatter.Items.Count);
        dialogs.SaveAnswers.Enqueue(SaveChoice.Save);
        Click("NewButton");
        Assert.Equal(2, dialogs.SaveQuestions);
        Assert.Empty(vm.Scatter.Items);
        Assert.Null(list.SelectedItem);
        Assert.Equal(77, s.Brush.Radius);
        Assert.Equal(20, s.FindBrush("Forest")!.Items[0].Share);

        // A second brush beside the first; the first name typed again is not overwritten without a yes.
        s.AddToBrush(Ficus, "b_ficus", null);
        HeadlessUi.Pump(3);
        dialogs.TextAnswers.Enqueue("forest");
        Click("SaveButton");
        Assert.Equal(2, Saved("Forest"));
        dialogs.TextAnswers.Enqueue("Garden");
        Click("SaveButton");
        Assert.Equal("Garden", list.SelectedItem);
        Assert.Equal(new[] { "Forest", "Garden" }, list.Items.Cast<string>());

        // Switching in the list: at once when nothing changed, after a question when something did.
        list.SelectedItem = "Forest";
        HeadlessUi.Pump(3);
        Assert.Equal(2, vm.Scatter.Items.Count);
        Assert.Equal(2, dialogs.SaveQuestions);
        vm.Scatter.Density = "300";
        list.SelectedItem = "Garden"; // Cancel: no answer is queued
        HeadlessUi.Pump(5);
        Assert.Equal(3, dialogs.SaveQuestions);
        Assert.Equal("Forest", list.SelectedItem);
        Assert.Equal("300", vm.Scatter.Density);
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        list.SelectedItem = "Garden";
        HeadlessUi.Pump(5);
        Assert.Equal("Garden", list.SelectedItem);
        Assert.Single(vm.Scatter.Items);
        list.SelectedItem = "Forest";
        HeadlessUi.Pump(5);
        Assert.Equal("100", vm.Scatter.Density);

        // The change and its mark are still there after a restart.
        vm.Scatter.Items[0].RemoveCommand.Execute(null);
        s.SaveBrush();
        var again = new EditorSession(AppSettings.Load(t.File("settings.json")));
        Assert.True(again.BrushHasChanges);
        Assert.Equal("Forest", again.SavedBrush!.Name);
        Assert.Equal(2, again.SavedBrush.Items.Count);

        // Deleting the brush in use leaves an empty one.
        dialogs.ConfirmAnswers.Enqueue(true);
        vm.Saved.DeleteSavedCommand.Execute(null);
        HeadlessUi.Pump(3);
        Assert.Empty(vm.Scatter.Items);
        Assert.Equal(new[] { "Garden" }, list.Items.Cast<string>());
        Assert.Null(list.SelectedItem);
        w.Close();
    });

    [Fact]
    public Task The_window_paints_erases_and_resizes_with_mouse_and_keys() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940 };
        window.DataContext = new MainWindowViewModel(s, dialogs);
        window.Show();
        HeadlessUi.Pump(20);
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        float w = (float)viewport.Bounds.Width, h = (float)viewport.Bounds.Height;
        viewport.Camera.LookAt(new Vector3(620, 10, 620), 0.3f, -0.65f, 170);
        Point ToWindow(Vector3 p)
        {
            var sp = viewport.Camera.WorldToScreen(p, w, h)!.Value;
            return viewport.TranslatePoint(new Point(sp.X, sp.Y), window)!.Value;
        }
        void Key(PhysicalKey key, RawInputModifiers m = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, m);
            window.KeyReleaseQwerty(key, m);
            HeadlessUi.Pump(2);
        }

        // 5 turns the brush on and brings its panel up; the preview follows the mouse.
        var at = ToWindow(new Vector3(620, 10, 620));
        viewport.Focus();
        Key(PhysicalKey.Digit5);
        Assert.Equal(EditTool.Brush, s.Tool);
        var panel = window.GetVisualDescendants().OfType<ObjectBrushView>().Single();
        Assert.True(panel.IsEffectivelyVisible && panel.Bounds.Width > 200, $"panel {panel.Bounds}");
        Assert.Null(viewport.BrushGround);
        window.MouseMove(at);
        HeadlessUi.Pump(3);
        SessionEditingTests.Near(new Vector3(620, 10, 620), viewport.BrushGround!.Value, 0.5f);
        int preview = viewport.BrushPreview.Count;
        Assert.InRange(preview, 25, 60);
        EditorWindowTests.Shot(window, "brush-preview.png");

        // Paint by dragging to the right; the click selects nothing.
        window.MouseDown(at, MouseButton.Left);
        var end = ToWindow(new Vector3(680, 10, 610));
        window.MouseMove(new Point((at.X + end.X) / 2, (at.Y + end.Y) / 2));
        window.MouseMove(end);
        window.MouseUp(end, MouseButton.Left);
        HeadlessUi.Pump(3);
        int painted = world.LiveObjectCount - 1;
        Assert.True(painted > preview, $"{painted} painted, {preview} in the first circle");
        Assert.Empty(s.Selection);
        Assert.Equal($"Paint {painted} objects", s.History!.UndoName);
        Assert.All(world.Objects.Skip(1), o => Assert.False(world.Roads!.IsNear(o.Transform.M41, o.Transform.M43, 2.3f))); // the box middle of a leaning tree is up to 0.7 m off its foot
        Assert.All(world.Objects.Skip(1), o => Assert.False(Math.Abs(o.Transform.M41 - 640) < 6 && Math.Abs(o.Transform.M43 - 640) < 4)); // not in the house

        // Ctrl shows the eraser at once and erases; undo by key brings the objects back.
        window.KeyPressQwerty(PhysicalKey.ControlLeft, RawInputModifiers.Control);
        HeadlessUi.Pump(2);
        Assert.Equal(BrushMode.EraseMix, viewport.BrushMode);
        EditorWindowTests.Shot(window, "brush-erase.png");
        window.MouseDown(end, MouseButton.Left, RawInputModifiers.Control);
        window.MouseUp(end, MouseButton.Left, RawInputModifiers.Control);
        Assert.InRange(world.LiveObjectCount, 1, painted - 20);
        window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        window.KeyReleaseQwerty(PhysicalKey.ControlLeft, RawInputModifiers.None);
        HeadlessUi.Pump(2);
        Assert.Equal(painted + 1, world.LiveObjectCount);
        Assert.Equal(BrushMode.Paint, viewport.BrushMode);

        // Size: Ctrl and the wheel, and the keys right of P.
        float radius = s.Brush.Radius;
        window.MouseWheel(end, new Avalonia.Vector(0, 1), RawInputModifiers.Control);
        Assert.Equal(radius * 1.15f, s.Brush.Radius, 2);
        Key(PhysicalKey.BracketLeft);
        Assert.Equal(radius, s.Brush.Radius, 2);

        // The panel's fields: a typed density, a share by its slider's value, and taking an item out.
        var vm = (ObjectBrushViewModel)panel.DataContext!;
        vm.Scatter.Density = "250";
        Assert.Equal(250, s.Brush.Density);
        vm.Scatter.Density = "many";
        Assert.Equal("250", vm.Scatter.Density);
        vm.RadiusSlider = 0;
        Assert.Equal("1", vm.Radius);
        vm.Radius = "30";
        vm.Scatter.Items[0].Share = 75;
        vm.Scatter.Items[1].Share = 25;
        Assert.Equal("75", vm.Scatter.Items[0].Percent);
        var row = vm.Scatter.Items[1];
        row.RemoveCommand.Execute(null);
        Assert.Single(s.Brush.Items);
        Assert.Equal("100", vm.Scatter.Items[0].Percent);

        // A model dragged from the assets joins the mix.
        s.DraggedAsset = (Ficus, null);
        Assert.True(vm.Scatter.DropAsset());
        s.DraggedAsset = null;
        Assert.Equal(2, vm.Scatter.Items.Count);
        EditorWindowTests.Shot(window, "brush-panel.png");

        // Docked in a wide place its three groups stand side by side, as in the approved mockup.
        var wide = new Window { Width = 960, Height = 330, Content = new ObjectBrushView { DataContext = vm } };
        wide.Show();
        HeadlessUi.Pump(5);
        var groups = wide.GetVisualDescendants().OfType<WrapPanel>().Single(p => p.Name == "Sections").Children;
        Assert.Equal(3, groups.Select(g => g.Bounds.X).Distinct().Count());
        Assert.Single(groups.Select(g => g.Bounds.Y).Distinct());
        if (Environment.GetEnvironmentVariable("DTS_TEST_SHOTS") is { Length: > 0 } shots)
            wide.CaptureRenderedFrame()?.Save(System.IO.Path.Combine(shots, "brush-wide.png"), new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        wide.Close();
        Assert.Single(panel.GetVisualDescendants().OfType<WrapPanel>().Single(p => p.Name == "Sections").Children.Select(g => g.Bounds.X).Distinct());

        // Escape leaves the brush, and the inspector comes back to the front.
        viewport.Focus();
        Key(PhysicalKey.Escape);
        Assert.Equal(EditTool.Select, s.Tool);
        HeadlessUi.Pump(5);
        Assert.True(window.GetVisualDescendants().OfType<InspectorView>().Single().IsEffectivelyVisible);

        // Closing the window keeps a brush that was changed and not used since.
        vm.Radius = "33";
        window.Close();
        HeadlessUi.Pump(5);
        Assert.Equal(33, AppSettings.Load(t.File("settings.json")).Brush.Radius);
    });
}
