using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Lines;

/// <summary>One object of a line.</summary>
public readonly record struct LinePlacement(string Path, Matrix4x4 Transform);

/// <summary>What a line comes out as.</summary>
/// <param name="Length">Metres along the line.</param>
/// <param name="Openings">Metres from the start where the line is open: at gates, gaps and roads.</param>
/// <param name="Notes">What could not be done as wanted.</param>
public sealed record LineResult(IReadOnlyList<LinePlacement> Objects, float Length, IReadOnlyList<(float From, float To)> Openings, IReadOnlyList<string> Notes);

/// <summary>Sets the pieces of a line along its way. It changes nothing; what it returns is to be placed.</summary>
/// <param name="model">What is known of a model by its path; null leaves it out.</param>
/// <param name="ends">The two ends of a model that is set in rows, in its own axes; null when it has none.</param>
/// <param name="blocked">Where no pole may stand besides on roads: in buildings.</param>
public sealed class LinePlacer(HeightField heights, Func<string, ModelInfo?> model, Func<ModelInfo, PieceEnds.Ends?> ends, RoadNetwork? roads = null, Func<Vector2, bool>? blocked = null)
{
    /// <summary>The drawn line turns by more than this at a corner: the pieces before it end there, and new ones begin.</summary>
    public const float CornerTurn = 20;

    private readonly List<LinePlacement> made = [];
    private readonly List<string> notes = [];

    /// <param name="way">The line on the map, a curve as many short pieces.</param>
    public LineResult Place(LineRecipe r, IReadOnlyList<Vector2> way, IReadOnlyList<LineGap>? gaps = null, ulong seed = 1)
    {
        made.Clear();
        notes.Clear();
        var path = new Way(way);
        var openings = new List<(float From, float To)>();
        if (path.Length < 0.5f) return new([], path.Length, [], []);
        var random = new Dice(seed);
        switch (r.Kind)
        {
            case LineKind.Joined: Join(r, path, gaps ?? [], openings, random); break;
            case LineKind.Spaced: Space(r, path, random); break;
            default: Wire(r, path); break;
        }
        return new([.. made], path.Length, openings, [.. notes]);
    }

    // ---- End to end ----

    /// <summary>How long the first piece of a wall is, its shorter one (0 = none) and the opening its gate takes; null when it is not set end to end.</summary>
    public (WholePieces Pieces, float? Gate)? Lengths(LineRecipe r)
    {
        if (r.Kind != LineKind.Joined || r.Pieces.Where(p => p.Share > 0).Select(p => model(p.Path)).FirstOrDefault(m => m is not null && ends(m) is not null) is not { } first) return null;
        var own = ends(first)!.Value;
        float little = r.Short is { } s && model(s) is { } m && ends(m) is { } e ? e.Length : 0;
        float? gate = r.Gate is { } g && model(g) is { HasBounds: true } gm ? Across(gm, MathF.Abs(own.B.X - own.A.X) >= MathF.Abs(own.B.Z - own.A.Z)).Length : null;
        return (new(own.Length, little), gate);
    }

