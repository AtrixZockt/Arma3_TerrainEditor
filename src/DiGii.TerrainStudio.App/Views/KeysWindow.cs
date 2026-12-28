using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.Services;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Help › Keys and mouse: everything the scene understands, in three columns.</summary>
public sealed class KeysWindow : Window
{
    private static (string Title, (string Keys, string What)[] Rows)[] First(KeyMap k) =>
    [
        (Tr("Tools"), [(k.ToolText(0), Tr("select")), (k.ToolText(1), Tr("move")), (k.ToolText(2), Tr("rotate")), (k.ToolText(3), Tr("scale")), (k.ToolText(4), Tr("brush")), (k.ToolText(5), Tr("zones")), (k.ToolText(6), Tr("lines: walls, fences, power lines")), (k.ToolText(7), Tr("place names")), (k.ToolText(8), Tr("measure")), (k.ToolText(9), Tr("airfields")), ($"{k.Text(StudioKey.Terrain)}, {k.Text(StudioKey.Ground)}, {k.Text(StudioKey.Roads)}", Tr("terrain, ground, roads, and back")), ("Esc", Tr("back to select, then nothing selected"))]),
        (Tr("Camera"), [(k.FlyText, Tr("fly; the arrow keys too")), (k.UpDownText, Tr("up and down")), (k.Text(StudioKey.Faster), Tr("faster")), (Tr("Right mouse"), Tr("look around")), (Tr("Middle mouse"), Tr("pan")), (Tr("Wheel"), Tr("towards the cursor or back")), (k.Text(StudioKey.Focus), Tr("go to the selection")), (k.Text(StudioKey.Whole), Tr("whole terrain")), (k.Text(StudioKey.SwitchView), Tr("map, and back to the scene")), (k.Text(StudioKey.FullScreen), Tr("full screen, and back"))]),
        (Tr("Map"), [(Tr("Right mouse"), Tr("shift it")), (Tr("Wheel"), Tr("zoom at the cursor")), (k.FlyText, Tr("shift it too")), (k.UpDownText, Tr("further away and closer")), (Tr("Double-click"), Tr("go there in the scene"))]),
        (Tr("Airfields"), [(Tr("Drag"), Tr("draw a runway, move a point")), ("Shift", Tr("in steps of 10°")), (Tr("Del"), Tr("remove the point, else the airfield"))]),
        (Tr("Files"), [(k.Text(StudioKey.New), Tr("new terrain")), (k.Text(StudioKey.Open), Tr("open")), (k.Text(StudioKey.Save), Tr("save")), (k.Text(StudioKey.SaveAs), Tr("save as"))]),
    ];

    private static (string Title, (string Keys, string What)[] Rows)[] Second(KeyMap k) =>
    [
        (Tr("Objects"), [(Tr("Click"), Tr("select; Ctrl adds or takes out")), (Tr("Drag"), Tr("select; Shift adds, Ctrl takes out")), (k.Text(StudioKey.Find), Tr("find objects")), (Tr("Alt + drag a handle"), Tr("copy")), (Tr("Ctrl + drag"), Tr("in steps, or free of steps and grid")), (Tr("Shift + drag"), Tr("without snapping")), (k.Text(StudioKey.VerticalMode), Tr("vertical mode: terrain or sea level")), (k.Text(StudioKey.SurfaceSnapping), Tr("surface snapping on or off")), (Tr("Ctrl while placing"), Tr("the other vertical mode")), ($"{k.Text(StudioKey.Copy)}, {k.Text(StudioKey.Paste)}", Tr("copy, paste at the cursor")), (k.Text(StudioKey.Duplicate), Tr("duplicate in place")), (k.Text(StudioKey.Replace), Tr("replace with another model")), (Tr("Del"), Tr("delete")), (k.Text(StudioKey.Check), Tr("check the terrain")), ($"{k.Text(StudioKey.Pack)}, {k.Text(StudioKey.Play)}", Tr("pack; pack and play in Arma")), ($"{k.Text(StudioKey.Undo)}, {k.Text(StudioKey.Redo)}", Tr("undo, redo"))]),
        (Tr("Zones"), [(Tr("Click"), Tr("pick a zone, or set a corner")), (Tr("Drag a corner"), Tr("move it")), (Tr("Click an edge"), Tr("add a corner; drag it on")), (Tr("Del"), Tr("remove the corner, else the zone")), ("Enter", Tr("close the outline, or fill")), (Tr("Backspace"), Tr("take the last corner back")), ("Esc", Tr("cancel, then done"))]),
        (Tr("Lines"), [(Tr("Click"), Tr("pick a line, or set a corner")), (Tr("Drag"), Tr("move a point or a gate")), (Tr("Click the line"), Tr("add a point; drag it on")), ("Shift", Tr("any length, not whole pieces")), (Tr("Ctrl"), Tr("along a road: the other side")), (Tr("Del"), Tr("remove the point or gate, else the line")), ("Enter", Tr("finish the line, or set it again"))]),
        (Tr("Brush"), [(Tr("Drag"), Tr("paint")), (Tr("Ctrl + drag"), Tr("erase the brush's models")), (Tr("Shift + drag"), Tr("erase everything in the layer")), (Tr("Ctrl + wheel, [ ]"), Tr("size"))]),
    ];

