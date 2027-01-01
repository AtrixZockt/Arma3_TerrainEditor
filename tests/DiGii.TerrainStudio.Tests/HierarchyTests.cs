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
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Formats.Project;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>The hierarchy: sections that keep their place, folders, kinds in a layer, and where new objects go.</summary>
public class HierarchyTests
{
    private static string[] Folders(params ObjectLayer[] layers) => LayerFolders.Of(layers);

    [Fact]
    public void Folders_come_from_the_first_word_until_somebody_chooses()
    {
        Assert.Equal(["City", "City", "", ""], Folders(new("City_chora"), new("city_kalamia"), new("Rocks"), new("Port_skala")));
        Assert.Equal(["Port", "Port"], Folders(new("Port_skala"), new("Cranes") { Folder = "Port" }));
        Assert.Equal(["", ""], Folders(new("City_chora"), new("City_kalamia") { Folder = "" }));
        Assert.Equal("chora", LayerFolders.NameIn("City", "city_chora"));
        Assert.Equal("Cranes", LayerFolders.NameIn("Port", "Cranes"));
        Assert.Equal("City_", LayerFolders.NameIn("City", "City_"));
    }

    [Fact]
    public void Long_sections_share_what_the_short_ones_leave()
    {
        Assert.Equal([25, 60, 100], SectionStack.Share([25, 60, 100], 400));
        Assert.Equal([25, 60, 157.5, 157.5], SectionStack.Share([25, 60, 900, 500], 400));
        Assert.Equal([25, 500], SectionStack.Share([25, 500], double.PositiveInfinity));
        Assert.All(SectionStack.Share([25, 25, 25], 30), h => Assert.InRange(h, 0, 25));
    }

    /// <summary>A yard with layers named as in a Terrain Builder project; all kinds of things in "things".</summary>
    private static (SnappingTests.Yard Yard, EditorSession Session, FakeDialogs Dialogs) Open(TempFolder t)
    {
        var y = new SnappingTests.Yard(t);
        foreach (var name in new[] { "City_chora", "City_kalamia", "City_skala", "Rocks" }) y.World.Layers.Add(new ObjectLayer(name));
        int things = y.World.Layers.FindIndex(l => l.Name == "things");
        Assert.Equal(1, things);
        y.Add(SnappingTests.Tree, 600, 600);
        y.Add(SnappingTests.Tree, 620, 600);
        y.Add(SnappingTests.House, 640, 620);
        y.Add(@"a3\structures_f\walls\stone_8m_f.p3d", 660, 600);
        var s = y.Open();
        var dialogs = new FakeDialogs();
        for (int i = 0; i < 3; i++) dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        s.Dialogs = dialogs;
        return (y, s, dialogs);
    }

    private static HierarchyRow Row(HierarchyViewModel h, string name) => h.Rows.Single(r => r.Name == name);
    private static string[] Below(HierarchyViewModel h) => [.. h.Sections.Single(s => s.Head.Key == "layers").Rows.Select(r => r.Name)];

    [Fact]
    public Task Layers_stand_in_folders_and_move_between_them() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (y, s, dialogs) = Open(t);
        var h = new HierarchyViewModel(s);
        Assert.Equal(["City", "default", "Rocks", "things"], Below(h));
        Assert.Equal(["City"], h.Folders);
        h.ToggleOpenCommand.Execute(Row(h, "City"));
        Assert.Equal(["City", "chora", "kalamia", "skala", "default", "Rocks", "things"], Below(h));

        // One out: the others stay together, also when only one is left.
        h.PutInFolder(Row(h, "chora").Node!, "");
        HeadlessUi.Pump(5);
        h.PutInFolder(Row(h, "kalamia").Node!, h.FolderAt(Row(h, "Rocks")));
        HeadlessUi.Pump(5);
        Assert.Equal(["City", "skala", "City_chora", "City_kalamia", "default", "Rocks", "things"], Below(h));
        h.PutInFolder(Row(h, "Rocks").Node!, h.FolderAt(Row(h, "skala")));
        HeadlessUi.Pump(5);
        Assert.Equal(["City", "Rocks", "skala", "City_chora", "City_kalamia", "default", "things"], Below(h));

