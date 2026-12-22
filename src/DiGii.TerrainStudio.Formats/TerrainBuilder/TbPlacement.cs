using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Formats.TerrainBuilder;

/// <summary>
/// How Terrain Builder turns an object of a layer (position, heading, pitch, roll, scale, height over
/// the ground) into the transform it writes to the WRP. Measured on a real project against its own
/// exported WRP (204,311 objects):
/// <list type="bullet">
/// <item>Attitude: in map axes (east, north, up) the model's forward is
/// (cos z sin x sin y + cos y sin z, cos x cos z, cos y cos z sin x - sin y sin z) and its up
/// (cos x sin y, -sin x, cos x cos y), with x = pitch, y = roll, z = heading. Exact.</item>
/// <item>The layer's X and Y are where the model's own vertical axis, at the height of the bounding
/// centre, stands; the model is tilted about that point. Its zero point then lies the relative height
/// over the ground beneath it (terrain triangles split south-east to north-west).</item>
/// <item>The WRP holds the bounding centre (the binarized model's origin), unless the template
/// has AutoCenter 0.</item>
/// </list>
/// Upright objects come out to float precision (16,927 of 16,927 within 1 cm). Tilted ones: 95 % of all
/// objects within 1 cm; steeply tilted rocks differ by a few centimetres, up to 0.5 m on large rocks
/// tilted 25 degrees, by a term that could not be identified.
/// </summary>
public static class TbPlacement
{
    /// <summary>The model's side, up and forward axes in Arma world axes (X east, Y up, Z north), unit length.</summary>
    public static (Vector3 Side, Vector3 Up, Vector3 Forward) Axes(double yaw, double pitch, double roll)
        => ObjectRotation.Axes(yaw, pitch, roll);

    /// <summary>The centre offset Terrain Builder applies for a template: its bounding centre, or zero.</summary>
    public static Vector3 Center(ObjectTemplate? template)
        => template is { AutoCenter: not 0, KnownCenter: { } c } ? c : Vector3.Zero;

    /// <summary>The WRP transform of a layer object.</summary>
    /// <param name="x">World easting (Terrain Builder's X minus its easting offset).</param>
    /// <param name="z">World northing.</param>
    public static Matrix4x4 ToTransform(double x, double z, double yaw, double pitch, double roll, double scale, double relativeHeight,
        Vector3 center, HeightField heights)
    {
        var (side, up, forward) = Axes(yaw, pitch, roll);
        float s = (float)scale;
        // The zero point: below the pivot (0, c.y, 0) along the tilted up axis.
        double zx = x - center.Y * scale * up.X, zz = z - center.Y * scale * up.Z;
        var zero = new Vector3((float)zx, (float)(heights.SurfaceHeight(zx, zz) + relativeHeight), (float)zz);
        var origin = zero + (center.X * side + center.Y * up + center.Z * forward) * s;
        return new Matrix4x4(
            side.X * s, side.Y * s, side.Z * s, 0,
            up.X * s, up.Y * s, up.Z * s, 0,
            forward.X * s, forward.Y * s, forward.Z * s, 0,
            origin.X, origin.Y, origin.Z, 1);
    }

    public static Matrix4x4 ToTransform(TbLayerObject o, double easting, double northing, Vector3 center, HeightField heights)
        => ToTransform(o.X - easting, o.Y - northing, o.Yaw, o.Pitch, o.Roll, o.Scale, o.RelativeElevation, center, heights);
}