    private void Join(LineRecipe r, Way path, IReadOnlyList<LineGap> gaps, List<(float From, float To)> openings, Dice random)
    {
        var pieces = r.Pieces.Where(p => p.Share > 0).Select(p => (p, Model: model(p.Path))).Where(p => p.Model is not null && ends(p.Model) is not null).Select(p => (p.p, Model: p.Model!, Ends: ends(p.Model!)!.Value)).ToList();
        if (pieces.Count == 0) { notes.Add(Tr("None of the pieces can be set end to end")); return; }
        var little = r.Short is { } s && model(s) is { } sm && ends(sm) is { } se ? (Model: sm, Ends: se) : ((ModelInfo Model, PieceEnds.Ends Ends)?)null;
        var gate = r.Gate is { } g && model(g) is { HasBounds: true } gm ? gm : null;

        var side = pieces[0].Ends.B - pieces[0].Ends.A;
        var across = gate is null ? default : Across(gate, MathF.Abs(side.X) >= MathF.Abs(side.Z));

        foreach (var gap in gaps)
        {
            float half = (gate is not null ? across.Length : gap.Width) / 2;
            if (gap.At - half < 0 || gap.At + half > path.Length) continue;
            openings.Add((gap.At - half, gap.At + half));
            if (gate is null) continue;
            var (from, to) = (path.At(gap.At - half), path.At(gap.At + half));
            Lay(gate, across, from, to, r with { Slope = false }, 0);
        }
        if (r.OffRoads && roads is not null)
        {
            float? since = null;
            for (float t = 0; ; t += 0.5f)
            {
                bool over = t >= path.Length;
                var p = path.At(MathF.Min(t, path.Length));
                bool on = !over && roads.IsNear(p.X, p.Y, 0.5f);
                if (on) since ??= t;
                else if (since is { } from) { openings.Add((from, MathF.Min(t, path.Length))); since = null; }
                if (over) break;
            }
        }

        // The stretches between corners and openings.
        openings.Sort();
        var cuts = new List<(float From, float To)>();
        float at = 0;
        void Stretch(float to)
        {
            foreach (float corner in path.Corners.Where(c => c > at + 0.01f && c < to - 0.01f).Append(to))
            {
                if (corner - at > 0.3f) cuts.Add((at, corner));
                at = corner;
            }
        }
        foreach (var (from, to) in openings)
        {
            if (from > at) Stretch(from);
            at = MathF.Max(at, to);
        }
        if (at < path.Length) Stretch(path.Length);

        foreach (var (from, to) in cuts)
        {
            // Whole pieces until the end is reached, the last one a short one where that is enough.
            float length = to - from, sum = 0;
            var row = new List<(ModelInfo Model, PieceEnds.Ends Ends, float Turn)>();
            while (sum < length * 0.985f - 0.05f || row.Count == 0)
            {
                var p = pieces[random.Pick(pieces.Select(x => x.p.Share))];
                bool enough = little is { } l && sum + l.Ends.Length >= length * 0.985f - 0.05f;
                row.Add(enough ? (little!.Value.Model, little.Value.Ends, p.p.Turn) : (p.Model, p.Ends, p.p.Turn));
                sum += row[^1].Ends.Length;
            }
            if (length < row[^1].Ends.Length * 0.4f && row.Count == 1) { notes.Add(Tr($"No piece is short enough for {length:0.0} m")); continue; }

            // Two short pieces that overlap are better than a whole one that sticks out at both ends.
            if (row.Count == 1 && little is { } half && length < row[0].Ends.Length * 0.93f && length > half.Ends.Length && length <= 2 * half.Ends.Length)
                row = [(half.Model, half.Ends, row[0].Turn), (half.Model, half.Ends, row[0].Turn)];

            // The first begins where the stretch does and the last ends where it does; what is too long goes into the joints between them.
            float low = 0, high = 1.03f;
            for (int i = 0; i < 24 && row.Count > 1; i++)
            {
                float mid = (low + high) / 2, end = from;
                for (int k = 0; k < row.Count; k++) end = path.Next(end, row[k].Ends.Length * (k < row.Count - 1 ? mid : 1));
                if (end > to) high = mid; else low = mid;
            }
            float t = from;
            foreach (var p in row)
            {
                Lay(p.Model, p.Ends, path.At(t), row.Count == 1 ? path.At(to) : path.At(path.Next(t, p.Ends.Length)), r, p.Turn);
                t = path.Next(t, p.Ends.Length * low);
            }
        }
        if (r.Post is not null && model(r.Post) is { } post)
        {
            var seen = new List<Vector2>();
            foreach (var (from, to) in cuts)
                foreach (float t in new[] { from, to })
                {
                    var p = path.At(t);
                    if (seen.Any(q => Vector2.Distance(p, q) < 0.4f)) continue;
                    seen.Add(p);
                    Stand(post, p, path.Heading(t), r.Height, 1);
                }
        }
    }

    /// <summary>A piece with its ends at two places; upright at the height of the ground in its middle, or along the slope.</summary>
    private void Lay(ModelInfo m, PieceEnds.Ends own, Vector2 from, Vector2 to, LineRecipe r, float turn)
    {
        var (a, b) = r.Flip != (turn is > 90 and < 270) ? (to, from) : (from, to);
        var axis = own.B - own.A;
        var flat = b - a;
        if (flat.LengthSquared() < 1e-6f) return;
        // The model's long side goes from a to b.
        double heading = (Math.Atan2(flat.X, flat.Y) - Math.Atan2(axis.X, axis.Z)) * 180 / Math.PI;
        var t = ObjectRotation.Compose(Vector3.Zero, heading, 0, 0, 1);
        var middle = (a + b) / 2;
        float ground = heights.SurfaceHeight(middle.X, middle.Y);
        if (r.Slope)
        {
            float ha = heights.SurfaceHeight(a.X, a.Y), hb = heights.SurfaceHeight(b.X, b.Y);
            var along = Vector3.Normalize(new Vector3(flat.X, 0, flat.Y));
            t *= Matrix4x4.CreateFromAxisAngle(Vector3.Cross(along, Vector3.UnitY), MathF.Atan2(hb - ha, flat.Length()));
            ground = (ha + hb) / 2;
        }
        t.Translation = new Vector3(middle.X, ground + r.Height, middle.Y) - Vector3.TransformNormal((own.A + own.B) / 2, t);
        made.Add(new(m.Path, t));
    }

