using System.Numerics;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>
/// A fly camera in Arma world axes (X east, Y up, Z north).
/// Yaw is the compass heading in radians (0 = north, π/2 = east); pitch is positive upwards.
/// The projection is reverse-Z with an infinite far plane, so a 40 km view keeps its depth precision.
/// With a <see cref="MapHeight"/> it is the camera of a map instead: it looks along parallel lines, so nothing leans or
/// gets smaller with distance.
/// </summary>
public sealed class Camera
{
    public Vector3 Position { get; set; }
    public float Yaw { get; set; }
    public float Pitch { get; set; }

    /// <summary>Vertical field of view in radians.</summary>
    public float FieldOfView { get; set; } = 60f * MathF.PI / 180f;

    public float Near { get; set; } = 0.25f;

    /// <summary>Metres from the bottom to the top of the picture of a map; 0 for a view with perspective.</summary>
    public float MapHeight { get; set; }

    public bool IsMap => MapHeight > 0;

    /// <summary>How deep a map sees. It looks down from half of that above the sea.</summary>
    private const float MapDepth = 20_000f;

    /// <summary>Turns this into a map with north on top that shows <paramref name="metres"/> from bottom to top around a place.</summary>
    public void LookDown(float x, float z, float metres)
    {
        Yaw = 0;
        Pitch = -MathF.PI / 2;
        MapHeight = metres;
        Position = new Vector3(x, MapDepth / 2, z);
    }

    public Vector3 Forward
    {
        get
        {
            if (IsMap) return -Vector3.UnitY; // exactly: the cosine of a quarter turn is not quite 0
            float cp = MathF.Cos(Pitch);
            return new Vector3(MathF.Sin(Yaw) * cp, MathF.Sin(Pitch), MathF.Cos(Yaw) * cp);
        }
    }

    public Vector3 Right => new(MathF.Cos(Yaw), 0, -MathF.Sin(Yaw));

    public Vector3 Up => Vector3.Cross(Forward, Right);

    /// <summary>Heading in degrees, 0..360, as the game shows it.</summary>
    public float HeadingDegrees
    {
        get
        {
            float d = Yaw * 180f / MathF.PI % 360f;
            return d < 0 ? d + 360f : d;
        }
    }

    public Matrix4x4 View
    {
        get
        {
            if (!IsMap) return Matrix4x4.CreateLookAtLeftHanded(Position, Position + Forward, Vector3.UnitY);
            var (r, u, f, p) = (Right, Up, Forward, Position); // straight down there is no "up" to look at it by
            return new Matrix4x4(
                r.X, u.X, f.X, 0,
                r.Y, u.Y, f.Y, 0,
                r.Z, u.Z, f.Z, 0,
                -Vector3.Dot(r, p), -Vector3.Dot(u, p), -Vector3.Dot(f, p), 1);
        }
    }

    public Matrix4x4 Projection(float aspect)
    {
        if (IsMap)
            return new Matrix4x4(
                2 / (MapHeight * aspect), 0, 0, 0,
                0, 2 / MapHeight, 0, 0,
                0, 0, -1 / MapDepth, 0,
                0, 0, 1, 1);
        float f = 1f / MathF.Tan(FieldOfView / 2);
        return new Matrix4x4(
            f / aspect, 0, 0, 0,
            0, f, 0, 0,
            0, 0, 0, 1,
            0, 0, Near, 0);
    }

    public Matrix4x4 ViewProjection(float aspect) => View * Projection(aspect);

    /// <summary>Clamp pitch so the view never flips over the poles.</summary>
    public void ClampPitch() => Pitch = Math.Clamp(Pitch, -1.55f, 1.55f);

    /// <summary>Where the ray through a pixel starts: the camera itself, or on a map the point above what the pixel shows.</summary>
    public Vector3 RayOrigin(float pixelX, float pixelY, float width, float height)
    {
        if (!IsMap) return Position;
        float metres = MapHeight / height;
        return Position + Right * ((pixelX - width / 2) * metres) + Up * ((height / 2 - pixelY) * metres);
    }

    /// <summary>How many metres one pixel covers at a place, in a picture <paramref name="viewHeight"/> pixels high.</summary>
    public float MetersPerPixel(Vector3 at, float viewHeight) =>
        IsMap ? MapHeight / viewHeight : MathF.Max(Vector3.Distance(Position, at), Near * 4) * MathF.Tan(FieldOfView / 2) * 2 / viewHeight;

    /// <summary>Direction of the ray through a pixel of a viewport of the given size.</summary>
    public Vector3 RayDirection(float pixelX, float pixelY, float width, float height)
    {
        if (IsMap) return Forward;
        float aspect = width / height;
        float f = 1f / MathF.Tan(FieldOfView / 2);
        float nx = 2 * pixelX / width - 1;
        float ny = 1 - 2 * pixelY / height;
        var dir = Right * (nx * aspect / f) + Up * (ny / f) + Forward;
        return Vector3.Normalize(dir);
    }

    /// <summary>Screen position of a world point, or null when it is behind the camera.</summary>
    public Vector2? WorldToScreen(Vector3 world, float width, float height)
    {
        var clip = Vector4.Transform(new Vector4(world, 1), ViewProjection(width / height));
        if (clip.W <= 1e-4f) return null;
        return new Vector2((clip.X / clip.W * 0.5f + 0.5f) * width, (0.5f - clip.Y / clip.W * 0.5f) * height);
    }

    /// <summary>Looks at a point from a given heading, downward angle and distance.</summary>
    public void LookAt(Vector3 target, float yaw, float pitch, float distance)
    {
        Yaw = yaw;
        Pitch = pitch;
        Position = target - Forward * distance;
    }
}

/// <summary>The side planes and near plane of a view, for culling boxes.</summary>
internal readonly struct Frustum
{
    private readonly Vector4[] planes;

    public Frustum(Matrix4x4 m)
    {
        // Row-vector convention: clip = v * M, so clip.x uses the first column.
        var c1 = new Vector4(m.M11, m.M21, m.M31, m.M41);
        var c2 = new Vector4(m.M12, m.M22, m.M32, m.M42);
        var c3 = new Vector4(m.M13, m.M23, m.M33, m.M43);
        var c4 = new Vector4(m.M14, m.M24, m.M34, m.M44);
        planes = new[] { c4 + c1, c4 - c1, c4 + c2, c4 - c2, c4 - c3 }; // reverse-Z: near is z <= w
        for (int i = 0; i < planes.Length; i++)
            planes[i] /= new Vector3(planes[i].X, planes[i].Y, planes[i].Z).Length(); // unit normals, for the sphere test
    }

    public bool IntersectsSphere(Vector3 centre, float radius)
    {
        foreach (var p in planes)
            if (p.X * centre.X + p.Y * centre.Y + p.Z * centre.Z + p.W < -radius)
                return false;
        return true;
    }

    public bool Intersects(Vector3 min, Vector3 max)
    {
        foreach (var p in planes)
        {
            // The box corner furthest along the plane normal.
            var v = new Vector3(p.X >= 0 ? max.X : min.X, p.Y >= 0 ? max.Y : min.Y, p.Z >= 0 ? max.Z : min.Z);
            if (p.X * v.X + p.Y * v.Y + p.Z * v.Z + p.W < 0)
                return false;
        }
        return true;
    }
}
