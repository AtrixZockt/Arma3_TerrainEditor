using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Zones;

/// <summary>What a zone's edge layer does where another forest stands beside the zone.</summary>
public enum BesideForest
{
    /// <summary>Nothing grows there but what grows inside: the forest goes on.</summary>
    NoEdge = 0,
    /// <summary>The same, and the trees of both forests mix over some metres.</summary>
    Blend = 1,
    /// <summary>The edge grows there as along open ground.</summary>
    Edge = 2,
}

/// <summary>Makes a layer the edge of its zone: a strip of its own along the outline, which the other layers begin behind.</summary>
public sealed record ZoneEdge
{
    /// <summary>Metres from the outline to where the strip ends.</summary>
    public float Width { get; init; } = 12;

    /// <summary>Metres of the strip the other layers reach into.</summary>
    public float Overlap { get; init; } = 3;

    public BesideForest Beside { get; init; }

    /// <summary>With <see cref="BesideForest.Blend"/>: metres into this forest over which trees of the other one stand in it.</summary>
    public float BlendOver { get; init; } = 25;

    /// <summary>The strip also grows around clearings, and along roads.</summary>
    public bool Clearings { get; init; } = true;
    public bool Roads { get; init; }

    public ZoneEdge Clamped()
    {
        float width = Fix(Width, 1, 500, 12);
        return this with { Width = width, Overlap = Fix(Overlap, 0, width, Math.Min(3, width)), BlendOver = Fix(BlendOver, 1, 500, 25), Beside = Enum.IsDefined(Beside) ? Beside : BesideForest.NoEdge };
    }

    private static float Fix(float v, float lo, float hi, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : otherwise;
}

/// <summary>
/// A zone's outline in pieces: those along open ground, and those with a forest behind them, which is another zone
/// with trees or trees that stand there already.
/// </summary>
public sealed class ZoneBorder
{
    /// <summary>Metres to the next forest up to which it counts as touching.</summary>
    public const float Touching = 8;

    private const float Step = 2;       // metres of outline looked at at once
    private const float Shortest = 14;  // a piece shorter than this goes with those around it
    private const float Look = 12;      // trees that stand already are counted in a circle this wide, just outside
    private const int Enough = 3;       // trees in it that make a forest: 66 on a hectare
    private const int Open = -2, Standing = -1; // what lies behind a piece; from 0 on the zone's place in the list

    /// <param name="In">Points into the zone, one metre long.</param>
    /// <param name="Forest">What stands behind the piece: null for open ground, otherwise the trees of that forest by their part of it.</param>
    public sealed record Piece(Vector2 A, Vector2 B, Vector2 In, IReadOnlyList<(BrushItem Item, float Part)>? Forest);

    public IReadOnlyList<Piece> Pieces { get; }

    private ZoneBorder(List<Piece> pieces) => Pieces = pieces;

    /// <summary>Another zone's trees make a forest of it; a field of stones or a hedge is open ground.</summary>
    public static bool IsForest(Zone zone) => !zone.KeepClear && zone.Points.Length > 2 && Trees(zone).Any();

    /// <summary>Both zones have the same trees, so a forest beside them blends with the same.</summary>
    public static bool SameTrees(Zone a, Zone b) => Trees(a).SequenceEqual(Trees(b));

    private static IEnumerable<(BrushItem Item, float Part)> Trees(Zone zone) =>
        from l in zone.Recipe.Layers
        where l.Enabled && l.Edge is null
        let total = l.Fill.Items.Sum(i => Math.Max(0, i.Share))
        from i in l.Fill.Items
        where i.Share > 0 && ModelLibrary.Classify(i.Path) == ObjectCategory.Tree
        select (i, i.Share / total * l.Fill.Density);

