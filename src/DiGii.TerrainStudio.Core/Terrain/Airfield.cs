using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>
/// A runway with what the game has to know for computer pilots: where they touch down, how steeply they come in, and the ways between
/// the runway and the parking place. The first airfield of a terrain is its main one, the others are the config's SecondaryAirports.
/// </summary>
public sealed record Airfield
{
    /// <summary>Half as steep again as what most of the game's airports have; a plane's usual 3°.</summary>
    public const float LeastGlide = 0.0524f, MostGlide = 0.0805f;

    /// <summary>Tells the airfields of one terrain apart; 0 until the terrain has it.</summary>
    public int Id { get; init; }

    /// <summary>Only for people: the game knows an airfield by its number.</summary>
    public string Name { get; init; } = "";

    /// <summary>The middle of the runway's first end, in metres on the map.</summary>
    public float X { get; init; }
    public float Z { get; init; }

    /// <summary>The way from the first end to the other, in degrees clockwise from north.</summary>
    public float Heading { get; init; } = 90;
    public float Length { get; init; } = 1200;
    public float Width { get; init; } = 40;

    /// <summary>Planes come in over the other end and roll towards the first.</summary>
    public bool LandsBack { get; init; }

    /// <summary>Planes take off towards the first end.</summary>
    public bool LeavesBack { get; init; }

    /// <summary>How steeply planes come in: metres down for each metre on the way.</summary>
    public float Glide { get; init; } = LeastGlide;

    /// <summary>How far behind the start of the runway they touch down.</summary>
    public float Touch { get; init; } = 90;

    /// <summary>The way from the runway to the parking place after landing, on the map.</summary>
    [JsonConverter(typeof(FlatPoints))] public IReadOnlyList<Vector2> TaxiOff { get; init; } = [];

    /// <summary>The way from the parking place to where a plane stands ready to take off.</summary>
    [JsonConverter(typeof(FlatPoints))] public IReadOnlyList<Vector2> TaxiIn { get; init; } = [];

    /// <summary>The taxiways were drawn or changed by hand: they are no longer made anew when the runway changes.</summary>
    public bool OwnTaxiways { get; init; }

    /// <summary>The suggested taxiways lie to the right of the way from the first end to the other; else to the left.</summary>
    public bool TaxiRight { get; init; }
    public float TurnRadius { get; init; } = 15;

    /// <summary>The ground is levelled to an even slope; else to one height.</summary>
    public bool EvenSlope { get; init; } = true;

    /// <summary>How far the levelled ground goes over into that around it.</summary>
    public float Border { get; init; } = 30;
    public bool LevelTaxiways { get; init; } = true;

    /// <summary>The height layer that holds the levelled ground; 0 while there is none.</summary>
    public int GroundLayer { get; init; }

    // ---- Where it lies ----

    [JsonIgnore] public Vector2 Start => new(X, Z);
    [JsonIgnore] public Vector2 End => Start + Along * Length;
    [JsonIgnore] public Vector2 Middle => Start + Along * (Length / 2);

    /// <summary>From the first end to the other, a metre long.</summary>
    [JsonIgnore] public Vector2 Along { get { var (s, c) = Math.SinCos(Heading * Math.PI / 180); return new((float)s, (float)c); } }

    /// <summary>To the left of <see cref="Along"/>.</summary>
    [JsonIgnore] public Vector2 Left => new(-Along.Y, Along.X);

    /// <summary>The way a landing plane rolls, and one that takes off.</summary>
    [JsonIgnore] public Vector2 Landing => LandsBack ? -Along : Along;
    [JsonIgnore] public Vector2 Leaving => LeavesBack ? -Along : Along;

    /// <summary>The end planes come in over, and the one they leave over.</summary>
    [JsonIgnore] public Vector2 LandingEnd => LandsBack ? End : Start;
    [JsonIgnore] public Vector2 LeavingEnd => LeavesBack ? Start : End;
    [JsonIgnore] public Vector2 Touchdown => LandingEnd + Landing * Touch;

    [JsonIgnore] public float GlideDegrees => MathF.Atan(Glide) * 180 / MathF.PI;

