using System.Numerics;

namespace DiGii.TerrainStudio.Editing;

/// <summary>
/// Lines on the map, <paramref name="Every"/> so many metres, that moved objects are set on where they cross. Places are x (east) and z (north).
/// </summary>
/// <param name="Origin">A place where two lines cross.</param>
/// <param name="Degrees">How far the lines are turned, clockwise from above as headings count.</param>
public readonly record struct MoveGrid(Vector2 Origin, float Every, float Degrees)
{
    /// <summary>The direction of an object's right side when it has the grid's heading.</summary>
    public Vector2 Right { get { var (s, c) = MathF.SinCos(Degrees * MathF.PI / 180); return new(c, -s); } }
    public Vector2 Front { get { var (s, c) = MathF.SinCos(Degrees * MathF.PI / 180); return new(s, c); } }

    /// <summary>A place counted in lines: whole numbers lie on one.</summary>
    public Vector2 InLines(Vector2 p) => new Vector2(Vector2.Dot(p - Origin, Right), Vector2.Dot(p - Origin, Front)) / Every;
    public Vector2 At(Vector2 lines) => Origin + (Right * lines.X + Front * lines.Y) * Every;

    /// <summary>The nearest crossing.</summary>
    public Vector2 Nearest(Vector2 p)
    {
        var n = InLines(p);
        return At(new(MathF.Round(n.X), MathF.Round(n.Y)));
    }

    /// <summary>The nearest place on the way from <paramref name="p"/> along <paramref name="direction"/> where it meets a line that runs across it.</summary>
    public Vector2 NearestAlong(Vector2 p, Vector2 direction)
    {
        var d = Vector2.Normalize(direction);
        var n = InLines(p);
        float right = Vector2.Dot(d, Right), front = Vector2.Dot(d, Front);
        bool byRight = MathF.Abs(right) >= MathF.Abs(front);
        float lines = byRight ? n.X : n.Y;
        return p + d * ((MathF.Round(lines) - lines) * Every / (byRight ? right : front));
    }
}