    private static (string Title, (string Keys, string What)[] Rows)[] Third(KeyMap k) =>
    [
        (Tr("Terrain||mode"), [(Tools(k, 0, 4), Tr("raise, smooth, flatten, ramp")), (Tools(k, 4, 4), Tr("roughen, erode, terraces, restore")), (k.ToolText(8), Tr("fill an area; its corners as with zones")), (Tr("Drag"), Tr("shape the ground")), (Tr("Ctrl + drag"), Tr("lower instead of raise")), (Tr("Ctrl + click"), Tr("with flatten: pick the height")), (Tr("Shift + drag"), Tr("smooth")), (Tr("Ctrl + wheel, [ ]"), Tr("size"))]),
        (Tr("Ground"), [(Tools(k, 0, 3), Tr("paint, blend borders, fill")), (Tools(k, 3, 3), Tr("along roads, whole terrain, restore")), (k.ToolText(6), Tr("fill an area; its corners as with zones")), (Tr("Ctrl + click"), Tr("pick the surface")), (Tr("Shift + drag"), Tr("restore")), ("Enter", Tr("whole terrain: paint it")), (Tr("Ctrl + wheel, [ ]"), Tr("size"))]),
        (Tr("Roads"), [(Tools(k, 0, 2), Tr("edit points, draw a road")), (Tools(k, 2, 2), Tr("find a gentle way, cut in two")), (Tr("Drag a point"), Tr("move it; an end joins a road near it")), (Tr("Click the line"), Tr("add a point; drag it on")), (Tr("Backspace"), Tr("take back the last point")), (Tr("Del"), Tr("remove the point, else the road")), ("Enter", Tr("finish the road, or take the way found"))]),
        (Tr("Place names"), [(Tr("Click"), Tr("pick a name or a summit")), (Tr("Drag"), Tr("move a name")), (Tr("Double-click, Enter"), Tr("type its name")), (Tr("Del"), Tr("remove it"))]),
        (Tr("Measure"), [(Tr("Click"), Tr("set a point; the first one closes it")), (Tr("Drag"), Tr("move a point")), (Tr("Backspace"), Tr("take back the last point")), ("Enter", Tr("end it")), (k.Text(StudioKey.Copy), Tr("copy the numbers")), ("Esc", Tr("clear, then done"))]),
    ];

    private static string Tools(KeyMap k, int first, int count) => string.Join(", ", Enumerable.Range(first, count).Select(k.ToolText));

    public KeysWindow(KeyMap keys)
    {
        Title = Tr("Keys and mouse");
        Width = Texts.Language == "en" ? 1140 : 1290; // German needs more words
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Bind(BackgroundProperty, this.GetResourceObservable("StudioPanelBrush"));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,1,*,1,*") };
        Control[] parts = [Column(First(keys)), Line(), Column(Second(keys)), Line(), Column(Third(keys))];
        for (int i = 0; i < parts.Length; i++) Grid.SetColumn(parts[i], i);
        grid.Children.AddRange(parts);
        Content = grid;
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { Close(); e.Handled = true; } };
    }

    private static Border Line() => new() { Background = new SolidColorBrush(Color.Parse("#232323")) };

    private static StackPanel Column((string Title, (string Keys, string What)[] Rows)[] groups)
    {
        var column = new StackPanel();
        foreach (var (title, rows) in groups)
        {
            var body = new StackPanel();
            foreach (var (keys, what) in rows)
                body.Children.Add(new PropertyRow
                {
                    Label = keys, LabelWidth = 140, Padding = new Thickness(20, 0, 0, 0),
                    Content = new TextBlock { Text = what, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                });
            column.Children.Add(new Section { Title = title, Content = body });
        }
        return column;
    }
}