    /// <summary>
    /// The two sides of a gate, at the height of its zero point. A gate lies the way the pieces of its wall do; its box doesn't tell, because
    /// it reaches as far as the wings swing (often twice as deep as the gate is wide).
    /// </summary>
    private static PieceEnds.Ends Across(ModelInfo m, bool x)
    {
        var (min, max) = (m.BoundsMin!.Value, m.BoundsMax!.Value);
        var middle = (min + max) / 2;
        float y = -(m.Center?.Y ?? 0), wide = max.X - min.X, deep = max.Z - min.Z;
        if (x ? wide < deep / 4 : deep < wide / 4) x = !x;
        return x ? new(new(min.X, y, middle.Z), new(max.X, y, middle.Z)) : new(new(middle.X, y, min.Z), new(middle.X, y, max.Z));
    }

    // ---- At a distance ----

    private void Space(LineRecipe r, Way path, Dice random)
    {
        var pieces = r.Pieces.Where(p => p.Share > 0).Select(p => (p, Model: model(p.Path))).Where(p => p.Model is not null).ToList();
        if (pieces.Count == 0) { notes.Add(Tr("None of the models can be placed")); return; }
        int left = 0;
        var places = Places(path, r.Spacing, corners: false);
        if (path.IsRing && places.Count > 1) places.RemoveAt(places.Count - 1); // it would stand in the first
        foreach (float at in places)
        {
            var (p, m) = pieces[random.Pick(pieces.Select(x => x.p.Share))];
            float along = (random.Next() * 2 - 1) * r.Scatter, across = (random.Next() * 2 - 1) * r.Scatter, turn = random.Next(), size = random.Next();
            float t = Math.Clamp(at + along, 0, path.Length), heading = path.Heading(t);
            var place = path.At(t) + new Vector2(MathF.Cos(heading), -MathF.Sin(heading)) * across;
            if (r.OffRoads && roads?.IsNear(place.X, place.Y, 0.3f) == true || blocked?.Invoke(place) == true) { left++; continue; }
            Stand(m!, place, r.RandomTurn ? turn * MathF.Tau : heading + (p.Turn + (r.Flip ? 180 : 0)) * MathF.PI / 180, r.Height, r.ScaleMin + (r.ScaleMax - r.ScaleMin) * size);
        }
        if (left > 0) notes.Add(Tr($"{left} left out on roads and in buildings"));
    }

    /// <summary>Metres from the start, evenly spaced; with corners one stands on each of them.</summary>
    private static List<float> Places(Way path, float spacing, bool corners)
    {
        var places = new List<float> { 0 };
        foreach (float to in (corners ? path.Corners : []).Append(path.Length))
        {
            float from = places[^1];
            if (to - from < MathF.Min(spacing * 0.3f, 2)) continue;
            int n = Math.Max(1, (int)MathF.Round((to - from) / spacing));
            for (int i = 1; i <= n; i++) places.Add(from + (to - from) * i / n);
        }
        return places;
    }

    /// <summary>Upright on the ground, its zero point at a place.</summary>
    private void Stand(ModelInfo m, Vector2 at, float heading, float height, float scale)
    {
        var t = ObjectRotation.Compose(Vector3.Zero, heading * 180 / Math.PI, 0, 0, scale);
        made.Add(new(m.Path, Placement.WithZeroPoint(t, m.Center ?? Vector3.Zero, new(at.X, heights.SurfaceHeight(at.X, at.Y) + height, at.Y))));
    }

    // ---- Poles and wires ----

