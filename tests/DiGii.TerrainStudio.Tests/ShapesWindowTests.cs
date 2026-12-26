using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using DiGii.TerrainStudio.Areas;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Roads;
using DiGii.TerrainStudio.Formats.Shapes;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Shapefiles and their tables, byte for byte.</summary>
public class ShapeFileTests
{
    [Fact]
    public void Points_lines_and_areas_come_back_as_they_were_written()
    {
        using var t = new TempFolder();
        (double X, double Y)[] outside = [(200_000.5, 10), (200_000.5, 110), (200_100.5, 110), (200_100.5, 10)], hole = [(200_020, 20), (200_020, 60), (200_060, 60), (200_060, 20)];
        (ShapeKind Kind, (double X, double Y)[][][] Records, int Type)[] all =
        [
            (ShapeKind.Points, [[[(1.25, 2)]], [[(-3, 4.5)]]], 1),
            (ShapeKind.Lines, [[[(0, 0), (5, 5), (9, 1)]], [[(1, 1), (2, 2)], [(3, 3), (4, 4)]]], 3),
            (ShapeKind.Areas, [[outside, hole], [[.. hole.Reverse()]]], 5),
        ];
        foreach (var (kind, records, type) in all)
        {
            var file = t.File(kind + ".shp");
            var table = new ShapeTable([new("ID", 'N'), new("NAME", 'C')], [["1", "Πεύκα"], ["2", "Olive grove"]]);
            ShapeFile.Save(file, kind, records, table, RoadShapes.Projection);
            Assert.Equal(["cpg", "dbf", "prj", "shp", "shx"], Directory.GetFiles(t.Path, kind + ".*").Select(f => Path.GetExtension(f)[1..]).Order());
            var d = File.ReadAllBytes(file);
            Assert.Equal((9994, d.Length / 2, 1000, type), (BinaryPrimitives.ReadInt32BigEndian(d), BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(24)), BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(28)), BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(32))));
            Assert.Equal(records.SelectMany(r => r).SelectMany(p => p).Min(p => p.X), BinaryPrimitives.ReadDoubleLittleEndian(d.AsSpan(36)));
            Assert.Equal(records.SelectMany(r => r).SelectMany(p => p).Max(p => p.Y), BinaryPrimitives.ReadDoubleLittleEndian(d.AsSpan(60)));

            // The index leads to every record.
            var x = File.ReadAllBytes(Path.ChangeExtension(file, ".shx"));
            Assert.Equal(100 + 8 * records.Length, x.Length);
            for (int i = 0; i < records.Length; i++)
            {
                int at = BinaryPrimitives.ReadInt32BigEndian(x.AsSpan(100 + i * 8)) * 2;
                Assert.Equal((i + 1, BinaryPrimitives.ReadInt32BigEndian(x.AsSpan(104 + i * 8)), type), (BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(at)), BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(at + 4)), BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(at + 8))));
            }

            var read = ShapeFile.Open(file);
            Assert.Equal(kind, read.Kind);
            Assert.Equal(records.SelectMany((r, i) => r.Select(p => (i, p.Length))), read.Parts.Select(p => (p.Record, p.Points.Length)));
            Assert.Equal(["Πεύκα", "Olive grove"], read.Table.Rows.Select(r => r[1]));
            if (kind != ShapeKind.Areas) Assert.Equal(records.SelectMany(r => r).SelectMany(p => p), read.Parts.SelectMany(p => p.Points));
            else Assert.Equal([10_000.0, -1600, 1600], read.Parts.Select(p => p.Clockwise)); // turned as the format wants them
            File.Delete(Path.ChangeExtension(file, ".dbf"));
            Assert.Empty(ShapeFile.Open(file).Table.Columns);
        }
    }

    [Fact]
    public void Heights_measures_and_several_points_are_read_and_damage_is_not_followed()
    {
        using var t = new TempFolder();
        // Three points in one record, of the kind with heights (18): the heights stand behind the points.
        var body = new byte[40 + 3 * 16 + 16 + 3 * 8];
        BinaryPrimitives.WriteInt32LittleEndian(body, 18);
        BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(36), 3);
        for (int i = 0; i < 6; i++) BinaryPrimitives.WriteDoubleLittleEndian(body.AsSpan(40 + i * 8), i + 1);
        byte[] File18(int length)
        {
            var d = new byte[108 + body.Length];
            BinaryPrimitives.WriteInt32BigEndian(d, 9994);
            BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(32), 18);
            BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(100), 1);
            BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(104), length);
            body.CopyTo(d, 108);
            return d;
        }
        File.WriteAllBytes(t.File("p.shp"), File18(body.Length / 2));
        var read = ShapeFile.Open(t.File("p.shp"));
        Assert.Equal((ShapeKind.Points, 3), (read.Kind, read.Parts.Count));
        Assert.Equal((5.0, 6.0), read.Parts[2].Points[0]);
        foreach (int wrong in new[] { 0, -5, 10, int.MaxValue })
        {
            File.WriteAllBytes(t.File("p.shp"), File18(wrong));
            ShapeFile.Open(t.File("p.shp")); // whatever it says, it ends
        }
        File.WriteAllText(t.File("p.shp"), "not one");
        Assert.Throws<FormatException>(() => ShapeFile.Open(t.File("p.shp")));
    }

    [Fact]
    public void A_table_keeps_its_letters_and_numbers()
    {
        using var t = new TempFolder();
        var table = new ShapeTable([new("NAME", 'C'), new("HEIGHT", 'N'), new("LONGCOLUMNNAME", 'C')], [["Mühle", "12.50", new string('x', 300)], ["", "-3", "é"]]);
        var (d, page) = table.Write();
        Assert.Equal("1252", page);
        File.WriteAllBytes(t.File("a.dbf"), d);
        File.WriteAllText(t.File("a.cpg"), page);
        var read = ShapeTable.Read(t.File("a.dbf"));
        Assert.Equal([("NAME", 'C', 5), ("HEIGHT", 'N', 5), ("LONGCOLUMN", 'C', 254)], read.Columns.Select(c => (c.Name, c.Kind, c.Size)));
        Assert.Equal(["Mühle", "12.50", new string('x', 254)], read.Rows[0]);
        Assert.Equal(["", "-3", "é"], read.Rows[1]);
        Assert.Equal((12.5, null), (ShapeTable.Number(read.Rows[0][1]), ShapeTable.Number(read.Rows[1][0])));
        Assert.Equal(1, read.Find("ELEV", "height"));
        File.Delete(t.File("a.cpg")); // the bytes are no UTF-8, so they are Windows letters
        Assert.Equal("Mühle", ShapeTable.Read(t.File("a.dbf")).Rows[0][0]);
        File.WriteAllBytes(t.File("a.dbf"), d[..40]);
        Assert.Empty(ShapeTable.Read(t.File("a.dbf")).Rows);
    }
}

