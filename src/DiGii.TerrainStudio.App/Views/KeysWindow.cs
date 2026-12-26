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
        ("Tools", [(k.ToolText(0), "select"), (k.ToolText(1), "move"), (k.ToolText(2), "rotate"), (k.ToolText(3), "scale"), (k.ToolText(4), "brush"), (k.ToolText(5), "zones"), (k.ToolText(6), "lines: walls, fences, power lines"), (k.ToolText(7), "place names"), (k.ToolText(8), "measure"), (k.Text(StudioKey.Terrain), "terrain, and back to objects"), (k.Text(StudioKey.Ground), "ground, and back to objects"), (k.Text(StudioKey.Roads), "roads, and back to objects"), ("Esc", "back to select, then nothing selected")]),
        ("Camera", [(k.FlyText, "fly; the arrow keys too"), (k.UpDownText, "up and down"), (k.Text(StudioKey.Faster), "faster"), ("Right mouse", "look around"), ("Middle mouse", "pan"), ("Wheel", "towards the cursor or back"), (k.Text(StudioKey.Focus), "go to the selection"), (k.Text(StudioKey.Whole), "whole terrain"), (k.Text(StudioKey.SwitchView), "map, and back to the scene")]),
        ("Map", [("Right mouse", "shift it"), ("Wheel", "zoom at the cursor"), (k.FlyText, "shift it too"), (k.UpDownText, "further away and closer"), ("Double-click", "go there in the scene")]),
        ("Files", [(k.Text(StudioKey.New), "new terrain"), (k.Text(StudioKey.Open), "open"), (k.Text(StudioKey.Save), "save"), (k.Text(StudioKey.SaveAs), "save as")]),
    ];

    private static (string Title, (string Keys, string What)[] Rows)[] Second(KeyMap k) =>
    [
        ("Objects", [("Click", "select; Ctrl adds or takes out"), ("Drag", "select; Shift adds, Ctrl takes out"), (k.Text(StudioKey.Find), "find objects"), ("Alt + drag a handle", "copy"), ("Ctrl + drag", "in steps, or free of steps and grid"), ("Shift + drag", "without snapping"), (k.Text(StudioKey.VerticalMode), "vertical mode: terrain or sea level"), (k.Text(StudioKey.SurfaceSnapping), "surface snapping on or off"), ("Ctrl while placing", "the other vertical mode"), ($"{k.Text(StudioKey.Copy)}, {k.Text(StudioKey.Paste)}", "copy, paste at the cursor"), (k.Text(StudioKey.Duplicate), "duplicate in place"), (k.Text(StudioKey.Replace), "replace with another model"), ("Del", "delete"), (k.Text(StudioKey.Check), "check the terrain"), ($"{k.Text(StudioKey.Pack)}, {k.Text(StudioKey.Play)}", "pack; pack and play in Arma"), ($"{k.Text(StudioKey.Undo)}, {k.Text(StudioKey.Redo)}", "undo, redo")]),
        ("Zones", [("Click", "pick a zone, or set a corner"), ("Drag a corner", "move it"), ("Click an edge", "add a corner; drag it on"), ("Del", "remove the corner, else the zone"), ("Enter", "close the outline, or fill"), ("Backspace", "take the last corner back"), ("Esc", "cancel, then done")]),
        ("Lines", [("Click", "pick a line, or set a corner"), ("Drag", "move a point or a gate"), ("Click the line", "add a point; drag it on"), ("Shift", "any length, not whole pieces"), ("Ctrl", "along a road: the other side"), ("Del", "remove the point or gate, else the line"), ("Enter", "finish the line, or set it again")]),
        ("Brush", [("Drag", "paint"), ("Ctrl + drag", "erase the brush's models"), ("Shift + drag", "erase everything in the layer"), ("Ctrl + wheel, [ ]", "size")]),
    ];

    private static (string Title, (string Keys, string What)[] Rows)[] Third(KeyMap k) =>
    [
        ("Terrain", [(Tools(k, 0, 4), "raise, smooth, flatten, ramp"), (Tools(k, 4, 4), "roughen, erode, terraces, restore"), (k.ToolText(8), "fill an area; its corners as with zones"), ("Drag", "shape the ground"), ("Ctrl + drag", "lower instead of raise"), ("Ctrl + click", "with flatten: pick the height"), ("Shift + drag", "smooth"), ("Ctrl + wheel, [ ]", "size")]),
        ("Ground", [(Tools(k, 0, 3), "paint, blend borders, fill"), (Tools(k, 3, 3), "along roads, whole terrain, restore"), (k.ToolText(6), "fill an area; its corners as with zones"), ("Ctrl + click", "pick the surface"), ("Shift + drag", "restore"), ("Enter", "whole terrain: paint it"), ("Ctrl + wheel, [ ]", "size")]),
        ("Roads", [(Tools(k, 0, 2), "edit points, draw a road"), (Tools(k, 2, 2), "find a gentle way, cut in two"), ("Drag a point", "move it; an end joins a road near it"), ("Click the line", "add a point; drag it on"), ("Backspace", "take back the last point"), ("Del", "remove the point, else the road"), ("Enter", "finish the road, or take the way found")]),
        ("Place names", [("Click", "pick a name or a summit"), ("Drag", "move a name"), ("Double-click, Enter", "type its name"), ("Del", "remove it")]),
        ("Measure", [("Click", "set a point; the first one closes it"), ("Drag", "move a point"), ("Backspace", "take back the last point"), ("Enter", "end it"), (k.Text(StudioKey.Copy), "copy the numbers"), ("Esc", "clear, then done")]),
    ];

    private static string Tools(KeyMap k, int first, int count) => string.Join(", ", Enumerable.Range(first, count).Select(k.ToolText));

    public KeysWindow(KeyMap keys)
    {
        Title = "Keys and mouse";
        Width = 1140;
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
        KeyDown += (_, e) => { if (e.Key is Key.Escape or Key.F1) { Close(); e.Handled = true; } };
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
