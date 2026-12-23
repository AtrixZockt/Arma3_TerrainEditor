using System.Numerics;
using DiGii.TerrainStudio.Checks;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>What the checks find and, as important, what they leave alone.</summary>
public class CheckTests
{
    private const string House = @"a3\structures_f\house.p3d", Tree = @"a3\plants_f\tree\t_pine.p3d", Bush = @"a3\plants_f\bush\b_ficus.p3d",
        Rock = @"a3\rocks_f\stone.p3d", Crate = @"a3\misc\crate.p3d", Wire = @"a3\misc\pole_wire.p3d", Coral = @"a3\plants_f\bw_coral.p3d", Pier = @"a3\misc\pier_long.p3d", Gate = @"a3\misc\bargate.p3d";

    /// <summary>
    /// An L-shaped house, zero point in the middle of its floor, 1 m of foundation, with a door gap of 1.5 m, a flat roof that
    /// covers the whole box and posts of a porch in the open corner. The walls run from (-5,-5) round to (5,5), without x &gt; 0, z &gt; 0.
    /// </summary>
    private static ModelMesh LHouse(float down = 1)
    {
        var v = new List<MeshVertex>();
        var indices = new List<uint>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            uint n = (uint)v.Count;
            foreach (var p in new[] { a, b, c, d }) v.Add(new MeshVertex(p, Vector3.UnitY, Vector2.Zero, Vector2.Zero));
            indices.AddRange([n, n + 1, n + 2, n, n + 2, n + 3]);
        }
        void Wall(float x0, float z0, float x1, float z1) => Quad(new(x0, -down, z0), new(x1, -down, z1), new(x1, 3, z1), new(x0, 3, z0));
        Wall(-5, -5, -1, -5); Wall(0.5f, -5, 5, -5); // the door is between -1 and 0.5
        Wall(5, -5, 5, 0); Wall(5, 0, 0, 0); Wall(0, 0, 0, 5); Wall(0, 5, -5, 5); Wall(-5, 5, -5, -5);
        Quad(new(-5, 3, -5), new(5, 3, -5), new(5, 3, 5), new(-5, 3, 5));
        Wall(4.9f, 4.8f, 5, 4.8f); // a post, too slim to be a wall
        return new ModelMesh(House, [new MeshLod(1, v.ToArray(), indices.ToArray(), [new MeshSection(0, indices.Count, null, Vector4.One)])]);
    }

    [Fact]
    public void A_wall_plan_is_the_house_and_not_its_box()
    {
        var plan = WallPlan.Of(LHouse(), Vector3.Zero);
        Assert.False(plan.IsEmpty);
        Assert.InRange(plan.Depth(-2.5f, 2), 2.2f, 2.8f); // cells of 25 cm
        Assert.True(plan.Depth(-2.5f, -2.5f) > 2);
        Assert.True(plan.Depth(3, -2) > 1.5f);
        Assert.Equal(0, plan.Depth(3, 3));    // under the roof of the porch
        Assert.Equal(0, plan.Depth(-6, 0));
        Assert.Equal(0, plan.Depth(500, 500));
        Assert.True(plan.Depth(-0.2f, -4.4f) > 0.3f); // behind the door
        Assert.All(plan.Feet, f => Assert.Equal(-1, f.Bottom, 3));
        Assert.True(plan.Feet.Count > 80, $"{plan.Feet.Count}");

        // Things without walls: a table, and a wall on its own.
        Assert.True(WallPlan.Of(new ModelMesh("x", []), Vector3.Zero).IsEmpty);
        var flat = new MeshVertex[] { new(new(-2, 0.8f, -2), Vector3.UnitY, default, default), new(new(2, 0.8f, -2), Vector3.UnitY, default, default), new(new(0, 0.8f, 2), Vector3.UnitY, default, default) };
        Assert.True(WallPlan.Of(new ModelMesh("x", [new MeshLod(1, flat, [0, 1, 2], [])]), Vector3.Zero).IsEmpty);
    }

    private sealed class Ground
    {
        public TerrainWorld World { get; }
        private readonly WallPlan plan;
        public WallPlan Plan => plan;

        /// <summary>Flat at 5 m, falling into the sea west of x = 300.</summary>
        public Ground(Func<float, float, float>? height = null, float foundation = 1)
        {
            plan = WallPlan.Of(LHouse(foundation), Vector3.Zero);
            var h = new float[128 * 128];
            for (int z = 0; z < 128; z++) for (int x = 0; x < 128; x++) h[z * 128 + x] = height?.Invoke(x * 10, z * 10) ?? (x < 30 ? -10 : 5);
            World = new TerrainWorld("Checks", new HeightField(128, 128, 10, h));
            foreach (var (path, lo, hi) in new[]
            {
                (House, new Vector3(-5, -foundation, -5), new Vector3(5, 3, 5)), (Tree, new(-3, 0, -3), new(3, 12, 3)), (Bush, new(-1, 0, -1), new(1, 2, 1)),
                (Rock, new(-2, -1, -2), new(2, 2, 2)), (Crate, new(-0.5f, 0, -0.5f), new(0.5f, 1, 0.5f)), (Wire, new(-20, 6, -0.1f), new(20, 7, 0.1f)),
                (Coral, new(-1, 0, -1), new(1, 1, 1)), (Pier, new(-10, -8, -3), new(10, 0, 3)), (Gate, new(-3, 0, -0.2f), new(3, 1, 0.2f)),
            })
            {
                var m = World.Models[World.Models.GetOrAdd(path)];
                (m.Center, m.BoundsMin, m.BoundsMax) = (Vector3.Zero, lo, hi);
            }
        }

        public int Add(string model, float x, float z, float over = 0, double heading = 0, double pitch = 0)
        {
            World.Objects.Add(new WorldObject(World.Objects.Count + 1, World.Models.GetOrAdd(model), ObjectRotation.Compose(new Vector3(x, World.Heights.SurfaceHeight(x, z) + over, z), heading, pitch, 0, 1), 0));
            return World.Objects.Count - 1;
        }

        public List<Finding> Check() => new TerrainChecker(World, new ObjectIndex(World), m => World.Models[m].Path == House ? plan : WallPlan.None).Run();
    }

    [Fact]
    public void Plants_are_found_inside_the_walls_only()
    {
        var g = new Ground();
        int house = g.Add(House, 600, 600, heading: 90);
        // Turned by 90 degrees the open corner (+x, +z) lies at (+x, -z) on the map.
        int inside = g.Add(Tree, 597, 597);
        g.Add(Tree, 603, 597);         // the porch
        g.Add(Bush, 607, 600);         // beside it
        g.Add(Bush, 597, 603, 3);      // in a pot on the roof
        g.Add(Crate, 598, 602);        // furniture
        var f = Assert.Single(g.Check());
        Assert.Equal((CheckKind.PlantInBuilding, inside, house), (f.Kind, f.Object, f.Other));
        Assert.Equal(2, f.Amount, 0);
        g.World.Objects[house] = g.World.Objects[house] with { Deleted = true };
        Assert.Equal(CheckKind.InTheAir, Assert.Single(g.Check()).Kind); // the pot, without its roof
    }

    [Fact]
    public void Roads_are_kept_free_but_for_what_belongs_on_them()
    {
        var g = new Ground();
        g.World.Roads = new RoadNetwork([new RoadLine([new(400, 800), new(1000, 800)], 8, 1)]);
        int tree = g.Add(Tree, 500, 802), rock = g.Add(Rock, 520, 797), crate = g.Add(Crate, 540, 801), house = g.Add(House, 700, 807.5f);
        g.Add(Tree, 510, 805);         // beside it
        g.Add(Crate, 560, 803.5f);     // half a metre in: a sign at the edge
        g.Add(Gate, 580, 800);
        g.Add(Wire, 600, 800);
        var found = g.Check().ToDictionary(f => f.Object);
        Assert.Equal(new[] { tree, rock, crate, house }, found.Keys.Order());
        Assert.Equal((CheckKind.PlantOnRoad, CheckLevel.Warning), (found[tree].Kind, found[tree].Level));
        Assert.Equal(2, found[tree].Amount, 1);
        Assert.Equal(CheckKind.PlantOnRoad, found[rock].Kind);
        Assert.Equal((CheckKind.ObjectOnRoad, CheckLevel.Hint), (found[crate].Kind, found[crate].Level));
        Assert.Equal(CheckKind.BuildingOnRoad, found[house].Kind);
        Assert.InRange(found[house].Amount, 1.2f, 1.6f);
    }

    [Fact]
    public void Doubles_strays_and_what_nobody_sees()
    {
        var g = new Ground();
        int first = g.Add(Tree, 600, 600), second = g.Add(Tree, 600.02f, 600, heading: 77);
        g.Add(Crate, 620, 600); g.Add(Crate, 620, 600, heading: 90); // two pieces about one corner
        int twin = g.Add(Crate, 640, 600), other = g.Add(Crate, 640, 600);
        int away = g.Add(Crate, 700, 700);
        var o = g.World.Objects[away];
        o.Transform.M41 = -5;
        g.World.Objects[away] = o;
        int buried = g.Add(Crate, 660, 600, -1.5f);
        int lost = g.Add(@"a3\nowhere\gone.p3d", 680, 600);
        g.World.Models[g.World.Objects[lost].ModelIndex].Problem = "not found";
        var found = g.Check().ToDictionary(f => f.Object);
        Assert.Equal(new[] { second, other, away, buried, lost }.Order(), found.Keys.Order());
        Assert.Equal((CheckKind.Duplicate, first), (found[second].Kind, found[second].Other));
        Assert.Equal((CheckKind.Duplicate, twin), (found[other].Kind, found[other].Other));
        Assert.Equal((CheckKind.OutsideTerrain, CheckLevel.Error), (found[away].Kind, found[away].Level));
        Assert.Equal(CheckKind.Buried, found[buried].Kind);
        Assert.Equal(0.5, found[buried].Amount, 2);
        Assert.Equal((CheckKind.MissingModel, CheckLevel.Error), (found[lost].Kind, found[lost].Level));
    }

    [Fact]
    public void In_the_air_means_nothing_is_under_it()
    {
        var g = new Ground();
        int bush = g.Add(Bush, 600, 600, 0.6f), crate = g.Add(Crate, 610, 600, 0.8f);
        g.Add(Crate, 620, 600); g.Add(Crate, 620.2f, 600, 1); g.Add(Bush, 620.1f, 600.1f, 2); // stacked, with a plant on top
        g.Add(Rock, 630, 600, 0.9f, pitch: 30);  // a tilted stone still in the ground with a corner
        g.Add(Wire, 640, 640);
        g.Add(Bush, 650, 600, 0.1f);
        // At sea: a coral on its floor, a land bush there, a crate afloat, a pier with a pot on it.
        g.Add(Coral, 100, 600);
        int drowned = g.Add(Bush, 120, 600);
        g.Add(Crate, 140, 600, 10);
        g.Add(Pier, 200, 600, 11); g.Add(Bush, 200, 600, 11);
        var found = g.Check().ToDictionary(f => f.Object);
        Assert.Equal(new[] { bush, crate, drowned }, found.Keys.Order());
        Assert.Equal((CheckKind.InTheAir, CheckKind.InTheAir, CheckKind.UnderWater), (found[bush].Kind, found[crate].Kind, found[drowned].Kind));
        Assert.Equal(0.6, found[bush].Amount, 2);
        Assert.Equal(10, found[drowned].Amount, 1);
    }

    [Fact]
    public void A_gap_under_a_house_is_what_its_foundation_does_not_reach()
    {
        // 1 m down every 10 m to the east: 0.5 m lower at the edge of a house 10 m wide.
        float Slope(float x, float z) => 200 - x / 10;
        Assert.Empty(One(1).Check());
        var f = Assert.Single(One(0.2f).Check());
        Assert.Equal(CheckKind.BuildingGap, f.Kind);
        Assert.Equal(0.3, f.Amount, 1);
        // On another object, as stacked containers are, it is no gap.
        var g = new Ground();
        g.Add(House, 600, 600); g.Add(House, 600, 600, 3.5f);
        Assert.Empty(g.Check());

        Ground One(float foundation) { var s = new Ground(Slope, foundation); s.Add(House, 600, 600); return s; }
    }

    [Fact]
    public void Fixes_put_things_where_nothing_is_found_any_more()
    {
        var g = new Ground();
        g.World.Roads = new RoadNetwork([new RoadLine([new(400, 800), new(1000, 800)], 8, 1), new RoadLine([new(800, 600), new(800, 1000)], 6, 1)]);
        int tree = g.Add(Tree, 500, 802, heading: 40), crate = g.Add(Crate, 540, 799), house = g.Add(House, 700, 807.5f, heading: 30), corner = g.Add(Tree, 798.5f, 797);
        int up = g.Add(Crate, 600, 600, 0.8f), down = g.Add(Rock, 620, 600, -4);
        var found = g.Check().ToDictionary(f => f.Object);
        Assert.Equal(new[] { tree, crate, house, corner, up, down }, found.Keys.Order());
        foreach (var (k, f) in found)
        {
            var o = g.World.Objects[k];
            var fix = f.Kind is CheckKind.InTheAir or CheckKind.Buried ? CheckFix.ToGround : CheckFix.MoveOffRoad;
            Assert.Contains(fix, CheckFixes.For(f.Kind));
            o.Transform = Assert.NotNull(CheckFixes.Place(g.World, f, fix, g.Plan));
            g.World.Objects[k] = o;
        }
        Assert.Empty(g.Check());

        // To the side it was on, half a metre from the edge, as it was turned; still on the ground.
        Assert.Equal(new Vector3(500, 5, 804.5f), g.World.Objects[tree].Position, (a, b) => Vector3.Distance(a, b) < 0.01f);
        Assert.Equal(40, ObjectRotation.Angles(g.World.Objects[tree].Transform).Heading, 1);
        Assert.Equal(new Vector3(540, 5, 795.5f), g.World.Objects[crate].Position, (a, b) => Vector3.Distance(a, b) < 0.01f);
        Assert.Equal(700, g.World.Objects[house].Position.X, 1);
        Assert.InRange(g.World.Objects[house].Position.Z, 809, 812);
        Assert.Equal(5, g.World.Objects[up].Position.Y, 2);
    }

    [Fact]
    public void A_house_is_lowered_by_its_gap_and_what_has_no_place_stays()
    {
        var g = new Ground((x, z) => 200 - x / 10, 0.2f);
        g.Add(House, 600, 600);
        var f = Assert.Single(g.Check());
        Assert.Equal([CheckFix.Lower], CheckFixes.For(f.Kind));
        var o = g.World.Objects[0];
        float before = o.Position.Y;
        o.Transform = Assert.NotNull(CheckFixes.Place(g.World, f, CheckFix.Lower, g.Plan));
        Assert.Equal(before - f.Amount, o.Position.Y, 3);
        g.World.Objects[0] = o;
        Assert.Empty(g.Check());

        // A road along the edge of the terrain: off it is outside.
        var e = new Ground();
        e.World.Roads = new RoadNetwork([new RoadLine([new(400, 1), new(1000, 1)], 8, 1)]);
        e.Add(Tree, 500, 0.5f);
        Assert.Null(CheckFixes.Place(e.World, Assert.Single(e.Check()), CheckFix.MoveOffRoad, null));
        Assert.All(Enum.GetValues<CheckKind>(), k => Assert.NotEmpty(CheckFixes.For(k)));
    }

    [Fact]
    public void Looking_around_a_change_finds_what_a_whole_check_does()
    {
        var g = new Ground();
        int house = g.Add(House, 600, 600), tree = g.Add(Tree, 597, 597), table = g.Add(Crate, 700, 700), pot = g.Add(Bush, 700, 700, 1), twin = g.Add(Crate, 720, 700), far = g.Add(Tree, 900, 900);
        g.Add(Crate, 720, 700);
        var around = new HashSet<int>();
        var checker = new TerrainChecker(g.World, new ObjectIndex(g.World), _ => g.Plan);
        checker.Around(TerrainChecker.SpotOf(g.World, house), around);
        Assert.Equal(new[] { house, tree }, around.Order());
        around.Clear();
        checker.Around(TerrainChecker.SpotOf(g.World, table), around);
        Assert.Equal(new[] { table, pot }, around.Order());
        around.Clear();
        checker.Around(TerrainChecker.SpotOf(g.World, twin), around);
        Assert.Equal(2, around.Count);
        Assert.DoesNotContain(far, around);
        Assert.Equal(g.Check().Where(f => f.Object == tree), checker.Run([tree, house]));
    }

    [Fact]
    public void What_is_ignored_is_saved_and_undone()
    {
        var g = new Ground();
        g.Add(Crate, 600, 600, 1); g.Add(Tree, 620, 600, 1); g.Add(Crate, 640, 600);
        var history = new EditHistory(g.World);
        var first = new IgnoredFinding(1, CheckKind.InTheAir);
        history.Do(new IgnoreFindings(g.World, [first, first, new(2, CheckKind.InTheAir)], true));
        Assert.Equal(2, g.World.IgnoredFindings.Count);
        history.Do(new IgnoreFindings(g.World, [first], false));
        Assert.DoesNotContain(first, g.World.IgnoredFindings);
        Assert.Equal(0, new IgnoreFindings(g.World, [first], false).Count);
        history.Undo();
        Assert.Contains(first, g.World.IgnoredFindings);
        var copy = g.World.Snapshot();
        history.Undo();
        Assert.Empty(g.World.IgnoredFindings);
        Assert.Equal(2, copy.IgnoredFindings.Count); // a save that runs meanwhile
        history.Redo();

        using var t = new TempFolder();
        ProjectFile.Save(t.File("ignored.dtsproj"), g.World, null);
        var again = ProjectFile.Load(t.File("ignored.dtsproj")).World;
        Assert.Equal(g.World.IgnoredFindings.OrderBy(f => f.ObjectId), again.IgnoredFindings.OrderBy(f => f.ObjectId));

        // A file of before there were checks.
        using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={t.File("ignored.dtsproj")};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "DROP TABLE ignored; PRAGMA user_version = 3;";
            cmd.ExecuteNonQuery();
        }
        again = ProjectFile.Load(t.File("ignored.dtsproj")).World;
        Assert.Equal((3, 0), (again.LiveObjectCount, again.IgnoredFindings.Count));
    }

    [Theory]
    [InlineData(@"a3\structures_f\households\stone_big\i_stone_housebig_v1_f.p3d", ObjectCategory.Building)]
    [InlineData(@"a3\structures_f\households\stone_shed\i_stone_shed_v1_f.p3d", ObjectCategory.Building)]
    [InlineData(@"a3\rocks_f\sharp\sharpstone_01.p3d", ObjectCategory.Rock)]
    [InlineData(@"a3\structures_f\walls\stone_8m_f.p3d", ObjectCategory.Wall)]
    public void Stone_houses_are_buildings_and_stones_are_rocks(string path, ObjectCategory category) => Assert.Equal(category, ModelLibrary.Classify(path));
}

