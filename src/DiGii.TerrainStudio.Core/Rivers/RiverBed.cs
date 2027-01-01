using System.Numerics;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Rivers;

/// <summary>A river's middle line every 2 m, with half the width of its bed there.</summary>
public sealed class RiverWay
{
    public const float Station = 2;
    private readonly RoadBed.SegmentIndex near;

    public RiverWay(River river)
    {
        (At, Along) = RoadCurve.Every(river.Line, Station);
        var at = river.Points.Select(p => RoadLines.Along(river.Line, p)).ToArray();
        // A line that comes back to itself could find a later point earlier; the order of the points holds.
        for (int i = 1; i < at.Length; i++) at[i] = MathF.Max(at[i], at[i - 1]);
        at[^1] = Along[^1];
        Half = new float[At.Length];
        for (int k = 0, i = 1; k < At.Length; k++)
        {
            while (i < at.Length - 1 && at[i] < Along[k]) i++;
            float t = at[i] > at[i - 1] ? Math.Clamp((Along[k] - at[i - 1]) / (at[i] - at[i - 1]), 0, 1) : 0;
            Half[k] = float.Lerp(river.Widths[i - 1], river.Widths[i], t) / 2;
        }
        MostHalf = Half.Max();
        near = new(At, MostHalf + 60);
        (Low, High) = (At.Aggregate(Vector2.Min), At.Aggregate(Vector2.Max));
    }

    public Vector2[] At { get; }

    /// <summary>Metres from the first point.</summary>
    public float[] Along { get; }
    public float[] Half { get; }
    public float MostHalf { get; }
    public float Length => Along[^1];
    public Vector2 Low { get; }
    public Vector2 High { get; }

    /// <summary>The nearest piece of the line, when it is not much farther away than the bed is wide.</summary>
    public (float Distance, int Index, float Part)? Nearest(Vector2 p) => near.Nearest(p);

    /// <summary>How far a place lies from the edge of the bed: below 0 in it. Infinite far away.</summary>
    public float FromEdge(Vector2 p) => Nearest(p) is { } n ? n.Distance - float.Lerp(Half[n.Index], Half[n.Index + 1], n.Part) : float.PositiveInfinity;

    /// <summary>A place lies in the bed or not farther beside it than that.</summary>
    public bool Covers(Vector2 p, float beside)
    {
        float reach = MostHalf + beside;
        return p.X >= Low.X - reach && p.Y >= Low.Y - reach && p.X <= High.X + reach && p.Y <= High.Y + reach && FromEdge(p) <= beside;
    }

    /// <summary>To the right of the line's way, at one of its steps.</summary>
    public Vector2 Side(int k)
    {
        var d = At[Math.Min(k + 1, At.Length - 1)] - At[Math.Max(k - 1, 0)];
        float l = d.Length();
        return l < 1e-4f ? Vector2.UnitX : new Vector2(d.Y, -d.X) / l;
    }
}

/// <summary>
/// How high a river's bed runs on a given ground: below the sea as far up as the sea is to come, above that so deep under the ground
/// that it never climbs on its way down.
/// </summary>
public sealed class RiverBed
{
    /// <summary>A dry bed stays this far over the sea, so no puddles lie in it.</summary>
    private const float Dry = 0.1f;

    /// <summary>How steeply the bed climbs at most where the water ends, in metres per metre.</summary>
    private const float Climb = 0.15f;

    private const float MostBank = 150;

    private RiverBed() { }

    public required River River { get; init; }
    public RiverWay Way => River.Way;

    /// <summary>The bed's height at each step of <see cref="Way"/>, and the ground's over the middle line.</summary>
    public required float[] Height { get; init; }
    public required float[] Ground { get; init; }

    /// <summary>The line was drawn downstream: its last point is the mouth.</summary>
    public required bool MouthIsLast { get; init; }

    public float Length => Way.Length;

    /// <summary>So many metres from the mouth lie below the sea; 0 when none do.</summary>
    public float Wet { get; private init; }

    public float AlongFromMouth(float along) => MouthIsLast ? Length - along : along;
    public int Mouth => MouthIsLast ? Height.Length - 1 : 0;
    public int Source => MouthIsLast ? 0 : Height.Length - 1;

    /// <summary>How deep the bed is cut in at most, and where.</summary>
    public (float Depth, int At) Deepest => Enumerable.Range(0, Height.Length).Select(k => (Ground[k] - Height[k], k)).MaxBy(d => d.Item1);

    /// <summary>The place at which the water ends.</summary>
    public Vector2 WaterEnd => Lines.ObjectLine.On(River.Line, AlongFromMouth(Wet));

