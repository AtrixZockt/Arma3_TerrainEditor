using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DiGii.TerrainStudio.App.Controls;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Help › Keys and mouse: everything the scene understands, in two columns.</summary>
public sealed class KeysWindow : Window
{
    private static readonly (string Title, (string Keys, string What)[] Rows)[] Left =
    [
        ("Camera", [(SceneKeys.FlyNames, "fly; the arrow keys too"), (SceneKeys.UpDownNames, "up and down"), ("Shift", "faster"), ("Right mouse", "look around"), ("Middle mouse", "pan"), ("Wheel", "towards the cursor or back"), ("F", "frame the selection"), ("Home", "whole terrain"), ("M", "map, and back to the scene")]),
        ("Map", [("Right mouse", "shift it"), ("Wheel", "zoom at the cursor"), (SceneKeys.FlyNames, "shift it too"), (SceneKeys.UpDownNames, "further away and closer"), ("Double-click", "go there in the scene")]),
        ("Files", [("Ctrl+N", "new terrain"), ("Ctrl+O", "open"), ("Ctrl+S", "save"), ("Ctrl+Shift+S", "save as")]),
        ("Roads", [("1, 2", "edit points, draw a road"), ("3, 4", "find a gentle way, cut in two"), ("Drag a point", "move it; an end joins a road near it"), ("Click the line", "add a point; drag it on"), ("Backspace", "take back the last point"), ("Del", "remove the point, else the road"), ("Enter", "finish the road, or take the way found")]),
        ("Zones", [("Click", "pick a zone, or set a corner"), ("Drag a corner", "move it"), ("Click an edge", "add a corner; drag it on"), ("Del", "remove the corner, else the zone"), ("Enter", "close the outline, or fill"), ("Backspace", "take the last corner back"), ("Esc", "cancel, then done")]),
        ("Lines", [("Click", "pick a line, or set a corner"), ("Drag", "move a point or a gate"), ("Click the line", "add a point; drag it on"), ("Shift", "any length, not whole pieces"), ("Ctrl", "along a road: the other side"), ("Del", "remove the point or gate, else the line"), ("Enter", "finish the line, or set it again")]),
        ("Place names", [("Click", "pick a name or a summit"), ("Drag", "move a name"), ("Double-click, Enter", "type its name"), ("Del", "remove it")]),
        ("Brush", [("Drag", "paint"), ("Ctrl + drag", "erase the brush's models"), ("Shift + drag", "erase everything in the layer"), ("Ctrl + wheel, [ ]", "size")]),
    ];
    private static readonly (string Title, (string Keys, string What)[] Rows)[] Right =
    [
        ("Tools", [("1", "select"), ("2", "move"), ("3", "rotate"), ("4", "scale"), ("5", "brush"), ("6", "zones"), ("7", "lines: walls, fences, power lines"), ("8", "place names"), ("T", "terrain, and back to objects"), ("G", "ground, and back to objects"), ("R", "roads, and back to objects"), ("Esc", "back to select, then nothing selected")]),
        ("Objects", [("Click", "select; Ctrl adds or takes out"), ("Drag", "select with a box"), ("Alt + drag a handle", "copy"), ("Ctrl + drag", "in steps, or free when steps are set"), ("Shift + drag", "without snapping"), (SceneKeys.VerticalModeName, "vertical mode: terrain or sea level"), (SceneKeys.SurfaceSnappingName, "surface snapping on or off"), ("Ctrl while placing", "the other vertical mode"), ("Ctrl+C, Ctrl+V", "copy, paste at the cursor"), ("Ctrl+D", "duplicate in place"), ("Ctrl+H", "replace with another model"), ("Del", "delete"), ("F7", "check the terrain"), ("F8, F5", "pack; pack and play in Arma"), ("Ctrl+Z, Ctrl+Y", "undo, redo")]),
        ("Terrain", [("1, 2, 3, 4", "raise, smooth, flatten, ramp"), ("5, 6, 7, 8", "roughen, erode, terraces, restore"), ("Drag", "shape the ground"), ("Ctrl + drag", "lower instead of raise"), ("Ctrl + click", "with flatten: pick the height"), ("Shift + drag", "smooth"), ("Ctrl + wheel, [ ]", "size")]),
        ("Ground", [("1, 2, 3", "paint, blend borders, fill"), ("4, 5, 6", "along roads, whole terrain, restore"), ("Ctrl + click", "pick the surface"), ("Shift + drag", "restore"), ("Enter", "whole terrain: paint it"), ("Ctrl + wheel, [ ]", "size")]),
    ];

    public KeysWindow()
    {
        Title = "Keys and mouse";
        Width = 760;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Bind(BackgroundProperty, this.GetResourceObservable("StudioPanelBrush"));
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,1,*") };
        var line = new Border { Background = new SolidColorBrush(Color.Parse("#232323")) };
        var right = Column(Right);
        Grid.SetColumn(line, 1);
        Grid.SetColumn(right, 2);
        grid.Children.AddRange([Column(Left), line, right]);
        Content = grid;
        KeyDown += (_, e) => { if (e.Key is Key.Escape or Key.F1) { Close(); e.Handled = true; } };
    }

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
