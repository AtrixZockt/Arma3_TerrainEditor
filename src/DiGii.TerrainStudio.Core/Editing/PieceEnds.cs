using System.Globalization;
using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>
/// Joins walls, fences, piers, rails and pavements end to end. Arma's models carry no points for that. How long a piece
/// counts is what the game's own maps say, where they do (piece-lengths.tsv: stones at the end of a wall reach into the
/// next piece, so it counts 8.00 m and not the 8.51 m it is long); otherwise it is as long as what is drawn of it.
/// </summary>
/// <param name="surface">The faces of a model by its number; null while they are not known.</param>
public sealed class PieceEnds(TerrainWorld world, ObjectIndex index, Func<int, ModelSurface?> surface)
{
    /// <summary>Of more pieces than this moved at once none are joined.</summary>
    private const int MostPieces = 100;

    /// <summary>The two ends in the model's axes, at the height of its zero point.</summary>
    public readonly record struct Ends(Vector3 A, Vector3 B)
    {
        public float Length => Vector3.Distance(A, B);
        public Ends In(in Matrix4x4 t) => new(Vector3.Transform(A, t), Vector3.Transform(B, t));
    }

    private static readonly Lazy<Dictionary<string, float>> Lengths = new(() =>
    {
        using var reader = new StreamReader(typeof(PieceEnds).Assembly.GetManifestResourceStream("piece-lengths.tsv")!);
        return reader.ReadToEnd().Split('\n').Select(l => l.TrimEnd('\r').Split('\t')).Where(l => l.Length == 2)
            .ToDictionary(l => l[0], l => float.Parse(l[1], CultureInfo.InvariantCulture), StringComparer.OrdinalIgnoreCase);
    });

    private static readonly string[] Names = ["wall", "fence", "barrier", "pier", "quay", "rail", "kerb", "pipe", "conveyor", "track", "pavement", "sidewalk", "canal"];

    /// <summary>How far apart the game's maps set a piece from the next; null for one they do not have in rows.</summary>
    public static float? MeasuredLength(string path) => Lengths.Value.TryGetValue(ModelLibrary.Normalize(path), out float l) ? l : null;

    /// <summary>A model that is set in rows, as far as its path and size tell.</summary>
    public static bool IsPiece(ModelInfo m)
    {
        if (MeasuredLength(m.Path) is not null) return true;
        if (!m.HasBounds || m.Category is ObjectCategory.Tree or ObjectCategory.Bush or ObjectCategory.Rock) return false;
        var size = m.BoundsMax!.Value - m.BoundsMin!.Value;
        float length = MathF.Max(size.X, size.Z), width = MathF.Min(size.X, size.Z);
        return length is > 1 and < 80 && length > 2 * width && (m.Category == ObjectCategory.Wall || Names.Any(n => m.Name.Contains(n, StringComparison.OrdinalIgnoreCase)));
    }

    public static Ends? Of(ModelInfo m, ModelSurface? drawn)
    {
        if (drawn is null || !IsPiece(m)) return null;
        var size = drawn.Max - drawn.Min;
        bool alongX = size.X >= size.Z;
        float half = (MeasuredLength(m.Path) ?? (alongX ? size.X : size.Z)) / 2, height = -(m.Center?.Y ?? 0);
        var middle = (drawn.Min + drawn.Max) / 2;
        return alongX ? new Ends(new(middle.X - half, height, drawn.Middle.Y), new(middle.X + half, height, drawn.Middle.Y))
            : new Ends(new(drawn.Middle.X, height, middle.Z - half), new(drawn.Middle.X, height, middle.Z + half));
    }

    private Ends? EndsOf(int k)
    {
        var o = world.Objects[k];
        if (o.Deleted || (uint)o.Layer < (uint)world.Layers.Count && !world.Layers[o.Layer].Visible) return null;
        var m = world.Models[o.ModelIndex];
        return IsPiece(m) ? Of(m, surface(o.ModelIndex))?.In(o.Transform) : null;
    }

