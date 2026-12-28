using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Checks;

/// <summary>What stands nearest to a way through the air.</summary>
/// <param name="Room">On the way in: metres between the plane and what is below it. On the way out: how steep a plane has to climb over it.</param>
/// <param name="Far">Metres from the touchdown point, or from the end of the runway.</param>
/// <param name="Along">The same along the runway, from its first end.</param>
/// <param name="Top">The height of what is there, over the sea.</param>
/// <param name="Object">The object, or -1 for the ground.</param>
public readonly record struct NearestThing(float Room, float Far, float Along, float Top, int Object);

/// <summary>What is good and what is not about an airfield.</summary>
public sealed record AirfieldReport
{
    /// <summary>A plane on its way down needs this much room; one that leaves climbs no steeper than <see cref="MostClimb"/>.</summary>
    public const float LeastRoom = 4, MostClimb = 0.06f, ShortUnder = 1000, MostBump = 0.6f, MostSlope = 0.025f;

    /// <summary>How far the runway goes up for each metre, and the furthest it gets from that even slope.</summary>
    public float Slope { get; init; }
    public float Bumps { get; init; }

    /// <summary>The furthest from a straight line over any 50 m of it: what a wheel feels.</summary>
    public float Rough { get; init; }
    public float Lowest { get; init; }

    /// <summary>Plants and stones on the runway, and those only on the taxiways.</summary>
    public int OnRunway { get; init; }
    public int OnTaxiways { get; init; }

    /// <summary>All that "Clear" takes away: also a little beside them.</summary>
    public IReadOnlyList<int> ToClear { get; init; } = [];

    /// <summary>Other things that stand on the runway or a taxiway; never taken away.</summary>
    public IReadOnlyList<int> Built { get; init; } = [];
    public NearestThing WayIn { get; init; }
    public NearestThing WayOut { get; init; }
    public bool TaxiwaysFit { get; init; }

    public bool IsBumpy => Rough > MostBump;
    public bool IsSteep => MathF.Abs(Slope) > MostSlope;
    public bool IsUnderWater => Lowest < 0.5f;
    public bool HasPlants => OnRunway + OnTaxiways > 0;
    public bool WayInIsTight => WayIn.Room < LeastRoom;
    public bool WayOutIsSteep => WayOut.Room > MostClimb;

    public int Warnings => new[] { IsBumpy, IsSteep, IsUnderWater, HasPlants, Built.Count > 0, WayInIsTight, WayOutIsSteep, !TaxiwaysFit }.Count(w => w);
}

/// <summary>The ground along a runway's line, before and behind it, and what stands there.</summary>
/// <param name="At">Metres from the first end, below 0 before it.</param>
/// <param name="Things">The tops of what stands near the line: where, how high, and on what ground.</param>
public sealed record FlightProfile(float[] At, float[] Ground, IReadOnlyList<(float At, float Top, float Foot, bool Plant)> Things, float Length)
{
    public float GroundAt(float at)
    {
        int i = Math.Clamp((int)((at - At[0]) / (At[1] - At[0])), 0, At.Length - 2);
        float t = Math.Clamp((at - At[i]) / (At[i + 1] - At[i]), 0, 1);
        return Ground[i] + (Ground[i + 1] - Ground[i]) * t;
    }
}

/// <summary>Looks at an airfield as a pilot would: the runway, what stands on it, and the ways in and out.</summary>
public static class AirfieldCheck
{
    /// <summary>Planes are not on a wire: the ground counts this far to each side of the line, and things that stand there.</summary>
    private const float GroundBeside = 40, ThingsBeside = 25;
    private const float InFrom = 120, InTo = 2900, OutFrom = 150, OutTo = 3000;