    /// <summary>How far along the runway a place lies, and how far to its left.</summary>
    public Vector2 Local(Vector2 at) => new(Vector2.Dot(at - Start, Along), Vector2.Dot(at - Start, Left));
    public Vector2 At(float along, float left = 0) => Start + Along * along + Left * left;

    public IReadOnlyList<Vector2> Corners => [At(0, -Width / 2), At(Length, -Width / 2), At(Length, Width / 2), At(0, Width / 2)];

    /// <summary>The runway between two places on the map.</summary>
    public Airfield Between(Vector2 start, Vector2 end)
    {
        var d = end - start;
        return this with { X = start.X, Z = start.Y, Length = d.Length(), Heading = d == Vector2.Zero ? Heading : HeadingOf(d) };
    }

    public static float HeadingOf(Vector2 way) => (float)((Math.Atan2(way.X, way.Y) * 180 / Math.PI + 360) % 360);

    /// <summary>What is painted on the end a plane rolls away from: 09 for one that rolls east.</summary>
    public static string NumberOf(float heading)
    {
        int n = (int)MathF.Round((heading % 360 + 360) % 360 / 10);
        return (n == 0 ? 36 : n).ToString("00");
    }
    [JsonIgnore] public string StartNumber => NumberOf(Heading);
    [JsonIgnore] public string EndNumber => NumberOf(Heading + 180);

    /// <summary>The same airfield elsewhere: its ways come along as they lie to the runway.</summary>
    public Airfield WithTaxiwaysOf(Airfield before)
    {
        // Along the runway they stay as far from the nearer end as they were, so a longer runway does not stretch its turns.
        Vector2 Moved(Vector2 p)
        {
            var q = before.Local(p);
            return At(q.X > before.Length / 2 ? q.X + Length - before.Length : q.X, q.Y);
        }
        return this with { TaxiOff = [.. before.TaxiOff.Select(Moved)], TaxiIn = [.. before.TaxiIn.Select(Moved)] };
    }

    public Airfield MovedBy(Vector2 by) => this with { X = X + by.X, Z = Z + by.Y, TaxiOff = [.. TaxiOff.Select(p => p + by)], TaxiIn = [.. TaxiIn.Select(p => p + by)] };

    /// <summary>How long a way is.</summary>
    public static float LengthOf(IReadOnlyList<Vector2> way)
    {
        float sum = 0;
        for (int i = 1; i < way.Count; i++) sum += Vector2.Distance(way[i - 1], way[i]);
        return sum;
    }

