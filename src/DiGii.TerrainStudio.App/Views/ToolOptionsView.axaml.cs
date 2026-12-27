using Avalonia.Controls;

namespace DiGii.TerrainStudio.App.Views;

/// <summary>The options of the tool in use, above the scene and the map.</summary>
public partial class ToolOptionsView : UserControl
{
    /// <summary>German words are longer.</summary>
    private static readonly bool German = Texts.Language == "de";

    /// <summary>What the options of the move tool need with all their words.</summary>
    private static readonly double Wide = German ? 815 : 730;

    /// <summary>The line tool has more of them.</summary>
    private static readonly double WideForLines = German ? 825 : 725;

    /// <summary>What the two pages of the Ground mode need with their names.</summary>
    private static readonly double WideForPages = 612;

    /// <summary>What the tool for filled areas needs, in the Terrain and in the Ground mode.</summary>
    private static readonly double WideForAreas = German ? 580 : 530, WideForGroundAreas = German ? 715 : 605;

    public ToolOptionsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) =>
        {
            Classes.Set("narrow", e.NewSize.Width < Wide);
            Classes.Set("tight", e.NewSize.Width < WideForPages);
            Classes.Set("medium", e.NewSize.Width < WideForLines);
            Classes.Set("small", e.NewSize.Width < WideForAreas);
            Classes.Set("smaller", e.NewSize.Width < WideForGroundAreas);
        };
    }
}