    public static AirfieldReport Look(TerrainWorld world, ObjectIndex index, Airfield f)
    {
        float Height(float x, float z) => world.Heights.SurfaceHeight(x, z);
        var (start, slope) = AirfieldGround.Fit(f, Height, even: true);
        var (bumps, lowest, rough) = (0f, float.MaxValue, 0f);
        int steps = Math.Max(4, (int)(f.Length / 5));
        float step = f.Length / steps;
        int window = Math.Max(1, (int)MathF.Round(25 / step));
        var line = new float[steps + 1];
        foreach (float side in new[] { -f.Width / 2, 0, f.Width / 2 })
        {
            for (int i = 0; i <= steps; i++)
            {
                var p = f.At(i * step, side);
                line[i] = Height(p.X, p.Y);
                lowest = MathF.Min(lowest, line[i]);
                bumps = MathF.Max(bumps, MathF.Abs(line[i] - start - slope * i * step));
            }
            for (int i = window; i + window <= steps; i++) rough = MathF.Max(rough, MathF.Abs(line[i] - (line[i - window] + line[i + window]) / 2));
        }

        var (clear, built) = (new List<int>(), new List<int>());
        var (onRunway, onTaxi) = (0, 0);
        var ways = new[] { f.TaxiOff, f.TaxiIn };
        float Taxi(Vector2 p) => MathF.Min(Airfield.FarFrom(f.TaxiOff, p), Airfield.FarFrom(f.TaxiIn, p));
        var points = ways.SelectMany(w => w).Concat(f.Corners).ToArray();
        float reach = points.Max(p => Vector2.Distance(p, f.Middle)) + 80;
        index.Near(f.Middle.X, f.Middle.Y, reach, k =>
        {
            var o = world.Objects[k];
            var model = world.Models[o.ModelIndex];
            var p = new Vector2(o.Transform.M41, o.Transform.M43);
            var q = f.Local(p);
            if (IsNatural(model.Category))
            {
                bool on = q.X >= 0 && q.X <= f.Length && MathF.Abs(q.Y) <= f.Width / 2;
                float far = Taxi(p);
                if (on) onRunway++;
                else if (far < 10) onTaxi++;
                if (q.X > -60 && q.X < f.Length + 60 && MathF.Abs(q.Y) < f.Width / 2 + 10 || far < 14) clear.Add(k);
                return true;
            }
            if (model.Category == ObjectCategory.Road || !model.HasBounds || model.Name.Contains("runway", StringComparison.OrdinalIgnoreCase) || model.Name.Contains("airstrip", StringComparison.OrdinalIgnoreCase)) return true;
            var (along, across, top) = Extent(model, o.Transform, f.Along, f.Left);
            if (top - Height(p.X, p.Y) < 0.8f) return true; // lamps, signs and markings
            bool over = q.X + along > 0 && q.X - along < f.Length && MathF.Abs(q.Y) - across < f.Width / 2;
            if (over || ways.Any(w => Reaches(w, model, o.Transform))) built.Add(k);
            return true;
        });

        return new AirfieldReport
        {
            Slope = slope, Bumps = bumps, Rough = rough, Lowest = lowest, OnRunway = onRunway, OnTaxiways = onTaxi, ToClear = clear, Built = built,
            WayIn = WayIn(world, index, f, f.LandsBack, f.Glide), WayOut = WayOut(world, index, f, f.LeavesBack), TaxiwaysFit = f.TaxiwaysFit,
        };
    }

    public static bool IsNatural(ObjectCategory c) => c is ObjectCategory.Tree or ObjectCategory.Bush or ObjectCategory.Rock;

    /// <summary>A taxiway goes through what an object covers.</summary>
    private static bool Reaches(IReadOnlyList<Vector2> way, ModelInfo model, in Matrix4x4 t)
    {
        var there = Footprint.Of(model, t);
        if (Airfield.FarFrom(way, new(t.M41, t.M43)) > there.Radius + 2) return false;
        for (int i = 1; i < way.Count; i++)
        {
            float length = Vector2.Distance(way[i - 1], way[i]);
            for (float d = 0; d <= length; d += 2)
            {
                var p = Vector2.Lerp(way[i - 1], way[i], length == 0 ? 0 : d / length);
                if (there.Covers(p.X, p.Y, 2)) return true;
            }
        }
        return false;
    }

    /// <summary>Half of what an object covers along a direction and across it, and how high its top is over the sea.</summary>
    private static (float Along, float Across, float Top) Extent(ModelInfo model, in Matrix4x4 t, Vector2 along, Vector2 left)
    {
        if (!model.HasBounds) return (0, 0, t.M42);
        var (low, high) = (model.BoundsMin!.Value, model.BoundsMax!.Value);
        var half = (high - low) / 2;
        var (a, b, c) = (new Vector2(t.M11, t.M13) * half.X, new Vector2(t.M21, t.M23) * half.Y, new Vector2(t.M31, t.M33) * half.Z);
        float On(Vector2 n) => MathF.Abs(Vector2.Dot(a, n)) + MathF.Abs(Vector2.Dot(b, n)) + MathF.Abs(Vector2.Dot(c, n));
        float top = Vector3.Transform((low + high) / 2, t).Y + MathF.Abs(t.M12) * half.X + MathF.Abs(t.M22) * half.Y + MathF.Abs(t.M32) * half.Z;
        return (On(along), On(left), top);
    }

