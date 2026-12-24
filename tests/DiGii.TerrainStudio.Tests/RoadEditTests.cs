using System.Diagnostics;
using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.Roads;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Roads as things to edit: what follows them, undo, and the files.</summary>
public class RoadEditTests
{
    private const int N = 256;

    private static TerrainWorld World(Func<float, float, float>? height = null)
    {
        var h = new float[N * N];
        for (int j = 0; j < N; j++) for (int i = 0; i < N; i++) h[i + j * N] = height?.Invoke(i * 5, j * 5) ?? 30 + 12 * MathF.Sin(i * 5 / 45f) + 9 * MathF.Cos(j * 5 / 38f);
        return new TerrainWorld("T", new HeightField(N, N, 5, h));
    }

    private static Road Drawn(int id, params Vector2[] points) => new() { Id = id, Name = "Road " + id, Points = points, Smooth = true, Fit = true, Clear = true };

    /// <summary>Changes the roads as one step of a history.</summary>
    private static RoadWork Change(TerrainWorld world, EditHistory history, params Road[] after)
    {
        var work = new RoadWork(world, new ObjectIndex(world));
        var (edits, changes) = (new List<IEdit>(), new List<ObjectChange>());
        work.Change(after, e => { edits.Add(e); changes.Add(e.Apply(world)); }, (e, c) => { edits.Add(e); changes.Add(c); });
        history.Record(new CompositeEdit("Roads", [.. edits]), CompositeEdit.Merge(changes));
        return work;
    }

    private static float Apart(HeightField a, float[] b)
    {
        float most = 0;
        for (int i = 0; i < b.Length; i++) most = MathF.Max(most, MathF.Abs(a.Heights[i] - b[i]));
        return most;
    }

    [Fact]
    public void Drawing_moving_and_undoing_leaves_the_ground_as_it_was()
    {
        var world = World();
        var history = new EditHistory(world);
        var natural = world.Heights.Heights.ToArray();
        Change(world, history, Drawn(1, new(200, 300), new(600, 320), new(1000, 300)));
        var one = world.Heights.Heights.ToArray();
        Assert.True(Apart(world.Heights, natural) > 1);
        Assert.True(Assert.Single(world.HeightLayers).OfRoads);
        Assert.Single(world.Roads!.Roads);

        // Moved far away: where it lay, the ground is the natural one again.
        Change(world, history, Drawn(1, new(200, 900), new(600, 920), new(1000, 900)));
        for (int j = 40; j < 80; j++) for (int i = 0; i < N; i++) Assert.Equal(natural[i + j * N], world.Heights[i, j], 1e-3f);
        history.Undo();
        Assert.True(Apart(world.Heights, one) < 1e-3f);
        history.Undo();
        Assert.True(Apart(world.Heights, natural) < 1e-3f);
        Assert.Empty(world.RoadList);
        Assert.Empty(world.HeightLayers);
        history.Redo();
        Assert.True(Apart(world.Heights, one) < 1e-3f);
    }

    [Fact]
    public void Changing_one_road_gives_the_same_ground_as_making_all_anew()
    {
        Road main = Drawn(1, new(100, 640), new(640, 660), new(1180, 640)) with { Type = 1 }, side = Drawn(2, new(640, 660), new(660, 1100)) with { Type = 6 },
            lane = Drawn(3, new(660, 1100), new(1000, 1080)) with { Type = 6 }, far = Drawn(4, new(100, 200), new(600, 180));
        var world = World();
        var history = new EditHistory(world);
        Change(world, history, main, side, lane, far);
        var moved = main with { Points = [new(100, 640), new(640, 600), new(1180, 640)] };
        var after = RoadWork.Follow(world.RoadList, [moved, side, lane, far]).ToArray();
        Assert.True(RoadLines.Nearest(moved.Line, after[1].Line[0]).Distance < 0.01f, "the side road still ends on the main road");
        Change(world, history, after);

        var fresh = World();
        Change(fresh, new EditHistory(fresh), after);
        Assert.True(Apart(world.Heights, fresh.Heights.Heights.ToArray()) < 0.02f);
        // The height where they meet is that of the wider road.
        var at = after[1].Line[0];
        Assert.InRange(world.Heights.Sample(at.X, at.Y + 6) - world.Heights.Sample(at.X, at.Y), -1.1f, 1.1f);
    }