    public static ZoneBorder Of(TerrainWorld world, ObjectIndex index, Zone zone)
    {
        var ring = zone.Points;
        var self = new Outline(ring);
        var forests = world.Zones.Where(z => z.Id != zone.Id && IsForest(z)).Select(z => (Zone: z, Outline: new Outline(z.Points)))
            .Where(f => self.Meets(f.Outline, Touching)).ToList();

        var steps = new List<(Vector2 A, Vector2 B, Vector2 In, int Side)>();
        var behind = new List<int>();
        for (int side = 0; side < ring.Length; side++)
        {
            var (a, b) = (ring[side], ring[(side + 1) % ring.Length]);
            float length = Vector2.Distance(a, b);
            if (length < 0.01f) continue;
            var along = (b - a) / length;
            var into = new Vector2(-along.Y, along.X);
            if (!self.Contains((a + b) / 2 + into * MathF.Min(0.5f, length / 4))) into = -into;
            int n = (int)MathF.Ceiling(length / Step);
            for (int i = 0; i < n; i++)
            {
                var (p, q) = (Vector2.Lerp(a, b, i / (float)n), Vector2.Lerp(a, b, (i + 1) / (float)n));
                var middle = (p + q) / 2;
                steps.Add((p, q, into, side));
                int found = forests.FindIndex(f => f.Outline.Contains(middle) || f.Outline.Distance(middle) < Touching);
                behind.Add(found >= 0 ? found : StandingAt(world, index, self, middle - into * Look).Count >= Enough ? Standing : Open);
            }
        }
        Smooth(steps.Select(s => Vector2.Distance(s.A, s.B)).ToList(), behind);

        var pieces = new List<Piece>();
        for (int i = 0, end; i < steps.Count; i = end)
        {
            for (end = i + 1; end < steps.Count && steps[end].Side == steps[i].Side && behind[end] == behind[i];) end++;
            IReadOnlyList<(BrushItem, float)>? forest = behind[i] switch
            {
                Open => null,
                Standing => MixOf(world, steps[i..end].SelectMany(s => StandingAt(world, index, self, (s.A + s.B) / 2 - s.In * Look))),
                var at => [.. Trees(forests[at].Zone)],
            };
            pieces.Add(new Piece(steps[i].A, steps[end - 1].B, steps[i].In, forest));
        }
        return new ZoneBorder(pieces);
    }

    /// <summary>Trees no zone and no line placed that stand outside, around a point there.</summary>
    private static List<int> StandingAt(TerrainWorld world, ObjectIndex index, Outline self, Vector2 at)
    {
        var found = new List<int>();
        index.Near(at.X, at.Y, Look, k =>
        {
            var o = world.Objects[k];
            var p = new Vector2(o.Transform.M41, o.Transform.M43);
            if (o.Zone == 0 && world.Models[o.ModelIndex].Category == ObjectCategory.Tree && Vector2.DistanceSquared(p, at) <= Look * Look && !self.Contains(p)) found.Add(k);
            return true;
        });
        return found;
    }

    private static List<(BrushItem, float)> MixOf(TerrainWorld world, IEnumerable<int> trees) =>
        trees.Distinct().GroupBy(k => world.Objects[k].ModelIndex).OrderBy(g => g.Key)
            .Select(g => (new BrushItem { Path = world.Models[g.Key].Path, Name = Path.GetFileNameWithoutExtension(world.Models[g.Key].Path) }, (float)g.Count())).ToList();

    /// <summary>Short gaps in a forest beside the zone are closed, then short stretches of forest are taken for single trees.</summary>
    private static void Smooth(List<float> lengths, List<int> behind)
    {
        foreach (bool open in new[] { true, false })
        {
            int n = behind.Count;
            int start = Enumerable.Range(0, n).FirstOrDefault(i => behind[i] == Open != (behind[(i + n - 1) % n] == Open), -1);
            if (start < 0) return; // the same all the way round
            for (int i = 0, end; i < n; i = end)
            {
                int first = (start + i) % n;
                bool isOpen = behind[first] == Open;
                float length = 0;
                for (end = i; end < n && behind[(start + end) % n] == Open == isOpen; end++) length += lengths[(start + end) % n];
                if (isOpen != open || length >= Shortest) continue;
                int with = open ? behind[(first + n - 1) % n] : Open;
                for (int k = i; k < end; k++) behind[(start + k) % n] = with;
            }
        }
    }

    /// <summary>Metres to the nearest piece that <paramref name="wanted"/> accepts, and that piece; a very long way when there is none.</summary>
    public (float Distance, Piece? Piece) Nearest(Vector2 p, Func<Piece, bool> wanted)
    {
        float best = float.MaxValue;
        Piece? nearest = null;
        foreach (var piece in Pieces)
            if (wanted(piece) && RoadNetwork.DistanceSquared(p, piece.A, piece.B) is var d && d < best) (best, nearest) = (d, piece);
        return (nearest is null ? 1e9f : MathF.Sqrt(best), nearest);
    }
}

/// <summary>Where a zone's edge grows, and how far a place is from there.</summary>
public sealed class ZoneEdgeStrip
{
    private readonly ZoneBorder border;
    private readonly List<Outline> clearings;
    private readonly RoadNetwork? roads;
    private readonly float offRoads, reach;

    /// <param name="clearings">Those that reach into the zone.</param>
    public ZoneEdgeStrip(TerrainWorld world, ObjectIndex index, Zone zone, ZoneLayer layer, IReadOnlyList<Outline> clearings)
    {
        Layer = layer;
        Edge = layer.Edge ?? throw new ArgumentException("not an edge layer", nameof(layer));
        border = ZoneBorder.Of(world, index, zone);
        this.clearings = Edge.Clearings ? [.. clearings] : [];
        roads = Edge.Roads ? world.Roads : null;
        offRoads = layer.Fill.AvoidRoads ? layer.Fill.RoadClearance : 0;
        reach = offRoads + Edge.Width + zone.Recipe.UnevenEdge + 60; // so far the other layers can still thin out towards it
    }