    /// <summary>Goes through the ground and all things below a way through the air: how far from its start each lies, and its top.</summary>
    private static void Below(TerrainWorld world, ObjectIndex index, Vector2 from, Vector2 way, float near, float far, Action<float, float, int> see)
    {
        var left = new Vector2(-way.Y, way.X);
        var (sizeX, sizeZ) = (world.Heights.SizeX, world.Heights.SizeZ);
        for (float d = near; d <= far; d += 10)
        {
            float top = 0; // the sea
            for (float s = -GroundBeside; s <= GroundBeside; s += 10)
            {
                var p = from + way * d + left * s;
                if (p.X >= 0 && p.Y >= 0 && p.X < sizeX && p.Y < sizeZ) top = MathF.Max(top, world.Heights.SurfaceHeight(p.X, p.Y));
            }
            see(d, top, -1);
        }
        // Piece by piece, so the search does not go through everything within three kilometres.
        var seen = new HashSet<int>();
        for (float d = near; d < far; d += 200)
        {
            var middle = from + way * (d + 100);
            index.Near(middle.X, middle.Y, 105, k =>
            {
                if (!seen.Add(k)) return true;
                var o = world.Objects[k];
                var model = world.Models[o.ModelIndex];
                var (along, across, top) = Extent(model, o.Transform, way, left);
                var q = new Vector2(o.Transform.M41, o.Transform.M43) - from;
                float x = Vector2.Dot(q, way), y = MathF.Abs(Vector2.Dot(q, left));
                if (IsNatural(model.Category)) (along, across) = (0, 0); // the box of a tree is much wider than its top
                if (y - across > ThingsBeside || x + along < near || x - along > far) return true;
                see(Math.Clamp(x, near, far), top, k);
                return true;
            });
        }
    }

    /// <summary>The least room below planes that come in.</summary>
    /// <param name="back">Over the other end.</param>
    public static NearestThing WayIn(TerrainWorld world, ObjectIndex index, Airfield f, bool back, float glide)
    {
        f = f with { LandsBack = back };
        var (from, way) = (f.Touchdown, -f.Landing);
        float down = MathF.Max(0, world.Heights.SurfaceHeight(from.X, from.Y));
        var best = new NearestThing(float.MaxValue, 0, 0, 0, -1);
        Below(world, index, from, way, InFrom, InTo, (d, top, k) =>
        {
            float room = down + d * glide - top;
            if (room < best.Room) best = new(room, d, back ? f.Length - f.Touch + d : f.Touch - d, top, k);
        });
        return best;
    }

    /// <summary>How steeply planes have to climb at least.</summary>
    /// <param name="back">Over the first end.</param>
    public static NearestThing WayOut(TerrainWorld world, ObjectIndex index, Airfield f, bool back)
    {
        f = f with { LeavesBack = back };
        var (from, way) = (f.LeavingEnd, f.Leaving);
        float up = MathF.Max(0, world.Heights.SurfaceHeight(from.X, from.Y));
        var best = new NearestThing(float.MinValue, 0, 0, 0, -1);
        Below(world, index, from, way, OutFrom, OutTo, (d, top, k) =>
        {
            float climb = (top - up) / d;
            if (climb > best.Room) best = new(climb, d, back ? -d : f.Length + d, top, k);
        });
        return best;
    }