/// <summary>The window that takes shapefiles in and writes them.</summary>
public class ShapesWindowTests
{
    private static T Named<T>(Window w, string name) where T : Control => w.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static async Task<EditorSession> Open(TempFolder t)
    {
        var w = CropTests.World();
        w.SavedMask = w.Mask!.Saved();
        w.Mask = null;
        w.Places = [new("Town", "NameCity", 700, 1550) { RadiusA = 400, RadiusB = 200, Angle = 30 }];
        var drive = new ProjectDrive(t.File("P"));
        Directory.CreateDirectory(drive.Root);
        var settings = HeadlessUi.Settings(t);
        settings.ProjectDrive = drive.Root;
        w.Models.GetOrAdd(@"a3\plants_f\tree\t_oleae1s_f.p3d");
        w.Models[0].Category = ObjectCategory.Tree;
        var s = new EditorSession(settings) { Terrain = new(w, null, drive, []) };
        Assert.True(await s.EnsureMaskAsync());
        return s;
    }

    private const double East = 200_000;
    private static (double X, double Y)[] Square(double x, double y, double size) => [(East + x, y), (East + x, y + size), (East + x + size, y + size), (East + x + size, y)];

    /// <summary>Fields, walls and olive trees, as drawn in another program over Terrain Builder's frame.</summary>
    private static string[] Drawn(TempFolder t)
    {
        ShapeFile.Save(t.File("fields.shp"), ShapeKind.Areas, [[Square(300, 300, 200)], [Square(800, 300, 100)], [Square(1200, 400, 100)]],
            new([new("ID", 'N'), new("NAME", 'C'), new("CROP", 'C'), new("LEVEL", 'N')], [["1", "Upper field", "Dirt", "40"], ["2", "Lower field", "grass", "35.5"], ["3", "", "Maize", ""]]), null);
        ShapeFile.Save(t.File("walls.shp"), ShapeKind.Lines, [[[(East + 300, 700), (East + 420, 720)]], [[(East + 428, 725), (East + 600, 900)]]],
            new([new("ID", 'N'), new("KIND", 'C')], [["1", "stone"], ["2", "stone"]]), null);
        ShapeFile.Save(t.File("olives.shp"), ShapeKind.Points, [.. Enumerable.Range(0, 6).Select(i => new[] { new[] { (East + 1500 + i * 20, 1500.0) } })],
            new([new("ID", 'N'), new("NAME", 'C'), new("MODEL", 'C')], [.. Enumerable.Range(0, 6).Select(i => new[] { $"{i + 1}", i == 0 ? "Old olive" : "", i == 5 ? "t_unknown" : "t_OleaE1s_F" })]), null);
        return [t.File("fields.shp"), t.File("walls.shp"), t.File("olives.shp")];
    }

