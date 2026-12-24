using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Lines as things to edit: their objects, what they clear, the roads they follow, undo, and the project file.</summary>
public class LineEditTests
{
    private static ModelInfo? Model(string path) => path switch
    {
        "wall.p3d" => Box(path, new(8, 2, 0.4f)), "half.p3d" => Box(path, new(4, 2, 0.4f)), "gate.p3d" => Box(path, new(5, 2, 0.4f)), "lamp.p3d" => Box(path, new(0.3f, 5, 0.3f)),
        "a3/t_oak.p3d" => Box(path, new(4, 9, 4)), _ => null,
    };
    private static ModelInfo Box(string path, Vector3 s) => new(path) { BoundsMin = -s / 2, BoundsMax = s / 2, Center = new(0, s.Y / 2, 0) };
    private static PieceEnds.Ends? Ends(ModelInfo m) => m.Path is "wall.p3d" or "half.p3d" ? new(new(m.BoundsMin!.Value.X, -1, 0), new(m.BoundsMax!.Value.X, -1, 0)) : null;

    private static readonly LineRecipe Wall = new() { Name = "Wall", Kind = LineKind.Joined, Pieces = [new("wall.p3d")], Short = "half.p3d", OffRoads = true };
    private static readonly LineRecipe Lamps = new() { Name = "Lamps", Kind = LineKind.Spaced, Pieces = [new("lamp.p3d")], Spacing = 20, FromRoad = 1 };

    private sealed class Ground
    {
        public readonly TerrainWorld World = new("T", new HeightField(256, 256, 5, new float[256 * 256].Select(_ => 10f).ToArray()));
        public readonly EditHistory History;
        public ObjectIndex Index;
        public LineWork? Work;

        public Ground()
        {
            History = new(World);
            Index = new(World);
        }

        public int Tree(float x, float z, int layer = 0)
        {
            var m = World.Models.Adopt(Model("a3/t_oak.p3d")!);
            World.Objects.Add(new WorldObject(World.NewObjectId(), m, Matrix4x4.CreateTranslation(x, 14.5f, z), layer));
            Index.Update([World.Objects.Count - 1]);
            return World.Objects.Count - 1;
        }

        public void Step(Action<LineWork> what) => Step((work, _) => what(work));
        public void Step(Action<LineWork, Action<IEdit>> what)
        {
            var (edits, changes) = (new List<IEdit>(), new List<ObjectChange>());
            void Done(IEdit e, ObjectChange c) { edits.Add(e); changes.Add(c); Index.Update(c.Objects); }
            void Apply(IEdit e) => Done(e, e.Apply(World));
            Index = new(World); // undo went past it
            what(Work = new LineWork(World, Index, Model, Ends, Apply, Done), Apply);
            History.Record(new CompositeEdit("Line", [.. edits]), CompositeEdit.Merge(changes));
        }

        public ObjectLine Line(int id) => World.Lines.Single(l => l.Id == id);
        public WorldObject[] Of(int id) => [.. ObjectZones.Of(World, id).Select(k => World.Objects[k])];
        public bool Stands(int k) => !World.Objects[k].Deleted;
    }

    private static ObjectLine New(TerrainWorld w, LineRecipe r, params Vector2[] points) => new() { Id = w.NewZoneId(), Name = r.Name, Recipe = r, Points = points, Into = "Walls" };

    [Fact]
    public void Setting_moving_and_undoing_brings_back_the_plants_and_leaves_no_old_pieces()
    {
        var g = new Ground();
        int near = g.Tree(140, 100.5f), far = g.Tree(140, 160), next = g.Tree(140, 130);
        var line = New(g.World, Wall, new(100, 100), new(180, 100));
        g.Step(w => w.Set(line));
        Assert.Equal(10, g.Of(line.Id).Length);
        Assert.Equal("Walls", g.World.Layers[g.Of(line.Id)[0].Layer].Name);
        Assert.Equal((false, true, true), (g.Stands(near), g.Stands(far), g.Stands(next)));
        Assert.Equal(1, g.Work!.Cleared);

        g.Step(w => w.Set(g.Line(line.Id).Moved([new(100, 130), new(180, 130)])));
        Assert.Equal(10, g.Of(line.Id).Length);
        Assert.All(g.Of(line.Id), o => Assert.Equal(130, o.Transform.M43, 0.1f));
        Assert.Equal((true, true, false), (g.Stands(near), g.Stands(far), g.Stands(next)));

        g.Step(w => w.Remove(g.Line(line.Id)));
        Assert.Empty(g.World.Lines);
        Assert.Empty(g.Of(line.Id));
        Assert.Equal((true, true, true), (g.Stands(near), g.Stands(far), g.Stands(next)));

        g.History.Undo();
        g.History.Undo();
        Assert.Equal(100, g.Line(line.Id).Points[0].Y);
        Assert.Equal(10, g.Of(line.Id).Length);
        Assert.Equal((false, true, true), (g.Stands(near), g.Stands(far), g.Stands(next)));
        g.History.Undo();
        Assert.Empty(g.World.Lines);
        Assert.Single(g.World.Layers);
        Assert.Equal((true, true, true), (g.Stands(near), g.Stands(far), g.Stands(next)));
        g.History.Redo();
        Assert.Equal(10, g.Of(line.Id).Length);
    }