    /// <summary>The airfield with the directions that have the most room, coming in as flat as that allows, and taxiways that fit them.</summary>
    public static Airfield Suggest(TerrainWorld world, ObjectIndex index, Airfield f)
    {
        // As flat as three degrees where that leaves room to spare, else steeper; the game's own airports lie between these.
        const float Plenty = 8;
        var made = f;
        float best = float.MinValue;
        foreach (float glide in new[] { Airfield.LeastGlide, 0.061f, 0.07f, 0.08f })
        {
            foreach (bool back in new[] { false, true })
                if (WayIn(world, index, f, back, glide).Room is var room && room > best) (best, made) = (room, made with { LandsBack = back, Glide = glide });
            if (best >= Plenty) break;
        }
        // The way they came, as usual, unless something stands there.
        float on = WayOut(world, index, f, made.LandsBack).Room, against = WayOut(world, index, f, !made.LandsBack).Room;
        made = made with { LeavesBack = on <= AirfieldReport.MostClimb / 2 || on <= against ? made.LandsBack : !made.LandsBack };
        return SuggestTaxiways(world, index, made);
    }

    /// <summary>Taxiways on the side of the runway where less is in their way.</summary>
    public static Airfield SuggestTaxiways(TerrainWorld world, ObjectIndex index, Airfield f)
    {
        var (left, right) = ((f with { TaxiRight = false }).WithSuggestedTaxiways(), (f with { TaxiRight = true }).WithSuggestedTaxiways());
        return Trouble(right) < Trouble(left) ? right : left;

        double Trouble(Airfield g)
        {
            var report = 0.0;
            foreach (var way in new[] { g.TaxiOff, g.TaxiIn })
                foreach (var p in way)
                    if (p.X < 0 || p.Y < 0 || p.X >= world.Heights.SizeX || p.Y >= world.Heights.SizeZ || world.Heights.SurfaceHeight(p.X, p.Y) < 0.5f) report += 1000;
            var points = g.TaxiOff.Concat(g.TaxiIn).ToArray();
            index.Near(g.Middle.X, g.Middle.Y, points.Max(p => Vector2.Distance(p, g.Middle)) + 40, k =>
            {
                var o = world.Objects[k];
                var model = world.Models[o.ModelIndex];
                if (model.Category == ObjectCategory.Road) return true;
                if (IsNatural(model.Category)) { if (MathF.Min(Airfield.FarFrom(g.TaxiOff, new(o.Transform.M41, o.Transform.M43)), Airfield.FarFrom(g.TaxiIn, new(o.Transform.M41, o.Transform.M43))) < 12) report += 0.3; }
                else if (Reaches(g.TaxiOff, model, o.Transform) || Reaches(g.TaxiIn, model, o.Transform)) report += 100;
                return true;
            });
            // The ground beside the runway, against that of the runway itself.
            foreach (var p in points)
            {
                var on = g.At(Math.Clamp(g.Local(p).X, 0, g.Length));
                report += Math.Abs(world.Heights.SurfaceHeight(p.X, p.Y) - world.Heights.SurfaceHeight(on.X, on.Y));
            }
            return report;
        }
    }

    /// <summary>The runway from the side: the ground along its line and what stands beside it.</summary>
    /// <param name="before">How far to look before the first end, and as far behind the other.</param>
    public static FlightProfile Profile(TerrainWorld world, ObjectIndex index, Airfield f, float before, float behind)
    {
        const float Step = 5;
        int n = Math.Max(2, (int)MathF.Ceiling((before + f.Length + behind) / Step) + 1);
        var (at, ground) = (new float[n], new float[n]);
        var h = world.Heights;
        for (int i = 0; i < n; i++)
        {
            at[i] = -before + i * Step;
            var p = f.At(at[i]);
            ground[i] = p.X < 0 || p.Y < 0 || p.X >= h.SizeX || p.Y >= h.SizeZ ? -10 : h.SurfaceHeight(p.X, p.Y);
        }
        // Only the highest in every 10 m: a wood would be thousands of lines.
        var tops = new SortedDictionary<int, (float At, float Top, float Foot, bool Plant)>();
        Below(world, index, f.At(-before), f.Along, 0, before + f.Length + behind, (d, top, k) =>
        {
            if (k < 0) return;
            var o = world.Objects[k];
            var c = world.Models[o.ModelIndex].Category;
            if (c == ObjectCategory.Road) return;
            float foot = h.SurfaceHeight(o.Transform.M41, o.Transform.M43);
            if (top - foot < 0.8f) return;
            int bin = (int)(d / 10);
            if (!tops.TryGetValue(bin, out var there) || top > there.Top) tops[bin] = (d - before, top, foot, IsNatural(c));
        });
        return new FlightProfile(at, ground, [.. tops.Values], f.Length);
    }
}