    [Fact]
    public Task Three_files_go_in_as_one_step() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var s = await Open(t);
        var world = s.Terrain!.World;
        var dialogs = new FakeDialogs();
        dialogs.Answers.Enqueue(string.Join('|', Drawn(t)));
        dialogs.OnShapes = async form =>
        {
            var w = new ShapesWindow { DataContext = form };
            w.Show();
            HeadlessUi.Pump(3);
            Assert.True(form.IsEmpty);
            Assert.False(Named<Button>(w, "GoButton").IsEffectivelyEnabled);
            await form.AddFilesCommand.ExecuteAsync(null);
            await form.Drawing;
            HeadlessUi.Pump(5);
            Assert.Equal(["3 areas, 6.0 ha", "2 lines, 367 m", "6 points"], form.Files.Select(f => f.Note));
            Assert.Equal([ShapeUse.Zones, ShapeUse.Lines, ShapeUse.Objects], form.Files.Select(f => f.Use));
            Assert.Equal((0, "found in the files by itself", "All shapes lie on the terrain"), (form.OriginIndex, form.OriginNote, form.Message));
            Assert.Equal(["ID", "NAME", "CROP", "LEVEL"], form.Head);
            var (fields, walls, olives) = (form.Files[0], form.Files[1], form.Files[2]);
            Assert.Equal(("from the column NAME", "from the column MODEL", "New: olives"), (fields.NameList.Now!.Label, olives.ModelList.Now!.Label, olives.IntoList.Now!.Label));
            Assert.Equal(("0.90", "1.15"), (olives.SizeFrom, olives.SizeTo)); // they are trees
            Assert.Equal("No model: t_unknown, left out", olives.Problem);
            Assert.Equal("Makes 3 zones, 2 lines, 5 objects. One step, Ctrl+Z takes it back.", form.Summary);
            EditorWindowTests.Shot(w, "shapes-import.png");

            // Another origin, and none of it is on the terrain.
            form.OriginIndex = 1;
            HeadlessUi.Pump(3);
            Assert.True(form.OriginIsWrong);
            Assert.Equal(("All shapes lie 200 km east of the terrain", "the files start at 200,300, 300", "Nothing to import yet"), (form.Message, form.OriginNote, form.Summary));
            Assert.False(form.GoCommand.CanExecute(null));
            form.OriginIndex = 0;

            // The fields become ground, by a column that is found by itself.
            fields.Uses[2].TakeCommand.Execute(null);
            HeadlessUi.Pump(3);
            Assert.Equal(("from the column CROP", 2, "No surface: Maize, left out"), (fields.SurfaceList.Now!.Label, fields.Count, fields.Problem));
            fields.Uneven = false;
            fields.Uses[1].TakeCommand.Execute(null);
            Assert.Equal("the average of each edge", fields.HeightList.Now!.Label);
            fields.HeightList.Pick(o => o.Label == "from the column LEVEL");
            Assert.Equal((3, "No height: nothing, the average of the edge is taken"), (fields.Count, fields.Problem));
            fields.Uses[2].TakeCommand.Execute(null);

            walls.Uses[1].TakeCommand.Execute(null);
            Assert.True(walls.JoinRoads);
            olives.SizeFrom = "2"; // the other goes along
            Assert.Equal("2.00", olives.SizeTo);
            HeadlessUi.Pump(3);
            Assert.Equal("Makes 2 painted areas, 2 roads, 5 objects. One step, Ctrl+Z takes it back.", form.Summary);
            EditorWindowTests.Shot(w, "shapes-import-other.png");
            var go = Named<Button>(w, "GoButton");
            var at = go.TranslatePoint(new(10, 10), w)!.Value;
            w.MouseDown(at, MouseButton.Left);
            w.MouseUp(at, MouseButton.Left);
            await HeadlessUi.Until(() => !w.IsVisible);
        };
        var model = new MainWindowViewModel(s, dialogs);
        await model.ShapesCommand.ExecuteAsync(null);

