using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Config;

/// <summary>
/// The airfields in a terrain's config: <c>ilsPosition</c> and what belongs to it in the terrain's class for the main one, and the
/// same in <c>class SecondaryAirports</c> for the others. The config has no runway, only where planes touch down and which way they
/// come from, so the ends of the runway are worked out from the ways to and from it and from the pieces it is built of.
/// </summary>
public static class AirfieldConfig
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The terrain's airfields; null when it has no config.cpp yet, or one that does not say what terrain it is of.</summary>
    /// <exception cref="FormatException">It is written in a way only Arma's own tools can read.</exception>
    public static IReadOnlyList<Airfield>? Find(TerrainWorld world, ProjectDrive drive)
    {
        if (world.AddonPath is not { Length: > 0 } addon) return null;
        var config = Path.Combine(drive.Resolve(addon), "config.cpp");
        return File.Exists(config) ? Read(config, drive, world) : null;
    }

    /// <summary>
    /// Reads the terrain's airfields and brings them together with those the project has: what was changed here stays, and what
    /// somebody changed in the config meanwhile is taken over.
    /// </summary>
    /// <param name="both">They were changed on both sides; those of the project stay.</param>
    public static void Refresh(TerrainWorld world, ProjectDrive drive, out bool both)
    {
        both = false;
        if (Find(world, drive) is not { } theirs) return;
        world.Airfields = Merge(world.FileAirfields ?? [], world.Airfields, theirs, out both);
        world.FileAirfields = theirs;
    }

    /// <param name="known">What the config said when it was read or written last.</param>
    /// <returns>The same list as <paramref name="ours"/> when nothing is taken over.</returns>
    public static IReadOnlyList<Airfield> Merge(IReadOnlyList<Airfield> known, IReadOnlyList<Airfield> ours, IReadOnlyList<Airfield> theirs, out bool both)
    {
        bool changedThere = !SayTheSame(known, theirs), changedHere = !SayTheSame(known, ours);
        both = changedThere && changedHere && !SayTheSame(theirs, ours);
        return changedThere && !changedHere ? Named(theirs, ours) : ours;
    }

    /// <summary>Airfields of the config with what only the project knows about them.</summary>
    private static List<Airfield> Named(IReadOnlyList<Airfield> theirs, IReadOnlyList<Airfield> ours)
    {
        var left = ours.ToList();
        return [.. theirs.Select(t =>
        {
            if (left.Where(o => Vector2.Distance(o.Middle, t.Middle) < 300).MinBy(o => Vector2.Distance(o.Middle, t.Middle)) is not { } same) return t;
            left.Remove(same);
            return t with { Id = same.Id, Name = same.Name, Width = same.Width, TurnRadius = same.TurnRadius, EvenSlope = same.EvenSlope, Border = same.Border, LevelTaxiways = same.LevelTaxiways, GroundLayer = same.GroundLayer };
        })];
    }

    /// <summary>Whether both would be written the same way into a config.</summary>
    public static bool SayTheSame(IReadOnlyList<Airfield> a, IReadOnlyList<Airfield> b) => a.Count == b.Count && a.Zip(b).All(p => SayTheSame(p.First, p.Second));

    private static bool SayTheSame(Airfield a, Airfield b)
    {
        static bool Near(Vector2 p, Vector2 q) => Vector2.DistanceSquared(p, q) < 0.0025f;
        static bool Same(IReadOnlyList<Vector2> p, IReadOnlyList<Vector2> q) => p.Count == q.Count && p.Zip(q).All(x => Near(x.First, x.Second));
        return Near(a.Touchdown, b.Touchdown) && Vector2.Distance(a.Landing, b.Landing) < 0.001f && Math.Abs(a.Glide - b.Glide) < 0.0001f
            && a.LandsBack == a.LeavesBack == (b.LandsBack == b.LeavesBack) && Same(a.TaxiOff, b.TaxiOff) && Same(a.TaxiIn, b.TaxiIn);
    }

    // ---- Reading ----

    /// <param name="world">For the pieces runways are built of; without it only the ways tell how long a runway is.</param>
    public static IReadOnlyList<Airfield>? Read(string config, ProjectDrive? drive = null, TerrainWorld? world = null)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(config))!;
        var root = ConfigParser.Parse(PlaceNames.WithIncludes(PlaceNames.WithoutComments(File.ReadAllText(config)), folder, drive, 0));
        var worlds = root.Class("CfgWorlds");
        var name = root.Class("CfgWorldList")?.Classes.LastOrDefault()?.Name;
        var w = name is null ? worlds?.Classes.LastOrDefault(c => c.GetString("worldName") is not null) : worlds?.Class(name);
        if (w is null) return null;

        var pieces = world is null ? [] : Pieces(world);
        var found = new List<Airfield>();
        if (One(w, "", pieces) is { } main) found.Add(main);
        foreach (var c in w.Class("SecondaryAirports")?.Classes ?? [])
            if (One(c, c.Name.Replace('_', ' '), pieces) is { } other) found.Add(other);
        return Airfield.Numbered([.. found.Select((f, i) => f.Name.Length > 0 ? f : f with { Name = i == 0 ? Tr("Airfield") : Tr("Airfield ") + (i + 1) })]);
    }

    private static Airfield? One(ConfigClass c, string name, IReadOnlyList<Piece> pieces)
    {
        if (c.GetNumbers("ilsPosition") is not { Length: >= 2 } at || c.GetNumbers("ilsDirection") is not { Length: >= 3 } from) return null;
        var (off, on) = (Way("ilsTaxiOff"), Way("ilsTaxiIn"));
        var back = new Vector2((float)from[0], (float)from[2]); // towards the plane that comes in
        if (at[0] == 0 && at[1] == 0 && off.Count == 0 && on.Count == 0 || back.Length() < 0.01f) return null; // none, as in a config without an airfield
        var (touch, way) = (new Vector2((float)at[0], (float)at[1]), Vector2.Normalize(-back));

        var (start, end, width) = Runway(touch, way, off, on, pieces);
        bool leavesBack = c.GetNumber("takeOffReversed") is > 0;
        // The first end is the western one, or the southern one of a runway that runs north, as on a map.
        bool turned = way.X < -0.001f || Math.Abs(way.X) <= 0.001f && way.Y < 0;
        var (a, along) = turned ? (touch + way * end, -way) : (touch + way * start, way);
        return new Airfield
        {
            Name = name, X = a.X, Z = a.Y, Heading = Airfield.HeadingOf(along), Length = end - start, Width = width,
            LandsBack = turned, LeavesBack = turned != leavesBack, Glide = (float)from[1], Touch = -start, TaxiOff = off, TaxiIn = on, OwnTaxiways = true,
        };

        IReadOnlyList<Vector2> Way(string key)
        {
            var n = c.GetNumbers(key) ?? [];
            return [.. Enumerable.Range(0, n.Length / 2).Select(i => new Vector2((float)n[2 * i], (float)n[2 * i + 1]))];
        }
    }

    private readonly record struct Piece(Vector2 At, Vector2 A, Vector2 B);

    /// <summary>What runways are built of: flat models that have it in their name.</summary>
    private static List<Piece> Pieces(TerrainWorld world)
    {
        var those = world.Models.Models.Select(m => m.HasBounds && Path.GetFileName(m.Path).Contains("runway", StringComparison.OrdinalIgnoreCase) && m.BoundsMax!.Value.Y - m.BoundsMin!.Value.Y < 2).ToArray();
        var made = new List<Piece>();
        if (!those.Contains(true)) return made;
        foreach (var o in world.Objects)
        {
            if (o.Deleted || !those[o.ModelIndex]) continue;
            var (t, m) = (o.Transform, world.Models[o.ModelIndex]);
            var half = (m.BoundsMax!.Value - m.BoundsMin!.Value) / 2;
            made.Add(new(new(t.M41, t.M43), new Vector2(t.M11, t.M13) * half.X, new Vector2(t.M31, t.M33) * half.Z));
        }
        return made;
    }

    /// <summary>Where the runway begins and ends, counted from the touchdown point along the way planes roll, and how wide it is.</summary>
    private static (float Start, float End, float Width) Runway(Vector2 touch, Vector2 way, IReadOnlyList<Vector2> off, IReadOnlyList<Vector2> on, IReadOnlyList<Piece> pieces)
    {
        var left = new Vector2(-way.Y, way.X);
        var parts = pieces.Select(p => (X: Vector2.Dot(p.At - touch, way), Y: Vector2.Dot(p.At - touch, left),
                Along: MathF.Abs(Vector2.Dot(p.A, way)) + MathF.Abs(Vector2.Dot(p.B, way)), Across: MathF.Abs(Vector2.Dot(p.A, left)) + MathF.Abs(Vector2.Dot(p.B, left))))
            .Where(p => MathF.Abs(p.Y) < 15).OrderBy(p => p.X - p.Along).ToList();
        // The pieces that lie end to end around the touchdown point.
        int k = parts.FindIndex(p => p.X - p.Along <= 0 && p.X + p.Along >= 0);
        if (k >= 0)
        {
            var (low, high) = (parts[k].X - parts[k].Along, parts[k].X + parts[k].Along);
            for (bool more = true; more;)
            {
                more = false;
                foreach (var p in parts)
                {
                    if (p.X - p.Along > high + 20 || p.X + p.Along < low - 20 || p.X - p.Along >= low && p.X + p.Along <= high) continue;
                    (low, high, more) = (MathF.Min(low, p.X - p.Along), MathF.Max(high, p.X + p.Along), true);
                }
            }
            if (high - low > 200) return (Tens(low), Tens(high), Math.Clamp(MathF.Round(parts.Where(p => p.X > low && p.X < high).Max(p => MathF.Abs(p.Y) + p.Across) * 2), 10, 100));
        }
        static float Tens(float v) => MathF.Round(v / 10) * 10; // the pieces are a little shorter than what they stand for
        // Else as far as the ways use it: planes turn onto it at one end and off it at the other.
        var used = off.Concat(on).Select(p => p - touch).Where(d => MathF.Abs(Vector2.Dot(d, left)) < 6).Select(d => Vector2.Dot(d, way)).ToList();
        float first = MathF.Min(-90, used.DefaultIfEmpty(0).Min() - 20), last = MathF.Max(400, used.DefaultIfEmpty(0).Max() + 40);
        return (first, last, last - first < 900 ? 25 : 40); // without pieces it is most likely a strip of grass or dirt
    }

    // ---- Writing ----

    /// <summary>What goes into the terrain's class in CfgWorlds, each line with <paramref name="indent"/> before it but the first.</summary>
    public static string Text(IReadOnlyList<Airfield> fields, string indent)
    {
        if (fields.Count == 0)
            return string.Join("\n" + indent, "ilsPosition[] = { 0, 0 };", "ilsDirection[] = { 0, 0.08, 1 };", "ilsTaxiIn[] = {};", "ilsTaxiOff[] = {};", "drawTaxiway = 0;", "class SecondaryAirports {};");
        var lines = new List<string>(Lines(fields[0]));
        if (fields.Count == 1) lines.Add("class SecondaryAirports {};");
        else
        {
            lines.Add("class SecondaryAirports");
            lines.Add("{");
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in fields.Skip(1))
            {
                var name = Regex.Replace(f.Name, "[^A-Za-z0-9_]", "_").Trim('_');
                if (name.Length == 0 || char.IsAsciiDigit(name[0])) name = ("Airfield_" + name).TrimEnd('_');
                var free = name;
                for (int n = 2; !used.Add(free); n++) free = $"{name}_{n}";
                lines.Add($"    class {free}");
                lines.Add("    {");
                lines.AddRange(Lines(f).Select(l => "        " + l));
                lines.Add("    };");
            }
            lines.Add("};");
        }
        return string.Join("\n" + indent, lines);
    }

    private static IEnumerable<string> Lines(Airfield f)
    {
        var (at, way) = (f.Touchdown, -f.Landing);
        yield return $"ilsPosition[] = {{ {N(at.X)}, {N(at.Y)} }};";
        yield return $"ilsDirection[] = {{ {D(way.X)}, {D(f.Glide)}, {D(way.Y)} }};";
        if (f.LandsBack != f.LeavesBack) yield return "takeOffReversed = 1;";
        yield return $"ilsTaxiIn[] = {{{Way(f.TaxiIn)}}};";
        yield return $"ilsTaxiOff[] = {{{Way(f.TaxiOff)}}};";
        yield return "drawTaxiway = 0;";
    }

    private static string Way(IReadOnlyList<Vector2> way)
    {
        if (way.Count == 0) return "";
        var made = new StringBuilder(" ");
        for (int i = 0; i < way.Count; i++) made.Append(i == 0 ? "" : ", ").Append(N(way[i].X)).Append(", ").Append(N(way[i].Y));
        return made.Append(' ').ToString();
    }

    private static string N(float v) => (Math.Round(v, 2) + 0.0).ToString("0.##", Inv);
    private static string D(float v) => (Math.Round(v, 6) + 0.0).ToString("0.######", Inv);
}
