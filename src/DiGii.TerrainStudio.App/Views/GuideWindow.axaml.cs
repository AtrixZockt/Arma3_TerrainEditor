using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using DiGii.TerrainStudio.App.Controls;
using DiGii.TerrainStudio.App.ViewModels;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>Help › Manual. It stays open beside the main window, so one can read and do.</summary>
public partial class GuideWindow : Window
{
    public GuideWindow()
    {
        InitializeComponent();
        KeyDown += (_, e) => { if (e.Key == Key.Escape && !e.Handled) { Close(); e.Handled = true; } };
        PageView.LinkClicked += target => (DataContext as GuideViewModel)?.Go(target);
        PageView.PropertyChanged += (_, e) => { if (e.Property == GuidePageView.PageProperty) PageScroll.Offset = default; };
    }

    /// <summary>The page about a window of the program, or null where it depends on what is being done in the main window.</summary>
    internal static string? PageOf(Window window) => window switch
    {
        FirstStartWindow => "what-you-need",
        NewTerrainWindow or GeneratorWindow => "first-terrain",
        SettingsWindow => "settings",
        KeysWindow => "keys-and-mouse",
        ReplaceWindow => "placing-and-moving",
        SurfaceWindow => "surfaces",
        PlantsWindow => "plants",
        SatelliteWindow => "satellite-picture",
        CropWindow => "crop-or-enlarge",
        ShapesWindow => "shapefiles",
        TerrainPictureWindow => "import-and-export",
        TerrainSettingsWindow => "terrain-settings",
        UsedContentWindow => "models-and-libraries",
        CompositionsWindow or UnpackWindow => "prefabs-and-compositions",
        RoadTypeWindow => "roads",
        _ => null,
    };
}
