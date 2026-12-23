using System.Numerics;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>The height written on a contour line.</summary>
/// <param name="At">Pixels from the top left of the map.</param>
/// <param name="Angle">Degrees the text is turned clockwise to lie along the line; it is never upside down.</param>
public readonly record struct ContourLabel(Vector2 At, float Height, float Angle);

/// <summary>Finds where on a map the heights of the strong contour lines are written.</summary>
public static class ContourLabels
{
    /// <summary>Pixels between two labels, and between two of the same height.</summary>
    private const float Apart = 110, ApartSame = 330;

    /// <param name="west">World X of the picture's left edge.</param>
    /// <param name="north">World Z of its top edge.</param>
    /// <param name="step">Metres between two strong lines.</param>
    public static List<ContourLabel> Find(HeightField heights, float west, float north, float metresPerPixel, int width, int height, float step)
    {
        var found = new List<ContourLabel>();
        if (step <= 0) return found;
        const float lane = 48, stride = 4; // lines across the picture along which crossings are looked for

        // Lanes are counted from the terrain's corner, so labels stay where they are while the map is dragged.
        float laneMetres = lane * metresPerPixel, strideMetres = stride * metresPerPixel;
        float south = MathF.Max(0, north - height * metresPerPixel), east = MathF.Min(heights.SizeX, west + width * metresPerPixel);
        float left = MathF.Max(0, west), top = MathF.Min(north, heights.SizeZ);
        for (int l = (int)MathF.Ceiling(south / laneMetres); l * laneMetres <= top; l++) Scan(left, east, l * laneMetres, alongX: true);
        for (int l = (int)MathF.Ceiling(left / laneMetres); l * laneMetres <= east; l++) Scan(south, top, l * laneMetres, alongX: false);
        return found;

        void Scan(float from, float to, float across, bool alongX)
        {
            from = MathF.Floor(from / strideMetres) * strideMetres;
            float before = At(from);
            for (float v = from + strideMetres; v <= to; v += strideMetres)
            {
                float h = At(v), low = MathF.Min(before, h), high = MathF.Max(before, h), level = MathF.Ceiling(low / step) * step;
                if (level > 0.5f && level > low && level <= high)
                {
                    float at = v - strideMetres * (h - level) / (h - before);
                    if (alongX) Add(at, across, level); else Add(across, at, level);
                }
                before = h;
            }

            float At(float v) => alongX ? heights.Sample(v, across) : heights.Sample(across, v);
        }

        void Add(float x, float z, float level)
        {
            var at = new Vector2((x - west) / metresPerPixel, (north - z) / metresPerPixel);
            if (at.X < 24 || at.Y < 12 || at.X > width - 24 || at.Y > height - 12) return;
            var n = heights.Normal(x, z);
            float rise = MathF.Sqrt(n.X * n.X + n.Z * n.Z) / n.Y; // metres up per metre along
            if (rise < 0.004f || step / rise / metresPerPixel < 13) return; // level ground, or lines too close to write between
            foreach (var other in found)
            {
                float d = Vector2.Distance(other.At, at);
                if (d < Apart || d < ApartSame && other.Height == level) return;
            }
            // The line runs across the slope. On the screen Z points up.
            float angle = MathF.Atan2(n.X, n.Z) * 180 / MathF.PI;
            if (angle > 90) angle -= 180;
            if (angle < -90) angle += 180;
            found.Add(new ContourLabel(at, level, angle));
        }
    }
}