    public ZoneLayer Layer { get; }
    public ZoneEdge Edge { get; }

    public ZoneBorder Border => border;

    /// <summary>The edge grows along this piece of the outline.</summary>
    public bool Grows(ZoneBorder.Piece piece) => piece.Forest is null || Edge.Beside == BesideForest.Edge;

    /// <summary>Metres from the nearest line the edge grows along.</summary>
    public float Distance(Vector2 p)
    {
        float d = border.Nearest(p, Grows).Distance;
        foreach (var c in clearings) d = MathF.Min(d, c.Distance(p));
        if (roads is not null)
            foreach (var (a, b, half) in roads.Near(p.X, p.Y, reach)) d = MathF.Min(d, MathF.Sqrt(RoadNetwork.DistanceSquared(p, a, b)) - half - offRoads);
        return d;
    }

    /// <summary>
    /// The strip's lines on the map, to be drawn: each the line it grows along with the line where it ends. Those of
    /// roads run on both sides.
    /// </summary>
    public List<(Vector2[] Outer, Vector2[] Inner, bool Closed)> Lines(Outline outline)
    {
        var lines = new List<(Vector2[], Vector2[], bool)>();
        void Add(List<(Vector2 P, Vector2 In)> run, bool closed)
        {
            if (run.Count < 2) return;
            var inner = run.Select(r => r.P + r.In * Edge.Width).Where(p => outline.Contains(p) && Distance(p) > Edge.Width - 0.4f).ToArray();
            if (inner.Length > 1) lines.Add(([.. run.Select(r => r.P)], inner, closed));
        }

        var pieces = border.Pieces;
        if (pieces.Count > 0 && pieces.All(Grows)) Add(pieces.SelectMany(Samples).ToList(), true);
        else if (pieces.Any(Grows))
        {
            int start = Enumerable.Range(0, pieces.Count).First(i => Grows(pieces[i]) && !Grows(pieces[(i + pieces.Count - 1) % pieces.Count]));
            var run = new List<(Vector2, Vector2)>();
            for (int k = 0; k < pieces.Count; k++)
            {
                var piece = pieces[(start + k) % pieces.Count];
                if (Grows(piece)) { run.AddRange(Samples(piece)); run.Add((piece.B, piece.In)); continue; }
                Add(run, false);
                run = [];
            }
            Add(run, false);
        }
        // Of clearings and roads only what lies in the zone.
        void Inside(List<(Vector2 P, Vector2 In)> samples, bool closed)
        {
            int start = closed ? samples.FindIndex(s => !outline.Contains(s.P)) : 0;
            if (start < 0) { Add(samples, true); return; }
            var run = new List<(Vector2, Vector2)>();
            for (int k = 0; k < samples.Count; k++)
            {
                var s = samples[(start + k) % samples.Count];
                if (outline.Contains(s.P)) { run.Add(s); continue; }
                Add(run, false);
                run = [];
            }
            Add(run, false);
        }
        foreach (var c in clearings)
        {
            var ring = c.Points;
            var run = new List<(Vector2, Vector2)>();
            for (int i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                if (Vector2.Distance(a, b) < 0.01f) continue;
                var outward = Vector2.Normalize(new Vector2(-(b - a).Y, (b - a).X));
                if (c.Contains((a + b) / 2 + outward * 0.3f)) outward = -outward;
                run.AddRange(Samples(new ZoneBorder.Piece(a, b, outward, null)));
            }
            Inside(run, true);
        }
        if (roads is not null)
        {
            foreach (var (a, b, half, _) in roads.In(outline.Min.X, outline.Min.Y, outline.Max.X, outline.Max.Y))
            {
                if (Vector2.Distance(a, b) < 0.01f) continue;
                var side = Vector2.Normalize(new Vector2(-(b - a).Y, (b - a).X));
                foreach (var s in new[] { side, -side })
                {
                    var from = s * (half + offRoads);
                    Inside([.. Samples(new ZoneBorder.Piece(a + from, b + from, s, null)), (b + from, s)], false);
                }
            }
        }
        return lines;
    }

    private static IEnumerable<(Vector2 P, Vector2 In)> Samples(ZoneBorder.Piece piece)
    {
        int n = Math.Max(1, (int)MathF.Ceiling(Vector2.Distance(piece.A, piece.B) / 3));
        for (int i = 0; i < n; i++) yield return (Vector2.Lerp(piece.A, piece.B, i / (float)n), piece.In);
    }
}
