using System.Buffers.Binary;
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
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.Shapes;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The zone tool in the editor: drawing, the panel, recipes, undo, and the whole window with mouse and keys.</summary>
public class ZoneEditingTests
{
    private const string Pine = @"a3\plants_f\tree\t_pine.p3d", Ficus = @"a3\plants_f\bush\b_ficus.p3d";

    /// <summary>200 × 200 m: 4 ha.</summary>
    private static readonly Vector2[] Square = [new(300, 300), new(500, 300), new(500, 500), new(300, 500)];

    private static ZoneRecipe Forest() => new()
    {
        Name = "Forest, test",
        Layers =
        [
            new ZoneLayer { Id = 1, Name = "Trees", Fill = new BrushSettings { Density = 100, Items = [new BrushItem { Name = "t_pine", Path = Pine, Share = 100 }] } },
            new ZoneLayer { Id = 2, Name = "Bushes", Fill = new BrushSettings { Density = 40, Items = [new BrushItem { Name = "b_ficus", Path = Ficus, Share = 100 }] } },
        ],
    };

    private static (EditorSession Session, TerrainWorld World) Open(TempFolder t)
    {
        var world = ObjectBrushTests.World();
        var settings = HeadlessUi.Settings(t);
        settings.Recipes = [Forest()];
        var s = new EditorSession(settings) { Terrain = new LoadedTerrain(world, null, null, []) };
        s.Tool = EditTool.Zone;
        return (s, world);
    }

    private static Zone Draw(EditorSession s, Vector2[] points, bool clearing = false)
    {
        s.ZoneMode = clearing ? ZoneMode.DrawClearing : ZoneMode.Draw;
        foreach (var p in points) s.AddZonePoint(p);
        Assert.True(s.FinishZone());
        return s.SelectedZone!;
    }

    private static List<WorldObject> Of(TerrainWorld w, int zone) => w.Objects.Where(o => !o.Deleted && o.Zone == zone).ToList();

    /// <summary>Objects that stand inside. Their foot counts: the box middle of a leaning tree may hang over the edge.</summary>
    private static int Inside(TerrainWorld w, Vector2[] outline) => w.Objects.Count(o =>
        !o.Deleted && Placement.ZeroPoint(o.Transform, w.Models[o.ModelIndex].Center ?? Vector3.Zero) is var foot && new Outline(outline).Contains(new Vector2(foot.X, foot.Z)));

    [Fact]
    public Task Drawing_makes_and_fills_a_zone_as_one_undo_step() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        s.ZoneMode = ZoneMode.Draw;
        s.AddZonePoint(Square[0]);
        s.AddZonePoint(Square[0]); // the second press of a double click
        s.AddZonePoint(Square[1]);
        Assert.Equal(2, s.ZoneDrawing.Count);
        Assert.False(s.FinishZone());
        Assert.Contains("three corners", s.StatusText);
        s.AddZonePoint(new Vector2(700, 700));
        s.RemoveLastZonePoint();
        s.AddZonePoint(Square[2]);
        s.AddZonePoint(Square[3]);
        Assert.Equal("4 corners, 4.0 ha", s.StatusText);
        Assert.True(s.FinishZone());

        var zone = Assert.Single(world.Zones);
        Assert.Equal(("Forest", ZoneMode.Edit), (zone.Name, s.ZoneMode));
        Assert.Equal(zone.Id, s.SelectedZone!.Id);
        Assert.NotSame(zone, s.SelectedZone);
        int placed = Of(world, zone.Id).Count;
        Assert.InRange(placed, 480, 570);
        Assert.Equal(new[] { "default", "Trees", "Bushes" }, world.Layers.Select(l => l.Name));
        Assert.Equal(placed, s.ZoneCounts(s.SelectedZone).Sum());
        Assert.Matches(@"^Forest: \d+ trees, \d+ bushes$", s.StatusText);
        Assert.Equal("Undo Draw zone", s.UndoText);

        s.Undo();
        Assert.Equal((0, 0, 1), (world.Zones.Count, world.LiveObjectCount, world.Layers.Count));
        Assert.Null(s.SelectedZone);
        Assert.False(s.CanUndo || s.IsDirty);
        s.Redo();
        Assert.Equal(placed, Of(world, zone.Id).Count);