        Assert.Equal(["Upper field", "Lower field"], world.FilledAreas.Select(a => a.Name));
        Assert.Equal(["dirt", "grass"], world.FilledAreas.Select(a => a.Surface));
        Assert.Equal((2, 5, "olives"), (world.RoadList.Count, world.LiveObjectCount, world.Layers[^1].Name));
        // The second road began 9.4 m beside the end of the first.
        Assert.Equal(world.RoadList[0].Points[^1], world.RoadList[1].Points[0]);
        var tree = world.Objects.First(o => !o.Deleted);
        Assert.Equal(2, ObjectRotation.Angles(tree.Transform).Item4, 0.001);
        var foot = Placement.ZeroPoint(tree.Transform, world.Models[tree.ModelIndex].Center ?? Vector3.Zero);
        Assert.Equal(world.Heights.SurfaceHeight(foot.X, foot.Z), foot.Y, 0.01);
        Assert.Equal((1500f, 1500f), (MathF.Round(foot.X, 2), MathF.Round(foot.Z, 2)));
        s.Undo();
        Assert.Equal((0, 0, 0), (world.FilledAreas.Count, world.RoadList.Count, world.LiveObjectCount));
        Assert.DoesNotContain(world.Layers, l => l.Name == "olives");
        Assert.False(s.CanUndo);
        s.Redo();
        Assert.Equal((2, 2, 5), (world.FilledAreas.Count, world.RoadList.Count, world.LiveObjectCount));
    });

    [Fact]
    public Task Heights_zones_lines_and_names_come_from_columns() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var s = await Open(t);
        var world = s.Terrain!.World;
        Drawn(t);
        var fields = ShapeFile.Open(t.File("fields.shp"));
        var origin = new ShapeOrigin(East, 0);
        Assert.True(await s.ImportShapesAsync([new(fields, ShapeUse.Heights) { Name = 1, Height = new(null, 3) }], origin));
        Assert.Equal((EditTool.Sculpt, 3), (s.Tool, world.FilledAreas.Count));
        Assert.Equal(40, world.Heights.SurfaceHeight(400, 400), 0.05);
        Assert.Equal(35.5, world.Heights.SurfaceHeight(850, 350), 0.05);
        Assert.False(world.FilledAreas[2].OwnHeight);
        Assert.Equal("fields 3", world.FilledAreas[2].Name);
        s.Undo();

        // Moved, with a recipe, and filled at once.
        Assert.True(await s.ImportShapesAsync([new(fields, ShapeUse.Zones) { Name = 1, Recipe = new(s.Settings.Recipes[0].Name) }], origin with { Move = new(100, 50) }));
        Assert.Equal((EditTool.Zone, 3, new Vector2(400, 350)), (s.Tool, world.Zones.Count, world.Zones[0].Points[0]));
        Assert.Equal(s.Settings.Recipes[0].Name, world.Zones[1].Recipe.Name);
        s.Undo();
        Assert.Empty(world.Zones);

        ShapeFile.Save(t.File("names.shp"), ShapeKind.Points, [[[(500, 600)]], [[(700, 800)]], [[(9000, 1)]]], new([new("NAME", 'C'), new("TYPE", 'C')], [["Kalamia", "Village"], ["", "Village"], ["Far", "Hill"]]), null);
        var names = ShapeFile.Open(t.File("names.shp"));
        Assert.True(s.ShapesCountFromCorner(names.Parts));
        var job = new ShapeJob(names, ShapeUse.Places) { Name = 0, Kind = new("NameLocal", 1) };
        Assert.Equal((1, "1 without a name, left out"), s.CheckShapes(job, new(0, 0)));
        Assert.True(await s.ImportShapesAsync([job], new(0, 0)));
        Assert.Equal((2, "Kalamia", "NameVillage", 500f, 600f), (world.Places.Count, world.Places[^1].Name, world.Places[^1].Type, world.Places[^1].X, world.Places[^1].Z));
        Assert.Equal(EditTool.Names, s.Tool);
    });

    [Fact]
    public void Roads_are_joined_at_their_ends_and_on_the_way()
    {
        Road Way(int id, params Vector2[] points) => new() { Id = id, Type = 3, Points = points };
        var made = new List<Road> { Way(1, new(0, 0), new(100, 0)), Way(2, new(50, 6), new(50, 80)), Way(3, new(104, 3), new(200, 0)), Way(4, new(300, 300), new(400, 300)), Way(5, new(50, 86), new(48, 90)) };
        EditorSession.Join(made, [Way(9, new(405, 200), new(405, 400))], 10);
        Assert.InRange(RoadLines.Nearest(made[0].Points, made[1].Points[0]).Distance, 0, 0.001);
        Assert.InRange(Vector2.Distance(new(50, 6), made[1].Points[0]), 4, 6.1);
        Assert.Equal(made[0].Points[^1], made[2].Points[0]);
        Assert.Equal(new Vector2(300, 300), made[3].Points[0]);
        Assert.InRange(Vector2.Distance(new(405, 300), made[3].Points[1]), 0, 0.01);
        Assert.True(made.All(r => Vector2.Distance(r.Points[0], r.Points[^1]) > 1)); // none is drawn together to nothing
    }

    [Fact]
    public Task What_goes_out_comes_back_the_same() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var s = await Open(t);
        var world = s.Terrain!.World;
        world.Zones.Add(new Zone { Id = 1, Name = "Grove", Points = [new(100, 100), new(100, 300), new(300, 300), new(300, 100)], Recipe = s.Settings.Recipes[0].Copy() });
        world.Zones.Add(new Zone { Id = 2, Name = "Hole", Points = [new(150, 150), new(150, 200), new(200, 200)], KeepClear = true });
        world.SetRoads([new Road { Id = 1, Name = "Through", Type = 2, Points = [new(0, 1000), new(2500, 1000)] }]);
        var stands = Placement.WithZeroPoint(ObjectRotation.Compose(Vector3.Zero, 75, 0, 0, 1.2f), Vector3.Zero, new(900, world.Heights.SurfaceHeight(900, 900), 900));
        world.Objects.Add(new WorldObject(1, 0, stands, 0));
        s.Select([0]);
        var dialogs = new FakeDialogs();
        dialogs.OnShapes = async form =>
        {
            var w = new ShapesWindow { DataContext = form };
            w.Show();
            Named<Button>(w, "ExportPage").Command!.Execute("export");
            await form.Drawing;
            HeadlessUi.Pump(5);
            Assert.Equal([true, false, true, false, false, true], form.Outputs.Select(o => o.IsOn));
            Assert.Equal(["2 areas", "none", "1 line", "1 point", "1 point", "1 area"], form.Outputs.Select(o => o.Note));
            Assert.Equal(["ID", "NAME", "RECIPE", "CLEARING"], form.Head);
            Assert.Equal("3 shapefiles for QGIS, Terrain Builder and others", form.Summary);
            EditorWindowTests.Shot(w, "shapes-export.png");
            foreach (var o in form.Outputs.Where(o => o.HasAny)) o.IsOn = true;
            form.Folder = "nowhere";
            Assert.False(form.GoCommand.CanExecute(null));
            form.Folder = t.File("gis");
            await form.GoCommand.ExecuteAsync(null);
            Assert.False(w.IsVisible);
        };
        await new MainWindowViewModel(s, dialogs).ShapesCommand.ExecuteAsync(null);
        string File(ShapeOutput o) => Path.Combine(t.File("gis"), s.ShapeFileName(o));
        Assert.Equal(5, Directory.GetFiles(t.File("gis"), "*.shp").Length);
        Assert.Empty(Directory.GetFiles(t.File("gis"), "*.saving"));
        Assert.Equal((200_000.0, 0.0), ShapeFile.Open(File(ShapeOutput.Frame)).Parts[0].Points[0]);
        Assert.True(RoadShapes.IsSame(File(ShapeOutput.Roads), world.RoadList, East, 0));

        if (Environment.GetEnvironmentVariable("DTS_TEST_SHOTS") is { Length: > 0 } shots) // for a look with QGIS
            foreach (var f in Directory.GetFiles(t.File("gis"))) System.IO.File.Copy(f, Path.Combine(Directory.CreateDirectory(Path.Combine(shots, "gis")).FullName, Path.GetFileName(f)), overwrite: true);

        // Into the terrain again: everything twice.
        using (var form = new ShapesViewModel(s))
        {
            await form.AddAsync([File(ShapeOutput.Zones), File(ShapeOutput.Roads), File(ShapeOutput.Places), File(ShapeOutput.Selection)]);
            Assert.Null(form.Unread);
            Assert.Equal([ShapeUse.Zones, ShapeUse.Roads, ShapeUse.Places, ShapeUse.Objects], form.Files.Select(f => f.Use));
            Assert.False(form.Files[1].JoinRoads);
            Assert.Equal(("from the column RECIPE", "from the column ID", "from the column TYPE", "from the column HEADING", "from the column SCALE"),
                (form.Files[0].RecipeList.Now!.Label, form.Files[1].RoadList.Now!.Label, form.Files[2].KindList.Now!.Label, form.Files[3].TurnedList.Now!.Label, form.Files[3].SizeList.Now!.Label));
            Assert.All(form.Files, f => Assert.Null(f.Problem));
            form.Files[0].FillThem = false;
            await form.GoCommand.ExecuteAsync(null);
        }
        Assert.Equal((4, 2, 2, 2), (world.Zones.Count, world.RoadList.Count, world.Places.Count, world.LiveObjectCount));
        Assert.Equal((true, "Hole"), (world.Zones[3].KeepClear, world.Zones[3].Name));
        Assert.Equal(2, world.RoadList[1].Type);
        Assert.Equal(world.Places[0], world.Places[1] with { Id = world.Places[0].Id, Class = world.Places[0].Class });
        var (a, b) = (world.Objects[0].Transform, world.Objects[1].Transform);
        Assert.InRange(Vector3.Distance(a.Translation, b.Translation), 0, 0.02);
        Assert.InRange(Vector3.Distance(Vector3.TransformNormal(Vector3.UnitX, a), Vector3.TransformNormal(Vector3.UnitX, b)), 0, 0.002);

        // Roads in the place of those there, and the second time the files are there already.
        using (var form = new ShapesViewModel(s, ShapeOutput.Roads))
        {
            Assert.Equal((true, "1 shapefile for QGIS, Terrain Builder and others. It is there already and replaced"), (form.IsExport, form.Summary));
            Assert.Equal(t.File("gis"), form.Folder);
        }
        var roads = new ShapeJob(ShapeFile.Open(File(ShapeOutput.Roads)), ShapeUse.Roads) { RoadType = new(0, 0), ReplaceRoads = true };
        Assert.True(await s.ImportShapesAsync([roads], new(East, 0)));
        Assert.Single(world.RoadList);
    });

    [Fact]
    public Task Files_that_cannot_be_read_are_named() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var s = await Open(t);
        File.WriteAllText(t.File("bad.shp"), "no shapes");
        using var form = new ShapesViewModel(s);
        await form.AddAsync([t.File("bad.shp")]);
        Assert.Equal("bad.shp could not be read: bad.shp is not a shapefile.", form.Unread);
        Assert.Empty(form.Files);
        await form.AddAsync([Drawn(t)[1], t.File("walls.shp")]);
        Assert.Null(form.Unread);
        Assert.Single(form.Files);
        form.Files[0].IsOn = false;
        Assert.Equal(("Nothing chosen", false), (form.Summary, form.GoCommand.CanExecute(null)));
    });

    /// <summary>The owner's terrain, to compare with the approved mockup; its files are only read.</summary>
    [Fact]
    public Task Meravos_shapes() => HeadlessUi.Run(async () =>
    {
        const string file = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p";
        if (Environment.GetEnvironmentVariable("DTS_TEST_SHOTS") is null || !File.Exists(file)) Assert.Skip("Pictures only on request.");
        using var t = new TempFolder();
        var loaded = await Task.Run(() => TerrainLoader.ImportTerrainBuilder(file, @"E:\PDrive"));
        var settings = HeadlessUi.Settings(t);
        settings.ProjectDrive = t.File("P"); // nothing goes to the real one
        var s = new EditorSession(settings) { Terrain = loaded };
        var world = loaded.World;
        var random = new Random(4);
        (double X, double Y) Near() => (East + 2600 + random.Next(1500), 3600 + random.Next(1500));
        ShapeFile.Save(t.File("fields.shp"), ShapeKind.Areas, [.. Enumerable.Range(0, 30).Select(_ => Near()).Select(p => new[] { Square(p.X - East, p.Y, 60 + random.Next(60)) })],
            new([new("ID", 'N'), new("NAME", 'C'), new("CROP", 'C')], [.. Enumerable.Range(1, 30).Select(i => new[] { $"{i}", $"Field {i}", i % 3 == 0 ? "Grass green" : "Dry grass" })]), null);
        var olive = world.Models.Models.First(m => m.Name.Contains("olea", StringComparison.OrdinalIgnoreCase)).Name;
        ShapeFile.Save(t.File("olives.shp"), ShapeKind.Points, [.. Enumerable.Range(0, 580).Select(_ => new[] { new[] { Near() } })],
            new([new("ID", 'N'), new("MODEL", 'C')], [.. Enumerable.Range(1, 580).Select(i => new[] { $"{i}", olive })]), null);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var form = new ShapesViewModel(s);
        TestContext.Current.TestOutputHelper?.WriteLine($"opening takes {clock.Elapsed.TotalMilliseconds:0} ms");
        var w = new ShapesWindow { DataContext = form };
        w.Show();
        await form.AddAsync([t.File("fields.shp"), t.File("olives.shp")]);
        await form.Drawing;
        HeadlessUi.Pump(5);
        EditorWindowTests.Shot(w, "shapes-meravos.png");
        clock.Restart();
        for (int i = 0; i < 10; i++) form.MoveEast = (i % 2).ToString();
        TestContext.Current.TestOutputHelper?.WriteLine($"a change takes {clock.Elapsed.TotalMilliseconds / 10:0.0} ms");
        form.TurnCommand.Execute("export");
        HeadlessUi.Pump(5);
        EditorWindowTests.Shot(w, "shapes-meravos-export.png");
        w.Close();
    });
}