    /// <param name="ground">The ground without rivers and roads.</param>
    public static RiverBed Of(River river, HeightField ground)
    {
        var way = river.Way;
        int n = way.At.Length;
        float At(Vector2 p) => ground.Sample(Math.Clamp(p.X, 0, ground.SizeX), Math.Clamp(p.Y, 0, ground.SizeZ));
        var middle = way.At.Select(At).ToArray();
        bool last = middle[^1] <= middle[0] + 0.01f;
        float FromMouth(int k) => last ? way.Length - way.Along[k] : way.Along[k];

        // Level from bank to bank: what counts is the lowest ground across.
        var low = new float[n];
        for (int k = 0; k < n; k++)
        {
            var side = way.Side(k);
            low[k] = middle[k];
            foreach (float s in (float[])[-1, -0.5f, 0.5f, 1]) low[k] = MathF.Min(low[k], At(way.At[k] + side * (way.Half[k] * s)));
        }
        var bed = Smoothed(low, 5);
        for (int k = 0; k < n; k++) bed[k] = MathF.Max(bed[k] - river.Depth, Dry);
        if (river.Falls)
            for (int i = 1; i < n; i++)
            {
                int k = last ? i : n - 1 - i, above = last ? k - 1 : k + 1;
                bed[k] = MathF.Min(bed[k], bed[above]);
            }

        float wet = river.FromSea ? MathF.Min(river.Reach, way.Length) : 0;
        if (wet > 0)
        {
            // Where the sea goes up all of it, it is a channel and does not rise to an end.
            float rise = wet >= way.Length ? 0 : MathF.Min(60, wet * 0.5f);
            for (int k = 0; k < n; k++)
            {
                float s = FromMouth(k);
                if (s >= wet && wet < way.Length) { bed[k] = MathF.Min(bed[k], Dry + (s - wet) * Climb); continue; }
                float t = rise > 0 ? Math.Clamp((s - (wet - rise)) / rise, 0, 1) : 0;
                bed[k] = -river.Deep * (1 - t * t);
            }
        }
        return new() { River = river, Height = bed, Ground = middle, MouthIsLast = last, Wet = wet };
    }

    /// <summary>What the river makes of a place whose ground lies at a height: how high it is then, and how much of the ground below still counts (0 in the bed, 1 beyond the banks).</summary>
    /// <param name="reach"><see cref="Reach"/>: there the bank has to be up at the ground, also on a hillside steeper than it is.</param>
    /// <param name="n">The piece of <see cref="Way"/> nearest to the place.</param>
    public (float Height, float Keep) Cut((float Distance, int Index, float Part) n, float ground, float cell, float reach)
    {
        float Mix(float[] v) => float.Lerp(v[n.Index], v[n.Index + 1], n.Part);
        // At least as wide as the samples lie apart, or the bed would have gaps.
        float half = MathF.Max(Mix(Way.Half), cell * 0.75f), bed = Mix(Height), beside = MathF.Max(0, n.Distance - half), slope = River.Banks / 100;
        float target = bed + beside * slope;
        if (target >= ground + Soft) return (ground, 1);
        float h = Math.Clamp(0.5f + 0.5f * (ground - target) / Soft, 0, 1); // 1 where the river decides
        float made = MathF.Min(ground, float.Lerp(ground, target, h) - Soft * h * (1 - h));
        float bank = ground - bed > 0.01f ? (ground - bed) / slope : 0;
        float keep = beside <= 0 ? 1 - h : Math.Clamp(MathF.Max(1 - h, bank > 0 ? beside / bank : 1), 0, 1);
        float end = Math.Clamp((beside / MathF.Max(1, reach - half) - 0.6f) / 0.4f, 0, 1);
        end = end * end * (3 - 2 * end);
        return (float.Lerp(made, ground, end), float.Lerp(keep, 1, end));
    }

    private const float Soft = 0.4f; // metres over which the top of a bank is rounded

    /// <summary>How far from its middle line the river can reach.</summary>
    public float Reach(float cell)
    {
        float most = 0;
        for (int k = 0; k < Height.Length; k++) most = MathF.Max(most, Ground[k] - Height[k]);
        return MathF.Max(Way.MostHalf, cell) + MathF.Min(MostBank, (most + 3) / (River.Banks / 100)) + 2 * cell;
    }

    private static float[] Smoothed(float[] v, int reach)
    {
        var made = new float[v.Length];
        for (int i = 0; i < v.Length; i++)
        {
            float sum = 0;
            int n = 0;
            for (int k = Math.Max(0, i - reach); k <= Math.Min(v.Length - 1, i + reach); k++) { sum += v[k]; n++; }
            made[i] = sum / n;
        }
        return made;
    }
}
