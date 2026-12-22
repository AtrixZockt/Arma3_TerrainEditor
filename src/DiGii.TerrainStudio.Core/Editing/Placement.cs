using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Editing;

/// <summary>
/// Moving, turning and scaling objects on the ground as Terrain Builder does. Heights are those of the model's
/// own zero point (<see cref="ModelInfo.Center"/>): an object whose zero point sits on the ground stands at
/// height 0, whatever the size of its box.
/// </summary>
public static class Placement
{
    /// <summary>The model's zero point in the world.</summary>
    public static Vector3 ZeroPoint(in Matrix4x4 t, Vector3 center) => Vector3.Transform(-center, t);

    /// <summary>Height of the zero point over the ground beneath it.</summary>
    public static float HeightAboveGround(in Matrix4x4 t, Vector3 center, HeightField heights)
    {
        var z = ZeroPoint(t, center);
        return z.Y - (float)heights.SurfaceHeight(z.X, z.Z);
    }

    /// <summary>Raises or lowers the object so its zero point is <paramref name="height"/> over the ground.</summary>
    public static Matrix4x4 SetHeightAboveGround(in Matrix4x4 t, Vector3 center, float height, HeightField heights)
    {
        var z = ZeroPoint(t, center);
        var r = t;
        r.M42 += (float)heights.SurfaceHeight(z.X, z.Z) + height - z.Y;
        return r;
    }

    /// <summary>
    /// Moves an object by <paramref name="delta"/>. On the ground it keeps its height over the ground (the
    /// vertical part of the delta is then ignored); tilted with the slope it takes the slope where it lands.
    /// </summary>
    public static Matrix4x4 MoveBy(in Matrix4x4 t, Vector3 center, Vector3 delta, HeightField heights, bool onGround, bool tiltWithSlope)
    {
        float height = HeightAboveGround(t, center, heights);
        var r = t;
        r.M41 += delta.X;
        r.M43 += delta.Z;
        if (!onGround) r.M42 += delta.Y;
        if (tiltWithSlope) r = TiltWithGround(r, center, heights);
        if (onGround) r = SetHeightAboveGround(r, center, height, heights);
        return r;
    }

    /// <summary>Stands the object along the ground's slope at its zero point, keeping heading, scale and the zero point.</summary>
    public static Matrix4x4 TiltWithGround(in Matrix4x4 t, Vector3 center, HeightField heights)
    {
        var zero = ZeroPoint(t, center);
        var (heading, _, _, scale) = ObjectRotation.Angles(t);
        var (pitch, roll) = ObjectRotation.Along(heights.Normal(zero.X, zero.Z));
        return WithRotation(t, center, heading, pitch, roll, scale);
    }

    /// <summary>New heading, pitch, roll and scale (Terrain Builder's degrees), turning about the zero point.</summary>
    public static Matrix4x4 WithRotation(in Matrix4x4 t, Vector3 center, double heading, double pitch, double roll, double scale)
    {
        var zero = ZeroPoint(t, center);
        var r = ObjectRotation.Compose(Vector3.Zero, heading, pitch, roll, scale);
        r.Translation = zero + Vector3.Transform(center, r);
        return r;
    }

    /// <summary>Puts the zero point at a place (x and z on the map, y absolute).</summary>
    public static Matrix4x4 WithZeroPoint(in Matrix4x4 t, Vector3 center, Vector3 zero)
    {
        var r = t;
        r.Translation = t.Translation + zero - ZeroPoint(t, center);
        return r;
    }

    /// <summary>
    /// Another model in the place of the one that stands there: its zero point where the old one was, leaning the same
    /// way, turned by <paramref name="turn"/> degrees (clockwise from above), at <paramref name="scale"/>.
    /// </summary>
    public static Matrix4x4 WithModel(in Matrix4x4 t, Vector3 oldCenter, Vector3 newCenter, float turn, float scale)
    {
        var zero = ZeroPoint(t, oldCenter);
        var r = turn == 0 ? t : TurnAbout(t, zero, turn);
        float before = (float)ObjectRotation.Angles(t).Scale;
        if (before > 0 && scale != before) r = ScaleAbout(r, zero, scale / before);
        return WithZeroPoint(r, newCenter, zero);
    }

    /// <summary>Turns about a vertical axis through <paramref name="pivot"/>; positive degrees turn clockwise seen from above, as heading counts.</summary>
    public static Matrix4x4 TurnAbout(in Matrix4x4 t, Vector3 pivot, float degrees)
        => t * Matrix4x4.CreateTranslation(-pivot) * Matrix4x4.CreateRotationY(degrees * MathF.PI / 180f) * Matrix4x4.CreateTranslation(pivot);

    /// <summary>Scales about <paramref name="pivot"/> (all three axes alike, as Arma scales objects).</summary>
    public static Matrix4x4 ScaleAbout(in Matrix4x4 t, Vector3 pivot, float factor)
        => t * Matrix4x4.CreateTranslation(-pivot) * Matrix4x4.CreateScale(factor) * Matrix4x4.CreateTranslation(pivot);
}
