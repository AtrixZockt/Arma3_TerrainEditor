using System.Globalization;
using DiGii.TerrainStudio.Rendering;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// What is written on a map, worked out without drawing. Pictures are drawn on other threads, and the views' own classes must
/// not be used first from there: what they draw with belongs to the thread that made it.
/// </summary>
internal static class MapMarks
{
    /// <summary>The longest of 1, 2, 5, 10, 20, ... metres that fits in some pixels.</summary>
    public static float BarFor(float metresPerPixel, float pixels)
    {
        float most = metresPerPixel * pixels, ten = MathF.Pow(10, MathF.Floor(MathF.Log10(most)));
        return most >= ten * 5 ? ten * 5 : most >= ten * 2 ? ten * 2 : ten;
    }

    /// <summary>How important a kind of place is, the first ones most: they keep their room and are written larger.</summary>
    public static int RankOf(string type) => type switch { "NameCityCapital" => 0, "NameCity" => 1, "NameVillage" or "Airport" => 2, "NameMarine" => 4, "NameLocal" => 5, _ => 6 };

    /// <summary>The values written beside a bar of colours so many pixels high.</summary>
    public static List<(float Value, string Text)> LabelsOf(GroundColour ground, IReadOnlyList<GroundStop> stops, float bar)
    {
        float low = stops[0].Value, high = stops[^1].Value, span = Math.Max(1e-3f, high - low);
        var labels = new List<(float Value, string Text)>();
        if (ground == GroundColour.Slope)
            foreach (int d in (ReadOnlySpan<int>)[0, 15, 30, 45, 60]) labels.Add((d, d + "°"));
        else
        {
            // Both ends exactly, round heights between, and the sea by its name.
            string format = span < 10 ? "0.0" : "0";
            string Metres(float h) => (h < 0 ? "−" : "") + MathF.Abs(h).ToString(format, CultureInfo.InvariantCulture);
            labels.Add((high, Metres(high) + " m"));
            labels.Add((low, Metres(low) + " m"));
            float room = span * 15 / bar;
            if (low < -room && high > room) labels.Add((0, Tr("Sea")));
            float step = BarFor(span, 1);
            step = span / step > 5 ? step : step / 2;
            for (float h = MathF.Ceiling(low / step) * step; h < high; h += step)
                if (labels.All(l => Math.Abs(l.Value - h) > room)) labels.Add((h, Metres(h)));
        }
        return labels;
    }
}
