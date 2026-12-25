using Avalonia;
using Avalonia.Controls;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// Stacks sections so that all headings stay in sight: each gets the height it wants, and when that is too much
/// together, the long ones share what the short ones leave and scroll by themselves.
/// </summary>
public sealed class SectionStack : Panel
{
    public static readonly AttachedProperty<double> WantedProperty = AvaloniaProperty.RegisterAttached<SectionStack, Control, double>("Wanted");
    public static double GetWanted(Control c) => c.GetValue(WantedProperty);
    public static void SetWanted(Control c, double value) => c.SetValue(WantedProperty, value);

    static SectionStack() => AffectsParentMeasure<SectionStack>(WantedProperty);

    private double[] heights = [];

    protected override Size MeasureOverride(Size available)
    {
        heights = Share([.. Children.Select(GetWanted)], available.Height);
        double width = 0;
        for (int i = 0; i < heights.Length; i++)
        {
            Children[i].Measure(new Size(available.Width, heights[i]));
            width = Math.Max(width, Children[i].DesiredSize.Width);
        }
        return new Size(width, Math.Min(heights.Sum(), available.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        double y = 0;
        for (int i = 0; i < heights.Length && i < Children.Count; i++)
        {
            Children[i].Arrange(new Rect(0, y, final.Width, heights[i]));
            y += heights[i];
        }
        return final;
    }

    internal static double[] Share(double[] wanted, double height)
    {
        var given = new double[wanted.Length];
        int left = wanted.Length;
        foreach (int i in Enumerable.Range(0, wanted.Length).OrderBy(i => wanted[i]))
        {
            given[i] = Math.Min(wanted[i], Math.Max(0, height / left--));
            height -= given[i];
        }
        return given;
    }
}
