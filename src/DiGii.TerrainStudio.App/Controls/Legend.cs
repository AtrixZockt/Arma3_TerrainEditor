using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using DiGii.TerrainStudio.App.Services;
using DiGii.TerrainStudio.Rendering;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>What the colours of height and slope mean, in the lower right corner of the scene or the map.</summary>
internal static class Legend
{
    private static readonly Typeface Plain = new("Segoe UI");
    private static readonly IImmutableBrush Plate = new ImmutableSolidColorBrush(Color.Parse("#202020"), 0.82), Ink = new ImmutableSolidColorBrush(Color.Parse("#E6E6E6"));
    private static readonly IPen Tick = new ImmutablePen(new ImmutableSolidColorBrush(Color.Parse("#E6E6E6"), 0.8), 1);

    /// <summary>What the colours of the tiles' borders mean, in the Ground mode.</summary>
    public static void DrawTiles(DrawingContext context, Size size)
    {
        (Color Colour, string Text)[] rows = [(Colors.White, Tr("Room for more")), (Color.Parse("#EDB34A"), Tr("6 surfaces, full")), (Color.Parse("#ED5445"), Tr("Too many for the game"))];
        var texts = rows.Select(r => new FormattedText(r.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Plain, 11, Ink)).ToList();
        double width = 9 + 16 + 7 + texts.Max(t => t.Width) + 9, height = rows.Length * 16 + 12, left = size.Width - 10 - width, top = size.Height - 10 - height;
        context.DrawRectangle(Plate, null, new RoundedRect(new Rect(left, top, width, height), 2));
        for (int i = 0; i < rows.Length; i++)
        {
            double y = top + 6 + i * 16 + 8;
            context.DrawLine(new ImmutablePen(new ImmutableSolidColorBrush(rows[i].Colour), 2), new Point(left + 9, y), new Point(left + 25, y));
            context.DrawText(texts[i], new Point(left + 32, y - texts[i].Height / 2));
        }
    }

    public static void Draw(DrawingContext context, Size size, GroundColour ground, TerrainWorld world)
    {
        const double bar = 132;
        var stops = TerrainViewport.StopsOf(ground, world);
        float low = stops[0].Value, high = stops[^1].Value, span = Math.Max(1e-3f, high - low);
        var labels = MapMarks.LabelsOf(ground, stops, (float)bar);
        var texts = labels.Select(l => (l.Value, Text: new FormattedText(l.Text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Plain, 11, Ink))).ToList();
        double width = 9 + 12 + 7 + texts.Max(l => l.Text.Width) + 9, height = bar + 18;
        double left = size.Width - 10 - width, top = size.Height - 10 - height;
        context.DrawRectangle(Plate, null, new RoundedRect(new Rect(left, top, width, height), 2));
        var colours = new LinearGradientBrush { StartPoint = new RelativePoint(0, 1, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 0, RelativeUnit.Relative) };
        foreach (var s in stops)
            colours.GradientStops.Add(new GradientStop(Color.FromRgb((byte)(s.Colour.X * 255), (byte)(s.Colour.Y * 255), (byte)(s.Colour.Z * 255)), (s.Value - low) / span));
        context.DrawRectangle(colours, null, new Rect(left + 9, top + 9, 12, bar));
        foreach (var (value, text) in texts)
        {
            double y = top + 9 + bar * (1 - (value - low) / span);
            context.DrawText(text, new Point(left + 28, Math.Clamp(y - text.Height / 2, top + 3, top + height - 3 - text.Height)));
            context.DrawLine(Tick, new Point(left + 21, y), new Point(left + 24, y));
        }
    }
}
