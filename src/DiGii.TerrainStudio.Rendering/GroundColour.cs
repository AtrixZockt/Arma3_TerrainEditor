using System.Numerics;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>What the ground of a view is coloured by.</summary>
public enum GroundColour
{
    /// <summary>The satellite picture, or by height in the plain look when there is none.</summary>
    Satellite,

    /// <summary>Its height above or below the sea.</summary>
    Height,

    /// <summary>How steep it is.</summary>
    Slope,

    /// <summary>The surfaces in the colours of the mask.</summary>
    Surfaces,

    /// <summary>The surfaces with their own pictures, as the ground looks in the game close up.</summary>
    Textures,
}

/// <summary>The colour of a height (metres) or a slope (degrees); between two the colours blend.</summary>
public readonly record struct GroundStop(float Value, Vector3 Colour)
{
    /// <summary>As many as the shader takes.</summary>
    public const int Most = 12;

    private static Vector3 Rgb(int hex) => new((hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f);

    // Shares of the highest and the deepest place, so a flat island shows its hills as clearly as a mountain range.
    private static readonly (float Share, Vector3 Colour)[] Land =
        [(0, Rgb(0xDCD3AC)), (0.03f, Rgb(0xA9BC84)), (0.18f, Rgb(0xC3CB92)), (0.40f, Rgb(0xDBC88D)), (0.65f, Rgb(0xC09A6B)), (0.85f, Rgb(0xA98A78)), (1, Rgb(0xEDEAE6))];
    private static readonly (float Share, Vector3 Colour)[] Sea = [(1, Rgb(0x2F5878)), (0.35f, Rgb(0x5D8DAB)), (0.08f, Rgb(0x8FB8C9)), (0, Rgb(0xB5D3D8))];

    /// <summary>Sea from its deepest place, then land up to the highest one.</summary>
    public static IReadOnlyList<GroundStop> Heights(float lowest, float highest)
    {
        var stops = new List<GroundStop>();
        if (lowest < 0) stops.AddRange(Sea.Select(s => new GroundStop(Math.Min(s.Share * lowest, -0.02f * (s.Share + 1)), s.Colour)));
        float from = Math.Max(0, lowest), span = Math.Max(1, highest - from);
        stops.AddRange(Land.Select(s => new GroundStop(from + s.Share * span, s.Colour)));
        return stops;
    }

    /// <summary>Level ground to cliffs, in degrees.</summary>
    public static IReadOnlyList<GroundStop> Slopes { get; } =
        [new(0, Rgb(0x6E9C78)), new(5, Rgb(0x8DB07A)), new(10, Rgb(0xC6C777)), new(20, Rgb(0xE3B45C)), new(30, Rgb(0xD5793F)), new(45, Rgb(0xA83A3A)), new(60, Rgb(0x5E2442))];

    /// <summary>The colour of one value.</summary>
    public static Vector3 ColourOf(IReadOnlyList<GroundStop> stops, float value)
    {
        if (value <= stops[0].Value) return stops[0].Colour;
        for (int i = 1; i < stops.Count; i++)
            if (value < stops[i].Value)
                return Vector3.Lerp(stops[i - 1].Colour, stops[i].Colour, (value - stops[i - 1].Value) / (stops[i].Value - stops[i - 1].Value));
        return stops[^1].Colour;
    }

    /// <summary>A contour step that keeps the lines apart at a scale: 1, 2, 5, 10, 20, 50 or 100 m.</summary>
    public static float ContourStepFor(float metresPerPixel)
    {
        foreach (float step in (ReadOnlySpan<float>)[1, 2, 5, 10, 20, 50])
            if (metresPerPixel < step * 0.42f) return step;
        return 100;
    }
}