        // The next one takes the recipe of the last, and a name of its own.
        s.SelectZone(zone.Id);
        s.SelectedZone!.Recipe.Layers[0].Fill.Density = 50;
        s.ZoneEdited();
        var second = Draw(s, Square.Select(p => p + new Vector2(300, 0)).ToArray());
        Assert.Equal("Forest 2", second.Name);
        Assert.Equal(50, second.Recipe.Layers[0].Fill.Density);
    });

    [Fact]
    public Task Settings_go_in_as_one_step_and_undo_brings_the_panel_back() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var vm = new ZoneViewModel(s);
        Assert.True(vm.HasNoZone);
        int id = Draw(s, Square).Id;
        Assert.True(vm.IsFilled);
        Assert.Equal(new[] { "Trees", "Bushes" }, vm.Layers.Select(l => l.Name));
        Assert.True(vm.Layers[0].IsOpen);
        Assert.False(vm.Layers[1].IsOpen);
        int before = Of(world, id).Count;
        Assert.Equal($"4.0 ha, {before} objects", vm.Facts);
        Assert.Equal(("Fill again", "Forest, test"), (vm.FillText, vm.Recipe.ShownName));

        // A slider dragged over many values: rows stay, and it is one step once the mouse rests.
        var row = vm.Layers[0];
        var item = row.Scatter.Items[0];
        for (int v = 60; v >= 45; v--) row.Scatter.DensitySlider = v;
        Assert.Same(row, vm.Layers[0]);
        Assert.Same(item, row.Scatter.Items[0]);
        Assert.Equal(before, Of(world, id).Count); // not yet
        Assert.True(s.IsDirty && s.CanUndo);
        float density = s.SelectedZone!.Recipe.Layers[0].Fill.Density;
        Assert.True(density < 60, $"{density}");
        s.CommitZone();
        int after = Of(world, id).Count;
        Assert.True(after < before * 0.8, $"{before} before, {after} after");
        Assert.Same(item, row.Scatter.Items[0]);
        Assert.Equal("Undo Change zone Forest", s.UndoText);
        Assert.True(row.Scatter.DensityChanged);
        Assert.Equal("Forest, test*", vm.Recipe.ShownName);

        s.Undo();
        Assert.Equal(before, Of(world, id).Count);
        Assert.Equal("100", vm.Layers[0].Scatter.Density);
        Assert.False(vm.Layers[0].Scatter.DensityChanged);
        Assert.Equal($"4.0 ha, {before} objects", vm.Facts);

        // Undo right after a change, before the pause is over, takes back that change.
        vm.Layers[1].Enabled = false;
        Assert.Equal("off", vm.Layers[1].Note);
        s.Undo();
        Assert.True(vm.Layers[1].Enabled);
        Assert.Equal(before, Of(world, id).Count);

        // The arrow brings the saved value back, and what is changed and changed back is no step.
        vm.Layers[0].EdgeDensity = "40";
        Assert.True(vm.Layers[0].EdgeDensityChanged && vm.Layers[0].HasEdge);
        vm.Layers[0].ResetCommand.Execute("edge density");
        Assert.Equal("100", vm.Layers[0].EdgeDensity);
        var redo = s.CanRedo;
        s.CommitZone();
        Assert.Equal(redo, s.CanRedo);

        // Not refilled while that is off; Fill does it then.
        s.RefillZones = false;
        vm.Layers[1].Enabled = false;
        s.CommitZone();
        Assert.Equal(before, Of(world, id).Count);
        Assert.True(s.FillZone());
        Assert.All(Of(world, id), o => Assert.Equal(1, o.Layer));
        Assert.Matches(@"^Filled Forest: \d+ trees\.$", s.StatusText);
        s.EmptyZone();
        Assert.Equal("Fill", vm.FillText);
        Assert.Empty(Of(world, id));
        s.Undo();
        Assert.NotEmpty(Of(world, id));
        Assert.False(AppSettings.Load(t.File("settings.json")).RefillZones);
    });

    [Fact]
    public Task Layers_are_added_renamed_copied_moved_and_sent_elsewhere() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var dialogs = new FakeDialogs();
        s.Dialogs = dialogs;
        var vm = new ZoneViewModel(s);
        int id = Draw(s, Square).Id;

        vm.AddLayerCommand.Execute(null);
        Assert.Equal(new[] { "Trees", "Bushes", "Layer 3" }, vm.Layers.Select(l => l.Name));
        Assert.Equal(new[] { false, false, true }, vm.Layers.Select(l => l.IsOpen));
        s.DraggedAsset = (Ficus, null);
        Assert.True(vm.Layers[2].Scatter.DropAsset());
        s.DraggedAsset = null;
        dialogs.TextAnswers.Enqueue("Shrubs");
        vm.Layers[2].RenameCommand.Execute(null);
        Assert.Equal("Shrubs", vm.Layers[2].Name);
        Assert.Equal("Shrubs  (new)", vm.Layers[2].IntoLayers[0]);
        Assert.Same(MapSymbol.Bush, vm.Layers[2].Symbol);
        s.CommitZone();
        Assert.Contains(world.Layers, l => l.Name == "Shrubs");
        Assert.Equal("Shrubs", vm.Layers[2].IntoLayers[vm.Layers[2].IntoIndex]);
        int shrubs = Of(world, id).Count(o => world.Layers[o.Layer].Name == "Shrubs");
        Assert.Equal(shrubs.ToString(), vm.Layers[2].Note);
        Assert.True(shrubs > 50, $"{shrubs}");

        // Renaming keeps the objects in the layer they are in.
        dialogs.TextAnswers.Enqueue("Undergrowth");
        vm.Layers[2].RenameCommand.Execute(null);
        s.CommitZone();
        Assert.DoesNotContain(world.Layers, l => l.Name == "Undergrowth");

        vm.Layers[0].IntoIndex = vm.Layers[0].IntoLayers.IndexOf("default");
        Assert.True(vm.Layers[0].IntoChanged);
        s.CommitZone();
        Assert.Contains(Of(world, id), o => o.Layer == 0);
        Assert.DoesNotContain(Of(world, id), o => world.Layers[o.Layer].Name == "Trees");

        vm.Layers[0].DuplicateCommand.Execute(null);
        Assert.Equal(new[] { "Trees", "Trees 2", "Bushes", "Undergrowth" }, vm.Layers.Select(l => l.Name));
        Assert.Equal(4, vm.Layers.Select(l => l.Id).Distinct().Count());
        vm.Layers[1].MoveDownCommand.Execute(null);
        vm.Layers[0].MoveUpCommand.Execute(null); // the first stays
        Assert.Equal(new[] { "Trees", "Bushes", "Trees 2", "Undergrowth" }, vm.Layers.Select(l => l.Name));
        vm.Layers[2].RemoveCommand.Execute(null);
        vm.Layers[2].RemoveCommand.Execute(null);
        s.CommitZone();
        Assert.Equal(new[] { "Trees", "Bushes" }, world.Zones[0].Recipe.Layers.Select(l => l.Name));
        Assert.Equal(Of(world, id).Count, s.ZoneCounts(s.SelectedZone!).Sum());

        // The rules in one line.
        Assert.Equal("Slope 0–35°, roads 3 m, 2 more", vm.Layers[0].WhereText);
        vm.Layers[0].EdgeFrom = "2";
        vm.Layers[0].EdgeTo = "10";
        Assert.StartsWith("2 to 10 m from the edge, slope 0–35°", vm.Layers[0].WhereText);
        vm.Layers[0].EdgeTo = "";
        Assert.Equal(0, s.SelectedZone!.Recipe.Layers[0].EdgeTo);
        vm.Layers[0].GroupMin = "4";
        Assert.Equal("4", vm.Layers[0].GroupMax);
        vm.Layers[0].GroupMax = "2";
        Assert.Equal(("2", "2"), (vm.Layers[0].GroupMin, vm.Layers[0].GroupMax));

        // A name typed in the panel.
        vm.Name = " Olive hill ";
        Assert.Equal("Olive hill", world.Zones[0].Name);
        vm.Name = "";
        Assert.Equal("Olive hill", vm.Name);
    });

    [Fact]
    public Task A_clearing_empties_the_ground_and_gives_it_back() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var vm = new ZoneViewModel(s);
        int forest = Draw(s, Square).Id;
        Vector2[] glade = [new(360, 360), new(440, 360), new(440, 440), new(360, 440)];
        int full = Inside(world, glade);
        Assert.True(full > 60, $"{full}");

        int clearing = Draw(s, glade, clearing: true).Id;
        Assert.True(vm.IsClearing);
        Assert.Equal("0.64 ha", vm.Facts);
        Assert.Equal(0, Inside(world, glade));
        Assert.Equal("Undo Draw clearing", s.UndoText);

        // Moved aside, the forest closes where it lay.
        for (int i = 0; i < 4; i++) { s.SelectCorner(i); s.MoveCorner(glade[i] + new Vector2(300, 0)); }
        s.EndOutline("Move corner");
        Assert.InRange(Inside(world, glade), full * 0.8, full * 1.2);
        s.Undo();
        Assert.Equal(0, Inside(world, glade));

        // The smaller of two is picked where they lie over each other.
        Assert.Equal(clearing, s.ZoneAt(new Vector2(400, 400))!.Id);
        Assert.Equal(forest, s.ZoneAt(new Vector2(320, 320))!.Id);
        Assert.Null(s.ZoneAt(new Vector2(100, 100)));

        s.SelectZone(clearing);
        s.SelectCorner(-1); // else Del would take the corner
        s.ZoneDelete();
        Assert.Null(s.SelectedZone);
        Assert.Single(world.Zones);
        Assert.InRange(Inside(world, glade), full * 0.8, full * 1.2);

        // A zone goes with what it placed, but not what was released or moved by hand.
        s.SelectZone(forest);
        s.SelectZoneObjects(forest);
        Assert.Equal((EditTool.Move, Of(world, forest).Count), (s.Tool, s.Selection.Count));
        int moved = s.Selection[0];
        s.SetTransforms("Move", [moved], [world.Objects[moved].Transform with { M42 = 11 }]);
        s.Tool = EditTool.Zone;
        Assert.Equal(forest, s.SelectedZone!.Id);
        Assert.Equal($"4.0 ha, {Of(world, forest).Count} objects", vm.Facts);
        world.Layers[1].Locked = true;
        s.DeleteZone(forest);
        Assert.Contains("locked", s.StatusText);
        Assert.Single(world.Zones);
        world.Layers[1].Locked = false;
        s.DeleteZone(forest);
        Assert.Empty(world.Zones);
        Assert.Equal(1, world.LiveObjectCount);
        s.Undo();
        s.SelectZone(forest);
        int own = Of(world, forest).Count;
        s.ReleaseZone();
        Assert.False(vm.HasObjects);
        s.Undo();
        Assert.Equal($"4.0 ha, {own} objects", vm.Facts);
    });

    [Fact]
    public Task Recipes_are_saved_and_used_again_and_a_big_zone_waits_for_Fill() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        var dialogs = new FakeDialogs();
        s.Dialogs = dialogs;
        var vm = new ZoneViewModel(s);
        int id = Draw(s, Square).Id;
        List<ZoneRecipe> Saved() => AppSettings.Load(t.File("settings.json")).Recipes;

        vm.Layers[1].RemoveCommand.Execute(null);
        Assert.True(vm.Recipe.CanSave && vm.Recipe.CanRevert);
        dialogs.TextAnswers.Enqueue("Pines only");
        await vm.Recipe.SaveAsCommand.ExecuteAsync(null);
        Assert.Equal("Pines only", vm.Recipe.ShownName);
        Assert.Equal(new[] { ("Forest, test", 2), ("Pines only", 1) }, Saved().Select(r => (r.Name, r.Layers.Count)));
        vm.Uneven = "12";
        Assert.True(vm.UnevenChanged);
        await vm.Recipe.SaveCommand.ExecuteAsync(null);
        Assert.Equal(12, Saved()[1].UnevenEdge);
        Assert.Equal(0, Saved()[0].UnevenEdge);

        // Another recipe is one step; nobody is asked, since undo brings the first back.
        vm.Uneven = "3";
        vm.Recipe.SavedName = "Forest, test";
        Assert.Equal(0, dialogs.SaveQuestions);
        Assert.Equal(2, vm.Layers.Count);
        Assert.Contains(Of(world, id), o => world.Layers[o.Layer].Name == "Bushes");
        s.Undo();
        Assert.Equal(("3", "Pines only*"), (vm.Uneven, vm.Recipe.ShownName));
        vm.Recipe.RevertCommand.Execute(null);
        Assert.Equal(("12", "Pines only"), (vm.Uneven, vm.Recipe.ShownName));
        dialogs.ConfirmAnswers.Enqueue(true);
        await vm.Recipe.DeleteSavedCommand.ExecuteAsync(null);
        Assert.Equal("Forest, test", Assert.Single(Saved()).Name);
        Assert.Single(vm.Layers); // the zone keeps what it has

        // Too many for a refill after each change: the zone says so, and Fill asks from 50,000 on.
        vm.Layers[0].Scatter.Density = "2000";
        s.SelectCorner(2);
        s.MoveCorner(new Vector2(1900, 1900));
        int before = Of(world, id).Count;
        s.EndOutline("Move corner");
        Assert.Contains("press Enter to fill it", s.StatusText);
        Assert.Equal(before, Of(world, id).Count);
        dialogs.ConfirmAnswers.Enqueue(false);
        await vm.FillCommand.ExecuteAsync(null);
        Assert.Equal(before, Of(world, id).Count);

        // A change not put in yet is in the saved project.
        vm.Layers[0].Scatter.Density = "77";
        Assert.True(await s.SaveAsync(t.File("z.dtsproj")));
        Assert.Equal(77, ProjectFile.Load(t.File("z.dtsproj")).World.Zones[0].Recipe.Layers[0].Fill.Density);
        Assert.False(s.IsDirty);
    });

    [Fact]
    public Task Areas_of_a_shapefile_become_zones_and_holes_clearings() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        world.Mapframe = world.Mapframe with { Easting = 200_000 };
        // Two areas, the first with a hole; outsides run clockwise. The third lies beyond the terrain.
        (double, double)[] Ring(double x, double y, double size, bool hole) => hole
            ? [(x, y), (x + size, y), (x + size, y + size), (x, y + size), (x, y)]
            : [(x, y), (x, y + size), (x + size, y + size), (x + size, y), (x, y)];
        foreach (double easting in new[] { 200_000.0, 0 })
        {
            world.Zones.Clear();
            var file = t.File("woods.shp");
            File.WriteAllBytes(file, Shape(5, [[Ring(easting + 100, 100, 200, false), Ring(easting + 150, 150, 50, true)], [Ring(easting + 600, 600, 100, false)], [Ring(easting + 9_000, 100, 50, false)]]));
            Assert.Equal(new[] { 0, 0, 1, 2 }, ShapeFile.Areas(file).Select(a => a.Record));
            Assert.Empty(ShapeFile.Lines(file));
            var job = new ShapeJob(ShapeFile.Open(file), ShapeUse.Zones) { Recipe = new(s.Settings.Recipes[0].Name), FillZones = false };
            bool corner = s.ShapesCountFromCorner(job.Layer.Parts);
            Assert.Equal(easting == 0, corner);
            Assert.True(await s.ImportShapesAsync([job], new(easting, 0)));
            Assert.Equal(new[] { ("woods 1", false, 4.0), ("woods clearing 1", true, 0.25), ("woods 2", false, 1.0) }, world.Zones.Select(z => (z.Name, z.KeepClear, z.Area / 10_000)));
            Assert.Equal(new Vector2(100, 100), world.Zones[0].Points[0]);
            Assert.Equal(4, world.Zones[0].Points.Length);
            Assert.Equal(0, world.LiveObjectCount);
        }
        Assert.True(s.FillAllZones());
        Assert.InRange(world.LiveObjectCount, 550, 720);
        Assert.Contains("Filled 2 zones", s.StatusText);
        s.Undo();
        Assert.Equal(0, world.LiveObjectCount);

        File.WriteAllText(t.File("bad.shp"), "no shapes");
        Assert.Throws<FormatException>(() => ShapeFile.Open(t.File("bad.shp")));
    });

    /// <summary>A shapefile of polygons (5) or lines (3), each record with its rings.</summary>
    private static byte[] Shape(int kind, (double X, double Y)[][][] records)
    {
        var file = new MemoryStream();
        var head = new byte[100];
        BinaryPrimitives.WriteInt32BigEndian(head, 9994);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(28), 1000);
        BinaryPrimitives.WriteInt32LittleEndian(head.AsSpan(32), kind);
        file.Write(head);
        for (int r = 0; r < records.Length; r++)
        {
            int points = records[r].Sum(p => p.Length);
            var body = new byte[44 + 4 * records[r].Length + 16 * points];
            BinaryPrimitives.WriteInt32LittleEndian(body, kind);
            BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(36), records[r].Length);
            BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(40), points);
            int at = 44 + 4 * records[r].Length, first = 0;
            for (int p = 0; p < records[r].Length; p++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(body.AsSpan(44 + 4 * p), first);
                first += records[r][p].Length;
                foreach (var (x, y) in records[r][p])
                {
                    BinaryPrimitives.WriteDoubleLittleEndian(body.AsSpan(at), x);
                    BinaryPrimitives.WriteDoubleLittleEndian(body.AsSpan(at + 8), y);
                    at += 16;
                }
            }
            var record = new byte[8];
            BinaryPrimitives.WriteInt32BigEndian(record, r + 1);
            BinaryPrimitives.WriteInt32BigEndian(record.AsSpan(4), body.Length / 2);
            file.Write(record);
            file.Write(body);
        }
        return file.ToArray();
    }

    [Fact]
    public Task The_window_draws_and_changes_zones_with_mouse_and_keys() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        s.Tool = EditTool.Move;
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940 };
        var model = new MainWindowViewModel(s, dialogs);
        window.DataContext = model;
        window.Show();
        HeadlessUi.Pump(20);
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        float w = (float)viewport.Bounds.Width, h = (float)viewport.Bounds.Height;
        viewport.Camera.LookAt(new Vector3(400, 10, 390), 0.25f, -0.8f, 330);
        Point At(Vector2 p)
        {
            var sp = viewport.Camera.WorldToScreen(new Vector3(p.X, 10, p.Y), w, h)!.Value;
            return viewport.TranslatePoint(new Point(sp.X, sp.Y), window)!.Value;
        }
        void Click(Vector2 p)
        {
            window.MouseMove(At(p));
            window.MouseDown(At(p), MouseButton.Left);
            window.MouseUp(At(p), MouseButton.Left);
            HeadlessUi.Pump(2);
        }
        void Drag(Vector2 from, Vector2 to)
        {
            window.MouseMove(At(from));
            window.MouseDown(At(from), MouseButton.Left);
            window.MouseMove(At((from + to) / 2));
            window.MouseMove(At(to));
            window.MouseUp(At(to), MouseButton.Left);
            HeadlessUi.Pump(2);
        }
        void Key(PhysicalKey key, RawInputModifiers m = RawInputModifiers.None)
        {
            window.KeyPressQwerty(key, m);
            window.KeyReleaseQwerty(key, m);
            HeadlessUi.Pump(2);
        }

        // 6 turns the tool on; its panel offers to draw.
        viewport.Focus();
        Key(PhysicalKey.Digit6);
        Assert.Equal(EditTool.Zone, s.Tool);
        var panel = window.GetVisualDescendants().OfType<ZoneView>().Single();
        Assert.True(panel.IsEffectivelyVisible && panel.Bounds.Width > 200, $"panel {panel.Bounds}");
        var vm = (ZoneViewModel)panel.DataContext!;
        vm.DrawCommand.Execute(null);
        Assert.Equal("Click", model.Hints[0].Key);
        Assert.Equal("set a corner", model.Hints[0].What);

        // Corner after corner; a click on the first one closes the outline.
        foreach (var p in Square) Click(p);
        window.MouseMove(At(new Vector2(280, 420)));
        HeadlessUi.Pump(3);
        EditorWindowTests.Shot(window, "zone-drawing.png");
        Assert.Equal(4, s.ZoneDrawing.Count);
        Assert.False(viewport.ClosesZone);
        Click(Square[0]);
        var zone = Assert.Single(world.Zones);
        Assert.Equal(4, zone.Points.Length);
        Assert.All(zone.Points.Zip(Square), p => Assert.True(Vector2.Distance(p.First, p.Second) < 0.6f, $"{p}"));
        Assert.True(world.LiveObjectCount > 400);
        Assert.Empty(s.Selection);
        HeadlessUi.Pump(20);
        var hierarchy = (HierarchyViewModel)window.GetVisualDescendants().OfType<HierarchyView>().First().DataContext!;
        Assert.Equal(new[] { "zones", "zone " + zone.Id, "layers" }, hierarchy.Rows.Where(r => !r.IsEmpty).Take(3).Select(r => r.Key));
        var zoneRow = hierarchy.Rows.Single(r => r.Zone is not null);
        Assert.Equal(zoneRow, hierarchy.SelectedRow);
        Assert.Equal(world.LiveObjectCount.ToString(), zoneRow.CountText);

        // A click on a corner only picks it; dragged, the zone follows and is filled again in the same step.
        Click(Square[2]);
        Assert.Equal(2, s.SelectedCorner);
        Assert.Equal("Undo Draw zone", s.UndoText);
        int before = world.LiveObjectCount;
        Drag(Square[2], new Vector2(560, 480));
        Assert.True(Vector2.Distance(new Vector2(560, 480), world.Zones[0].Points[2]) < 0.6f, $"{world.Zones[0].Points[2]}");
        Assert.Equal("Undo Move corner", s.UndoText);
        Assert.True(world.LiveObjectCount > before);

        // The middle of an edge gives a new corner, which can be dragged on at once.
        Drag(new Vector2(400, 300), new Vector2(400, 250));
        Assert.Equal(5, world.Zones[0].Points.Length);
        Assert.True(Vector2.Distance(new Vector2(400, 250), world.Zones[0].Points[1]) < 0.6f);
        Assert.Equal((1, "Undo Add corner"), (s.SelectedCorner, s.UndoText));
        window.MouseMove(At(new Vector2(420, 400)));
        HeadlessUi.Pump(20);
        EditorWindowTests.Shot(window, "zone-edit.png");

        // Escape in the middle of a drag gives the corner back.
        window.MouseMove(At(new Vector2(400, 250)));
        window.MouseDown(At(new Vector2(400, 250)), MouseButton.Left);
        window.MouseMove(At(new Vector2(450, 200)));
        Key(PhysicalKey.Escape);
        window.MouseUp(At(new Vector2(450, 200)), MouseButton.Left);
        Assert.True(Vector2.Distance(new Vector2(400, 250), s.SelectedZone!.Points[1]) < 0.6f);
        Assert.Equal("Undo Add corner", s.UndoText);

        // Delete takes the picked corner, Ctrl+Z brings it back.
        Click(new Vector2(400, 250));
        Key(PhysicalKey.Delete);
        Assert.Equal(4, world.Zones[0].Points.Length);
        Key(PhysicalKey.Z, RawInputModifiers.Control);
        Assert.Equal(5, world.Zones[0].Points.Length);
        Assert.Equal(EditTool.Zone, s.Tool);

        // A clearing in it, closed with Enter.
        var scene = (SceneDocumentViewModel)window.GetVisualDescendants().OfType<SceneDocumentView>().Single().DataContext!;
        scene.ZoneClears = true;
        Assert.True(scene.ZoneClears && !scene.ZoneEdits && !scene.ZoneDraws);
        foreach (var p in new Vector2[] { new(370, 370), new(430, 370), new(440, 420), new(380, 430) }) Click(p);
        Key(PhysicalKey.Enter);
        Assert.Equal(2, world.Zones.Count);
        Assert.True(vm.IsClearing);
        EditorWindowTests.Shot(window, "zone-clearing.png");

        // A click beside corners picks the zone there, one outside picks none.
        Click(new Vector2(330, 330));
        Assert.Equal(zone.Id, s.SelectedZone!.Id);
        vm.Layers[0].EdgeDensity = "60";
        vm.Layers[1].IsOpen = true;
        vm.Layers[1].WhereOpen = true;
        await Task.Delay(500); // the pause after which a change goes in by itself
        HeadlessUi.Pump(20);
        Assert.Equal(0.6f, world.Zones[0].Recipe.Layers[0].EdgeDensity);
        Assert.Equal("Undo Change zone Forest", s.UndoText);
        EditorWindowTests.Shot(window, "zone-panel.png");
        Click(new Vector2(260, 400));
        Assert.Null(s.SelectedZone);
        Assert.True(vm.HasNoZone);

        // The hierarchy picks zones too, also from another tool.
        s.Tool = EditTool.Move;
        HeadlessUi.Pump(20);
        hierarchy.ToggleOpenCommand.Execute(hierarchy.Rows.Single(r => r.Key == "zones")); // it folded with the tool
        hierarchy.SelectedRow = hierarchy.Rows.First(r => r.Zone?.KeepClear == true);
        Assert.Equal((EditTool.Zone, "Clearing"), (s.Tool, s.SelectedZone!.Name));
        HeadlessUi.Pump(5);
        Assert.True(panel.IsEffectivelyVisible);

        // Escape: first the corner, then the tool; the inspector is back.
        s.SelectCorner(0);
        viewport.Focus();
        Key(PhysicalKey.Escape);
        Assert.Equal((-1, EditTool.Zone), (s.SelectedCorner, s.Tool));
        Key(PhysicalKey.Escape);
        Assert.Equal(EditTool.Select, s.Tool);
        HeadlessUi.Pump(5);
        Assert.Contains(window.GetVisualDescendants().OfType<InspectorView>(), v => v.IsEffectivelyVisible);
        window.Close();
    });

    /// <summary>The edge layer and the places kept free in the panel, with undo, and what they do to the zones beside this one.</summary>
    [Fact]
    public Task An_edge_is_added_and_what_is_deleted_stays_away() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (s, world) = Open(t);
        ObjectBrushTests.Model(world, @"a3\plants_f\bush\b_ficusc2d_f.p3d", new Vector3(3, 2, 3), new Vector3(0, 1, 0));
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(s, new FakeDialogs()) };
        s.Tool = EditTool.Move;
        window.Show();
        HeadlessUi.Pump(5);
        s.Tool = EditTool.Zone;
        var first = Draw(s, Square);
        HeadlessUi.Pump(20);
        var panel = window.GetVisualDescendants().OfType<ZoneView>().Single();
        var vm = (ZoneViewModel)panel.DataContext!;
        int plain = Of(world, first.Id).Count;
        Assert.True(vm.CanAddEdge && !vm.HasKept);
        vm.AddEdgeCommand.Execute(null);
        s.CommitZone();
        Assert.False(vm.CanAddEdge);
        var row = vm.Layers[0];
        Assert.Equal(("Edge", true, true, false), (row.Name, row.IsEdge, row.IsOpen, row.IsInside));
        Assert.True(row.BesideNone && row.AlongClearings && !row.AlongRoads && !row.Blends);
        Assert.True(s.ZoneCounts(s.SelectedZone!)[0] > 100, s.StatusText);
        Assert.Contains("at the edge", s.StatusText);
        Assert.Single(s.ZoneStrip);
        vm.Layers[1].MoveUpCommand.Execute(null); // the edge stays the first
        Assert.True(vm.Layers[0].IsEdge);

        row.StripWidth = "20";
        row.StripOverlap = "50"; // no more than the width
        row.SetBesideCommand.Execute(BesideForest.Blend);
        Assert.Equal(new ZoneEdge { Width = 20, Overlap = 20, Beside = BesideForest.Blend }, s.SelectedZone!.Recipe.Layers[0].Edge);
        row.StripOverlap = "3";
        s.CommitZone();
        Assert.Equal(20, world.Zones[0].Recipe.EdgeLayer!.Edge!.Width);
        Assert.InRange(s.ZoneStrip[0].Inner.Min(p => new Outline(Square).Distance(p)), 19.5f, 20.1f);

        // A second forest beside it takes the edge away there, in the same step; deleting it brings the edge back.
        int Between() => Of(world, first.Id).Count(o => world.Models[o.ModelIndex].Path.Contains("b_ficusc2d") && o.Transform.M41 > 484 && o.Transform.M43 is > 325 and < 475);
        int along = Between();
        Assert.True(along > 20, $"{along}");
        var second = Draw(s, [new(502, 300), new(700, 300), new(700, 500), new(502, 500)]);
        Assert.Equal(0, Between());
        s.Undo();
        Assert.Equal(along, Between());
        s.Redo();
        Assert.Equal(0, Between());
        s.DeleteZone(second.Id);
        Assert.Equal(along, Between());

        // Some trees deleted by hand with another tool.
        s.SelectZone(first.Id);
        s.Tool = EditTool.Move;
        var taken = world.Objects.Select((o, k) => (o, k)).Where(x => !x.o.Deleted && x.o.Zone == first.Id && Vector2.Distance(new(x.o.Transform.M41, x.o.Transform.M43), new(400, 330)) < 25).Select(x => x.k).ToList();
        var places = taken.Select(k => new Vector2(world.Objects[k].Transform.M41, world.Objects[k].Transform.M43)).ToList();
        Assert.True(taken.Count > 8);
        s.Select(taken);
        s.DeleteSelection();
        Assert.Equal(taken.Count, world.Zones[0].Kept.Length);
        s.Undo();
        Assert.Empty(world.Zones[0].Kept);
        s.Redo();
        s.Tool = EditTool.Zone;
        s.SelectZone(first.Id);
        Assert.Equal((true, $"{taken.Count} objects by hand"), (vm.HasKept, vm.KeptText));
        vm.FillCommand.Execute(null);
        bool Stands() => Of(world, first.Id).Any(o => places.Any(p => Vector2.Distance(p, new(o.Transform.M41, o.Transform.M43)) < 0.3f));
        Assert.False(Stands());
        Assert.Contains($"{taken.Count} places kept free", s.StatusText);
        vm.ShuffleCommand.Execute(null);
        Assert.False(Stands());
        Assert.Equal(taken.Count, s.SelectedZone!.Kept.Length);
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        viewport.Camera.LookAt(new Vector3(400, 10, 390), 0.25f, -0.8f, 330);
        s.SelectCorner(0);
        HeadlessUi.Pump(20);
        EditorWindowTests.Shot(window, "zone-kept.png");
        s.Undo(); // the shuffle

        vm.LetGrowCommand.Execute(null);
        Assert.Equal((false, 0, "Undo Let them grow again"), (vm.HasKept, world.Zones[0].Kept.Length, s.UndoText));
        Assert.True(Stands());
        s.Undo();
        Assert.Equal((taken.Count, true), (s.SelectedZone!.Kept.Length, vm.HasKept));

        // One turned in the inspector.
        int one = world.Objects.FindIndex(o => !o.Deleted && o.Zone == first.Id);
        s.Select([one]);
        s.SetTransforms("Turn object", [one], [Matrix4x4.CreateRotationY(1) * world.Objects[one].Transform]);
        Assert.Equal(taken.Count + 1, world.Zones[0].Kept.Length);
        s.Undo();
        Assert.Equal((taken.Count, first.Id), (world.Zones[0].Kept.Length, world.Objects[one].Zone));
        // One dragged in the scene: its transform is in the terrain already when the step is recorded.
        var (from, to) = (world.Objects[one].Transform, world.Objects[one].Transform);
        to.M41 += 40;
        world.Objects[one] = world.Objects[one] with { Transform = to };
        s.RecordTransforms("Move object", [one], [from], [to]);
        Assert.Equal((taken.Count + 1, 0), (world.Zones[0].Kept.Length, world.Objects[one].Zone));
        Assert.True(Vector2.Distance(world.Zones[0].Kept[^1].At, new(from.M41, from.M43)) < 0.5f);
        s.Undo();
        Assert.Equal((taken.Count, first.Id, from), (world.Zones[0].Kept.Length, world.Objects[one].Zone, world.Objects[one].Transform));
        s.Redo();
        Assert.Equal(taken.Count + 1, world.Zones[0].Kept.Length);
        s.Undo();

        // A stroke with the eraser over trees: undo brings them and the zone back.
        s.Tool = EditTool.Brush;
        s.Brush.Items = [new BrushItem { Name = "t_pine", Path = Pine, Share = 100 }];
        s.Brush.Radius = 25;
        int all = Of(world, first.Id).Count;
        s.BeginStroke(new Vector3(400, 10, 420), BrushMode.EraseMix);
        s.EndStroke();
        int erased = all - Of(world, first.Id).Count;
        Assert.True(erased > 5, $"{erased}");
        Assert.Equal(taken.Count + erased, world.Zones[0].Kept.Length);
        s.Undo();
        Assert.Equal((all, taken.Count), (Of(world, first.Id).Count, world.Zones[0].Kept.Length));
        s.Tool = EditTool.Zone;
        s.SelectZone(first.Id);
        vm.ReleaseCommand.Execute(null); // these are nobody's now
        s.Select([one]);
        s.DeleteSelection();
        Assert.Equal(taken.Count, world.Zones[0].Kept.Length);
        Assert.True(plain > 0);
        s.Settings.Save();
        s.History!.MarkSaved();
        window.Close();
    });

    /// <summary>
    /// The owner's terrain with a forest drawn in it, to look at; the 3D image behind the outline is a real one, made
    /// off-screen with the same camera. Runs only when DTS_TEST_SHOTS names a folder. The terrain's files are only read.
    /// </summary>
    [Fact]
    public Task Meravos_with_a_zone() => HeadlessUi.Run(async () =>
    {
        const string tv4p = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(tv4p)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var window = new MainWindow { Width = 1600, Height = 900 };
        window.DataContext = new MainWindowViewModel(s, new FakeDialogs());
        window.Show();
        await s.OpenAsync(tv4p);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        HeadlessUi.Pump(20);
        var world = s.Terrain!.World;
        s.Tool = EditTool.Zone;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var forest = Draw(s, [new(3100, 4720), new(3220, 4700), new(3300, 4770), new(3390, 4790), new(3370, 4890), new(3290, 4940), new(3240, 4910), new(3190, 4950), new(3110, 4870)]);
        long filled = watch.ElapsedMilliseconds;
        Draw(s, [new(3255, 4830), new(3290, 4825), new(3310, 4850), new(3285, 4875), new(3250, 4865)], clearing: true);
        s.SelectZone(forest.Id);
        s.SelectCorner(3);
        HeadlessUi.Pump(20);

        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        viewport.Camera.LookAt(new Vector3(3245, world.Heights.Sample(3245, 4830), 4830), 0.35f, -0.75f, 330);
        PutSceneBehind(s, viewport, t);
        s.SelectCorner(3); // without a graphics card no frame tells the overlay that the camera moved
        s.Thumbnails.Paused = false;
        var assets = (AssetsViewModel)window.GetVisualDescendants().OfType<AssetsView>().First().DataContext!;
        assets.SourceIndex = assets.Sources.ToList().FindIndex(l => l.Name == "arma3");
        await HeadlessUi.Until(() => assets.Items.Count(i => i.HasThumbnail) >= Math.Min(20, assets.Items.Count - 2), 40);
        HeadlessUi.Pump(20);
        EditorWindowTests.Shot(window, "meravos-zone.png");
        var panel = window.GetVisualDescendants().OfType<ZoneView>().Single();
        var vm = (ZoneViewModel)panel.DataContext!;
        vm.Layers[0].IsOpen = false;
        vm.Layers[1].IsOpen = vm.Layers[1].WhereOpen = true;
        s.ZoneMode = ZoneMode.Draw;
        foreach (var p in new Vector2[] { new(3130, 4660), new(3230, 4640), new(3290, 4700) }) s.AddZonePoint(p);
        HeadlessUi.Pump(20);
        EditorWindowTests.Shot(window, "meravos-zone-end.png");
        TestContext.Current.TestOutputHelper?.WriteLine($"filled in {filled} ms");
        Assert.True(filled < 2000, $"{filled} ms to draw and fill 7 ha");
        window.Close();
    });

    /// <summary>
    /// Two forests with an edge on the owner's terrain, one beside trees that stand there, and places kept free. Only to look at, as above.
    /// </summary>
    [Fact]
    public Task Meravos_with_a_forest_edge() => HeadlessUi.Run(async () =>
    {
        const string tv4p = @"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(tv4p)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var window = new MainWindow { Width = 1600, Height = 900, DataContext = new MainWindowViewModel(s, new FakeDialogs()) };
        window.Show();
        await s.OpenAsync(tv4p);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        HeadlessUi.Pump(20);
        var world = s.Terrain!.World;
        s.Tool = EditTool.Zone;
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single();
        var o = new Vector2(3240, 4811);
        Vector2[] At(params float[] n) => [.. Enumerable.Range(0, n.Length / 2).Select(i => o + new Vector2(n[2 * i], n[2 * i + 1]) * .62f)];
        var recipe = ZoneRecipe.PineForestWithEdge();
        var first = Draw(s, At(-190, -66, -120, -92, -48, -78, 40, -88, 52, -10, 34, 84, -66, 112, -172, 74));
        s.UseRecipe(recipe, "Use recipe");
        var second = Draw(s, At(43, -89, 130, -104, 214, -58, 226, 48, 128, 108, 37, 85, 55, -10));
        s.SelectedZone!.Recipe.Layers[0].Edge = new ZoneEdge { Beside = BesideForest.Blend };
        s.SelectedZone.Recipe.Layers[1].Fill.Items = [new BrushItem { Name = "t_QuercusIR2s_F", Path = @"a3\plants_f\tree\t_quercusir2s_f.p3d", Share = 100 }];
        s.ZoneEdited();
        Draw(s, At(-104, 8, -76, -20, -44, -12, -38, 20, -68, 40, -98, 34), clearing: true);
        s.SelectZone(first.Id);
        s.SelectedZone!.Recipe.Layers[0].Edge = new ZoneEdge { Beside = BesideForest.Blend };
        s.ZoneEdited();
        s.CommitZone();
        HeadlessUi.Pump(20);
        var panel = window.GetVisualDescendants().OfType<ZoneView>().Single();
        void Look(Vector2 at, float turn, float down, float away, string name)
        {
            viewport.Camera.LookAt(new Vector3(at.X, world.Heights.Sample(at.X, at.Y), at.Y), turn, down, away);
            PutSceneBehind(s, viewport, t, name);
            s.SelectCorner(0);
            HeadlessUi.Pump(20);
            EditorWindowTests.Shot(window, name);
        }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.NotEmpty(s.ZoneStrip);
        long strip = watch.ElapsedMilliseconds;
        Look(o + new Vector2(8, 8), 0.1f, -0.75f, 260, "meravos-edge.png");
        var spot = o + new Vector2(-24, 50);
        s.Select(world.Objects.Select((x, k) => (x, k)).Where(x => !x.x.Deleted && x.x.Zone == first.Id && Vector2.Distance(new(x.x.Transform.M41, x.x.Transform.M43), spot) < 15).Select(x => x.k));
        s.DeleteSelection();
        s.FillZone();
        var vm = (ZoneViewModel)panel.DataContext!;
        vm.Layers[0].IsOpen = false;
        Look(spot, 3.1f, -0.65f, 110, "meravos-kept.png");
        // The terrain's own forests: a zone drawn against the densest ones has them beside it, one in the open has not.
        var index = new ObjectIndex(world);
        var trees = world.Objects.Where(x => !x.Deleted && x.Zone == 0 && world.Models[x.ModelIndex].Category == ObjectCategory.Tree)
            .GroupBy(x => ((int)(x.Transform.M41 / 100), (int)(x.Transform.M43 / 100))).ToDictionary(g => g.Key, g => g.Count());
        var lines = new List<string> { $"strip {strip} ms; squares of 1 ha by trees: " + string.Join(", ", new[] { 1, 30, 50, 66, 80, 100, 130, 200 }.Select(n => $"{n}+: {trees.Count(c => c.Value >= n)}")) };
        foreach (int about in new[] { 200, 130, 100, 80, 66, 50, 30, 10 })
        {
            float share = 0;
            var some = trees.Where(c => Math.Abs(c.Value - about) <= about / 10).OrderBy(c => c.Key).Where((_, i) => i % 7 == 0).Take(40).ToList();
            watch.Restart();
            foreach (var ((x, y), _) in some)
            {
                // Its western side lies along the middle of the square: half of the trees are outside.
                var beside = new Zone { Id = 9999, Points = [new(x * 100 + 50, y * 100 + 10), new(x * 100 + 200, y * 100 + 10), new(x * 100 + 200, y * 100 + 90), new(x * 100 + 50, y * 100 + 90)] };
                share += ZoneBorder.Of(world, index, beside).Pieces.Where(q => q.Forest is not null && q.In.X > 0.9f).Sum(q => Vector2.Distance(q.A, q.B)) / 80;
            }
            lines.Add($"{about} trees/ha: {some.Count} squares, {100 * share / Math.Max(1, some.Count):0} % of the side counts as forest, {watch.Elapsed.TotalMilliseconds / Math.Max(1, some.Count):0.0} ms a zone");
        }
        File.WriteAllLines(Path.Combine(folder!, "meravos-edge.txt"), lines);
        s.History!.MarkSaved();
        window.Close();
    });

    /// <summary>The real 3D image of the terrain, made off-screen with the view's camera, behind what is drawn over it.</summary>
    private static void PutSceneBehind(EditorSession s, TerrainViewport viewport, TempFolder t, string name = "scene.png")
    {
        int w = (int)viewport.Bounds.Width, h = (int)viewport.Bounds.Height;
        using (var gpu = Rendering.GpuDevice.Create())
        using (var scene = new Rendering.TerrainScene(gpu, s.Terrain!.World, s.Terrain!.Satellite, new Formats.Models.ModelAssetReader(s.Terrain!.Drive!)))
        using (var renderer = new Rendering.SceneRenderer(gpu))
        using (var target = Rendering.RenderTarget.Create(gpu, w, h))
        {
            for (int i = 0; i < 3; i++)
            {
                renderer.Render(target, viewport.Camera, scene, new Rendering.ViewSettings());
                if (i < 2) scene.Objects.Models.LoadWanted();
            }
            Formats.Images.PngWriter.WriteBgra(t.File(name), target.ReadPixels(gpu), w, h);
        }
        ((Grid)viewport.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(t.File(name)));
    }
}
