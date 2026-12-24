using System.Numerics;
using System.Text.Json.Serialization;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Lines;

/// <summary>A line that runs beside a road and goes along with it when the road is moved.</summary>
/// <param name="Side">1 = to the right of the road's way, -1 = to the left.</param>
/// <param name="From">Metres along the road at which the line begins.</param>
/// <param name="To">Where it ends; null = with the road.</param>
public sealed record LineFollow(int Road, int Side, float From = 0, float? To = null);

/// <summary>
/// Objects set along a line: a wall, a power line, a row of trees. One in <see cref="World.TerrainWorld.Lines"/> is never changed,
/// only replaced by a changed copy (<see cref="Editing.ChangeLines"/>), so undo can go back to it.
/// </summary>
public sealed record ObjectLine
{
    private readonly string? into;

    /// <summary>What <see cref="WorldObject.Zone"/> of its objects says; lines and zones share their numbers.</summary>
    public required int Id { get; init; }

    public string Name { get; init; } = "";

    /// <summary>The corners on the map (X east, Y north, metres). Of a line that follows a road the way beside it, as last worked out.</summary>
    [JsonIgnore] public Vector2[] Points { get; init; } = [];

    /// <summary>It ends where it starts.</summary>
    public bool Closed { get; init; }

    public LineRecipe Recipe { get; init; } = new();
    public IReadOnlyList<LineGap> Gaps { get; init; } = [];
    public LineFollow? Follow { get; init; }

    /// <summary>The same number always gives the same row of trees.</summary>
    public ulong Seed { get; init; } = 1;

    /// <summary>The object layer its objects go into, by name.</summary>
    public string? Into
    {
        get => Target?.Name ?? into;
        init { into = value; Target = null; }
    }

    /// <summary>The object layer itself once it is known, so renaming it does not lose it.</summary>
    [JsonIgnore] public ObjectLayer? Target { get; init; }

    /// <summary>The plants and rocks it took out: indices, only while the terrain is open. They come back when it moves away.</summary>
    [JsonIgnore] public IReadOnlyList<int> Cleared { get; init; } = [];

    /// <summary>Poles with wires have two ends; walls and rows can run in a ring.</summary>
    [JsonIgnore] public bool IsRing => Closed && Follow is null && Points.Length > 2 && Recipe.Kind != LineKind.Wired;

    /// <summary>The line the objects are set along.</summary>
    [JsonIgnore] public Vector2[] Way => IsRing ? [.. Points, Points[0]] : Points;

    /// <summary>The points to take hold of: the corners, or beside a road the two ends.</summary>
    [JsonIgnore] public Vector2[] Handles => Follow is null || Points.Length < 2 ? Points : [Points[0], Points[^1]];

    [JsonIgnore] public float Length => Way is var w ? w.Zip(w.Skip(1), Vector2.Distance).Sum() : 0;

    /// <summary>Both give the same objects in the same places.</summary>
    public bool SetsAs(ObjectLine o) => Closed == o.Closed && Seed == o.Seed && Follow == o.Follow && Recipe.SameAs(o.Recipe) && Gaps.SequenceEqual(o.Gaps)
        && string.Equals(Into, o.Into, StringComparison.OrdinalIgnoreCase) && Points.AsSpan().SequenceEqual(o.Points);

    public bool SameAs(ObjectLine o) => Id == o.Id && Name == o.Name && Recipe.Name == o.Recipe.Name && SetsAs(o);

    /// <summary>The line through other corners. Its openings keep their distance from the corner before them.</summary>
    public ObjectLine Moved(Vector2[] points)
    {
        var after = this with { Points = points };
        if (Gaps.Count == 0 || points.Length != Points.Length) return after with { Gaps = Placed(after.Way) };
        var (was, now) = (Way, after.Way);
        return after with
        {
            Gaps = [.. Gaps.Select(g =>
            {
                float old = 0, start = 0;
                for (int i = 1; i < was.Length; i++)
                {
                    float before = Vector2.Distance(was[i - 1], was[i]), length = Vector2.Distance(now[i - 1], now[i]);
                    if (g.At <= old + before || i == was.Length - 1) return g with { At = start + Math.Clamp(g.At - old, 0, length) };
                    (old, start) = (old + before, start + length);
                }
                return g;
            })],
        };
    }

