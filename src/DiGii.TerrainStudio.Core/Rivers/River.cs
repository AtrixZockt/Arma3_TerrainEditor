using System.Numerics;
using System.Text.Json.Serialization;
using DiGii.TerrainStudio.Areas;
using DiGii.TerrainStudio.Roads;

namespace DiGii.TerrainStudio.Rivers;

/// <summary>A plant or rock a river took out.</summary>
/// <param name="Index">Its place in <see cref="World.TerrainWorld.Objects"/>.</param>
/// <param name="Over">How high over the ground it stood.</param>
public readonly record struct ClearedPlant(int Index, float Over);

/// <summary>What lies in the dry part of a river's bed.</summary>
public enum RiverStones { None, Round, Sharp }

/// <summary>
/// A river: a bed dug along a line. The game's only real water is the sea, so near the coast the bed is dug below it and fills; higher
/// up it is a dry bed with stones. One in <see cref="World.TerrainWorld.Rivers"/> is never changed, only replaced by a changed copy
/// (<see cref="Editing.ChangeRivers"/>), so undo can go back to it.
/// </summary>
public sealed record River
{
    public const float LeastWidth = 1, MostWidth = 400;

    private readonly Vector2[] points = [];
    private readonly float[] widths = [];
    private Vector2[]? line;
    private RiverWay? way;

    /// <summary>What <see cref="Objects.WorldObject.Zone"/> of its stones says; rivers, lines and zones share their numbers.</summary>
    public required int Id { get; init; }
    public string Name { get; init; } = "";

    /// <summary>What it is drawn with (X east, Y north, metres), from either end: the lower one is the mouth.</summary>
    [JsonIgnore]
    public Vector2[] Points
    {
        get => points;
        init { points = value; line = null; way = null; }
    }

    /// <summary>How wide the bed is at each point, in metres.</summary>
    public float[] Widths
    {
        get => widths;
        init { widths = value; way = null; }
    }

    /// <summary>Metres from the ground down to the bed.</summary>
    public float Depth { get; init; } = 1.5f;

    /// <summary>How steep the banks are, in per cent.</summary>
    public float Banks { get; init; } = 45;

    /// <summary>The bed never goes up on its way down: a rise in the ground is cut through.</summary>
    public bool Falls { get; init; } = true;

    /// <summary>The sea comes up the river, so many metres from the mouth.</summary>
    public bool FromSea { get; init; } = true;
    public float Reach { get; init; } = 200;

    /// <summary>How deep the water is at the mouth.</summary>
    public float Deep { get; init; } = 1.5f;

    /// <summary>The surfaces painted on the bed and on the banks, by name; null for none.</summary>
    public string? Bed { get; init; }
    public string? Bank { get; init; }

    /// <summary>Metres beside the bed that get the surface of the banks.</summary>
    public float BankWidth { get; init; } = 4;

    /// <summary>Trees, bushes and rocks are taken out of its way.</summary>
    public bool Clear { get; init; } = true;

    public RiverStones Stones { get; init; } = RiverStones.Round;

    /// <summary>Stones on 100 m of dry bed.</summary>
    public float StonesPer100 { get; init; } = 20;

    /// <summary>It is in the ground. Else only its line and settings are kept.</summary>
    public bool Dug { get; init; } = true;

    // ---- What digging did

    /// <summary>The plants and rocks it took out. They come back when it moves away.</summary>
    [JsonIgnore] public IReadOnlyList<ClearedPlant> Cleared { get; init; } = [];
    [JsonIgnore] public AreaPaint? Paint { get; init; }

    /// <summary>The middle line.</summary>
    [JsonIgnore] public Vector2[] Line => line ??= RoadCurve.Through(Points);
    [JsonIgnore] public float Length => Line.Length < 2 ? 0 : Way.Length;

    /// <summary>The line in short steps with its width, for asking how near something is.</summary>
    [JsonIgnore] public RiverWay Way => way ??= new RiverWay(this);

    /// <summary>Both make the same river, whatever they are called.</summary>
    public bool DigsAs(River o) => Points.AsSpan().SequenceEqual(o.Points) && Widths.AsSpan().SequenceEqual(o.Widths)
        && this with { Name = o.Name, Points = o.Points, Widths = o.Widths, Cleared = o.Cleared, Paint = o.Paint, line = null, way = null } == (o with { line = null, way = null });

    public bool SameAs(River o) => Name == o.Name && DigsAs(o);

    /// <summary>Brings values from a file written by hand or by another version into their ranges.</summary>
    public River Clamped()
    {
        static float Fix(float v, float low, float high, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, low, high) : otherwise;
        float last = Widths is { Length: > 0 } ? Widths[^1] : 12;
        return this with
        {
            Widths = [.. Enumerable.Range(0, Points.Length).Select(i => Fix(i < (Widths?.Length ?? 0) ? Widths![i] : last, LeastWidth, MostWidth, 12))],
            Depth = Fix(Depth, 0.2f, 50, 1.5f), Banks = Fix(Banks, 5, 400, 45), Reach = Fix(Reach, 0, 100_000, 200), Deep = Fix(Deep, 0.2f, 50, 1.5f), BankWidth = Fix(BankWidth, 0, 100, 4),
            StonesPer100 = Fix(StonesPer100, 0, 500, 20), Stones = Enum.IsDefined(Stones) ? Stones : RiverStones.Round,
        };
    }

    /// <summary>The place so many metres along its line, counted from its first point.</summary>
    public Vector2 At(float along) => Lines.ObjectLine.On(Line, along);

    /// <summary>A point more on its line, as wide as the river is there.</summary>
    /// <returns>The river and the number of the point.</returns>
    public (River River, int Point) WithPoint(Vector2 near)
    {
        var at = RoadLines.Nearest(Line, near).At;
        float along = RoadLines.Along(Line, at);
        int k = 1;
        while (k < Points.Length - 1 && RoadLines.Along(Line, Points[k]) < along) k++;
        float a = RoadLines.Along(Line, Points[k - 1]), b = RoadLines.Along(Line, Points[k]);
        float width = float.Lerp(Widths[k - 1], Widths[k], b > a ? Math.Clamp((along - a) / (b - a), 0, 1) : 0);
        return (this with { Points = [.. Points[..k], at, .. Points[k..]], Widths = [.. Widths[..k], MathF.Round(width, 1), .. Widths[k..]] }, k);
    }

    public River Without(int point) => this with { Points = [.. Points[..point], .. Points[(point + 1)..]], Widths = [.. Widths[..point], .. Widths[(point + 1)..]] };
}
