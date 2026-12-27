using Avalonia.Controls;
using Avalonia.VisualTree;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Docking;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.App.Views;
using Dock.Model.Controls;
using Dock.Model.Core;
using Xunit;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Where the panels are: those that come with their tool, saved layouts, and what a next start finds.</summary>
public class LayoutTests
{
    private sealed class Desk
    {
        public Desk(TempFolder t, AppSettings? settings = null)
        {
            var yard = new SnappingTests.Yard(t);
            if (settings is not null)
            {
                Session = new EditorSession(settings);
                Model = new MainWindowViewModel(Session, Dialogs);
                Session.Terrain = new(yard.World, null, yard.Drive, []);
            }
            else
            {
                Session = yard.Open();
                Model = new MainWindowViewModel(Session, Dialogs);
            }
            for (int i = 0; i < 3; i++) Dialogs.SaveAnswers.Enqueue(SaveChoice.Discard);
            Window = new MainWindow { Width = 1600, Height = 940, DataContext = Model };
            Window.Show();
            HeadlessUi.Pump(20);
        }

        public EditorSession Session { get; }
        public FakeDialogs Dialogs { get; } = new();
        public MainWindowViewModel Model { get; }
        public MainWindow Window { get; }

        public IDockable Panel(string id) => All(Model.Layout).First(d => d.Id == id);
        public string Tabs(string dock) => string.Join(" ", ((IDock)All(Model.Layout).First(d => d.Id == dock)).VisibleDockables!.Select(d => d.Id));
        public string TabsWith(string panel) => string.Join(" ", ((IDock)Panel(panel).Owner!).VisibleDockables!.Select(d => d.Id));
        public bool Has(string id) => All(Model.Layout).Any(d => d.Id == id);
        public void Use(EditTool tool) { Session.Tool = tool; HeadlessUi.Pump(5); }

        private static IEnumerable<IDockable> All(IDockable at)
        {
            yield return at;
            if (at is IRootDock { Windows: { } windows }) foreach (var w in windows) if (w.Layout is { } l) foreach (var d in All(l)) yield return d;
            if (at is IDock { VisibleDockables: { } inside }) foreach (var d in inside.SelectMany(All)) yield return d;
        }
    }

    [Fact]
    public Task Panels_come_with_their_tool_and_go_again() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        Assert.Equal("Inspector BuildSetup", d.Tabs("Right"));
        Assert.Equal("Assets Checks Build Console", d.Tabs("Bottom"));
        EditorWindowTests.Shot(d.Window, "layout-default.png");
        d.Use(EditTool.Line);
        Assert.Equal("Inspector Line BuildSetup", d.Tabs("Right"));
        Assert.Equal("Assets LineRecipes Checks Build Console", d.Tabs("Bottom"));
        Assert.Equal("LineRecipes", ((IDock)d.Panel("Bottom")).ActiveDockable!.Id);
        d.Session.SwitchRoads();
        HeadlessUi.Pump(5);
        Assert.Equal("Inspector Road BuildSetup", d.Tabs("Right"));
        Assert.Equal("Assets RoadProfile RoadTypes Checks Build Console", d.Tabs("Bottom"));
        d.Use(EditTool.Select);
        Assert.Equal("Inspector BuildSetup", d.Tabs("Right"));
        Assert.Equal(("Inspector", "Assets"), (((IDock)d.Panel("Right")).ActiveDockable!.Id, ((IDock)d.Panel("Bottom")).ActiveDockable!.Id));

        // Asked for by the Window menu it shows without its tool.
        d.Model.ShowPanelCommand.Execute("Zone");
        HeadlessUi.Pump(5);
        Assert.Equal("Inspector Zone BuildSetup", d.Tabs("Right"));