    /// <summary>How far a place lies from a way.</summary>
    public static float FarFrom(IReadOnlyList<Vector2> way, Vector2 p)
    {
        float best = way.Count == 1 ? Vector2.Distance(way[0], p) : float.MaxValue;
        for (int i = 1; i < way.Count; i++)
        {
            var (a, d) = (way[i - 1], way[i] - way[i - 1]);
            float t = d == Vector2.Zero ? 0 : Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1);
            best = MathF.Min(best, Vector2.Distance(p, a + d * t));
        }
        return best;
    }

    // ---- The taxiways ----

    /// <summary>
    /// Ways off the runway and back onto it as the game's airports have them: a plane rolls out, turns off, comes back beside the
    /// runway to the parking place, and goes from there to the end it takes off from.
    /// </summary>
    public Airfield WithSuggestedTaxiways()
    {
        float r = Math.Clamp(TurnRadius, 2, Length / 8);
        float side = MathF.Max(60, MathF.Max(Width / 2 + 45, 2 * r + 10)), edge = MathF.Min(20, Length / 10);
        // The place to turn off: far enough for a jet to slow down, near enough that it does not roll forever.
        float off = Math.Clamp(MathF.Max(Length * 0.7f, Touch + 380), 3 * r, MathF.Max(3 * r, MathF.Min(Length - edge, 1100)));
        float park = MathF.Max(off - 140, off * 0.3f);
        // Counted from the end planes come in over; the left of the runway is the right of a plane that lands the other way.
        Vector2 P(float x, float y) => At(LandsBack ? Length - x : x, TaxiRight ? -y : y);
        bool same = LandsBack == LeavesBack;
        float from = same ? edge : Length - edge, roll = same ? 1 : -1;
        float ready = MathF.Max(r + 1, MathF.Min(50, Length / 6));
        return this with
        {
            OwnTaxiways = false,
            TaxiOff = Rounded([P(MathF.Max(0, off - 90), 0), P(off, 0), P(off, side), P(park, side)], r),
            TaxiIn = Rounded([P(park, side), P(from, side), P(from, 0), P(from + roll * ready, 0)], r),
        };
    }

    /// <summary>A way with its corners as turns: a point before each, one in its middle and one behind.</summary>
    public static IReadOnlyList<Vector2> Rounded(IReadOnlyList<Vector2> way, float radius)
    {
        if (way.Count < 3 || radius <= 0) return way;
        var made = new List<Vector2> { way[0] };
        for (int i = 1; i < way.Count - 1; i++)
        {
            var (back, on) = (way[i - 1] - way[i], way[i + 1] - way[i]);
            float a = back.Length(), b = on.Length();
            if (a < 0.1f || b < 0.1f) continue;
            (back, on) = (back / a, on / b);
            float half = MathF.Acos(Math.Clamp(Vector2.Dot(back, on), -1, 1)) / 2; // half the angle between both sides
            if (half > 80 * MathF.PI / 180 || half < 5 * MathF.PI / 180) { made.Add(way[i]); continue; } // hardly a turn, or straight back
            float cut = MathF.Min(radius / MathF.Tan(half), MathF.Min(a, b) * 0.49f), r = cut * MathF.Tan(half);
            var middle = way[i] + Vector2.Normalize(back + on) * (r / MathF.Sin(half));
            made.Add(way[i] + back * cut);
            made.Add(middle + Vector2.Normalize(way[i] - middle) * r);
            made.Add(way[i] + on * cut);
        }
        made.Add(way[^1]);
        return made;
    }

    /// <summary>Whether the way after landing starts on the runway in the direction planes roll, and the one before take-off ends on it facing the right way.</summary>
    [JsonIgnore] public bool TaxiwaysFit => Fits(TaxiOff, true, Landing) && Fits(TaxiIn, false, Leaving);

    private bool Fits(IReadOnlyList<Vector2> way, bool start, Vector2 rolling)
    {
        if (way.Count < 2) return false;
        var (on, a, b) = start ? (way[0], way[0], way[1]) : (way[^1], way[^2], way[^1]);
        var q = Local(on);
        if (q.X < -5 || q.X > Length + 5 || MathF.Abs(q.Y) > MathF.Max(5, Width / 2)) return false;
        return a != b && Vector2.Dot(Vector2.Normalize(b - a), rolling) > 0.7f;
    }

    // ---- ----

    /// <summary>The airfields with ids: those that have none yet get them.</summary>
    public static IReadOnlyList<Airfield> Numbered(IReadOnlyList<Airfield> fields)
    {
        var used = new HashSet<int>();
        if (fields.All(f => f.Id > 0 && used.Add(f.Id))) return fields;
        int next = fields.Select(f => f.Id).DefaultIfEmpty(0).Max() + 1;
        used.Clear();
        return [.. fields.Select(f => f.Id > 0 && used.Add(f.Id) ? f : f with { Id = next++ })];
    }

    /// <summary>Points as [x, y, x, y, …], as the game's configs have them too.</summary>
    private sealed class FlatPoints : JsonConverter<IReadOnlyList<Vector2>>
    {
        public override IReadOnlyList<Vector2> Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            var n = JsonSerializer.Deserialize<float[]>(ref reader, options) ?? [];
            return [.. Enumerable.Range(0, n.Length / 2).Select(i => new Vector2(n[2 * i], n[2 * i + 1]))];
        }

        public override void Write(Utf8JsonWriter writer, IReadOnlyList<Vector2> value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            foreach (var p in value) { writer.WriteNumberValue(p.X); writer.WriteNumberValue(p.Y); }
            writer.WriteEndArray();
        }
    }
}