    private void Wire(LineRecipe r, Way path)
    {
        if (WireSet.All.FirstOrDefault(s => s.Name == r.Wires) is not { } set) { notes.Add(Tr("Poles without wires are set at a distance")); return; }
        if (model(set.Pole) is not { } pole || model(set.End) is not { } end || model(set.Wire) is not { } wire) { notes.Add(Tr("The poles or wires are not on the project drive")); return; }
        var side = set.SideWire is { } w ? model(w) : null;

        // A pole on every corner; one that would stand on a road or in a building goes along the line to the nearest free place.
        var places = Places(path, Math.Clamp(r.Spacing, WireSet.LeastSpan, WireSet.MostSpan * 0.8f), corners: true);
        for (int i = 0; i < places.Count; i++)
        {
            if (Free(places[i])) continue;
            float low = i > 0 ? places[i - 1] + WireSet.LeastSpan : 0, high = i + 1 < places.Count ? places[i + 1] - WireSet.LeastSpan : path.Length;
            float? found = null;
            for (float d = 1; d < 25 && found is null; d++)
                foreach (float t in new[] { places[i] + d, places[i] - d })
                    if (t >= low && t <= high && Free(t)) { found = t; break; }
            if (found is { } free) places[i] = free;
            else { var p = path.At(places[i]); notes.Add(Tr($"The pole at {p.X:0}, {p.Y:0} stands on a road or in a building")); }
        }
        bool Free(float t) { var p = path.At(t); return !(r.OffRoads && roads?.IsNear(p.X, p.Y, 0.5f) == true) && blocked?.Invoke(p) != true; }

        var at = places.Select(path.At).ToArray();
        var poles = new (Matrix4x4 T, ModelInfo Model, WireEnds Ends)[at.Length];
        for (int i = 0; i < at.Length; i++)
        {
            bool last = i == at.Length - 1;
            // An end pole's wires leave along its forward; the others stand half way between the two directions.
            Vector2 from = i == 0 ? at[0] : at[i - 1], to = last ? at[i] : at[i + 1];
            var dir = i == 0 ? at[1] - at[0] : last ? at[i - 1] - at[i] : Vector2.Normalize(at[i] - from) + Vector2.Normalize(to - at[i]);
            float heading = MathF.Atan2(dir.X, dir.Y);
            var (m, e) = i == 0 || last ? (end, set.AtEnd) : (pole, set.AtPole);
            int k = made.Count;
            Stand(m, at[i], heading, r.Height, 1);
            poles[i] = (made[k].Transform, m, e);
        }
        for (int i = 1; i < poles.Length && !r.Unwired; i++)
        {
            var toB = at[i] - at[i - 1];
            if (toB.Length() is < WireSet.LeastSpan * 0.6f or > WireSet.MostSpan) notes.Add(Tr($"The wires at {at[i].X:0}, {at[i].Y:0} span {toB.Length():0} m; the game's are 20 to 95 m long"));
            var (a, b) = (poles[i - 1], poles[i]);
            Span(wire, End(a, a.Ends.Middle, toB), End(b, b.Ends.Middle, -toB));
            if (side is null) continue;
            // Each side wire stays on its side of the line, whichever way the poles are turned.
            var left = new Vector2(-toB.Y, toB.X);
            var (of, on) = (Ordered(a, toB), Ordered(b, -toB));
            for (int k = 0; k < of.Length; k++) Span(side, of[k], on[k]);
            Vector3[] Ordered((Matrix4x4 T, ModelInfo Model, WireEnds Ends) p, Vector2 d) => [.. p.Ends.Sides.Select(x => End(p, x, d)).OrderBy(v => Vector2.Dot(new Vector2(v.X, v.Z), left))];
        }
    }

    private static Vector3 End((Matrix4x4 T, ModelInfo Model, WireEnds Ends) pole, float x, Vector2 towards)
    {
        float z = pole.Ends.Out > 0 ? pole.Ends.Out * (Vector2.Dot(towards, new(pole.T.M31, pole.T.M33)) > 0 ? 1 : -1) : pole.Ends.Z;
        return Vector3.Transform(new Vector3(x, pole.Ends.Height - (pole.Model.Center?.Y ?? 0), z), pole.T);
    }

