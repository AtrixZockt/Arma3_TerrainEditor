using System.Numerics;
using Avalonia;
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
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using Xunit;
using static DiGii.TerrainStudio.Tests.TestAddons;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Standing on floors and roofs, vertical mode, and walls that join end to end.</summary>
public class SnappingTests
{
    internal const string House = @"my\house.p3d", Table = @"my\table.p3d", Crate = @"my\crate.p3d", Tree = @"a3\plants_f\tree\t_oak.p3d";
    private const string Stone = @"a3\structures_f\walls\stone_8m_f.p3d", Plank = @"my\walls\plank.p3d";
    private static readonly float StoneLength = PieceEnds.MeasuredLength(Stone)!.Value; // about 8 m

    /// <summary>A terrain whose models are real files: a house 3 m high, a table of 1 m, a crate, a tree and two walls.</summary>
    internal sealed class Yard
    {
        public Yard(TempFolder t, float slope = 0, Func<float, float, float>? height = null)
        {
            const int n = 129;
            var heights = new float[n * n];
            for (int z = 0; z < n; z++) for (int x = 0; x < n; x++) heights[z * n + x] = height?.Invoke(x * 10, z * 10) ?? 5 + x * 10 * slope;
            World = new TerrainWorld("Yard", new HeightField(n, n, 10, heights));
            World.Layers.Add(new ObjectLayer("things"));
            Drive = new ProjectDrive(t.File("P"));
            foreach (var (path, data) in new[] { (House, Box(10, 3, 8)), (Table, Box(2, 1, 1.5f)), (Crate, Box(0.5f, 0.5f, 0.5f)), (Tree, Box(3, 8, 3)), (Stone, Box(8.51f, 2, 0.7f)), (Plank, Box(4, 1.5f, 0.1f)) })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Drive.Resolve(path))!);
                File.WriteAllBytes(Drive.Resolve(path), data);
                ModelBoundsReader.Read(World.Models[World.Models.GetOrAdd(path)], Drive);
            }
            Session = new EditorSession(HeadlessUi.Settings(t));
        }

        public TerrainWorld World { get; }
        public ProjectDrive Drive { get; }
        public EditorSession Session { get; }

        /// <summary>Puts an object there; <paramref name="y"/> counts from the ground.</summary>
        public int Add(string model, float x, float z, float y = 0, float heading = 0)
        {
            World.Models.TryGetIndex(model, out int m);
            var at = ObjectRotation.Compose(new Vector3(x, World.Heights.SurfaceHeight(x, z) + y, z), heading, 0, 0, 1);
            World.Objects.Add(new WorldObject(World.NewObjectId(), m, at, 1));
            return World.Objects.Count - 1;
        }

        public EditorSession Open()
        {
            Session.Terrain = new LoadedTerrain(World, null, Drive, []);
            return Session;
        }

        public Vector3 At(int k) => World.Objects[k].Position;
        public (SurfaceFinder Finder, PieceEnds Ends) Direct()
        {
            var reader = new ModelAssetReader(Drive);
            var known = new Dictionary<int, ModelSurface?>();
            ModelSurface? Of(int m) => known.TryGetValue(m, out var s) ? s : known[m] = new ModelSurface(reader.LoadMesh(World.Models[m].Path));
            var index = new ObjectIndex(World);
            return (new SurfaceFinder(World, index, Of), new PieceEnds(World, index, Of));
        }
    }

    /// <summary>Drags as the viewport does: again when models were read meanwhile.</summary>
    private static void Move(EditorSession s, TransformDrag drag, Vector3 delta, bool vertical = false, float? on = null, float reach = 0, bool free = false)
    {
        s.DragMove(drag, delta, vertical, on: on, reach: reach, free: free);
        for (int n = 0; n < 4 && s.SettleSurfaces(); n++) s.DragMove(drag, delta, vertical, on: on, reach: reach, free: free);
    }

    private static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-3f) => SessionEditingTests.Near(expected, actual, tolerance);

    // ---- The engine ----

    [Fact]
    public void Rays_find_the_same_face_as_looking_at_all_of_them()
    {
        var random = new Random(5);
        Vector3 Any(float size) => new((random.NextSingle() - 0.5f) * size, (random.NextSingle() - 0.5f) * size, (random.NextSingle() - 0.5f) * size);
        var vertices = new List<MeshVertex>();
        for (int f = 0; f < 700; f++)
        {
            var at = Any(20);
            for (int k = 0; k < 3; k++) vertices.Add(new MeshVertex(at + Any(4), Vector3.UnitY, default, default));
        }
        var indices = Enumerable.Range(0, vertices.Count).Select(i => (uint)i).ToArray();
        var surface = new ModelSurface(new ModelMesh("x", [new MeshLod(1, vertices.ToArray(), indices, [new MeshSection(0, 1800, null, Vector4.One), new MeshSection(1800, 300, @"x\leaf_ca.paa", Vector4.One)])]));
        Assert.Equal(600, surface.Faces); // leaves do not count
        int hits = 0;
        for (int r = 0; r < 3000; r++)
        {
            var from = Any(40);
            var to = r % 3 == 0 ? new Vector3(0, -2, 0) : Any(20) - from; // straight down too, along the sides of the boxes
            float facing = r % 2 == 0 ? 0.5f : 0;
            float? expected = null;
            for (int f = 0; f < 600; f++)
            {
                Vector3 a = vertices[f * 3].Position, n = Vector3.Cross(vertices[f * 3 + 1].Position - a, vertices[f * 3 + 2].Position - a);
                float d = Vector3.Dot(n, to);
                if (MathF.Abs(d) < 1e-6f || MathF.Abs(d) < facing * n.Length() * to.Length()) continue;
                float t = Vector3.Dot(n, a - from) / d;
                if (t < 0 || t > 30) continue;
                var p = from + to * t;
                bool inside = Enumerable.Range(0, 3).All(k => Vector3.Dot(Vector3.Cross(vertices[f * 3 + (k + 1) % 3].Position - vertices[f * 3 + k].Position, p - vertices[f * 3 + k].Position), n) >= 0);
                if (inside && !(t >= expected)) expected = t;
            }
            var found = surface.Cast(from, to, 30, out var normal, facing);
            Assert.True(expected is null == found is null && MathF.Abs((expected ?? 0) - (found ?? 0)) < 2e-3f, $"ray {r}: {found} is not {expected}");
            if (found is null) continue;
            hits++;
            Assert.True(Vector3.Dot(normal, to) <= 0); // towards where the ray comes from
        }
        Assert.InRange(hits, 300, 2900);
    }

    [Fact]
    public void Things_stand_on_what_is_under_them_but_not_on_plants_hidden_layers_or_themselves()
    {
        using var t = new TempFolder();
        var y = new Yard(t);
        int house = y.Add(House, 100, 100), table = y.Add(Table, 200, 100, heading: 30);
        y.Add(Tree, 300, 100);
        var finder = y.Direct().Finder;
        var nobody = SurfaceFinder.Mover.None;
        Assert.Equal(6, finder.Beneath(200, 100, 6.2f, nobody), 3); // on the table
        Assert.Equal(6, finder.Beneath(200, 100, 6, nobody), 3); // exactly on it
        Assert.Equal(5, finder.Beneath(200, 100, 5.5f, nobody), 3); // under its top
        Assert.Equal(5, finder.Beneath(203, 100, 9, nobody), 3); // beside it
        Assert.Equal(5, finder.Beneath(200, 100, 3, nobody), 3); // from under the ground: the ground
        Assert.Equal(8, finder.Beneath(104, 103, 50, nobody), 3); // the roof
        Assert.Equal(5, finder.Beneath(300, 100, 50, nobody), 3); // no tree
        Assert.Equal(5, finder.Beneath(200, 100, 9, new SurfaceFinder.Mover(new HashSet<int> { table }, 0)), 3);
        Assert.Equal(5, finder.Beneath(100, 100, 50, new SurfaceFinder.Mover(new HashSet<int>(), 200)), 3); // a larger house does not climb on it

        // Where a line of sight ends: on the roof, at the foot of the wall it meets, on the ground, in the sky.
        Near(new(100, 8, 100), finder.PointAt(new(100, 40, 100), -Vector3.UnitY, nobody)!.Value);
        var foot = finder.PointAt(new(100, 6, 60), Vector3.UnitZ, nobody)!.Value;
        Near(new(100, 5, 96), foot, 0.06f);
        Assert.True(foot.Z < 96);
        Near(new(150, 5, 150), finder.PointAt(new(150, 15, 140), new Vector3(0, -1, 1), nobody)!.Value, 0.01f);
        Assert.Null(finder.PointAt(new(100, 40, 100), Vector3.UnitY, nobody));

        y.World.Layers[1].Visible = false;
        Assert.Equal(5, finder.Beneath(100, 100, 50, nobody), 3);
        y.World.Layers[1].Visible = true;
        var o = y.World.Objects[house]; o.Deleted = true; y.World.Objects[house] = o;
        Assert.Equal(5, finder.Beneath(100, 100, 50, nobody), 3);
    }

    [Theory]
    [InlineData(@"a3\structures_f\walls\stone_8m_f.p3d", 8f)]
    [InlineData(@"\A3\Structures_F\Walls\City_8m_F.p3d", 6.95f)]
    [InlineData(@"a3\structures_f\mil\fortification\hbarrier_5_f.p3d", 5.6f)]
    [InlineData(@"a3\structures_f_exp\infrastructure\railways\track_01_20m_f.p3d", 20f)]
    [InlineData(@"my\walls\plank.p3d", null)]
    public void Lengths_of_pieces_are_those_of_the_games_maps(string path, float? length)
    {
        if (length is null) Assert.Null(PieceEnds.MeasuredLength(path));
        else Assert.Equal(length.Value, Assert.NotNull(PieceEnds.MeasuredLength(path)), 0.06f);
    }

    [Fact]
    public void A_wall_is_as_long_as_the_maps_say_or_as_it_is_drawn()
    {
        using var t = new TempFolder();
        var y = new Yard(t);
        var reader = new ModelAssetReader(y.Drive);
        PieceEnds.Ends? Of(string path) { y.World.Models.TryGetIndex(path, out int m); return PieceEnds.Of(y.World.Models[m], new ModelSurface(reader.LoadMesh(path))); }
        Assert.Equal(8, Of(Stone)!.Value.Length, 0.02f); // drawn it is 8.51 m
        Assert.Equal(4, Of(Plank)!.Value.Length, 3);
        Near(new(-2, 0, 0), Of(Plank)!.Value.A);
        Assert.Null(Of(Table));
        Assert.Null(Of(House));
        Assert.Null(Of(Tree));
    }

    // ---- Dragging ----

    [Fact]
    public Task Dragged_onto_a_table_it_stands_on_the_table_and_off_it_on_the_ground() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new Yard(t);
        y.Add(Table, 200, 100);
        int crate = y.Add(Crate, 205, 100);
        var s = y.Open();
        s.Select([crate]);
        var drag = s.BeginDrag()!;
        Move(s, drag, new(-5, 0, 0), on: 6);
        Near(new(200, 6, 100), y.At(crate));
        Move(s, drag, new(-5, 0, 0), on: 6, free: true); // Shift
        Near(new(200, 5, 100), y.At(crate));
        s.SnapToSurfaces = false;
        Move(s, drag, new(-5, 0, 0), on: 6);
        Near(new(200, 5, 100), y.At(crate));
        s.SnapToSurfaces = true;
        Move(s, drag, new(-9, 0, 0), on: 5);
        Near(new(196, 5, 100), y.At(crate));
        Move(s, drag, new(-5.2f, 0, 0.3f), on: 6);
        s.EndDrag(drag);
        Near(new(199.8f, 6, 100.3f), y.At(crate));
        Assert.Equal("Move object", s.History!.UndoName);

        // Taken from the table it does not float beside it: its height counts from what it stood on.
        drag = s.BeginDrag()!;
        Move(s, drag, new(4, 0, 0), on: 5);
        Near(new(203.8f, 5, 100.3f), y.At(crate));
        s.EndDrag(drag);
        s.Undo();
        s.Undo();
        Near(new(205, 5, 100), y.At(crate));
    });

    [Fact]
    public Task Over_the_sea_heights_stay_and_over_the_terrain_they_follow() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new Yard(t, slope: 0.1f); // 1 m up every 10 m east
        int a = y.Add(Crate, 200, 100), b = y.Add(Crate, 210, 100, y: 2);
        var s = y.Open();
        Assert.True(s.StandOnGround);
        s.Select([a, b]);
        var drag = s.BeginDrag()!;
        Move(s, drag, new(50, 7, 0));
        Near(new(250, 30, 100), y.At(a));
        Near(new(260, 33, 100), y.At(b));
        s.SeaLevel = true;
        Assert.False(s.StandOnGround);
        Move(s, drag, new(50, 0, 0));
        Near(new(250, 25, 100), y.At(a));
        Near(new(260, 28, 100), y.At(b));
        s.CancelDrag(drag);
        Near(new(200, 25, 100), y.At(a));
    });

    [Fact]
    public Task Raised_near_a_surface_it_stands_on_it() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new Yard(t);
        y.Add(House, 100, 100);
        int crate = y.Add(Crate, 102, 100);
        var s = y.Open();
        s.Select([crate]);
        var drag = s.BeginDrag()!;
        Move(s, drag, new(0, 2.9f, 0), vertical: true, reach: 0.2f);
        Assert.Equal(8, y.At(crate).Y, 3); // the roof
        Move(s, drag, new(0, 3.15f, 0), vertical: true, reach: 0.2f);
        Assert.Equal(8, y.At(crate).Y, 3);
        Move(s, drag, new(0, 3.5f, 0), vertical: true, reach: 0.2f);
        Assert.Equal(8.5f, y.At(crate).Y, 3); // too far
        Move(s, drag, new(0, 3.15f, 0), vertical: true, reach: 0.2f, free: true);
        Assert.Equal(8.15f, y.At(crate).Y, 3);
        Move(s, drag, new(0, -0.1f, 0), vertical: true, reach: 0.2f);
        Assert.Equal(5, y.At(crate).Y, 3); // the ground is one too
        s.EndDrag(drag);
        Assert.False(s.CanUndo); // back where it was
    });

    [Fact]
    public Task Walls_join_end_to_end_whatever_way_they_face() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new Yard(t);
        y.Add(Stone, 100, 100);
        int second = y.Add(Stone, 130, 100), across = y.Add(Stone, 130, 120, heading: 90);
        var s = y.Open();
        s.Select([second]);
        var drag = s.BeginDrag()!;
        Move(s, drag, new(-21.7f, 0, 0.2f), reach: 0.5f);
        Near(new(100 + StoneLength, 5, 100), y.At(second), 0.01f);
        Move(s, drag, new(-21.7f, 0, 0.2f), reach: 0.5f, free: true);
        Near(new(108.3f, 5, 100.2f), y.At(second));
        Move(s, drag, new(-20, 0, 0), reach: 0.5f); // 2 m away: left alone
        Near(new(110, 5, 100), y.At(second));
        Move(s, drag, new(-21.7f, 0, 0.2f), reach: 0.5f);
        s.EndDrag(drag);

        // A corner: the end of one at the end of the other.
        s.Select([across]);
        drag = s.BeginDrag()!;
        Move(s, drag, new(-17.8f, 0, -15.9f), reach: 0.5f);
        Near(new(100 + StoneLength * 1.5f, 5, 100 + StoneLength / 2), y.At(across), 0.01f);
        s.CancelDrag(drag);
        s.SnapEnds = false;
        drag = s.BeginDrag()!;
        Move(s, drag, new(-17.8f, 0, -15.9f), reach: 0.5f);
        Near(new(112.2f, 5, 104.1f), y.At(across));
        s.CancelDrag(drag);

        // A copy pulled off the end of a row goes on with it.
        s.SnapEnds = true;
        s.Select([second]);
        drag = s.BeginDrag(copy: true)!;
        Move(s, drag, new(7.7f, 0, -0.1f), reach: 0.5f);
        s.EndDrag(drag);
        Near(new(100 + StoneLength * 2, 5, 100), y.At(y.World.Objects.Count - 1), 0.01f);
    });

    // ---- Placing from the Assets panel ----

    private static Vector3 Place(EditorSession s, Yard y, Vector3 at, bool otherLevel = false, bool free = false)
    {
        Assert.True(s.PlaceAt(at, at.Y, otherLevel, free));
        for (int n = 0; n < 4 && s.SettleSurfaces(); n++) s.PlaceAt(at, at.Y, otherLevel, free);
        return y.World.Objects[^1].Position;
    }

    [Fact]
    public Task A_wall_placed_near_the_end_of_a_row_goes_on_in_line() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new Yard(t);
        int first = y.Add(Stone, 100, 100, y: -0.4f, heading: 37);
        var along = Vector3.TransformNormal(Vector3.UnitX, y.World.Objects[first].Transform);
        var s = y.Open();
        s.DraggedAsset = (Stone, null);
        var next = y.At(first) + along * StoneLength;
        Near(next, Place(s, y, next + new Vector3(1.1f, 0, -1)), 0.03f); // as deep in the ground as the first
        Assert.Equal(37, ObjectRotation.Angles(y.World.Objects[^1].Transform).Heading, 2);
        Near(y.At(first) - along * StoneLength, Place(s, y, y.At(first) - along * 7), 0.03f); // its other end
        Near(next with { Y = 5 } + new Vector3(1.1f, 0, -1), Place(s, y, next with { Y = 5 } + new Vector3(1.1f, 0, -1), free: true));
        Assert.Equal(0, ObjectRotation.Angles(y.World.Objects[^1].Transform).Heading, 2); // turned back
        Near(new(140, 5, 140), Place(s, y, new(140, 5, 140)));

        // Another kind of wall meets it too; where one stands already nothing is put on top.
        Place(s, y, next);
        s.EndPlacing();
        s.DraggedAsset = (Plank, null);
        Near((next + along * (StoneLength / 2 + 2)) with { Y = 5 }, Place(s, y, next + along * 6.5f), 0.03f);
        s.CancelPlacing();
        s.DraggedAsset = (Stone, null);
        var beside = next with { Y = 5 } + new Vector3(0.3f, 0, 0.3f);
        Near(beside, Place(s, y, beside));
        s.CancelPlacing();
        Assert.Equal(2, y.World.LiveObjectCount);
    });

    [Fact]
    public Task A_prefab_follows_the_slope_or_stays_as_it_was_built() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new Yard(t, slope: 0.1f);
        y.Add(House, 500, 500, y: -1); // its roof is level
        var s = y.Open();
        // A crate on the ground on either side, and one that stood 1 m up in the middle, on something else.
        s.DraggedPrefab = new Prefab
        {
            Name = "Camp",
            Items = { new() { Model = Crate, X = -20 }, new() { Model = Crate, X = 20 }, new() { Model = Crate, Height = 1, Rise = 1 } },
        };
        float[] Heights(Vector3 at, bool other = false) { Place(s, y, at, other); return y.World.Objects.TakeLast(3).Select(o => MathF.Round(o.Position.Y, 2)).ToArray(); }
        var there = new Vector3(300, 35, 300);
        Assert.Equal([33, 37, 36], Heights(there));
        Assert.Equal([35, 35, 36], Heights(there, other: true)); // Ctrl
        s.SeaLevel = true;
        Assert.Equal([35, 35, 36], Heights(there));
        Assert.Equal([33, 37, 36], Heights(there, other: true));
        // On a roof, with what does not fit on it beside the house, or all as high as the roof.
        var roof = new Vector3(500, 57, 500);
        Assert.Equal([57, 57, 58], Heights(roof));
        s.StandOnGround = true;
        Assert.Equal([53, 57, 58], Heights(roof));
        s.EndPlacing();
        Assert.Equal("Place Camp", s.History!.UndoName);
        Assert.False(s.IsPlacing);
    });

    [Fact]
    public Task Put_down_copied_and_pasted_things_count_from_the_floor() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new Yard(t);
        y.Add(House, 100, 100);
        y.Add(Table, 200, 100);
        int crate = y.Add(Crate, 101, 101, y: 4);
        var s = y.Open();
        s.Select([crate]);
        s.PutOnGround();
        Near(new(101, 8, 101), y.At(crate)); // the roof, not through it
        s.CopySelection();
        s.CursorGround = new(200, 5, 101);
        s.CursorRay = (new(200, 30, 100.2f), -Vector3.UnitY);
        s.Paste();
        Near(new(200, 6, 100.2f), y.At(y.World.Objects.Count - 1));
        s.SnapToSurfaces = false;
        s.Paste();
        Near(new(200, 5, 101), y.At(y.World.Objects.Count - 1));
        s.Select([crate]);
        s.PutOnGround();
        Near(new(101, 5, 101), y.At(crate));
    });

    // ---- In the window ----

    [Fact]
    public Task Keys_and_switches_work_during_a_drag_and_are_remembered() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var y = new Yard(t);
        y.Add(House, 200, 212);
        int crate = y.Add(Crate, 200, 200);
        var s = y.Open();
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(s, dialogs) };
        var vm = (MainWindowViewModel)window.DataContext;
        window.Show();
        HeadlessUi.Pump(20);
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        viewport.Camera.LookAt(new Vector3(200, 6, 206), 0, -0.9f, 26);
        Point On(Vector3 p)
        {
            var q = viewport.Camera.WorldToScreen(p, (float)viewport.Bounds.Width, (float)viewport.Bounds.Height)!.Value;
            return viewport.TranslatePoint(new Point(q.X, q.Y), window)!.Value;
        }
        s.Select([crate]);
        HeadlessUi.Pump(5);
        viewport.Focus();
        window.MouseDown(On(new(200, 5.25f, 200)), MouseButton.Left);
        window.MouseMove(On(new(200, 5.25f, 201)));
        window.MouseMove(On(new(200, 8, 211)));
        Assert.True(s.SettleSurfaces() || y.At(crate).Y > 7); // the house is read
        window.MouseMove(On(new(200.1f, 8, 211)));
        Near(new(200.1f, 8, 211), y.At(crate), 0.6f);
        Assert.Equal(8, y.At(crate).Y, 3);

        // Shift lets go of the roof at once and takes hold again; so does the key.
        window.KeyPressQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.Shift);
        Assert.Equal(5, y.At(crate).Y, 3);
        window.KeyReleaseQwerty(PhysicalKey.ShiftLeft, RawInputModifiers.None);
        Assert.Equal(8, y.At(crate).Y, 3);
        window.KeyPressQwerty(PhysicalKey.Backslash, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Backslash, RawInputModifiers.None);
        Assert.False(s.SnapToSurfaces);
        Assert.Equal(5, y.At(crate).Y, 3);
        window.KeyPressQwerty(PhysicalKey.Backslash, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Backslash, RawInputModifiers.None);
        Assert.Equal(8, y.At(crate).Y, 3);
        window.KeyPressQwerty(PhysicalKey.Quote, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Quote, RawInputModifiers.None);
        Assert.True(s.SeaLevel);
        Assert.Equal(5, y.At(crate).Y, 3);
        window.KeyPressQwerty(PhysicalKey.Quote, RawInputModifiers.None);
        window.KeyReleaseQwerty(PhysicalKey.Quote, RawInputModifiers.None);
        window.MouseUp(On(new(200.1f, 8, 211)), MouseButton.Left);
        Assert.Equal(8, y.At(crate).Y, 3);
        Assert.True(s.StandOnGround);
        Assert.Equal("Move object", s.History!.UndoName);

        // Dragged in from the Assets panel: Ctrl and Shift, and what the status bar says of them.
        s.DraggedAsset = (Crate, null);
        var roof = viewport.PointToClient(window.PointToScreen(On(new(198, 8, 212))));
        Assert.True(viewport.AssetOver(roof));
        Assert.Contains(vm.Hints, h => h.Key == "Ctrl" && h.What.Contains("sea level"));
        Near(new(198, 8, 212), y.World.Objects[^1].Position, 0.05f);
        Assert.True(viewport.AssetOver(roof, KeyModifiers.Shift));
        Assert.Equal(5, y.World.Objects[^1].Position.Y, 3);
        viewport.AssetDropped(roof);
        Assert.Equal(8, y.World.Objects[^1].Position.Y, 3);
        Assert.DoesNotContain(vm.Hints, h => h.What.Contains("sea level"));

        s.SnapEnds = false;
        s.SnapToSurfaces = false;
        var again = AppSettings.Load(s.Settings.FilePath);
        Assert.Equal((false, false), (again.SnapEnds, again.SnapToSurfaces));
        window.Close();
        HeadlessUi.Pump(5);
    });

    /// <summary>
    /// Real models in the owner's Chora, for a person to look at, and how long it takes to follow the mouse there. Runs only when
    /// DTS_TEST_SHOTS names a folder. The terrain's files are only read.
    /// </summary>
    [Fact]
    public Task Meravos_with_things_on_roofs_and_walls_in_line() => HeadlessUi.Run(async () =>
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(wrp)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 900, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        await s.OpenAsync(wrp);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        HeadlessUi.Pump(20);
        var world = s.Terrain!.World;
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        using var gpu = Rendering.GpuDevice.Create();
        using var scene = new Rendering.TerrainScene(gpu, world, s.Terrain.Satellite, new ModelAssetReader(s.Terrain.Drive!));
        using var renderer = new Rendering.SceneRenderer(gpu);
        s.ObjectsChanged += c => scene.Objects.Update(c.Objects);
        int[] lit = [];
        var log = new List<string>();
        void Shoot(string name)
        {
            HeadlessUi.Pump(5);
            scene.Objects.SetHighlights(lit, lit = [.. s.Selection]);
            int w = (int)viewport.Bounds.Width, h = (int)viewport.Bounds.Height;
            using var target = Rendering.RenderTarget.Create(gpu, w, h);
            for (int i = 0; i < 3; i++)
            {
                renderer.Render(target, viewport.Camera, scene, s.View);
                if (i < 2) scene.Objects.Models.LoadWanted();
            }
            var file = t.File(name);
            Formats.Images.PngWriter.WriteBgra(file, target.ReadPixels(gpu), w, h);
            ((Avalonia.Controls.Grid)viewport.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(file));
            EditorWindowTests.Shot(window, name);
        }
        Vector3 Drop(string path, Vector3 at)
        {
            s.DraggedAsset = (path, null);
            var p = Place(s, world, at);
            s.EndPlacing();
            s.DraggedAsset = null;
            return p;
        }

        // Every roof a line of sight from above meets around the middle of the town.
        var houses = Enumerable.Range(0, world.Objects.Count).Where(k => !world.Objects[k].Deleted && Checks.TerrainChecker.IsBuilding(world.Models[world.Objects[k].ModelIndex]) && world.Models[world.Objects[k].ModelIndex].Name.Contains("house", StringComparison.OrdinalIgnoreCase))
            .Select(k => new Vector2(world.Objects[k].Position.X, world.Objects[k].Position.Z)).ToList();
        var town = houses.MaxBy(a => houses.Count(b => Vector2.Distance(a, b) < 60));
        log.Add($"town at {town}, {houses.Count} houses");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var eye = new Vector3(town.X, world.Heights.SurfaceHeight(town.X, town.Y) + 60, town.Y - 90);
        List<Vector3> Look()
        {
            var hits = new List<Vector3>();
            for (int x = -40; x <= 40; x++)
                for (int z = -12; z <= 12; z++)
                    if (s.PlaceUnder(eye, new Vector3(x * 0.02f, -0.55f + z * 0.02f, 1)) is { } hit) hits.Add(hit);
            return hits;
        }
        var first = Look();
        log.Add($"{first.Count} looks, models unread: {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        while (s.SettleSurfaces()) Look();
        log.Add($"all models read after {watch.ElapsedMilliseconds} ms");
        watch.Restart();
        var seen = Look();
        log.Add($"{seen.Count} looks, models read: {watch.Elapsed.TotalMilliseconds / seen.Count:0.000} ms each; {seen.Count(p => p.Y > world.Heights.SurfaceHeight(p.X, p.Z) + 2)} on something over 2 m");

        var roofs = seen.Where(p => p.Y > world.Heights.SurfaceHeight(p.X, p.Z) + 2.5f).OrderBy(p => Vector2.Distance(new(p.X, p.Z), town)).ToList();
        foreach (var r in roofs.Take(6)) log.Add($"barrel on a roof at {Drop(@"a3\structures_f\items\vessels\metalbarrel_f.p3d", r)}");
        viewport.Camera.LookAt(roofs[0], 0.4f, -0.5f, 22);
        Shoot("snap-roof.png");

        // The free end of a wall in the town, carried on by three more pieces.
        int wall = Enumerable.Range(0, world.Objects.Count).Where(k => !world.Objects[k].Deleted && PieceEnds.IsPiece(world.Models[world.Objects[k].ModelIndex]) && world.Models[world.Objects[k].ModelIndex].Name.Contains("city", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => Vector2.Distance(new(world.Objects[k].Position.X, world.Objects[k].Position.Z), town)).First();
        var path = world.Models[world.Objects[wall].ModelIndex].Path;
        float length = PieceEnds.MeasuredLength(path) ?? 0;
        log.Add($"{path} {length} m");
        var out1 = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, world.Objects[wall].Transform));
        foreach (var way in new[] { out1, -out1 })
        {
            var at = world.Objects[wall].Position;
            for (int i = 0; i < 3; i++) { at += way * length; var p = Drop(path, at + new Vector3(0.6f, 0, 0.5f)); log.Add($"  meant {at}, stands {p}, heading {ObjectPicker.Heading(world.Objects[^1].Transform):0.0} of {ObjectPicker.Heading(world.Objects[wall].Transform):0.0}"); }
        }
        viewport.Camera.LookAt(world.Objects[wall].Position, 0.4f, -0.6f, 32);
        Shoot("snap-walls.png");

        // A camp on a slope: following it, and as it was built.
        var slope = Enumerable.Range(0, 4000).Select(i => new Vector2(5400 + i % 80 * 20, 4600 + i / 80 * 20)).Where(q => world.Heights.SurfaceHeight(q.X, q.Y) > 5 && world.Heights.Normal(q.X, q.Y).Y is > 0.95f and < 0.975f).First();
        var camp = new Prefab { Name = "Camp" };
        for (int i = 0; i < 4; i++) foreach (int side in new[] { -1, 1 })
        {
            camp.Items.Add(new() { Model = @"a3\structures_f\mil\fortification\hbarrier_5_f.p3d", X = (i - 1.5f) * 5.6f, Y = side * 11.2f });
            camp.Items.Add(new() { Model = @"a3\structures_f\mil\fortification\hbarrier_5_f.p3d", X = side * 11.2f, Y = (i - 1.5f) * 5.6f, Heading = 90 });
        }
        foreach (bool sea in new[] { false, true })
        {
            s.SeaLevel = sea;
            s.DraggedPrefab = camp;
            Place(s, world, new(slope.X, world.Heights.SurfaceHeight(slope.X, slope.Y), slope.Y));
            viewport.Camera.LookAt(new(slope.X, world.Heights.SurfaceHeight(slope.X, slope.Y), slope.Y), 0.4f, -0.35f, 38);
            Shoot(sea ? "snap-camp-sea.png" : "snap-camp-terrain.png");
            s.CancelPlacing();
        }
        s.SeaLevel = false;

        // 800 objects held over the town.
        s.DraggedPrefab = new Prefab { Name = "Many", Items = [.. Enumerable.Range(0, 800).Select(i => new PrefabItem { Model = @"a3\structures_f\items\vessels\metalbarrel_f.p3d", X = i % 40 * 2 - 40, Y = i / 40 * 2 - 20 })] };
        Place(s, world, roofs[0]);
        watch.Restart();
        for (int i = 0; i < 20; i++) s.PlaceAt(roofs[i % roofs.Count], roofs[i % roofs.Count].Y);
        log.Add($"800 objects placed in {watch.ElapsedMilliseconds / 20.0} ms");
        s.CancelPlacing();
        File.WriteAllLines(Path.Combine(folder!, "snap.txt"), log);
        window.Close();
        HeadlessUi.Pump(5);

        static Vector3 Place(EditorSession s, TerrainWorld world, Vector3 at)
        {
            s.PlaceAt(at, at.Y);
            for (int n = 0; n < 4 && s.SettleSurfaces(); n++) s.PlaceAt(at, at.Y);
            return world.Objects[^1].Position;
        }
    });
}
