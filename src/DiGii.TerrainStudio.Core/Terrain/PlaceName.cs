using System.Text.RegularExpressions;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>A name on the terrain's map, from <c>class Names</c> of its config (metres from the terrain's corner, X east, Z north).</summary>
/// <param name="Type">Arma's location type: NameCityCapital, NameCity, NameVillage, NameLocal, NameMarine, Airport, Hill, ...</param>
public sealed partial record PlaceName(string Name, string Type, float X, float Z)
{
    /// <summary>Tells the names of one terrain apart while it is open; 0 until the terrain has it.</summary>
    public int Id { get; init; }

    /// <summary>The name of its class in the config. Missions may know the place by it, so it stays when the place gets another name.</summary>
    public string Class { get; init; } = "";

    /// <summary>The area the name stands for, half its length along <see cref="Angle"/>. The game does not draw it, scripts read it.</summary>
    public float RadiusA { get; init; } = 100;

    /// <summary>Half its width.</summary>
    public float RadiusB { get; init; } = 100;

    /// <summary>How far the area is turned, in degrees clockwise.</summary>
    public float Angle { get; init; }

    /// <summary>Whether both say the same about a place, whatever their ids.</summary>
    public bool SaysAs(PlaceName o) => Name == o.Name && string.Equals(Type, o.Type, StringComparison.OrdinalIgnoreCase) && Near(X, o.X) && Near(Z, o.Z)
        && Near(RadiusA, o.RadiusA) && Near(RadiusB, o.RadiusB) && Near(Angle, o.Angle);

    /// <summary>Configs are written with two decimals.</summary>
    public static bool Near(float a, float b) => Math.Abs(a - b) < 0.0051f;

    /// <summary>The names with ids and classes: those that have none yet get them.</summary>
    public static IReadOnlyList<PlaceName> Numbered(IReadOnlyList<PlaceName> places)
    {
        var used = new HashSet<int>();
        if (places.All(p => p.Id > 0 && p.Class.Length > 0 && used.Add(p.Id))) return places;
        int next = places.Select(p => p.Id).DefaultIfEmpty(0).Max() + 1;
        var (made, ids) = (new List<PlaceName>(), new HashSet<int>());
        foreach (var p in places)
        {
            var q = p.Id > 0 && ids.Add(p.Id) ? p : p with { Id = next++ };
            made.Add(q.Class.Length > 0 ? q : q with { Class = ClassFor(q.Name, places.Concat(made).Select(o => o.Class)) });
        }
        return made;
    }

    /// <summary>
    /// A class for a new name: Item20 where the others are Item0 to Item19 (as Terrain Builder's users write them), else made of
    /// the name itself.
    /// </summary>
    public static string ClassFor(string name, IEnumerable<string> others)
    {
        var used = others.Where(c => c.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var counted = used.Select(c => Counted().Match(c)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).ToList();
        if (counted.Count > 0 && counted.Count * 2 >= used.Count) return "Item" + (counted.Max() + 1);
        var made = NotAllowed().Replace(name, "_").Trim('_');
        if (made.Length == 0 || char.IsAsciiDigit(made[0])) made = ("Place_" + made).TrimEnd('_');
        var free = made;
        for (int n = 2; used.Contains(free); n++) free = $"{made}_{n}";
        return free;
    }

    [GeneratedRegex(@"^Item(\d{1,6})$", RegexOptions.IgnoreCase)]
    private static partial Regex Counted();

    [GeneratedRegex("[^A-Za-z0-9_]")]
    private static partial Regex NotAllowed();
}

/// <summary>A kind of place the editor offers, with the usual size of its area on Arma's own maps.</summary>
public sealed record PlaceKind(string Type, string Title, float RadiusA, float RadiusB)
{
    // Rounded from the middle values of Altis, Stratis, Tanoa, Livonia and Malden (December 2026).
    public static IReadOnlyList<PlaceKind> All { get; } =
    [
        new("NameCityCapital", Tr("Capital"), 500, 200), new("NameCity", Tr("City"), 500, 225),
        new("NameVillage", Tr("Village"), 200, 150), new("NameLocal", Tr("Local name"), 300, 150),
        new("Hill", Tr("Hill"), 200, 150), new("NameMarine", Tr("Water"), 500, 200),
        new("Airport", Tr("Airport"), 300, 100), new("ViewPoint", Tr("Viewpoint"), 75, 50),
    ];

    /// <summary>The kind of an Arma type; null for the ones the editor only shows (RockArea, StrongpointArea, ...).</summary>
    public static PlaceKind? Of(string type) => All.FirstOrDefault(k => string.Equals(k.Type, type, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Brings together what was changed here and what somebody changed in the config meanwhile.</summary>
public static class PlaceMerge
{
    /// <param name="known">The names as the file had them when it was last read or written here.</param>
    /// <param name="mine">The names as they are here.</param>
    /// <param name="theirs">The names as the file has them now.</param>
    /// <param name="both">Places changed on both sides: what was changed here counts.</param>
    public static IReadOnlyList<PlaceName> Merge(IReadOnlyList<PlaceName> known, IReadOnlyList<PlaceName> mine, IReadOnlyList<PlaceName> theirs, out IReadOnlyList<string> both)
    {
        var (was, now) = (ByClass(known), ByClass(theirs));
        var clash = new List<string>();
        var made = new List<PlaceName>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var renamed = new List<PlaceName>();
        foreach (var m in mine)
        {
            was.TryGetValue(m.Class, out var w);
            now.TryGetValue(m.Class, out var t);
            if (t is null)
            {
                if (w is not null && w.SaysAs(m)) continue; // taken out of the file, and not changed here
                made.Add(m);
            }
            else if (w is null && !t.SaysAs(m)) { renamed.Add(m); continue; } // added on both sides under one class
            else if (w is null || w.SaysAs(m)) made.Add(t with { Id = m.Id });
            else
            {
                if (!t.SaysAs(w) && !t.SaysAs(m)) clash.Add(m.Name);
                made.Add(m);
            }
            taken.Add(m.Class);
        }
        foreach (var t in theirs)
            if (!taken.Contains(t.Class) && !was.ContainsKey(t.Class)) made.Add(t with { Id = 0 });
        foreach (var m in renamed) made.Add(m with { Class = PlaceName.ClassFor(m.Name, made.Select(p => p.Class).Concat(theirs.Select(p => p.Class))) });
        both = clash;
        return PlaceName.Numbered(made);
    }

    /// <summary>How many names a file with <paramref name="there"/> lacks, has too many or has otherwise.</summary>
    public static (int Added, int Changed, int Removed) Differences(IReadOnlyList<PlaceName> there, IReadOnlyList<PlaceName> here)
    {
        var (old, now) = (ByClass(there), ByClass(here));
        return (here.Count(p => !old.ContainsKey(p.Class)), here.Count(p => old.TryGetValue(p.Class, out var o) && !o.SaysAs(p)), there.Count(p => !now.ContainsKey(p.Class)));
    }

    private static Dictionary<string, PlaceName> ByClass(IReadOnlyList<PlaceName> places)
    {
        var made = new Dictionary<string, PlaceName>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in places) made[p.Class] = p;
        return made;
    }
}
