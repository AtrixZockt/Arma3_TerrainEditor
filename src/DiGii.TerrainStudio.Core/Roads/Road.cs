using System.Numerics;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Roads;

/// <summary>
/// A road of the terrain. One in <see cref="World.TerrainWorld.RoadList"/> is never changed, only replaced by a changed
/// copy (<see cref="Editing.ChangeRoads"/>), so undo can go back to it.
/// </summary>
public sealed record Road
{
    private readonly Vector2[] points = [];
    private readonly bool smooth;
    private Vector2[]? line, handles;
    private bool handlesSmooth;

    public required int Id { get; init; }
    public string Name { get; init; } = "";

    /// <summary>What to call it on the screen: many roads of a shapefile have no name.</summary>
    public string Title => Name.Length > 0 ? Name : Tr("Road ") + Id;

    /// <summary>The number of its kind in roadslib.cfg.</summary>
    public int Type { get; init; } = 3;

    /// <summary>The ORDER of roads.shp: which road is drawn over which.</summary>
    public int Order { get; init; }

    /// <summary>What it is drawn with; or, when it is not <see cref="Smooth"/>, the line itself, as a shapefile has it.</summary>
    public required Vector2[] Points
    {
        get => points;
        init { points = value; line = handles = null; }
    }

    /// <summary>The road runs in a smooth curve through its points.</summary>
    public bool Smooth
    {
        get => smooth;
        init { smooth = value; line = handles = null; }
    }

    /// <summary>The ground is fitted to it.</summary>
    public bool Fit { get; init; }
    public BedSettings Bed { get; init; } = new();

    /// <summary>Trees, bushes and rocks are taken off it and <see cref="Beside"/> metres beside its edge.</summary>
    public bool Clear { get; init; }
    public float Beside { get; init; } = 1.5f;

    /// <summary>The surface painted below it and <see cref="PaintBeside"/> metres beside its edge; null for none.</summary>
    public string? Paint { get; init; }
    public float PaintBeside { get; init; } = 1.5f;

    /// <summary>The objects it took out: indices, only while the terrain is open. They come back when it moves away.</summary>
    public IReadOnlyList<int> Cleared { get; init; } = [];

    /// <summary>The pixels of the mask it painted, with what was there before; only while the terrain is open.</summary>
    public IReadOnlyDictionary<int, byte> Painted { get; init; } = new Dictionary<int, byte>();

    /// <summary>The middle line, as roads.shp holds it.</summary>
    public Vector2[] Line => line ??= Smooth ? RoadCurve.Through(Points) : Points;

    /// <summary>The points to take hold of. A road from a shapefile has far more than one can work with: the few that make the same line.</summary>
    public Vector2[] Handles
    {
        get
        {
            if (Smooth) return Points;
            if (handles is null)
            {
                var (few, curve) = RoadCurve.Fewest(Points, 0.4f);
                handlesSmooth = curve; // first: another thread may be waiting for the points
                handles = few;
            }
            return handles;
        }
    }

    /// <summary>False as long as <see cref="Handles"/> takes its time: a long road of a shapefile, asked for the first time.</summary>
    public bool HasHandles => Smooth || handles is not null || Points.Length < 60;

    /// <summary>Whether both are set the same way; what they took out or painted does not count.</summary>
    public bool SameAs(Road o) => Id == o.Id && Name == o.Name && Type == o.Type && Order == o.Order && Smooth == o.Smooth && Fit == o.Fit && Bed == o.Bed && Clear == o.Clear
        && Beside == o.Beside && Paint == o.Paint && PaintBeside == o.PaintBeside && Points.AsSpan().SequenceEqual(o.Points);

    /// <summary>The road drawn with other points. One from a shapefile becomes one drawn with <see cref="Handles"/>.</summary>
    public Road With(Vector2[] through)
    {
        _ = Handles;
        return this with { Points = through, Smooth = Smooth || handlesSmooth || through.Length < 3 };
    }

    public float Length => Line.Zip(Line.Skip(1), Vector2.Distance).Sum();
}

/// <summary>Finds places on lines and joins roads.</summary>
public static class RoadLines
{
    /// <summary>The place on a line nearest to a point, how far it is away, and the piece of the line it lies on.</summary>
    public static (Vector2 At, float Distance, int Index) Nearest(IReadOnlyList<Vector2> line, Vector2 p)
    {
        var (found, best, index) = (line[0], float.MaxValue, 0);
        for (int i = 1; i < line.Count; i++)
        {
            var (a, ab) = (line[i - 1], line[i] - line[i - 1]);
            float l = ab.LengthSquared();
            var at = a + ab * (l > 0 ? Math.Clamp(Vector2.Dot(p - a, ab) / l, 0, 1) : 0);
            float d = Vector2.DistanceSquared(p, at);
            if (d < best) (found, best, index) = (at, d, i - 1);
        }
        return (found, MathF.Sqrt(best), index);
    }

    /// <summary>How far along a line the place nearest to a point lies.</summary>
    public static float Along(IReadOnlyList<Vector2> line, Vector2 p)
    {
        var (at, _, index) = Nearest(line, p);
        float so = 0;
        for (int i = 1; i <= index; i++) so += Vector2.Distance(line[i - 1], line[i]);
        return so + Vector2.Distance(line[index], at);
    }

    /// <summary>Both roads a road becomes when it is cut at the place nearest to a point; null too close to an end.</summary>
    public static (Road First, Road Second)? Cut(Road road, Vector2 at, int id)
    {
        var line = road.Line;
        float along = Along(line, at), length = road.Length;
        if (along < 2 || length - along < 2) return null;
        var place = Nearest(line, at).At;
        // The points before and after the place; one that is all but at it is the place itself.
        var before = new List<Vector2>();
        var after = new List<Vector2>();
        foreach (var p in road.Points)
        {
            float a = Along(line, p);
            if (a < along - 1) before.Add(p);
            else if (a > along + 1) after.Add(p);
        }
        before.Add(place);
        after.Insert(0, place);
        // A curve drawn anew from the cut on would swing another way: more points of the old one hold it.
        if (road.Smooth)
        {
            var (every, far) = RoadCurve.Every(line, 1);
            before = [.. RoadCurve.Fitted([.. every.Where((_, k) => far[k] < along - 0.1f), place], before, 0.3f) ?? [.. before]];
            after = [.. RoadCurve.Fitted([place, .. every.Where((_, k) => far[k] > along + 0.1f)], after, 0.3f) ?? [.. after]];
        }
        return (road with { Points = [.. before] }, road with { Id = id, Points = [.. after], Painted = new Dictionary<int, byte>() });
    }
}