    /// <summary>A piece of wire between two places, scaled to the span and tilted along it, never sideways.</summary>
    private void Span(ModelInfo m, Vector3 a, Vector3 b)
    {
        float length = Vector3.Distance(a, b), s = length / WireSet.Piece;
        var forward = (b - a) / length;
        var aside = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, forward));
        var up = Vector3.Cross(forward, aside);
        var at = (a + b) / 2 - up * (WireSet.Sag * s);
        made.Add(new(m.Path, new Matrix4x4(aside.X * s, aside.Y * s, aside.Z * s, 0, up.X * s, up.Y * s, up.Z * s, 0, forward.X * s, forward.Y * s, forward.Z * s, 0, at.X, at.Y, at.Z, 1)));
    }

    /// <summary>A line beside a road, so many metres from its edge; to the right of its way for a positive side.</summary>
    public static Vector2[] Beside(IReadOnlyList<Vector2> road, float width, float distance, int side)
    {
        var p = Roads.RoadCurve.Every(road, 4).Points;
        float off = (width / 2 + distance) * side;
        var line = new List<Vector2>();
        for (int i = 0; i < p.Length; i++)
        {
            var d = Vector2.Normalize(p[Math.Min(i + 1, p.Length - 1)] - p[Math.Max(i - 1, 0)]);
            var q = p[i] + new Vector2(d.Y, -d.X) * off;
            // In a bend tighter than the distance the line would turn back on itself.
            if (line.Count > 0 && Vector2.Dot(q - line[^1], d) < 0.2f) continue;
            line.Add(q);
        }
        return [.. line];
    }

    /// <summary>A polyline that knows places by their distance from the start.</summary>
    private sealed class Way
    {
        private readonly Vector2[] p;
        private readonly float[] far;

        public Way(IReadOnlyList<Vector2> points)
        {
            p = [.. points.Where((q, i) => i == 0 || Vector2.Distance(q, points[i - 1]) > 0.01f)];
            far = new float[p.Length];
            for (int i = 1; i < p.Length; i++) far[i] = far[i - 1] + Vector2.Distance(p[i - 1], p[i]);
            Corners = [.. Enumerable.Range(1, Math.Max(0, p.Length - 2)).Where(i => Turn(i) > CornerTurn).Select(i => far[i])];
        }

        public float Length => p.Length == 0 ? 0 : far[^1];
        public bool IsRing => p.Length > 3 && Vector2.Distance(p[0], p[^1]) < 0.05f;
        public IReadOnlyList<float> Corners { get; }

        private float Turn(int i)
        {
            var (a, b) = (Vector2.Normalize(p[i] - p[i - 1]), Vector2.Normalize(p[i + 1] - p[i]));
            return MathF.Acos(Math.Clamp(Vector2.Dot(a, b), -1, 1)) * 180 / MathF.PI;
        }

        private int Part(float t)
        {
            int i = Array.BinarySearch(far, t);
            return Math.Clamp(i >= 0 ? i : ~i - 1, 0, p.Length - 2);
        }

        /// <summary>A place; beyond the ends the line goes on straight.</summary>
        public Vector2 At(float t)
        {
            int i = Part(t);
            return p[i] + (p[i + 1] - p[i]) * ((t - far[i]) / (far[i + 1] - far[i]));
        }

        /// <summary>The direction at a place in radians from north; on a corner half way between both.</summary>
        public float Heading(float t)
        {
            var d = At(MathF.Min(t + 0.5f, Length)) - At(MathF.Max(t - 0.5f, 0));
            return MathF.Atan2(d.X, d.Y);
        }

        /// <summary>The place further on that is so many metres away as the crow flies: where a straight piece ends that begins here.</summary>
        public float Next(float t, float chord)
        {
            var from = At(t);
            float low = t, high = t + chord;
            while (high < Length && Vector2.Distance(from, At(high)) < chord) { low = high; high += chord * 0.25f; }
            if (high >= Length && Vector2.Distance(from, At(high)) < chord) high += chord; // on the straight beyond the end
            for (int i = 0; i < 18; i++)
            {
                float mid = (low + high) / 2;
                if (Vector2.Distance(from, At(mid)) < chord) low = mid; else high = mid;
            }
            return (low + high) / 2;
        }
    }

    private sealed class Dice(ulong seed)
    {
        private ulong state = seed;
        public float Next()
        {
            state += 0x9E3779B97F4A7C15;
            return (CellRandom.Mix(state) >> 40) / (float)(1 << 24);
        }
        public int Pick(IEnumerable<float> shares)
        {
            var s = shares.ToList();
            float at = Next() * s.Sum();
            for (int i = 0; i < s.Count; i++) if ((at -= s[i]) < 0) return i;
            return s.Count - 1;
        }
    }
}