    /// <summary>
    /// How far moved objects have to go on so that one of their ends meets the end of a piece that stands; null when none is
    /// nearer than <paramref name="reach"/>. The height is that between the two zero points.
    /// </summary>
    /// <param name="moved">The moved objects with the place each would have now.</param>
    public Vector3? Join(IReadOnlyList<(int Object, Matrix4x4 At)> moved, IReadOnlySet<int> objects, float reach)
    {
        var mine = moved.Take(MostPieces * 10).Where(m => IsPiece(world.Models[world.Objects[m.Object].ModelIndex])).Take(MostPieces + 1).ToList();
        if (mine.Count is 0 or > MostPieces) return null;
        float best = reach;
        Vector3? by = null;
        foreach (var (k, at) in mine)
        {
            if (Of(world.Models[world.Objects[k].ModelIndex], surface(world.Objects[k].ModelIndex)) is not { } own) continue;
            var ends = own.In(at);
            foreach (var end in new[] { ends.A, ends.B })
                index.Near(end.X, end.Z, reach, n =>
                {
                    if (objects.Contains(n) || EndsOf(n) is not { } other) return true;
                    foreach (var e in new[] { other.A, other.B })
                    {
                        var d = e - end;
                        float far = new Vector2(d.X, d.Z).Length();
                        if (far < best && MathF.Abs(d.Y) < 3) { best = far; by = d; }
                    }
                    return true;
                });
        }
        return by;
    }

    /// <summary>
    /// Where a new piece near <paramref name="at"/> goes on in line with one that stands, turned as that one is; null when
    /// none is near or something stands there already. The piece's height is that of the other.
    /// </summary>
    public (Matrix4x4 At, int After)? Continue(int model, in Matrix4x4 now, Vector3 at, IReadOnlySet<int> objects)
    {
        var m = world.Models[model];
        if (Of(m, surface(model)) is not { } own) return null;
        float scale = ObjectPicker.Scale(now), length = own.Length * scale, best = MathF.Max(1, length * 0.35f);
        (Vector3 End, Vector3 Out, int After)? found = null;
        var near = new List<(int Object, Ends Ends)>();
        index.Near(at.X, at.Z, length + 1, n =>
        {
            if (!objects.Contains(n) && EndsOf(n) is { } e) near.Add((n, e));
            return true;
        });
        foreach (var (n, e) in near)
            foreach (var (end, other) in new[] { (e.A, e.B), (e.B, e.A) })
            {
                var along = Flat(end - other);
                var middle = end + along * (length / 2);
                float far = Flat(middle - at, unit: false).Length();
                if (far >= best || MathF.Abs(end.Y - at.Y) > 4) continue;
                if (near.Any(x => Flat((x.Ends.A + x.Ends.B) / 2 - middle, unit: false).Length() < length * 0.3f)) continue; // taken
                (best, found) = (far, (end, along, n));
            }
        if (found is not { } f) return null;

        // Turned so that its long side lies along the other's; of the two ways the one nearer to the other's heading.
        var axis = own.B - own.A;
        float turned = Degrees(f.Out) - Degrees(axis), like = ObjectPicker.Heading(world.Objects[f.After].Transform);
        float heading = MathF.Abs(MathF.IEEERemainder(turned - like, 360)) <= 90 ? turned : turned + 180;
        var center = m.Center ?? Vector3.Zero;
        var t = ObjectRotation.Compose(Vector3.Zero, heading, 0, 0, scale);
        var placed = own.In(t);
        var (nearEnd, _) = Vector3.Dot(placed.A - placed.B, f.Out) < 0 ? (placed.A, placed.B) : (placed.B, placed.A);
        t.Translation += f.End - nearEnd;
        return (t, f.After);

        static float Degrees(Vector3 v) => MathF.Atan2(v.X, v.Z) * 180 / MathF.PI;
    }

    private static Vector3 Flat(Vector3 v, bool unit = true)
    {
        v.Y = 0;
        float l = v.Length();
        return unit && l > 1e-6f ? v / l : v;
    }
}
