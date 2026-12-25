using System.Numerics;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.Editing;

/// <summary>A point of a measurement.</summary>
/// <param name="On">How high over the sea it was set, on a roof for example; null for on the ground.</param>
public readonly record struct MeasuredPoint(Vector2 At, float? On = null);

/// <summary>What the measuring tool says about a way through points, or about the area they enclose.</summary>
public sealed class Measurement
{
    /// <summary>The steepest part counts over so many metres: a single stone is no slope.</summary>
    public const float SlopeOver = 10;

    private readonly HeightField heights;

    /// <param name="closed">The points enclose an area; the last side goes back to the first one.</param>
    /// <param name="onGround">The way lies on the ground; otherwise it goes straight from point to point, at the heights they were set at.</param>
    public Measurement(IReadOnlyList<MeasuredPoint> points, HeightField heights, bool closed, bool onGround)
    {
        this.heights = heights;
        IsClosed = closed && points.Count > 2;
        OnGround = onGround;
        Points = [.. points.Select(p => p.At)];
        Heights = [.. points.Select(p => HeightOf(p, heights, onGround))];
        After = new float[Points.Length];
        for (int i = 1; i < Points.Length; i++) After[i] = After[i - 1] + Vector2.Distance(Points[i - 1], Points[i]);
        Length = Points.Length < 2 ? 0 : After[^1] + (IsClosed ? Vector2.Distance(Points[^1], Points[0]) : 0);
        if (IsClosed)
        {
            Area = new Zone { Id = 0, Points = Points }.Area;
            Crosses = SidesCross(Points);
            return;
        }
        if (Points.Length < 2) return;
        if (Length < 0.01f) // straight up
        {
            Slanted = Heights.Zip(Heights.Skip(1), (a, b) => MathF.Abs(b - a)).Sum();
            Up = Heights.Zip(Heights.Skip(1), (a, b) => MathF.Max(0, b - a)).Sum();
            Down = Slanted - Up;
            return;
        }

        Profile = MakeProfile();
        var way = onGround ? Profile.Height : Profile.Ground;
        for (int i = 1; i < way.Length; i++)
        {
            float rise = way[i] - way[i - 1], along = Profile.At[i] - Profile.At[i - 1];
            Slanted += MathF.Sqrt(rise * rise + along * along);
            if (rise > 0) Up += rise;
            else Down -= rise;
        }
        Steepest = SteepestOf(Profile.At, way);
    }

    public static float HeightOf(MeasuredPoint p, HeightField heights, bool onGround) => onGround || p.On is null ? heights.SurfaceHeight(p.At.X, p.At.Y) : p.On.Value;

    /// <summary>From one point to the next: as on a map, or through the air when points are not held on the ground.</summary>
    public static float Between(MeasuredPoint a, MeasuredPoint b, HeightField heights, bool onGround)
    {
        float along = Vector2.Distance(a.At, b.At);
        return onGround ? along : MathF.Sqrt(along * along + MathF.Pow(HeightOf(b, heights, false) - HeightOf(a, heights, false), 2));
    }

    public bool IsClosed { get; }
    public bool OnGround { get; }
    public Vector2[] Points { get; }

    /// <summary>How high each point is over the sea.</summary>
    public float[] Heights { get; }

    /// <summary>How far each point is along the way.</summary>
    public float[] After { get; }

    /// <summary>The length of the way as on a map; of an area the way around it.</summary>
    public float Length { get; }

    /// <summary>The length with all its ups and downs.</summary>
    public float Slanted { get; }

    /// <summary>What is said of the way in one number: <see cref="Length"/>, or through the air when it does not lie on the ground.</summary>
    public float Shown => OnGround || IsClosed ? Length : Slanted;

    public float Up { get; }
    public float Down { get; }

    /// <summary>In per cent, over <see cref="SlopeOver"/> metres or the whole of a shorter way.</summary>
    public float Steepest { get; }

    /// <summary>From the first to the last point as the crow flies, and its direction in degrees, clockwise from north.</summary>
    public float Straight => Points.Length < 2 ? 0 : Vector2.Distance(Points[0], Points[^1]);
    public float Heading => Points.Length < 2 ? 0 : (MathF.Atan2(Points[^1].X - Points[0].X, Points[^1].Y - Points[0].Y) * 180 / MathF.PI + 360) % 360;