    [Fact]
    public void What_is_painted_below_the_roads_stays_when_they_change()
    {
        var world = World((x, z) => 30 + 3 * MathF.Sin(x / 40) + z * 0.05f);
        var history = new EditHistory(world);
        Change(world, history, Drawn(1, new(200, 300), new(1000, 300)));
        float natural = world.Heights.Sample(610, 700);
        var stroke = new HeightStroke(world, new ObjectIndex(world), new HeightBrush { Tool = HeightTool.Raise, Radius = 60, Speed = 5 }, -1, create: new HeightLayer { Id = 9, Name = "By hand" });
        stroke.Begin(new(600, 700));
        stroke.Move(new(620, 700), 2);
        history.Record(stroke.Finish()!, ObjectChange.None);
        Assert.Equal(["By hand", "Roads"], world.HeightLayers.Select(l => l.Name));
        float raised = world.Heights.Sample(610, 700);
        Assert.True(raised > natural + 3);
        Change(world, history, Drawn(1, new(200, 320), new(1000, 320)));
        Assert.Equal(raised, world.Heights.Sample(610, 700));
        Assert.Equal(["By hand", "Roads"], world.HeightLayers.Select(l => l.Name));
    }

    [Fact]
    public void Plants_are_cleared_come_back_when_the_road_moves_and_stay_in_locked_layers()
    {
        var world = World((_, _) => 30);
        world.Models.GetOrAdd(@"a3\plants_f\tree\t_pinuss2s_f.p3d");
        world.Layers.Add(new ObjectLayer("Locked") { Locked = true });
        void Tree(float x, float z, int layer = 0) => world.Objects.Add(new WorldObject(world.NewObjectId(), 0, Matrix4x4.CreateTranslation(x, 30, z), layer));
        Tree(400, 301); Tree(500, 299); Tree(600, 340); Tree(700, 300, 1); Tree(450, 600);
        var history = new EditHistory(world);
        var work = Change(world, history, Drawn(1, new(200, 300), new(1000, 300)));
        Assert.Equal((2, 1), (work.Cleared, work.Kept));
        Assert.Equal([true, true, false, false, false], world.Objects.Select(o => o.Deleted));

        Change(world, history, world.RoadList[0] with { Points = [new(200, 600), new(1000, 600)] });
        Assert.Equal([false, false, false, false, true], world.Objects.Select(o => o.Deleted));
        history.Undo();
        Assert.Equal([true, true, false, false, false], world.Objects.Select(o => o.Deleted));
        Change(world, history); // the road is deleted
        Assert.All(world.Objects, o => Assert.False(o.Deleted));
    }

    [Fact]
    public void Cutting_keeps_the_line_and_the_name_of_the_first()
    {
        var road = Drawn(1, new(100, 100), new(300, 160), new(500, 100), new(800, 300));
        var cut = RoadLines.Cut(road, new(400, 150), 2);
        Assert.NotNull(cut);
        var (a, b) = cut.Value;
        Assert.Equal((1, 2), (a.Id, b.Id));
        Assert.Equal(a.Points[^1], b.Points[0]);
        Assert.InRange(a.Length + b.Length, road.Length - 1, road.Length + 1);
        foreach (var p in RoadCurve.Every(a.Line, 5).Points.Concat(RoadCurve.Every(b.Line, 5).Points)) Assert.True(RoadLines.Nearest(road.Line, p).Distance < 0.5f, $"{p} lies {RoadLines.Nearest(road.Line, p).Distance} m beside");
        Assert.Null(RoadLines.Cut(road, new(100, 100), 2));
    }

    [Fact]
    public void After_a_cut_both_halves_a_side_road_and_the_cleared_plants_stay_where_they_are()
    {
        var world = World();
        var history = new EditHistory(world);
        world.Layers.Add(new ObjectLayer("trees"));
        int oak = world.Models.GetOrAdd(@"a3\plants_f\tree\t_oak.p3d");
        foreach (float x in (float[])[300, 900]) world.Objects.Add(new WorldObject(world.NewObjectId(), oak, Matrix4x4.CreateTranslation(x, world.Heights.SurfaceHeight(x, 600), 600), 0));
        Change(world, history, Drawn(1, new(200, 600), new(600, 600), new(1000, 600)), Drawn(2, new(800, 600), new(800, 900)));
        Assert.All(world.Objects, o => Assert.True(o.Deleted));
        var (a, b) = RoadLines.Cut(world.RoadList[0], new(500, 600), 3)!.Value;
        Change(world, history, [.. RoadWork.Follow(world.RoadList, [a, b, world.RoadList[1]])]);
        Assert.Equal(300, world.RoadList[0].Length, 1f);
        Assert.Equal(500, world.RoadList[1].Length, 1f);
        Assert.InRange(Vector2.Distance(world.RoadList[2].Line[0], new(800, 600)), 0, 0.1f);
        Assert.All(world.Objects, o => Assert.True(o.Deleted));
        history.Undo();
        Assert.Equal(2, world.RoadList.Count);
        Change(world, history);
        Assert.All(world.Objects, o => Assert.False(o.Deleted));
    }