    [Fact]
    public void Locked_layers_keep_their_plants_and_stop_a_line_that_goes_into_them()
    {
        var g = new Ground();
        int tree = g.Tree(140, 100);
        g.World.Layers[0].Locked = true;
        var line = New(g.World, Wall, new(100, 100), new(180, 100));
        g.Step(w => w.Set(line));
        Assert.True(g.Stands(tree));
        Assert.Equal((0, 1), (g.Work!.Cleared, g.Work.Kept));
        g.World.Layers[1].Locked = true;
        Assert.Equal("Layer Walls is locked", g.Work.Problem(g.Line(line.Id)));
        Assert.NotNull(g.Work.Problem(line with { Recipe = Wall with { Pieces = [] } }));
    }

    [Fact]
    public void Two_lines_and_a_road_over_one_tree_only_the_last_gives_it_back()
    {
        var g = new Ground();
        int tree = g.Tree(140, 100);
        var one = New(g.World, Wall, new(100, 100), new(180, 100));
        g.Step(w => w.Set(one));
        var two = New(g.World, Wall with { OffRoads = false }, new(140, 60), new(140, 140));
        g.Step(w => w.Set(two));
        g.Step(w => w.Remove(g.Line(one.Id)));
        Assert.False(g.Stands(tree));
        var road = new Road { Id = 1, Points = [new(60, 98), new(220, 98)], Clear = true };
        g.Step((_, apply) => new RoadWork(g.World, g.Index).Change([road], apply, (_, _) => { }));
        g.Step(w => w.Remove(g.Line(two.Id)));
        Assert.False(g.Stands(tree));
    }

    [Fact]
    public void Released_objects_stay_when_the_line_is_gone()
    {
        var g = new Ground();
        var line = New(g.World, Wall, new(100, 100), new(180, 100));
        g.Step(w => w.Set(line));
        g.Step(w => w.Release(g.Line(line.Id)));
        Assert.Empty(g.World.Lines);
        Assert.Equal(10, g.World.Objects.Count(o => !o.Deleted && o.Zone == 0));
        g.History.Undo();
        Assert.Equal(10, g.Of(line.Id).Length);
    }

    [Fact]
    public void Lamps_go_along_with_their_road_and_stay_when_it_is_deleted()
    {
        var g = new Ground();
        var road = new Road { Id = 1, Type = 4, Points = [new(100, 200), new(300, 200)] };
        Set([road]);
        var line = New(g.World, Lamps) with { Follow = new(1, 1) };
        g.Step(w => w.Set(line));
        float off = g.World.WidthOf(4) / 2 + 1;
        Assert.Equal(11, g.Of(line.Id).Length);
        Assert.All(g.Of(line.Id), o => Assert.Equal(200 - off, o.Transform.M43, 0.1f));
        Assert.Equal(2, g.Line(line.Id).Handles.Length);

        Set([road with { Points = [new(100, 260), new(300, 260)] }]);
        Assert.All(g.Of(line.Id), o => Assert.Equal(260 - off, o.Transform.M43, 0.1f));
        Set([]);
        Assert.Null(g.Line(line.Id).Follow);
        Assert.Equal(11, g.Of(line.Id).Length);
        Assert.Equal(2, g.Line(line.Id).Points.Length);

        void Set(Road[] roads)
        {
            var before = g.World.RoadList.ToArray();
            g.Step((w, apply) =>
            {
                apply(new ChangeRoads("", roads));
                foreach (var l in LineWork.After(g.World, before, g.World.RoadTypes)) w.Set(l);
            });
        }
    }

    [Fact]
    public void A_road_drawn_through_a_wall_opens_it()
    {
        var g = new Ground();
        var wall = New(g.World, Wall, new(100, 100), new(260, 100));
        var other = New(g.World, Wall, new(100, 400), new(260, 400)) with { Id = 900 };
        g.Step(w => { w.Set(wall); w.Set(other); });
        var road = new Road { Id = 1, Points = [new(180, 40), new(180, 160)] };
        g.World.SetRoads([road], null);
        Assert.Equal([wall.Id], LineWork.After(g.World, [], g.World.RoadTypes).Select(l => l.Id));
        g.Step(w => w.Set(g.Line(wall.Id)));
        Assert.DoesNotContain(g.Of(wall.Id), o => MathF.Abs(o.Transform.M41 - 180) < 3);
        Assert.Single(g.Work!.Result!.Openings);
    }

    [Fact]
    public void A_ring_of_trees_has_none_twice()
    {
        var g = new Ground();
        var ring = New(g.World, Lamps, new(100, 100), new(180, 100), new(180, 180), new(100, 180)) with { Closed = true };
        g.Step(w => w.Set(ring));
        var at = g.Of(ring.Id).Select(o => new Vector2(o.Transform.M41, o.Transform.M43)).ToArray();
        Assert.Equal(16, at.Length);
        for (int i = 0; i < at.Length; i++) for (int k = 0; k < i; k++) Assert.True(Vector2.Distance(at[i], at[k]) > 10);
    }

