using System.Runtime.InteropServices;
using System.Text;
using Avalonia.Input;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// The keys of the two snapping switches: those of the Eden editor, two and one place left of Enter. What is printed on them
/// differs (' and \ on an American keyboard, Ä and # on a German one), so the program asks Windows how they are called.
/// </summary>
public static class SnapKeys
{
    public const PhysicalKey VerticalMode = PhysicalKey.Quote;
    public const PhysicalKey SurfaceSnapping = PhysicalKey.Backslash;

    public static string VerticalModeName { get; } = NameOf(0x28, "'");
    public static string SurfaceSnappingName { get; } = NameOf(0x2B, "\\");

    private static string NameOf(int scanCode, string otherwise)
    {
        if (!OperatingSystem.IsWindows()) return otherwise;
        var name = new StringBuilder(32);
        return GetKeyNameText(scanCode << 16, name, name.Capacity) > 0 ? name.ToString() : otherwise;
    }

    [DllImport("user32.dll", EntryPoint = "GetKeyNameTextW", CharSet = CharSet.Unicode)]
    private static extern int GetKeyNameText(int param, StringBuilder name, int size);
}
