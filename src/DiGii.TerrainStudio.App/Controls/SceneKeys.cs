using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Editing;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The keys of the 3D view, laid out as in the Eden editor: W A S D fly, Q and the key left of X go up and down, the
/// number row picks the tool, T switches between objects and the terrain, G between objects and the ground, R between objects and the roads. All by position. What is printed on them differs (' \ and Z on an American keyboard are Ä # and Y
/// on a German one), so the program asks Windows how they are called.
/// </summary>
public static class SceneKeys
{
    public const PhysicalKey VerticalMode = PhysicalKey.Quote;
    public const PhysicalKey SurfaceSnapping = PhysicalKey.Backslash;
    public const PhysicalKey Up = PhysicalKey.Q;
    public const PhysicalKey Down = PhysicalKey.Z;

    public static string VerticalModeName { get; } = NameOf(0x28, "'");
    public static string SurfaceSnappingName { get; } = NameOf(0x2B, "\\");
    public static string FlyNames { get; } = $"{NameOf(0x11, "W")} {NameOf(0x1E, "A")} {NameOf(0x1F, "S")} {NameOf(0x20, "D")}";
    public static string UpDownNames { get; } = $"{NameOf(0x10, "Q")} {NameOf(0x2C, "Z")}";

    /// <summary>The tool a key of the number row picks. 1 to 4 are Eden's: no widget, move, rotate, scale.</summary>
    public static EditTool? ToolFor(PhysicalKey key) => key switch
    {
        PhysicalKey.Digit1 => EditTool.Select,
        PhysicalKey.Digit2 => EditTool.Move,
        PhysicalKey.Digit3 => EditTool.Rotate,
        PhysicalKey.Digit4 => EditTool.Scale,
        PhysicalKey.Digit5 => EditTool.Brush,
        PhysicalKey.Digit6 => EditTool.Zone,
        PhysicalKey.Digit7 => EditTool.Line,
        PhysicalKey.Digit8 => EditTool.Names,
        _ => null,
    };

    /// <summary>In the Terrain mode the same keys pick the height brush.</summary>
    public static HeightTool? HeightToolFor(PhysicalKey key) => key switch
    {
        PhysicalKey.Digit1 => HeightTool.Raise,
        PhysicalKey.Digit2 => HeightTool.Smooth,
        PhysicalKey.Digit3 => HeightTool.Flatten,
        PhysicalKey.Digit4 => HeightTool.Ramp,
        PhysicalKey.Digit5 => HeightTool.Roughen,
        PhysicalKey.Digit6 => HeightTool.Erode,
        PhysicalKey.Digit7 => HeightTool.Terrace,
        PhysicalKey.Digit8 => HeightTool.Restore,
        _ => null,
    };

    /// <summary>In the Ground mode they pick the surface tool, in the order of its buttons.</summary>
    public static SurfaceTool? SurfaceToolFor(PhysicalKey key) => key is >= PhysicalKey.Digit1 and <= PhysicalKey.Digit6 ? SurfaceSettings.Tools[key - PhysicalKey.Digit1] : null;

    /// <summary>On its page for the satellite picture they pick the tool for that.</summary>
    public static PictureTool? PictureToolFor(PhysicalKey key) => key is >= PhysicalKey.Digit1 and <= PhysicalKey.Digit6 ? PictureSettings.Tools[key - PhysicalKey.Digit1] : null;

    /// <summary>In the Roads mode they pick what a click does.</summary>
    public static RoadTool? RoadToolFor(PhysicalKey key) => key is >= PhysicalKey.Digit1 and <= PhysicalKey.Digit4 ? (RoadTool)(key - PhysicalKey.Digit1) : null;

    /// <summary>A letter that moves the camera.</summary>
    public static bool IsFlyLetter(PhysicalKey key) => key is PhysicalKey.W or PhysicalKey.A or PhysicalKey.S or PhysicalKey.D or Up or Down;

    /// <summary>A key that moves the camera while the scene has the keyboard: a letter, or an arrow.</summary>
    public static bool IsFlyKey(PhysicalKey key) => IsFlyLetter(key) || key is PhysicalKey.ArrowUp or PhysicalKey.ArrowDown or PhysicalKey.ArrowLeft or PhysicalKey.ArrowRight;

    /// <summary>
    /// Whether the scene takes this key even when a panel was clicked last. Not the arrows, Enter, Delete and so on: lists use them.
    /// </summary>
    public static bool WorksAnywhere(KeyEventArgs e)
    {
        if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return false;
        if (IsFlyLetter(e.PhysicalKey) || e.PhysicalKey is VerticalMode or SurfaceSnapping) return true;
        return e.KeyModifiers == KeyModifiers.None && (HeightToolFor(e.PhysicalKey) is not null || e.Key is Key.F or Key.M or Key.T or Key.G or Key.R);
    }

    private static string NameOf(int scanCode, string otherwise)
    {
        if (!OperatingSystem.IsWindows()) return otherwise;
        var name = new StringBuilder(32);
        return GetKeyNameText(scanCode << 16, name, name.Capacity) > 0 ? name.ToString() : otherwise;
    }

    [DllImport("user32.dll", EntryPoint = "GetKeyNameTextW", CharSet = CharSet.Unicode)]
    private static extern int GetKeyNameText(int param, StringBuilder name, int size);
}
