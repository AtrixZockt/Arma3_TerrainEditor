using System.Numerics;

namespace DiGii.TerrainStudio.Objects;

/// <summary>
/// Heading, pitch and roll as Terrain Builder shows and writes them (degrees), and the transform they give.
/// Measured on a real project against its exported WRP: in map axes (east, north, up) the model's forward is
/// (cos z sin x sin y + cos y sin z, cos x cos z, cos y cos z sin x - sin y sin z) and its up
/// (cos x sin y, -sin x, cos x cos y), with x = pitch, y = roll, z = heading.
/// </summary>
public static class ObjectRotation
{
    /// <summary>The model's side, up and forward axes in Arma world axes (X east, Y up, Z north), unit length.</summary>
    public static (Vector3 Side, Vector3 Up, Vector3 Forward) Axes(double heading, double pitch, double roll)
    {
        double x = pitch * Math.PI / 180, y = roll * Math.PI / 180, z = heading * Math.PI / 180;
        double sx = Math.Sin(x), cx = Math.Cos(x), sy = Math.Sin(y), cy = Math.Cos(y), sz = Math.Sin(z), cz = Math.Cos(z);
        // Map axes (east, north, up) -> world axes (east, up, north).
        var forward = new Vector3((float)(cz * sx * sy + cy * sz), (float)(cy * cz * sx - sy * sz), (float)(cx * cz));
        var up = new Vector3((float)(cx * sy), (float)(cx * cy), (float)(-sx));
        var side = Vector3.Cross(up, forward);
        return (side, up, forward);
    }

    /// <summary>A transform with the origin at <paramref name="origin"/>.</summary>
    public static Matrix4x4 Compose(Vector3 origin, double heading, double pitch, double roll, double scale)
    {
        var (side, up, forward) = Axes(heading, pitch, roll);
        float s = (float)scale;
        return new Matrix4x4(
            side.X * s, side.Y * s, side.Z * s, 0,
            up.X * s, up.Y * s, up.Z * s, 0,
            forward.X * s, forward.Y * s, forward.Z * s, 0,
            origin.X, origin.Y, origin.Z, 1);
    }

    /// <summary>
    /// Heading (0..360), pitch and roll (-180..180) in degrees and the uniform scale of a transform: the
    /// inverse of <see cref="Compose"/>. Pitch is taken within -90..90 degrees.
    /// </summary>
    public static (double Heading, double Pitch, double Roll, double Scale) Angles(in Matrix4x4 t)
    {
        double scale = new Vector3(t.M11, t.M12, t.M13).Length();
        if (scale < 1e-9) return (0, 0, 0, 0);
        var up = Vector3.Normalize(new Vector3(t.M21, t.M22, t.M23));
        var fw = Vector3.Normalize(new Vector3(t.M31, t.M32, t.M33));
        // up (world) = (cx sy, cx cy, -sx); forward (world) = (cz sx sy + cy sz, cy cz sx - sy sz, cx cz).
        double x = Math.Asin(Math.Clamp(-up.Z, -1f, 1f));
        double y = Math.Atan2(up.X, up.Y);
        double cx = Math.Cos(x), sy = Math.Sin(y), cy = Math.Cos(y);
        double sz = cy * fw.X - sy * fw.Y;
        double z = Math.Atan2(sz * cx, fw.Z);
        double heading = z * 180 / Math.PI;
        if (heading < 0) heading += 360;
        if (heading >= 360) heading -= 360;
        return (heading, x * 180 / Math.PI, y * 180 / Math.PI, scale);
    }

    /// <summary>Pitch and roll that stand an object's up axis along <paramref name="normal"/> (a slope), in degrees.</summary>
    public static (double Pitch, double Roll) Along(Vector3 normal)
    {
        normal = Vector3.Normalize(normal);
        return (Math.Asin(Math.Clamp(-normal.Z, -1f, 1f)) * 180 / Math.PI, Math.Atan2(normal.X, normal.Y) * 180 / Math.PI);
    }
}