        // One in a place of its own stays there.
        d.Model.Factory.SplitToDock((IDock)d.Panel("Left"), Own(d, "Zone"), DockOperation.Bottom);
        HeadlessUi.Pump(10);
        d.Use(EditTool.Brush);
        d.Use(EditTool.Select);
        Assert.Equal("Zone", d.TabsWith("Zone"));
        Assert.Equal("Inspector BuildSetup", d.Tabs("Right"));
        d.Window.Close();
    });

    /// <summary>Takes a panel out of its tabs into a dock of its own, as dragging it to an edge does.</summary>
    private static IDock Own(Desk d, string id)
    {
        var panel = d.Panel(id);
        d.Model.Factory.RemoveDockable(panel, true);
        return new Dock.Model.Mvvm.Controls.ToolDock { Id = "Own", Proportion = 0.4, VisibleDockables = d.Model.Factory.CreateList(panel), ActiveDockable = panel };
    }

    [Fact]
    public Task Layouts_are_saved_switched_and_deleted() => HeadlessUi.Run(async () =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        Assert.Equal("Default layout", d.Model.LayoutText);
        d.Model.Factory.SplitToDock((IDock)d.Panel("Left"), Own(d, "Console"), DockOperation.Bottom);
        ((IDock)d.Panel("Left")).Proportion = 0.6;
        HeadlessUi.Pump(10);
        d.Dialogs.TextAnswers.Enqueue("Painting_wide");
        await d.Model.SaveLayoutAsCommand.ExecuteAsync(null);
        Assert.Equal(("Painting_wide", "Painting_wide"), (d.Model.LayoutText, Assert.Single(d.Model.LayoutNames)));
        Assert.Equal("Console", d.TabsWith("Console"));

        Items(d);
        d.Model.SwitchLayoutCommand.Execute("");
        HeadlessUi.Pump(20);
        Assert.Equal("Assets Checks Build Console", d.Tabs("Bottom"));
        Assert.Equal("Default layout", d.Model.LayoutText);

        // With a tool in use its panels are where the other layout has them.
        d.Use(EditTool.Line);
        d.Model.SwitchLayoutCommand.Execute("Painting_wide");
        HeadlessUi.Pump(20);
        Assert.Equal("Console", d.TabsWith("Console"));
        Assert.Equal("Assets LineRecipes Checks Build", d.Tabs("Bottom"));
        Assert.Equal("Inspector Line BuildSetup", d.Tabs("Right"));
        Assert.Contains(d.Window.GetVisualDescendants().OfType<LineView>(), v => v.IsEffectivelyVisible);
        var view = d.Window.GetVisualDescendants().OfType<TerrainViewport>().Single(v => v.IsEffectivelyVisible);
        Assert.True(view.Bounds.Width > 400);
        EditorWindowTests.Shot(d.Window, "layout-own.png");
        Assert.Contains("Save the changes to “Painting_wide”", Items(d));

        d.Dialogs.ConfirmAnswers.Enqueue(true);
        await d.Model.DeleteLayoutCommand.ExecuteAsync(null);
        Assert.Empty(AppSettings.Load(d.Session.Settings.FilePath).Layouts);
        Assert.Equal("Console", d.TabsWith("Console")); // the panels stay
        d.Window.Close();
    });

    [Fact]
    public Task The_terrain_menu_is_short_and_everything_in_it_works() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var menu = d.Window.GetVisualDescendants().OfType<MenuItem>().Single(m => m.Header as string == Tr("_Terrain"));
        menu.Open();
        HeadlessUi.Pump(5);
        var groups = menu.Items.OfType<MenuItem>().Where(m => m.ItemCount > 0).ToList();
        Assert.Equal(["Heights", "Surfaces", "Satellite picture", "Roads"], groups.Select(g => g.Header as string));
        Assert.InRange(menu.Items.OfType<MenuItem>().Count(), 7, 11);
        foreach (var g in groups)
        {
            g.IsSubMenuOpen = true;
            HeadlessUi.Pump(5);
            EditorWindowTests.Shot(d.Window, $"menu-{(g.Header as string)!.Split(' ')[0].ToLowerInvariant()}.png");
            foreach (var item in g.Items.OfType<MenuItem>().SelectMany(i => i.ItemCount > 0 ? i.Items.OfType<MenuItem>() : [i]))
                if (item.Parent == g) Assert.True(item.Command?.CanExecute(item.CommandParameter), item.Header as string);
            g.IsSubMenuOpen = false;
        }
        menu.Close();
        d.Window.Close();
    });

    [Fact]
    public Task The_file_menu_has_all_that_comes_in_and_goes_out() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        var menu = d.Window.GetVisualDescendants().OfType<MenuItem>().Single(m => m.Header as string == Tr("_File"));
        menu.Open();
        HeadlessUi.Pump(5);
        var groups = menu.Items.OfType<MenuItem>().Where(m => m.ItemCount > 0).ToList();
        Assert.Equal(["_Import", "_Export"], groups.Select(g => g.Header as string));
        foreach (var g in groups)
        {
            g.IsSubMenuOpen = true;
            HeadlessUi.Pump(5);
            EditorWindowTests.Shot(d.Window, $"menu-file{(g.Header as string)!.ToLowerInvariant()}.png");
            foreach (var item in g.Items.OfType<MenuItem>().Where(i => i.ItemCount == 0)) Assert.True(item.Command?.CanExecute(item.CommandParameter), item.Header as string);
            g.IsSubMenuOpen = false;
        }
        menu.Close();
        d.Window.Close();
    });

    private static List<string?> Items(Desk d)
    {
        var button = d.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "LayoutButton");
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        HeadlessUi.Pump(5);
        EditorWindowTests.Shot(d.Window, "layout-menu.png");
        var items = d.Window.LayoutMenu!.Items.OfType<MenuItem>().Select(i => ((TextBlock)i.Header!).Text).ToList();
        d.Window.LayoutMenu.Hide();
        HeadlessUi.Pump(5);
        return items;
    }

    [Fact]
    public Task The_next_start_finds_the_panels_where_they_were() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var d = new Desk(t);
        d.Model.Factory.FloatDockable(d.Panel("Checks"));
        HeadlessUi.Pump(20);
        Assert.Single(d.Model.Layout.Windows!);
        ((IDock)d.Panel("Left")).Proportion = 0.31;
        d.Use(EditTool.Zone);
        HeadlessUi.Pump(10);
        double left = ((IDock)d.Panel("Left")).Proportion; // the shares of a row are evened out to 1
        Assert.InRange(left, 0.25, 0.31);
        d.Window.Close();
        HeadlessUi.Pump(10);

        using var t2 = new TempFolder();
        var again = new Desk(t2, AppSettings.Load(d.Session.Settings.FilePath));
        Assert.False(again.Session.IsZone);
        Assert.Equal("Inspector BuildSetup", again.Tabs("Right"));
        Assert.Equal("Assets Build Console", again.Tabs("Bottom"));
        Assert.Equal(left, ((IDock)again.Panel("Left")).Proportion, 0.01);
        Assert.Equal("Checks", again.TabsWith("Checks"));
        Assert.Single(again.Model.Layout.Windows!);
        again.Use(EditTool.Zone);
        Assert.Equal("Inspector Zone BuildSetup", again.Tabs("Right"));

        again.Model.ResetLayoutCommand.Execute(null);
        HeadlessUi.Pump(20);
        Assert.Empty(again.Model.Layout.Windows ?? []);
        Assert.Equal("Assets Checks Build Console", again.Tabs("Bottom"));
        again.Window.Close();
    });

    [Fact]
    public Task A_layout_that_lacks_panels_or_is_broken_still_shows_them_all() => HeadlessUi.Run(() =>
    {
        using var t = new TempFolder();
        var settings = HeadlessUi.Settings(t);
        settings.Layout = new() { Main = new() { Kind = LayoutKind.Row, Parts = [new() { Kind = LayoutKind.Panels, Tabs = ["Inspector", "NoSuchPanel", "Inspector"] }, new() { Kind = LayoutKind.Views, Id = "Documents", Tabs = ["Map"] }] } };
        var d = new Desk(t, settings);
        Assert.Equal("Hierarchy Inspector BuildSetup Assets Checks Build Console", d.TabsWith("Inspector"));
        Assert.Equal("Map Scene", d.TabsWith("Map"));
        d.Window.Close();

        using var t2 = new TempFolder();
        settings = HeadlessUi.Settings(t2);
        settings.Layout = new() { Main = new() { Kind = LayoutKind.Column } };
        d = new Desk(t2, settings);
        Assert.Equal("Inspector BuildSetup", d.Tabs("Right"));
        d.Window.Close();
    });
}