        // Saved with the terrain.
        var file = t.File("yard.dtsproj");
        ProjectFile.Save(file, y.World, null);
        Assert.Equal(LayerFolders.Of(y.World.Layers), LayerFolders.Of(ProjectFile.Load(file).World.Layers));

        s.Undo();
        s.Undo();
        s.Undo();
        HeadlessUi.Pump(5);
        Assert.All(y.World.Layers, l => Assert.Null(l.Folder));
        Assert.Equal(["City", "chora", "kalamia", "skala", "default", "Rocks", "things"], Below(h));

        dialogs.TextAnswers.Enqueue("Towns");
        await h.RenameFolderCommand.ExecuteAsync(Row(h, "City"));
        HeadlessUi.Pump(5);
        Assert.Equal(["Towns", "City_chora", "City_kalamia", "City_skala"], Below(h).SkipWhile(n => n != "Towns").Take(4));
        h.RemoveFolderCommand.Execute(Row(h, "Towns"));
        HeadlessUi.Pump(5);
        Assert.Empty(h.Folders);
        Assert.Equal(6, y.World.Layers.Count);
    });

    [Fact]
    public Task A_layer_is_dragged_with_the_mouse() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (y, s, dialogs) = Open(t);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        HeadlessUi.Pump(20);
        var view = window.GetVisualDescendants().OfType<HierarchyView>().Single();
        var h = (HierarchyViewModel)view.DataContext!;
        Point At(string name) => view.GetVisualDescendants().OfType<Control>().First(i => i.IsEffectivelyVisible && i.DataContext is HierarchyRow r && r.Name == name && i is ListBoxItem or Border { Name: null } && i.Bounds.Width > 100).TranslatePoint(new Point(90, 10), window)!.Value;
        void Drag(string from, string to)
        {
            var (a, b) = (At(from), At(to));
            window.MouseMove(a);
            window.MouseDown(a, MouseButton.Left);
            window.MouseMove(a + new Point(0, 8), RawInputModifiers.LeftMouseButton);
            HeadlessUi.Pump(3);
            window.MouseMove(b, RawInputModifiers.LeftMouseButton);
            HeadlessUi.Pump(3);
            window.MouseUp(b, MouseButton.Left);
            HeadlessUi.Pump(10);
        }

        // Onto a layer in no folder: both go into a new one. Without a name nothing happens.
        Drag("Rocks", "things");
        Assert.Equal(["City"], h.Folders);
        dialogs.TextAnswers.Enqueue("Nature");
        Drag("Rocks", "things");
        Assert.Equal(["City", "Nature"], h.Folders);
        Assert.Equal(["City", "default", "Nature", "Rocks", "things"], Below(h));

        // Onto a folder, and out again onto the heading.
        Drag("default", "Nature");
        Assert.Equal(["City", "Nature", "default", "Rocks", "things"], Below(h));
        Drag("Rocks", "Layers");
        Assert.Equal(["City", "Nature", "default", "things", "Rocks"], Below(h));
        s.Undo();
        s.Undo();
        s.Undo();
        HeadlessUi.Pump(10);
        Assert.Equal(["City"], h.Folders);
        window.Close();
    });

    [Fact]
    public Task Folders_may_be_empty_and_stay_until_they_are_removed() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var (y, s, dialogs) = Open(t);
        var h = new HierarchyViewModel(s);
        async Task New(string name)
        {
            dialogs.TextAnswers.Enqueue(name);
            await h.NewFolderCommand.ExecuteAsync(null);
            HeadlessUi.Pump(5);
        }
        await New("Nature");
        await New("nature"); // there already
        Assert.Equal(["City", "default", "Nature", "Rocks", "things"], Below(h));

        // A layer made in it, one put into it, both out again: it stays, and so it does in the project.
        dialogs.TextAnswers.Enqueue("Palms");
        await h.NewLayerCommand.ExecuteAsync(Row(h, "Nature"));
        HeadlessUi.Pump(5);
        h.PutInFolder(Row(h, "Rocks").Node!, "Nature");
        HeadlessUi.Pump(5);
        Assert.Equal(["City", "default", "Nature", "Palms", "Rocks", "things"], Below(h));
        Assert.True(Row(h, "Nature") is { HasCaret: true, HasSwitches: true });
        h.PutInFolder(Row(h, "Rocks").Node!, "");
        h.PutInFolder(Row(h, "Palms").Node!, "");
        HeadlessUi.Pump(5);
        Assert.True(Row(h, "Nature") is { HasCaret: false, HasSwitches: false });
        var file = t.File("yard.dtsproj");
        ProjectFile.Save(file, y.World.Snapshot(), null);
        Assert.Contains("Nature", ProjectFile.Load(file).World.Folders);

        dialogs.TextAnswers.Enqueue("Plants");
        await h.RenameFolderCommand.ExecuteAsync(Row(h, "Nature"));
        HeadlessUi.Pump(5);
        Assert.Equal(["City", "Plants"], h.Folders);
        h.RemoveFolderCommand.Execute(Row(h, "Plants"));
        HeadlessUi.Pump(5);
        Assert.Equal(["City"], h.Folders);
        s.Undo();
        s.Undo();
        HeadlessUi.Pump(5);
        Assert.Equal(["City", "Nature"], h.Folders);
    });

    [Fact]
    public Task A_layer_lists_its_kinds_and_splits_by_them() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (y, s, _) = Open(t);
        var world = y.World;
        world.Objects.Add(world.Objects[0] with { Id = 90, Deleted = true });
        var h = new HierarchyViewModel(s);
        h.ToggleOpenCommand.Execute(Row(h, "things"));
        var kinds = h.Rows.Where(r => r.Kind == HierarchyKind.Category).ToList();
        Assert.True(kinds.Count >= 2, string.Join(", ", kinds.Select(k => k.Name)));
        Assert.Equal(4, kinds.Sum(k => int.Parse(k.CountText)));
        h.SelectRowCommand.Execute(kinds[0]);
        Assert.Equal(int.Parse(kinds[0].CountText), s.Selection.Count);

        // A click marks a layer and leaves the pencil where it is; the menu moves it.
        h.SelectedRow = Row(h, "Rocks");
        Assert.Equal(0, s.ActiveLayer);
        h.MakeTargetCommand.Execute(Row(h, "things").Node);
        Assert.True(Row(h, "things").IsTarget);
        Assert.Single(h.Rows, r => r.IsTarget);

        int layers = world.Layers.Count;
        var before = world.Objects.Select(o => o.Layer).ToArray();
        h.SplitCommand.Execute(Row(h, "things").Node);
        HeadlessUi.Pump(5);
        Assert.Equal(layers - 1 + kinds.Count, world.Layers.Count);
        Assert.DoesNotContain(world.Layers, l => l.Name == "things");
        Assert.All(world.Objects.Where(o => !o.Deleted), o => Assert.StartsWith("things_", world.Layers[o.Layer].Name));
        Assert.StartsWith("things_", world.Layers[s.ActiveLayer].Name);
        Assert.Contains("things", h.Folders);
        var after = world.Objects.Select(o => o.Layer).ToArray();
        s.Undo();
        Assert.Equal(before, world.Objects.Select(o => o.Layer));
        Assert.Equal(layers, world.Layers.Count);
        s.Redo();
        Assert.Equal(after, world.Objects.Select(o => o.Layer));
    });

    [Fact]
    public Task What_a_zone_set_stays_when_its_layer_is_split() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (y, s, _) = Open(t);
        y.World.Objects[0] = y.World.Objects[0] with { Zone = 7 };
        s.SplitLayer(1);
        Assert.Equal("things", y.World.Layers[y.World.Objects[0].Layer].Name);
        Assert.NotEqual("things", y.World.Layers[y.World.Objects[1].Layer].Name);
        s.Undo();
        Assert.All(y.World.Objects, o => Assert.Equal(1, o.Layer));
    });

    [Fact]
    public Task A_layer_is_merged_into_another_with_its_zones() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (y, s, _) = Open(t);
        var world = y.World;
        world.Objects.Add(world.Objects[0] with { Id = 90, Deleted = true });
        world.Objects[0] = world.Objects[0] with { Zone = 7 };
        var zone = new Zones.Zone { Id = 7, Name = "wood", Points = [new(10, 10), new(60, 10), new(60, 60)] };
        zone.Recipe.Layers.Add(new Zones.ZoneLayer { Name = "Trees", Into = "things" });
        world.Zones.Add(zone);
        int things = world.Layers.FindIndex(l => l.Name == "things"), chora = world.Layers.FindIndex(l => l.Name == "City_chora");
        var (into, count, before) = (world.Layers[chora], world.Layers.Count, world.Objects.Select(o => o.Layer).ToArray());
        s.ActiveLayer = things;
        world.Layers[chora].Locked = true;
        s.MergeLayer(things, chora);
        Assert.Equal(count, world.Layers.Count);
        world.Layers[chora].Locked = false;

        s.MergeLayer(things, chora);
        Assert.Equal(count - 1, world.Layers.Count);
        Assert.DoesNotContain(world.Layers, l => l.Name == "things");
        Assert.All(world.Objects, o => Assert.Same(into, world.Layers[o.Layer]));
        Assert.Equal(7, world.Objects[0].Zone);
        Assert.Equal(("City_chora", into), (zone.Recipe.Layers[^1].Into, zone.Recipe.Layers[^1].Target));
        Assert.Same(into, world.Layers[s.ActiveLayer]);
        var after = world.Objects.Select(o => o.Layer).ToArray();
        s.Undo();
        Assert.Equal((count, "things"), (world.Layers.Count, zone.Recipe.Layers[^1].Into));
        Assert.Equal(before, world.Objects.Select(o => o.Layer));
        s.Redo();
        Assert.Equal(after, world.Objects.Select(o => o.Layer));
        Assert.Equal(1, world.Objects.Count(o => o.Deleted));
    });

    [Fact]
    public Task Only_one_layer_shows_and_then_all_again() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (y, s, _) = Open(t);
        var h = new HierarchyViewModel(s);
        h.ShowOnlyCommand.Execute(Row(h, "City"));
        HeadlessUi.Pump(5);
        Assert.Equal(["City_chora", "City_kalamia", "City_skala"], y.World.Layers.Where(l => l.Visible).Select(l => l.Name));
        Assert.False(Row(h, "Rocks").IsShown);
        h.ShowAllCommand.Execute(null);
        HeadlessUi.Pump(5);
        Assert.All(y.World.Layers, l => Assert.True(l.Visible));
    });

    [Fact]
    public Task Sections_keep_their_order_and_the_tool_opens_its_own() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var (y, s, dialogs) = Open(t);
        for (int i = 0; i < 60; i++) y.World.Layers.Add(new ObjectLayer($"layer{i:00}"));
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        HeadlessUi.Pump(20);
        var view = window.GetVisualDescendants().OfType<HierarchyView>().Single();
        var h = (HierarchyViewModel)view.DataContext!;
        string[] order = ["rivers", "places", "airfields", "roads", "lines", "prefabs", "zones", "layers"];
        Assert.Equal(order, h.Sections.Select(x => x.Head.Key));
        Assert.All(h.Sections.Take(7), x => Assert.True(x.Head is { IsEmpty: true, HasCaret: false, CountText: "0" }));
        Assert.All(h.Sections, x => Assert.NotNull(x.Head.AddTip));

        // Every heading is in sight, however long the layers are; the picked layer is scrolled to.
        var bars = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("bar") && b.IsEffectivelyVisible).ToList();
        Assert.Equal(8, bars.Count);
        double last = 0;
        foreach (var b in bars)
        {
            double at = b.TranslatePoint(default, view)!.Value.Y;
            Assert.InRange(at, last, view.Bounds.Height - 25);
            last = at + 1;
        }

        s.SetRoadTool(RoadTool.Draw);
        HeadlessUi.Pump(5);
        Assert.Equal(order, h.Sections.Select(x => x.Head.Key));
        s.Tool = EditTool.Select;
        HeadlessUi.Pump(10);

        // A click on a bar folds its section.
        void Click(Control c, Point p)
        {
            var at = c.TranslatePoint(p, window)!.Value;
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            HeadlessUi.Pump(5);
        }
        var layersBar = bars.Single(b => ((HierarchyRow)b.DataContext!).Key == "layers");
        Click(layersBar, new Point(60, 12));
        Assert.False(h.Sections[^1].Head.IsOpen);
        Click(layersBar, new Point(60, 12));
        Assert.True(h.Sections[^1].Head.IsOpen);

        // The + of the bar makes a layer and does not fold.
        dialogs.TextAnswers.Enqueue("Added");
        var plus = layersBar.GetVisualDescendants().OfType<Button>().Single(b => b.IsVisible);
        Click(plus, new Point(plus.Bounds.Width / 2, plus.Bounds.Height / 2));
        string?[] Offered() => [.. view.Menu!.Items.OfType<MenuItem>().Select(i => i.Header as string)];
        void Choose(string what)
        {
            var item = view.Menu!.Items.OfType<MenuItem>().Single(i => i.Header as string == what);
            item.Command!.Execute(item.CommandParameter);
            view.Menu.Hide();
            HeadlessUi.Pump(5);
        }
        Assert.Equal(["New layer…", "New folder…"], Offered());
        Choose("New layer…");
        Assert.Equal("Added", y.World.Layers[^1].Name);
        dialogs.TextAnswers.Enqueue("An empty one");
        Click(plus, new Point(plus.Bounds.Width / 2, plus.Bounds.Height / 2));
        Choose("New folder…");
        Assert.True(Row(h, "An empty one") is { Kind: HierarchyKind.Folder, HasCaret: false, HasSwitches: false });
        Assert.True(h.Sections[^1].Head.IsOpen);

        // A click on a folder opens it, its eye hides all its layers without folding it.
        ListBoxItem Item(string name) => view.GetVisualDescendants().OfType<ListBoxItem>().Single(i => i.IsEffectivelyVisible && i.DataContext is HierarchyRow r && r.Name == name);
        Click(Item("City"), new Point(80, 10));
        Assert.True(Row(h, "City").IsOpen);
        Click(Item("City"), new Point(10, 10));
        Assert.Equal(3, y.World.Layers.Count(l => !l.Visible));
        Assert.True(Row(h, "City").IsOpen);
        Click(Item("chora"), new Point(80, 10));
        Assert.Equal("chora", h.SelectedRow?.Name);
        EditorWindowTests.Shot(window, "hierarchy.png");

        // The menu of a layer.
        var spot = Item("skala").TranslatePoint(new Point(80, 10), window)!.Value;
        window.MouseMove(spot);
        window.MouseDown(spot, MouseButton.Right);
        window.MouseUp(spot, MouseButton.Right);
        HeadlessUi.Pump(5);
        var items = view.Menu!.Items.OfType<MenuItem>().Select(i => i.Header as string ?? (i.Header as TextBlock)?.Text).ToList();
        Assert.Contains("New objects go here", items);
        Assert.Contains("Move to folder", items);
        Assert.Contains("Show only this layer", items);
        EditorWindowTests.Shot(window, "hierarchy-menu.png");
        view.Menu.Hide();
        window.Close();
    });

    /// <summary>The owner's layers, for a person to compare with the approved mockup. Runs only when DTS_TEST_SHOTS names a folder. The files are only read.</summary>
    [Theory]
    [InlineData(@"E:\PDrive\z\arm\addons\Meravos\Meravos.wrp", "hierarchy-wrp.png")]
    [InlineData(@"E:\PDrive\Arma 3 Projects\TerrainBuilder\Meravos\meravos.tv4p", "hierarchy-tv4p.png")]
    public Task Meravos_in_the_hierarchy(string path, string file) => HeadlessUi.Run(async () =>
    {
        var folder = Environment.GetEnvironmentVariable("DTS_TEST_SHOTS");
        if (string.IsNullOrEmpty(folder) || !File.Exists(path)) Assert.Skip("Only to look at.");
        using var t = new TempFolder();
        var s = new EditorSession(HeadlessUi.Settings(t), new ModelThumbnails(Path.Combine(folder!, "thumbs")));
        var dialogs = new FakeDialogs();
        dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
        var window = new MainWindow { Width = 1600, Height = 940, DataContext = new MainWindowViewModel(s, dialogs) };
        window.Show();
        await s.OpenAsync(path);
        await HeadlessUi.Until(() => s.Terrain is not null && !s.IsLoading);
        HeadlessUi.Pump(20);
        var h = (HierarchyViewModel)window.GetVisualDescendants().OfType<HierarchyView>().Single().DataContext!;
        if (h.Rows.FirstOrDefault(r => r.Kind == HierarchyKind.Folder) is { } first) h.ToggleOpenCommand.Execute(first);
        HeadlessUi.Pump(20);
        EditorWindowTests.Shot(window, file);
        window.Close();
    });
}