/// <summary>The checks on one of the game's own maps, which is finished: few findings, and quick. Skipped where the game's data is not unpacked.</summary>
public class GameMapCheckTests
{
    [Fact]
    public void Stratis_shows_little()
    {
        const string wrp = @"E:\PDrive\a3\map_stratis\Stratis.wrp";
        Assert.SkipUnless(File.Exists(wrp), "needs Stratis on the project drive");
        var opened = TerrainLoader.OpenWrp(wrp, @"E:\PDrive");
        var world = opened.World;
        Assert.NotNull(world.Roads);
        var plans = new WallPlanReader(opened.Drive!);
        var found = new TerrainChecker(world, new ObjectIndex(world), m => plans.Read(world.Models[m])).Run(stop: TestContext.Current.CancellationToken);
        var count = found.CountBy(f => f.Kind).ToDictionary();
        Assert.InRange(found.Count, 80, 200);
        Assert.Equal(0, count.GetValueOrDefault(CheckKind.MissingModel) + count.GetValueOrDefault(CheckKind.OutsideTerrain) + count.GetValueOrDefault(CheckKind.UnderWater));
        Assert.InRange(count.GetValueOrDefault(CheckKind.PlantInBuilding), 0, 5);
        Assert.InRange(count.GetValueOrDefault(CheckKind.InTheAir), 1, 20);
        // The next run has all plans at hand.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(found, new TerrainChecker(world, new ObjectIndex(world), m => plans.Read(world.Models[m])).Run(stop: TestContext.Current.CancellationToken));
        Assert.True(watch.ElapsedMilliseconds < 3000, $"{watch.ElapsedMilliseconds} ms");
    }
}