    [Fact]
    public void Openings_keep_their_distance_from_the_corner_before_them()
    {
        var line = new ObjectLine { Id = 1, Points = [new(0, 0), new(100, 0), new(100, 100)], Gaps = [new(20, 4), new(130, 4)] };
        Assert.Equal([20, 80], line.Moved([new(0, 0), new(50, 0), new(50, 100)]).Gaps.Select(g => g.At));
        // A corner more: each opening stays where it is.
        Assert.Equal([20, 130], line.Moved([new(0, 0), new(60, 0), new(100, 0), new(100, 100)]).Gaps.Select(g => MathF.Round(g.At, 2)));
        // A side shorter than that: the opening stays on it.
        Assert.Equal(10, line.Moved([new(0, 0), new(10, 0), new(10, 100)]).Gaps[0].At);
    }

    [Fact]
    public void Corners_go_where_whole_pieces_fill_both_sides()
    {
        var pieces = new WholePieces(8, 4);
        Assert.Equal(24, pieces.Nearest(23));
        Assert.Equal(28, pieces.Nearest(27));
        Assert.Equal(4, pieces.Nearest(1));
        Assert.Equal(29, pieces.Nearest(28.4f, 5));
        Assert.True(Vector2.Distance(new(140, 100), pieces.Corner(new(139, 100), (new(100, 100), 0), null)) < 0.01f);
        var random = new Random(4);
        int both = 0;
        for (int i = 0; i < 300; i++)
        {
            Vector2 a = new(0, 0), b = new(60 + random.NextSingle() * 40, random.NextSingle() * 60), wanted = new(random.NextSingle() * 100, 40 + random.NextSingle() * 80);
            var p = pieces.Corner(wanted, (a, 0), (b, 5));
            Assert.True(Vector2.Distance(p, wanted) < 4.9f, $"{wanted} went to {p}");
            Assert.True(Whole(Vector2.Distance(a, p)), $"{wanted}: {Vector2.Distance(a, p)}");
            if (Whole(Vector2.Distance(b, p) - 5)) both++;
        }
        Assert.InRange(both, 270, 300);
        static bool Whole(float l) => MathF.Abs(l / 4 - MathF.Round(l / 4)) < 0.005f;
    }

    [Fact]
    public void Whole_pieces_need_no_overlap_at_the_corner()
    {
        var g = new Ground();
        g.Step(w => w.Set(New(g.World, Wall, new(100, 100), new(148, 100), new(148, 136))));
        var at = g.Of(g.World.Lines[0].Id).Select(o => new Vector2(o.Transform.M41, o.Transform.M43)).ToArray();
        Assert.Equal(6 + 4 + 1, at.Length);
        Assert.Equal(new Vector2(144, 100), at[5], (a, b) => Vector2.Distance(a, b) < 0.05f);
        Assert.Equal(new Vector2(148, 134), at[^1], (a, b) => Vector2.Distance(a, b) < 0.05f);
    }

    [Fact]
    public void A_project_keeps_the_lines_and_an_older_one_has_none()
    {
        var g = new Ground();
        g.World.SetRoads([new Road { Id = 3, Points = [new(100, 200), new(300, 200)] }], null);
        g.World.RoadsAreOwn = true;
        var wall = New(g.World, Wall with { Gate = "gate.p3d", Clear = false, ClearBeside = 2.5f }, new(100, 100), new(180, 100), new(180, 150)) with { Closed = true, Gaps = [new(30, 5)], Seed = 77 };
        g.Step(w => w.Set(wall));
        var lamps = New(g.World, Lamps) with { Follow = new(3, -1, 10, 150), Into = "Lamps" };
        g.Step(w => w.Set(lamps));
        string file = Path.Combine(Path.GetTempPath(), $"dts-lines-{Guid.NewGuid():N}.dtsproj");
        try
        {
            ProjectFile.Save(file, g.World, null);
            var again = ProjectFile.Load(file).World;
            Assert.Equal(2, again.Lines.Count);
            foreach (var (a, b) in g.World.Lines.Zip(again.Lines)) Assert.True(a.SameAs(b), a.Name);
            Assert.Equal("Walls", again.Lines[0].Target?.Name);
            Assert.Equal(g.Of(wall.Id).Length, ObjectZones.Of(again, wall.Id).Length);
            Assert.True(again.NewZoneId() > lamps.Id);

            using (var db = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={file};Pooling=False"))
            {
                db.Open();
                using var cmd = db.CreateCommand();
                cmd.CommandText = "DROP TABLE lines; PRAGMA user_version = 10";
                cmd.ExecuteNonQuery();
            }
            Assert.Empty(ProjectFile.Load(file).World.Lines);
        }
        finally { File.Delete(file); }
    }
}
