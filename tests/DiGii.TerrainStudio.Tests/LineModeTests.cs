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
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The line tool in the editor window: drawing walls and rows, moving points and gates, lines beside roads, recipes, the panels.</summary>
public class LineModeTests
{
    private const string Plank = @"my\walls\plank.p3d"; // 4 m long
    private static readonly LineRecipe Fence = new() { Name = "Plank fence", Pieces = [new(Plank)], Slope = true };
    private static readonly LineRecipe Row = new() { Name = "Row of oaks", Kind = LineKind.Spaced, Pieces = [new(SnappingTests.Tree)], Spacing = 10, FromRoad = 3 };

    private sealed class Desk
    {
        public Desk(TempFolder t, Action<SnappingTests.Yard>? with = null)
        {
            Yard = new SnappingTests.Yard(t);
            with?.Invoke(Yard);
            Session = Yard.Open();
            Session.Settings.LineRecipes = [Fence, Row];
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Model = new MainWindowViewModel(Session, Dialogs);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
            View.Camera.LookAt(new Vector3(640, 5, 640), 0, -1.2f, 300);
            View.Focus();
            Tap(PhysicalKey.Digit7);
        }

        public SnappingTests.Yard Yard { get; }
        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }
        public TerrainViewport View => Window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        public T Find<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().First(v => v.IsEffectivelyVisible);
        public bool Shows<T>() where T : Visual => Window.GetVisualDescendants().OfType<T>().Any(v => v.IsEffectivelyVisible);
        public T Named<T>(string name) where T : Control => Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name && c.IsEffectivelyVisible);
        public LineViewModel Panel => (LineViewModel)Find<LineView>().DataContext!;
        public HierarchyViewModel Hierarchy => (HierarchyViewModel)Find<HierarchyView>().DataContext!;
        public string Rows => string.Join(" | ", Hierarchy.Rows.TakeWhile(r => r.Key != "layers").Where(r => !r.IsEmpty).Select(r => $"{r.Name} {r.CountText}".Trim()));
        public HierarchyRow LineRow => Hierarchy.Rows.First(r => r.Kind == HierarchyKind.Line);
        public ObjectLine Only => Assert.Single(Session.LineList);
        public WorldObject[] Set => [.. Session.Terrain!.World.Objects.Where(o => o.Zone == Only.Id && !o.Deleted)];

        public void Tap(PhysicalKey key, RawInputModifiers with = RawInputModifiers.None)
        {
            Window.KeyPressQwerty(key, with);
            HeadlessUi.Pump(5);
            Window.KeyReleaseQwerty(key, with);
            HeadlessUi.Pump(5);
        }

        public Point On(float x, float z)
        {
            var q = View.Camera.WorldToScreen(new Vector3(x, Session.Terrain!.World.Heights.SurfaceHeight(x, z), z), (float)View.Bounds.Width, (float)View.Bounds.Height)!.Value;
            return View.TranslatePoint(new Point(q.X, q.Y), Window)!.Value;
        }

        public void Click(float x, float z, RawInputModifiers with = RawInputModifiers.None)
        {
            var p = On(x, z);
            Window.MouseMove(p, with);
            Window.MouseDown(p, MouseButton.Left, with);
            Window.MouseUp(p, MouseButton.Left, with);
            HeadlessUi.Pump(8);
        }

        public void Drag(float x, float z, float toX, float toZ, bool release = true, RawInputModifiers with = RawInputModifiers.None)
        {
            var (a, b) = (On(x, z), On(toX, toZ));
            Window.MouseMove(a, with);
            Window.MouseDown(a, MouseButton.Left, with);
            for (int i = 1; i <= 10; i++) Window.MouseMove(a + (b - a) * (i / 10.0), RawInputModifiers.LeftMouseButton | with);
            if (release) Window.MouseUp(b, MouseButton.Left, with);
            HeadlessUi.Pump(8);
        }

        public ObjectLine Draw(params (float X, float Z)[] points)
        {
            Session.LineMode = LineMode.Draw;
            HeadlessUi.Pump(3);
            foreach (var (x, z) in points) Click(x, z);
            Tap(PhysicalKey.Enter);
            return Session.SelectedLine!;
        }

        /// <summary>A straight road along Z = 640, drawn without the mouse.</summary>
        public int Road()
        {
            Session.SwitchRoads();
            int id = Session.AddRoad([new(500, 640), new(640, 640), new(780, 640)])!.Id;
            Session.Tool = EditTool.Line;
            HeadlessUi.Pump(5);
            return id;
        }
    }

    private static void At(Vector2 expected, Vector2 actual, float within = 0.8f) => Assert.True(Vector2.Distance(expected, actual) <= within, $"expected {expected}, got {actual}");

    [Fact]
    public Task A_fence_is_drawn_with_whole_pieces() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        int tree = -1;
        var d = new Desk(t, y => tree = y.Add(SnappingTests.Tree, 620, 600));
        Assert.True(d.Session.IsLine && d.Shows<LineView>());
        Assert.True(d.Panel.HasNone);
        Assert.Contains(d.Model.Hints, h => h.What == "add a point");
        EditorWindowTests.Shot(d.Window, "lines-empty.png");

        d.Session.LineMode = LineMode.Draw;
        Assert.Contains(d.Model.Hints, h => h.What == "next corner");
        d.Click(600, 600);
        d.Click(641.3f, 600); // goes to 40 m, ten pieces
        d.Click(700, 700);
        d.Tap(PhysicalKey.Backspace);
        d.Click(640, 625);
        EditorWindowTests.Shot(d.Window, "lines-drawing.png");
        Assert.Equal(3, d.Session.LineDrawing.Count);
        Assert.Empty(d.Session.LineList);
        d.Tap(PhysicalKey.Enter);

        var line = d.Only;
        Assert.Equal(("Plank fence", LineMode.Edit, line.Id), (line.Name, d.Session.LineMode, d.Session.SelectedLine!.Id));
        Assert.Equal(40, Vector2.Distance(line.Points[0], line.Points[1]), 0.1f);
        Assert.Equal(24, Vector2.Distance(line.Points[1], line.Points[2]), 0.1f);
        Assert.Equal(16, d.Set.Length);
        Assert.True(d.Session.Terrain!.World.Objects[tree].Deleted);
        Assert.Equal("Plank fence: 16 pieces, 1 plant or rock cleared", d.Session.LineText);
        Assert.Equal("64 m, 16 objects", d.Panel.Facts);
        Assert.Contains("Lines 1 | Plank fence 16", d.Rows);
        Assert.Equal(3, d.Find<LineOverlay>().Dots);
        EditorWindowTests.Shot(d.Window, "lines-fence.png");

        d.Session.Undo();
        Assert.Empty(d.Session.LineList);
        Assert.False(d.Session.Terrain.World.Objects[tree].Deleted);
        Assert.True(d.Panel.HasNone);
        d.Session.Redo();
        Assert.Equal(16, d.Set.Length);
    });

    [Fact]
    public Task Shift_draws_any_length_and_the_first_point_closes_it() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.LineMode = LineMode.Draw;
        d.Click(600, 600);
        d.Click(641.5f, 600, RawInputModifiers.Shift);
        At(new(641.5f, 600), d.Session.LineDrawing[1], 0.6f);
        Assert.True(MathF.Abs(d.Session.LineDrawing[1].X - 640) > 0.8f);
        d.Click(641.5f, 640);
        d.Click(600, 640);
        d.Click(600, 600);
        Assert.True(d.Only.IsRing);
        Assert.Equal(4, d.Only.Points.Length);
        Assert.True(d.Panel.Closed);
        d.Named<CheckBox>("ClosedCheck").IsChecked = false;
        d.Session.CommitLine();
        Assert.False(d.Only.IsRing);
        d.Session.Undo();
        Assert.True(d.Only.IsRing);
        // A single point is no line, and Escape drops what is drawn, then the mode, the line and the tool.
        d.Session.LineMode = LineMode.Draw;
        d.Click(700, 600);
        d.Tap(PhysicalKey.Enter);
        Assert.Equal("It takes two points at least", d.Session.LineText);
        d.Tap(PhysicalKey.Escape);
        Assert.Equal((0, LineMode.Draw), (d.Session.LineDrawing.Count, d.Session.LineMode));
        d.Tap(PhysicalKey.Escape);
        Assert.Equal(LineMode.Edit, d.Session.LineMode);
        d.Session.SelectLine(d.Only.Id, 1);
        d.Tap(PhysicalKey.Escape);
        Assert.Equal((-1, true), (d.Session.SelectedLinePoint, d.Session.SelectedLine is not null));
        d.Tap(PhysicalKey.Escape);
        Assert.Null(d.Session.SelectedLine);
        d.Tap(PhysicalKey.Escape);
        Assert.Equal(EditTool.Select, d.Session.Tool);
    });

    [Fact]
    public Task Points_are_dragged_added_and_removed() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Draw((600, 600), (640, 600), (640, 640));
        // Whole pieces: the end goes to a length they fill; with Shift it stays under the mouse.
        d.Drag(640, 640, 640, 657.4f);
        Assert.Equal(56, Vector2.Distance(d.Only.Points[1], d.Only.Points[2]), 0.1f);
        Assert.Equal(24, d.Set.Length);
        d.Drag(640, 656, 640, 662.2f, with: RawInputModifiers.Shift);
        At(new(640, 662.2f), d.Only.Points[2]);
        d.Session.Undo();
        Assert.Equal(56, Vector2.Distance(d.Only.Points[1], d.Only.Points[2]), 0.1f);
        // A click only picks the point.
        d.Click(600, 600);
        Assert.Equal(0, d.Session.SelectedLinePoint);
        Assert.Equal("Point 1 of 3", d.Panel.PointTitle);
        d.Named<NumberField>("PointXField").Text = "590";
        Assert.Equal(590, d.Only.Points[0].X, 0.1f);
        d.Session.Undo();
        // A drag on the line adds a corner; Escape takes a drag back.
        d.Drag(620, 600, 620, 580, with: RawInputModifiers.Shift);
        Assert.Equal(4, d.Only.Points.Length);
        At(new(620, 580), d.Only.Points[1]);
        d.Drag(620, 580, 620, 560, release: false, with: RawInputModifiers.Shift);
        d.Tap(PhysicalKey.Escape);
        d.Window.MouseUp(d.On(620, 560), MouseButton.Left);
        At(new(620, 580), d.Only.Points[1]);
        d.Click(d.Only.Points[1].X, d.Only.Points[1].Y);
        d.Tap(PhysicalKey.Delete);
        Assert.Equal(3, d.Only.Points.Length);
        // A click elsewhere picks none, one on the line picks it again, Delete deletes all of it.
        d.Click(700, 560);
        Assert.Null(d.Session.SelectedLine);
        d.Click(610, 600);
        Assert.NotNull(d.Session.SelectedLine);
        d.Tap(PhysicalKey.Delete);
        Assert.Empty(d.Session.LineList);
        Assert.DoesNotContain(d.Session.Terrain!.World.Objects, o => o.Zone != 0 && !o.Deleted);
        d.Session.Undo();
        Assert.NotEmpty(d.Set);
    });

    [Fact]
    public Task Openings_are_added_and_dragged() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Draw((600, 600), (640, 600));
        Assert.Equal(10, d.Set.Length);
        d.Named<Button>("AddOpening").Command!.Execute(null);
        HeadlessUi.Pump(5);
        var gap = Assert.Single(d.Only.Gaps);
        Assert.Equal(9, d.Set.Length);
        Assert.Equal(1, d.Find<LineOverlay>().Gaps);
        Assert.Equal("Opening", Assert.Single(d.Panel.Gaps).Label);
        float from = gap.At;
        d.Drag(600 + from, 600, 600 + from + 8.6f, 600);
        Assert.Equal(from + 8, d.Only.Gaps[0].At, 0.1f); // whole pieces up to it
        d.Panel.Gaps[0].Width = "12";
        d.Session.CommitLine();
        Assert.Equal(7, d.Set.Length);
        d.Panel.Gaps[0].At = "10";
        d.Session.CommitLine();
        Assert.Equal(10, d.Only.Gaps[0].At, 0.1f);
        d.Click(610, 600);
        Assert.Equal(0, d.Session.SelectedGap);
        d.Tap(PhysicalKey.Delete);
        Assert.Empty(d.Only.Gaps);
        Assert.Equal(10, d.Set.Length);
        // With a gate the opening is as wide as the gate.
        d.Panel.Parts[2].Take(SnappingTests.Table);
        d.Session.AddGap();
        Assert.Equal("Gate", d.Panel.Gaps[0].Label);
        Assert.Equal(1, d.Session.CountLine(d.Only).Gates);
    });

    [Fact]
    public Task A_row_runs_beside_a_road_and_goes_along_with_it() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        int road = d.Road();
        d.Session.UseLineRecipe(Row, "");
        d.Session.LineMode = LineMode.AlongRoad;
        HeadlessUi.Pump(5);
        Assert.Contains(d.Model.Hints, h => h.Key == "Drag along a road" || h.What == "other side");
        d.Drag(700, 560, 720, 560);
        Assert.Equal("Start on a road, or close beside one", d.Session.LineText);
        Assert.Empty(d.Session.LineList);
        d.Drag(580, 645, 680, 645);
        var line = d.Only;
        Assert.Equal((road, -1), (line.Follow!.Road, line.Follow.Side)); // north of a road that runs east: on its left
        float beside = line.Points[0].Y;
        Assert.True(beside > 644);
        Assert.InRange(d.Set.Length, 9, 12);
        EditorWindowTests.Shot(d.Window, "lines-road.png");
        Assert.True(d.Panel.Follows);
        d.Named<ComboBox>("SideBox").SelectedIndex = 1;
        d.Session.CommitLine();
        Assert.True(d.Only.Points[0].Y < 636);
        d.Session.Undo();

        // The road moves, and the row with it, in one step.
        d.Session.SwitchRoads();
        d.Session.SelectRoad(road, 1);
        d.Session.MoveRoadPoint(new(640, 670));
        d.Session.EndRoadLine("Move point");
        d.Session.CommitRoad();
        HeadlessUi.Pump(5);
        Assert.True(d.Only.Points.Max(p => p.Y) > beside + 20);
        Assert.Contains(d.Set, o => o.Position.Z > beside + 20);
        d.Session.Undo();
        Assert.True(d.Set.All(o => o.Position.Z < beside + 2));

        // On its own again, then beside the whole road.
        d.Session.Tool = EditTool.Line;
        d.Session.SelectLine(d.Only.Id);
        HeadlessUi.Pump(10);
        d.Panel.LetGoCommand.Execute(null);
        Assert.Null(d.Only.Follow);
        Assert.True(d.Only.Points.Length >= 2);
        d.Named<ComboBox>("RoadBox").SelectedIndex = 1;
        Assert.Equal(road, d.Only.Follow!.Road);
        // Ctrl: the other side of where the mouse is.
        d.Session.LineMode = LineMode.AlongRoad;
        d.Drag(560, 645, 600, 645, with: RawInputModifiers.Control);
        Assert.Equal(1, d.Session.SelectedLine!.Follow!.Side);
    });

    [Fact]
    public Task Settings_in_the_panel_change_the_line_and_go_back() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Session.UseLineRecipe(Row, "");
        d.Draw((600, 600), (660, 600));
        Assert.Equal(7, d.Set.Length);
        Assert.Equal("7 trees on 60 m", d.Panel.SpacingFact);
        d.Named<NumberField>("RowSpacing").Text = "20";
        d.Session.CommitLine();
        Assert.Equal(4, d.Set.Length);
        Assert.True(d.Panel.SpacingChanged && d.Panel.Saved.IsChanged);
        Assert.Equal("Row of oaks*", d.Panel.Saved.ShownName);
        d.Panel.ResetCommand.Execute("spacing");
        d.Session.CommitLine();
        Assert.Equal(7, d.Set.Length);
        Assert.False(d.Panel.Saved.IsChanged);
        // Not set at once: Enter does it.
        d.Session.ResetLines = false;
        d.Panel.Spacing = "30";
        d.Session.CommitLine();
        Assert.Equal((30f, 7), (d.Only.Recipe.Spacing, d.Set.Length));
        Assert.Equal("Press Enter to set its objects again", d.Session.LineText);
        d.View.Focus();
        d.Tap(PhysicalKey.Enter);
        Assert.Equal(3, d.Set.Length);
        d.Session.ResetLines = true;
        // Rubbish in a field leaves the value.
        d.Panel.Spacing = "many";
        Assert.Equal("30", d.Panel.Spacing);
        // Another layer.
        d.Session.Terrain!.World.Layers.Add(new ObjectLayer("walls"));
        d.Session.SelectLine(d.Only.Id);
        d.Panel.LayerIndex = d.Panel.Layers.IndexOf("walls");
        d.Session.CommitLine();
        Assert.All(d.Set, o => Assert.Equal("walls", d.Session.Terrain.World.Layers[o.Layer].Name));
    });

    [Fact]
    public Task Recipes_are_used_saved_shared_and_deleted() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Model.Factory.ShowPanel("LineRecipes");
        HeadlessUi.Pump(20);
        var list = (LineRecipesViewModel)d.Find<LineRecipesView>().DataContext!;
        Assert.Equal(["Plank fence", "Row of oaks"], list.Items.Select(i => i.Name));
        EditorWindowTests.Shot(d.Window, "lines-recipes.png");
        d.Draw((600, 600), (640, 600));
        list.Selected = list.Items[1];
        HeadlessUi.Pump(5);
        Assert.Equal(("Row of oaks", LineKind.Spaced, 5), (d.Only.Name, d.Only.Recipe.Kind, d.Set.Length));
        d.Session.Undo();
        Assert.Equal(("Plank fence", 10), (d.Only.Name, d.Set.Length));
        // The drop-down above the scene.
        d.Named<ComboBox>("LineRecipe").SelectedItem = "Row of oaks";
        HeadlessUi.Pump(5);
        Assert.Equal(LineKind.Spaced, d.Only.Recipe.Kind);

        d.Panel.Spacing = "8";
        d.Session.SaveLineRecipeAs("Close oaks");
        HeadlessUi.Pump(5);
        Assert.Equal(8, d.Session.FindLineRecipe("Close oaks")!.Spacing);
        Assert.Equal(10, d.Session.FindLineRecipe("Row of oaks")!.Spacing);
        Assert.Equal("Close oaks", d.Panel.Saved.SavedName);

        string file = t.File("oaks.json");
        d.Dialogs.Answers.Enqueue(file);
        await list.ExportCommand.ExecuteAsync(list.Items.Single(i => i.Name == "Close oaks"));
        d.Dialogs.ConfirmAnswers.Enqueue(true);
        await list.DeleteCommand.ExecuteAsync(list.Items.Single(i => i.Name == "Close oaks"));
        Assert.Null(d.Session.FindLineRecipe("Close oaks"));
        string bad = t.File("bad.json");
        File.WriteAllText(bad, "{ \"no\": 1 ");
        d.Dialogs.Answers.Enqueue($"{file}|{bad}|{file}");
        await list.ImportCommand.ExecuteAsync(null);
        HeadlessUi.Pump(5);
        Assert.Equal(["Plank fence", "Row of oaks", "Close oaks", "Close oaks 2"], list.Items.Select(i => i.Name));
        Assert.True(d.Session.FindLineRecipe("Close oaks 2")!.SameAs(d.Session.FindLineRecipe("Close oaks")!));

        foreach (var kind in Enum.GetValues<LineKind>())
        {
            list.NewCommand.Execute(kind);
            Assert.Equal((kind, ""), (d.Session.LineRecipeInUse.Kind, d.Session.LineRecipeInUse.Name));
            HeadlessUi.Pump(5);
            EditorWindowTests.Shot(d.Window, $"lines-new-{kind}.png");
        }
    });

    [Fact]
    public Task The_hierarchy_lists_lines_and_works_on_them() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Draw((600, 600), (640, 600));
        d.Session.UseLineRecipe(d.Session.LineRecipeInUse, "");
        d.Draw((600, 640), (620, 640));
        Assert.Contains("Lines 2 | Plank fence 10 | Plank fence 2 5", d.Rows);
        d.Hierarchy.SelectedRow = d.LineRow;
        Assert.Equal("Plank fence", d.Session.SelectedLine!.Name);
        d.Dialogs.TextAnswers.Enqueue("North side");
        await d.Hierarchy.RenameLineCommand.ExecuteAsync(d.LineRow);
        HeadlessUi.Pump(5);
        Assert.Contains("Lines 2 | North side 10", d.Rows);
        d.Hierarchy.SelectLineObjectsCommand.Execute(d.LineRow);
        Assert.Equal((EditTool.Move, 10), (d.Session.Tool, d.Session.Selection.Count));
        // With another tool on, a click in the list goes back to the lines.
        d.Hierarchy.SelectedRow = d.Hierarchy.Rows.Last(r => r.Kind == HierarchyKind.Line);
        Assert.True(d.Session.IsLine);
        Assert.Equal("Plank fence 2", d.Session.SelectedLine!.Name);
        d.Hierarchy.ReleaseLineCommand.Execute(d.LineRow);
        HeadlessUi.Pump(5);
        Assert.Equal("Plank fence 2", d.Only.Name);
        Assert.Equal(10, d.Session.Terrain!.World.Objects.Count(o => !o.Deleted && o.Zone == 0));
        d.Hierarchy.DeleteLineCommand.Execute(d.LineRow);
        HeadlessUi.Pump(5);
        Assert.Empty(d.Session.LineList);
        d.Hierarchy.DrawLineCommand.Execute(null);
        Assert.Equal(LineMode.Draw, d.Session.LineMode);
    });

    [Fact]
    public Task Lines_are_kept_in_the_project_and_can_be_drawn_on_the_map() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Tap(PhysicalKey.M);
        HeadlessUi.Pump(20);
        d.View.Focus();
        Assert.True(d.View.IsMap && d.Session.IsLine);
        d.Session.LineMode = LineMode.Draw;
        d.Click(500, 500);
        d.Click(700, 500);
        d.Tap(PhysicalKey.Enter);
        Assert.InRange(d.Only.Length, 190, 210);
        Assert.Equal(0, d.Only.Length % 4, 0.1f);
        Assert.Equal(2, d.Find<LineOverlay>().Dots);
        EditorWindowTests.Shot(d.Window, "lines-map.png");
        d.Named<NumberField>("NameField").Text = "Long fence";
        var line = d.Only;
        string file = t.File("yard.dtsproj");
        ProjectFile.Save(file, d.Session.Terrain!.World, null);
        var again = Assert.Single(ProjectFile.Load(file).World.Lines);
        Assert.Equal("Long fence", again.Name);
        Assert.Equal(line.Points, again.Points);
        await Task.CompletedTask;
    });

    /// <summary>Lines on the owner's terrain, for a person to compare with the approved mockup. Runs only when DTS_TEST_SHOTS names a folder. The terrain's files are only read.</summary>
    [Fact]
    public Task Meravos_with_new_lines() => HeadlessUi.Run(async () =>
    {
        const string wrp = @"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp";
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(wrp)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var main = new MainWindowViewModel(s, dialogs);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = main };
        window.Show();
        await s.OpenAsync(wrp);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        s.Tool = EditTool.Line;
        main.Factory.ShowPanel("LineRecipes");
        HeadlessUi.Pump(30);
        var viewport = window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        var world = s.Terrain!.World;
        using var gpu = Rendering.GpuDevice.Create();
        var log = new List<string>();
        void Look(float x, float z, float yaw, float pitch, float far) =>
            viewport.Camera.LookAt(new Vector3(x, world.Heights.SurfaceHeight(x, z), z), yaw * MathF.PI / 180, -pitch * MathF.PI / 180, far);
        void Shoot(string name)
        {
            foreach (var o in window.GetVisualDescendants().OfType<LineOverlay>()) o.InvalidateVisual(); // the camera was set past the viewport
            HeadlessUi.Pump(10);
            int w = (int)viewport.Bounds.Width, h = (int)viewport.Bounds.Height;
            using var scene = new Rendering.TerrainScene(gpu, world, s.Terrain.Satellite, new Formats.Models.ModelAssetReader(s.Terrain.Drive!));
            using var renderer = new Rendering.SceneRenderer(gpu);
            using var target = Rendering.RenderTarget.Create(gpu, w, h);
            for (int i = 0; i < 3; i++)
            {
                renderer.Render(target, viewport.Camera, scene, s.View);
                if (i < 2) scene.Objects.Models.LoadWanted();
            }
            var picture = t.File(name);
            Formats.Images.PngWriter.WriteBgra(picture, target.ReadPixels(gpu), w, h);
            ((Grid)viewport.Parent!).Background = new Avalonia.Media.ImageBrush(new Avalonia.Media.Imaging.Bitmap(picture));
            EditorWindowTests.Shot(window, name);
        }
        ObjectLine Draw(string recipe, bool free, bool closed, params (float X, float Z)[] points)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            s.SelectLine(0);
            s.UseLineRecipe(LineRecipe.Ready.Single(r => r.Name == recipe), "");
            s.LineMode = LineMode.Draw;
            foreach (var (x, z) in points) s.AddLinePoint(new(x, z), free);
            Assert.True(s.FinishLine(closed));
            log.Add($"{clock.ElapsedMilliseconds} ms: {s.LineText}");
            return s.SelectedLine!;
        }

        (float, float)[] field = [(7302, 4308), (7262, 4352), (7190, 4330), (7180, 4262), (7285, 4215)];
        var free = Draw("Stone wall", true, true, field);
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        Look(7240, 4285, 350, 28, 190);
        Shoot("meravos-lines-free.png");
        var corner = free.Points[1];
        Look(corner.X, corner.Y, 200, 25, 16);
        Shoot("meravos-corner-free.png");
        s.Undo();
        var wall = Draw("Stone wall", false, true, field);
        s.AddGap();
        Look(7240, 4285, 350, 28, 190);
        Shoot("meravos-lines.png");
        foreach (int k in new[] { 1, 3, 0 })
        {
            Look(wall.Points[k].X, wall.Points[k].Y, 200, 25, 16);
            Shoot($"meravos-corner-{k}.png");
        }
        s.UseLineRecipe(LineRecipe.Ready[1], "Use recipe");
        Look(7240, 4285, 350, 28, 190);
        Shoot("meravos-lines-town.png");
        s.Undo();
        var road = s.RoadNear(new(7318, 4210), 200)!.Value;
        s.SelectLine(0);
        s.UseLineRecipe(LineRecipe.Ready.Single(r => r.Wires == "Telephone"), "");
        s.LineMode = LineMode.AlongRoad;
        Assert.True(s.BeginAlong(road.At, 25));
        float at = Roads.RoadLines.Along(road.Road.Line, road.At);
        s.MoveAlong(ObjectLine.On(road.Road.Line, MathF.Min(at + 420, road.Road.Length)), false);
        var clockAlong = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(s.EndAlong());
        log.Add($"{clockAlong.ElapsedMilliseconds} ms: {s.LineText}");
        Look(road.At.X, road.At.Y, 350, 22, 220);
        Shoot("meravos-lines-poles.png");
        var first = s.SelectedLine!.Points[0];
        Look(first.X, first.Y, 20, 12, 45);
        s.SelectLine(0);
        Shoot("meravos-lines-wires.png");
        Look(wall.Points[4].X - 12, wall.Points[4].Y + 5, 20, 20, 40);
        Shoot("meravos-lines-near.png");
        await File.WriteAllLinesAsync(Path.Combine(folder!, "meravos-lines.txt"), log, TestContext.Current.CancellationToken);
        window.Close();
    });
}
