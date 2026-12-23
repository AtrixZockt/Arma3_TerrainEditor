using System.Numerics;

namespace DiGii.TerrainStudio.Formats.Satellite;

/// <summary>A map of the game whose colours a picture can take on: the mean colour of its satellite picture, 0 to 255.</summary>
/// <remarks>Measured from the AVGC tags of all its satellite tiles.</remarks>
public sealed record ColourModel(string Name, Vector3 Mean)
{
    public static readonly IReadOnlyList<ColourModel> All = [new("Livonia", new(65, 72, 53)), new("Tanoa", new(61, 62, 44)), new("Malden", new(84, 78, 70))];
}

/// <summary>Where a picture is laid on the terrain, in metres from its south-west corner.</summary>
/// <param name="Edge">Over how many metres it blends into the picture around it. Not where it reaches the edge of the terrain.</param>
public sealed record PictureSpot(double X, double Y, double Width, double Height, double Edge = 0)
{
    public static PictureSpot Whole(float size) => new(0, 0, size, size);

    /// <summary>It covers the terrain, but for a pixel or so.</summary>
    public bool IsWhole(double size, double tolerance = 1.5) => X <= tolerance && Y <= tolerance && X + Width >= size - tolerance && Y + Height >= size - tolerance;
    public bool Meets(double size) => X < size && Y < size && X + Width > 0 && Y + Height > 0;

    /// <summary>How much of the new picture shows at a place: 1 in it, 0 outside, less towards its edge.</summary>
    public float Weight(double x, double y, double size)
    {
        if (x < X || y < Y || x >= X + Width || y >= Y + Height) return 0;
        if (Edge <= 0) return 1;
        double near = double.MaxValue;
        if (X > 1) near = Math.Min(near, x - X);
        if (Y > 1) near = Math.Min(near, y - Y);
        if (X + Width < size - 1) near = Math.Min(near, X + Width - x);
        if (Y + Height < size - 1) near = Math.Min(near, Y + Height - y);
        if (near >= Edge) return 1;
        float t = (float)(near / Edge);
        return t * t * (3 - 2 * t);
    }
}

/// <summary>A satellite picture to make for a terrain: from a file or from its ground.</summary>
public abstract record SatelliteSource;

/// <param name="Like">The map whose colours it takes on; null leaves them.</param>
/// <param name="Brightness">-1 to 1, as are Contrast and Saturation.</param>
public sealed record FileSource(PictureFile File, PictureSpot Spot, ColourModel? Like, float Brightness = 0, float Contrast = 0, float Saturation = 0) : SatelliteSource;

/// <param name="Colours">The colour of each surface, 0 to 255.</param>
/// <param name="Variation">How much lighter and darker spots the ground has, 0 to 1.</param>
/// <param name="Light">How much slopes show, 0 to 1.</param>
/// <param name="DeepFrom">The depth in metres from which the sea has its deep colour.</param>
public sealed record GroundSource(IReadOnlyList<Vector3> Colours, float Variation, float Light, bool Roads, Vector3 Shallow, Vector3 Deep, float DeepFrom) : SatelliteSource;