    [Fact]
    public void A_road_of_a_shapefile_is_worked_on_with_few_points()
    {
        var curve = RoadCurve.Through([new(100, 100), new(300, 160), new(500, 100), new(800, 300)]);
        var road = new Road { Id = 1, Points = RoadCurve.Every(curve, 4).Points };
        Assert.False(road.Smooth);
        Assert.InRange(road.Handles.Length, 4, 25);
        var moved = road.With(road.Handles);
        Assert.True(moved.Smooth);
        foreach (var p in RoadCurve.Every(moved.Line, 5).Points) Assert.True(RoadLines.Nearest(road.Line, p).Distance < 0.5f);
    }

    [Fact]
    public void The_shapefile_reads_as_it_was_written()
    {
        var folder = Directory.CreateTempSubdirectory("dts-roads").FullName;
        try
        {
            var file = Path.Combine(folder, "Island", "data", "roads", "roads.shp");
            Road[] roads = [Drawn(1, new(100, 100), new(300, 160.5f), new(500, 100)) with { Name = "Küstenstraße", Type = 3, Order = 3 }, Drawn(2, new(50, 700), new(900, 700)) with { Name = "", Type = 6, Order = 0 }];
            Assert.Null(RoadShapes.Write(file, roads, 200_000, 0));
            Assert.Equal([".dbf", ".prj", ".shp", ".shx"], Directory.GetFiles(Path.GetDirectoryName(file)!).Select(Path.GetExtension).Order());
            Assert.True(RoadShapes.IsSame(file, roads, 200_000, 0));
            Assert.False(RoadShapes.IsSame(file, [roads[0]], 200_000, 0));
            Assert.False(RoadShapes.IsSame(file, [roads[0], roads[1] with { Type = 7 }], 200_000, 0));
            var read = RoadShapes.Read(file, 200_000, 0);
            Assert.Equal(["Küstenstraße", ""], read.Roads.Select(r => r.Name));
            Assert.Equal(3, read.Roads[0].Type);
            var kept = RoadShapes.Write(file, [roads[1]], 200_000, 0, Path.Combine(folder, "backups"));
            Assert.True(RoadShapes.IsSame(Path.Combine(kept!, "roads.shp"), roads, 200_000, 0));
            Assert.Contains("roads_Island_", kept);

            // An empty list is a file without records, which the game takes.
            RoadShapes.Write(file, [], 200_000, 0);
            Assert.Empty(RoadShapes.Read(file, 200_000, 0).Roads);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_kinds_of_road_are_read_with_their_names()
    {
        var folder = Directory.CreateTempSubdirectory("dts-roads").FullName;
        try
        {
            var file = Path.Combine(folder, "roadslib.cfg");
            File.WriteAllText(file, RoadShapes.LibraryText([.. StandardRoads.Types.Values, new RoadType(12, 7.25f) { Name = "Harbour quay", Texture = @"my\quay_ca.paa", Map = "road", PathOffset = 0.5f }]));
            var read = RoadShapes.FindLibrary(Path.Combine(folder, "roads.shp"))!;
            Assert.Equal(StandardRoads.Types[4], read[4]);
            Assert.Equal((7.25f, "Harbour quay", 0.5f), (read[12].Width, read[12].Name, read[12].PathOffset));
            File.WriteAllText(file, "// All kinds\nclass RoadTypesLibrary\n{\n  // Town street, two lanes of concrete\n  class Road0004 { width = 8; mainStrTex = \"a\"; };\n  class Road0005 { width = 5; };\n};");
            read = RoadShapes.FindLibrary(Path.Combine(folder, "roads.shp"))!;
            Assert.Equal(("Town street", "Type 5"), (read[4].Name, read[5].Name));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_project_keeps_roads_kinds_and_their_ground()
    {
        var file = Path.Combine(Path.GetTempPath(), $"dts-{Guid.NewGuid():N}.dtsproj");
        try
        {
            var world = World();
            var road = Drawn(1, new(200, 300), new(600, 320), new(1000, 300)) with { Name = "Hill road", Bed = new BedSettings { Steepest = 9 }, Paint = "dirt" };
            Change(world, new EditHistory(world), road);
            world.RoadTypes = new Dictionary<int, RoadType>(StandardRoads.Types) { [12] = new(12, 7) { Name = "Quay" } };
            ProjectFile.Save(file, world.Snapshot(), null);
            var (read, _) = ProjectFile.Load(file);
            var back = Assert.Single(read.RoadList);
            Assert.Equal((road.Name, road.Bed, road.Paint, road.Smooth, road.Fit), (back.Name, back.Bed, back.Paint, back.Smooth, back.Fit));
            Assert.Equal(road.Points, back.Points);
            Assert.True(read.RoadsAreOwn && read.HasOwnRoadTypes);
            Assert.Equal("Quay", read.RoadTypes[12].Name);
            Assert.True(Assert.Single(read.HeightLayers).OfRoads);
            Assert.True(Apart(read.Heights, world.Heights.Heights.ToArray()) < 1e-3f);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void The_surface_beside_a_road_goes_where_the_road_goes()
    {
        var world = World();
        var mask = world.Mask = new SurfaceMask(1280, 1, new TileLayout(512, 32, 480, 3, 0), [new GroundSurface("grass"), new GroundSurface("dirt")], new byte[1280 * 1280]);
        var before = Enumerable.Range(0, mask.Size * mask.Size).Select(p => mask[p % mask.Size, p / mask.Size]).ToArray();
        float s = world.SizeMeters;
        string paint = mask.Surfaces[1].Name;
        var history = new EditHistory(world);
        var road = Drawn(1, new(s * 0.1f, s * 0.3f), new(s * 0.9f, s * 0.3f)) with { Fit = false, Clear = false, Paint = paint, PaintBeside = 2 };
        Change(world, history, road);
        byte At(float x, float z) { var (px, py) = mask.PixelAt(x, z); return mask[px, py]; }
        Assert.Equal(1, At(s / 2, s * 0.3f));
        Change(world, history, world.RoadList[0] with { Points = [new(s * 0.1f, s * 0.6f), new(s * 0.9f, s * 0.6f)] });
        Assert.Equal(1, At(s / 2, s * 0.6f));
        var (mx, my) = mask.PixelAt(s / 2, s * 0.3f);
        Assert.Equal(before[mx + my * mask.Size], mask[mx, my]);
        history.Undo(); history.Undo();
        Assert.Equal(before, Enumerable.Range(0, mask.Size * mask.Size).Select(p => mask[p % mask.Size, p / mask.Size]));
    }

    [Fact]
    public void The_real_roads_of_Meravos_can_all_be_worked_on()
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        Assert.SkipUnless(File.Exists(wrp), "needs Meravos");
        var world = Formats.Wrp.WrpImporter.Load(wrp);
        world.AddonPath = @"z\arm\addons\Meravos";
        world.Roads = RoadShapes.Find(world, new ProjectDrive(@"E:\PDrive"));
        Assert.True(world.RoadList.Count >= 42); // the owner may have drawn more
        Assert.Equal("Dirt road", world.RoadTypes[6].Name);
        var clock = Stopwatch.StartNew();
        var few = world.RoadList.Select(r => (r.Points.Length, r.Handles.Length)).ToList();
        TestContext.Current.TestOutputHelper!.WriteLine($"{few.Sum(f => f.Item1)} points as {few.Sum(f => f.Item2)} handles, {clock.ElapsedMilliseconds} ms");
        Assert.True(few.Sum(f => f.Item2) * 2 < few.Sum(f => f.Item1));
        var index = new ObjectIndex(world);
        var history = new EditHistory(world);
        clock.Restart();
        Change(world, history, [.. world.RoadList.Select(r => r with { Fit = true })]);
        TestContext.Current.TestOutputHelper.WriteLine($"All {world.RoadList.Sum(r => r.Length) / 1000:0.0} km fitted: {clock.ElapsedMilliseconds} ms");
        clock.Restart();
        var one = world.RoadList[0];
        var points = one.Handles.ToArray();
        points[points.Length / 2] += new Vector2(10, 5);
        Change(world, history, [.. RoadWork.Follow(world.RoadList, [one.With(points), .. world.RoadList.Skip(1)])]);
        TestContext.Current.TestOutputHelper.WriteLine($"One of {one.Length:0} m changed: {clock.ElapsedMilliseconds} ms");
    }
}