    public float Rise => Points.Length < 2 ? 0 : Heights[^1] - Heights[0];

    /// <summary>In square metres, as on a map.</summary>
    public double Area { get; }

    /// <summary>Sides of the area cross each other: its size means little then.</summary>
    public bool Crosses { get; }

    /// <summary>The way from start to end: as its height that of the ground, as the ground below the straight line, or the way from point to point.</summary>
    public RoadProfile? Profile { get; }

    private RoadProfile MakeProfile()
    {
        float step = Math.Clamp(Length / 3000, MathF.Min(0.5f, heights.CellSize / 4), 50);
        var (places, at, ground, line) = (new List<Vector2>(), new List<float>(), new List<float>(), new List<float>());
        for (int side = 1; side < Points.Length; side++)
        {
            var (a, b) = (Points[side - 1], Points[side]);
            float length = After[side] - After[side - 1];
            int n = Math.Max(1, (int)MathF.Ceiling(length / step));
            for (int i = side == 1 ? 0 : 1; i <= n; i++)
            {
                float t = i / (float)n, along = After[side - 1] + length * t;
                var p = Vector2.Lerp(a, b, t);
                places.Add(p);
                at.Add(along);
                ground.Add(heights.SurfaceHeight(p.X, p.Y));
                line.Add(OnGround ? float.Lerp(Heights[0], Heights[^1], along / Length) : float.Lerp(Heights[side - 1], Heights[side], t));
            }
        }
        return new([.. places], [.. at], [.. line], [.. ground]);
    }

    private static float SteepestOf(float[] at, float[] height)
    {
        float over = MathF.Min(SlopeOver, at[^1]) - 1e-3f, best = 0;
        for (int i = 0, j = 0; j < at.Length; j++)
        {
            while (i + 1 < j && at[j] - at[i + 1] >= over) i++;
            if (at[j] - at[i] >= over) best = MathF.Max(best, MathF.Abs(height[j] - height[i]) / (at[j] - at[i]) * 100);
        }
        return best;
    }

    /// <summary>A place inside an outline with room around it, for its size to be written there.</summary>
    public static Vector2 MiddleOf(IReadOnlyList<Vector2> points)
    {
        var outline = new Outline([.. points]);
        var origin = points[0];
        double sum = 0, x = 0, y = 0;
        for (int i = 0; i < points.Count; i++)
        {
            var (a, b) = (points[i] - origin, points[(i + 1) % points.Count] - origin);
            double cross = (double)a.X * b.Y - (double)b.X * a.Y;
            (sum, x, y) = (sum + cross, x + (a.X + b.X) * cross, y + (a.Y + b.Y) * cross);
        }
        if (Math.Abs(sum) > 1e-3 && origin + new Vector2((float)(x / (3 * sum)), (float)(y / (3 * sum))) is var centre && outline.Contains(centre)) return centre;
        // Bent round its middle: halfway across the widest part at some height.
        var (best, widest) = ((outline.Min + outline.Max) / 2, 0f);
        for (int k = 1; k < 10; k++)
        {
            float z = float.Lerp(outline.Min.Y, outline.Max.Y, k / 10f);
            var cuts = new List<float>();
            for (int i = 0; i < points.Count; i++)
            {
                var (a, b) = (points[i], points[(i + 1) % points.Count]);
                if (a.Y > z != b.Y > z) cuts.Add(a.X + (b.X - a.X) * (z - a.Y) / (b.Y - a.Y));
            }
            cuts.Sort();
            for (int i = 1; i < cuts.Count; i += 2)
                if (cuts[i] - cuts[i - 1] > widest) (best, widest) = (new((cuts[i] + cuts[i - 1]) / 2, z), cuts[i] - cuts[i - 1]);
        }
        return best;
    }

    private static bool SidesCross(Vector2[] p)
    {
        int n = p.Length;
        for (int i = 0; i < n; i++)
            for (int j = i + 2; j < n; j++)
                if ((j + 1) % n != i && Cross(p[i], p[(i + 1) % n], p[j], p[(j + 1) % n])) return true;
        return false;

        static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d) => Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
        static int Side(Vector2 a, Vector2 b, Vector2 p) => Math.Sign((double)(b.X - a.X) * (p.Y - a.Y) - (double)(b.Y - a.Y) * (p.X - a.X));
    }
}
