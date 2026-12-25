using Avalonia.Controls;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>The options of the tool in use, above the scene and the map.</summary>
public partial class ToolOptionsView : UserControl
{
    /// <summary>What the options of the move tool need with all their words.</summary>
    private const double Wide = 660;

    /// <summary>The line tool has more of them.</summary>
    private const double WideForLines = 725;

    /// <summary>What the two pages of the Ground mode need with their names.</summary>
    private const double WideForPages = 600;

    public ToolOptionsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            Classes.Set("narrow", e.NewSize.Width < Wide);
            Classes.Set("tight", e.NewSize.Width < WideForPages);
            Classes.Set("medium", e.NewSize.Width < WideForLines);
        };
    }
}