    /// <summary>The openings at the places on another way that are nearest to where they are.</summary>
    private IReadOnlyList<LineGap> Placed(Vector2[] way)
    {
        if (Gaps.Count == 0 || way.Length < 2 || Way.Length < 2) return Gaps;
        var was = Way;
        return [.. Gaps.Select(g => g with { At = Roads.RoadLines.Along(way, On(was, g.At)) })];
    }

    /// <summary>The place so many metres along a line.</summary>
    public static Vector2 On(IReadOnlyList<Vector2> way, float at)
    {
        for (int i = 1; i < way.Count; i++)
        {
            float l = Vector2.Distance(way[i - 1], way[i]);
            if (at <= l || i == way.Count - 1) return l > 0 ? Vector2.Lerp(way[i - 1], way[i], Math.Clamp(at / l, 0, 1)) : way[i];
            at -= l;
        }
        return way[0];
    }
}

/// <summary>
/// Sides of a wall as long as whole pieces of it: a corner that is moved goes to the nearest place where the pieces fill its sides
/// exactly, so none has to reach into the next.
/// </summary>
/// <param name="Whole">Length of a piece.</param>
/// <param name="Short">Length of the shorter piece that may end a side, or 0.</param>
public readonly record struct WholePieces(float Whole, float Short)
{
    /// <summary>The lengths about <paramref name="wanted"/> that whole pieces make, beside <paramref name="gates"/> metres of gates.</summary>
    private IEnumerable<float> About(float wanted, float gates)
    {
        int n = (int)MathF.Floor((wanted - gates) / Whole);
        for (int k = Math.Max(0, n - 1); k <= Math.Max(0, n) + 1; k++)
        {
            if (k > 0) yield return k * Whole + gates;
            if (Short > 0) yield return k * Whole + Short + gates;
        }
    }

    public float Nearest(float wanted, float gates = 0) => About(wanted, gates).MinBy(l => MathF.Abs(l - wanted));

    /// <summary>Where a corner goes that is wanted at a place.</summary>
    /// <param name="before">The corner before it, or null, and the width of the gates on the way there.</param>
    /// <param name="after">The same for the corner after it.</param>
    public Vector2 Corner(Vector2 wanted, (Vector2 At, float Gates)? before, (Vector2 At, float Gates)? after)
    {
        if (Whole < 0.5f) return wanted;
        var lengths = this;
        if ((before ?? after) is not var (one, gates)) return wanted;
        if (before is null || after is not var (two, gatesAfter)) return OnRay(one, gates);

        // Both sides at once: where two circles around the neighbours meet. Where the line hardly bends that can be far off; then one side has to do.
        Vector2? found = null;
        float best = Whole * 0.6f, apart = Vector2.Distance(one, two);
        if (apart > 0.1f)
            foreach (float a in About(Vector2.Distance(one, wanted), gates))
                foreach (float b in About(Vector2.Distance(two, wanted), gatesAfter))
                {
                    float x = (a * a - b * b + apart * apart) / (2 * apart), high = a * a - x * x;
                    if (high < 0) continue;
                    var along = (two - one) / apart;
                    var side = new Vector2(-along.Y, along.X) * MathF.Sqrt(high);
                    foreach (var p in new[] { one + along * x + side, one + along * x - side })
                        if (Vector2.Distance(p, wanted) is var d && d < best) (best, found) = (d, p);
                }
        return found ?? OnRay(one, gates);

        Vector2 OnRay(Vector2 from, float open)
        {
            var d = wanted - from;
            float l = d.Length();
            return l < 0.1f ? wanted : from + d / l * lengths.Nearest(l, open);
        }
    }
}
