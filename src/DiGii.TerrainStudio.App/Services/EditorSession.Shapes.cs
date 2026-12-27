using System.Globalization;
using System.Numerics;
using DiGii.TerrainStudio.App.ViewModels;
using DiGii.TerrainStudio.Areas;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.Roads;
using DiGii.TerrainStudio.Formats.Shapes;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>What the shapes of a file become. Those that change the ground come first, those that stand on it later.</summary>
public enum ShapeUse { Heights, Ground, Roads, Lines, Objects, Zones, Places }

/// <summary>A setting that is the same for all shapes of a file, or read for each from a column of its table.</summary>
public readonly record struct ShapeValue<T>(T All, int Column = -1);

/// <summary>A file to import, and how.</summary>
public sealed record ShapeJob(ShapeLayer Layer, ShapeUse Use)
{
    /// <summary>The column with their names; -1 = they are counted.</summary>
    public int Name { get; init; } = -1;

    /// <summary>Of zones and lines, by name.</summary>
    public ShapeValue<string> Recipe { get; init; } = new("");
    public bool FillZones { get; init; } = true;
    public AreaWay Way { get; init; }

    /// <summary>What an area is levelled to, null for the average of its edge; or by how much it is raised.</summary>
    public ShapeValue<float?> Height { get; init; } = new(null);
    public ShapeValue<string> Surface { get; init; } = new("");
    public float Uneven { get; init; }
    public bool WholePieces { get; init; } = true;
    public ShapeValue<int> RoadType { get; init; } = new(3);

    /// <summary>Metres within which the end of a road goes to another road; 0 leaves it where it is.</summary>
    public float Join { get; init; }
    public bool ReplaceRoads { get; init; }

    /// <summary>A model by its path or, from a column, by its name.</summary>
    public ShapeValue<string> Model { get; init; } = new("");

    /// <summary>Degrees; null for any.</summary>
    public ShapeValue<float?> Turned { get; init; } = new(null);
    public ShapeValue<(float From, float To)> Size { get; init; } = new((1, 1));

    /// <summary>The object layer by name; one that is not there yet is made.</summary>
    public string Into { get; init; } = "";
    public ShapeValue<string> Kind { get; init; } = new("NameLocal");
}

/// <summary>Where the numbers in a file count from, and by how much its shapes are moved.</summary>
public readonly record struct ShapeOrigin(double Easting, double Northing, Vector2 Move = default)
{
    public Vector2[] OnMap(ShapePart p)
    {
        var move = Move;
        return move == default ? p.OnMap(Easting, Northing) : [.. p.OnMap(Easting, Northing).Select(q => q + move)];
    }
}

public enum ShapeOutput { Zones, Lines, Roads, Places, Selection, Frame }

/// <summary>What a shapefile is written from; the points count from the terrain's corner.</summary>
public sealed record ShapesOut(ShapeKind Kind, IReadOnlyList<Vector2[][]> Records, ShapeTable Table);

/// <summary>Shapefiles in and out, all from one window.</summary>
public sealed partial class EditorSession
{
    /// <summary>Opens the window for shapefiles.</summary>
    /// <param name="use">Lets the person choose files first, whose shapes become this where they can.</param>
    /// <param name="output">Opens the page for writing with only this ticked.</param>
    /// <param name="export">Opens the page for writing with what is usually wanted.</param>
    public async Task AskShapesAsync(ShapeUse? use = null, ShapeOutput? output = null, bool export = false)
    {
        if (Dialogs is not { } d || IsLoading || IsBuilding || IsGroundWorking || Terrain is null) return;
        IReadOnlyList<string> files = use is null ? [] : await d.OpenFilesAsync(Tr("Import shapefiles"), Tr("Shapefiles"), ["*.shp"]);
        if (use is not null && files.Count == 0 || Terrain is null) return;
        FinishPending();
        if (Mask is null && readingMask is null) // the names of the surfaces; a terrain without them can still take the rest
        {
            readQuietly = true;
            readingMask = ReadMaskAsync(Terrain);
        }
        using var form = new ShapesViewModel(this, output);
        if (files.Count > 0) await form.AddAsync(files, use);
        if (export) form.TurnCommand.Execute("export");
        await d.ShapesAsync(form);
    }

    private string? shapesFolder;

    /// <summary>Where shapefiles were written last; at first a folder beside the project.</summary>
    public string ShapesFolder
    {
        get => shapesFolder ?? (Terrain is { } t ? Path.Combine(Path.GetDirectoryName(ProjectPath ?? DefaultProjectFile(t.World.Name))!, "Shapefiles") : "");
        set => shapesFolder = value;
    }

    /// <summary>Whether a place lies on the terrain; its edge counts.</summary>
    private static bool OnTerrain(TerrainWorld w, Vector2 p) => p.X >= -1 && p.Y >= -1 && p.X <= w.SizeMeters + 1 && p.Y <= w.SizeMeters + 1;

    /// <summary>The origin with which more of the shapes lie on the terrain: Terrain Builder adds 200,000 to the easting, a file drawn elsewhere may count from the corner.</summary>
    public bool ShapesCountFromCorner(IEnumerable<ShapePart> parts)
    {
        if (Terrain is not { } t) return false;
        var (all, frame) = (parts.ToList(), t.World.Mapframe);
        int On(double e, double n) => all.Count(p => p.OnMap(e, n).Any(q => OnTerrain(t.World, q)));
        return On(frame.Easting, frame.Northing) < On(0, 0);
    }

    private List<(ShapePart Part, Vector2[] Points)> Lying(ShapeJob job, ShapeOrigin origin) =>
        [.. job.Layer.Parts.Select(p => (Part: p, Points: origin.OnMap(p))).Where(p => p.Points.Any(q => OnTerrain(Terrain!.World, q)))];

    /// <summary>How many things a file would make, and what is wrong with it. Nothing is changed.</summary>
    public (int Count, string? Problem) CheckShapes(ShapeJob job, ShapeOrigin origin)
    {
        if (Terrain is not { } t) return (0, Tr("No terrain open"));
        var lying = Lying(job, origin);
        var (layer, world) = (job.Layer, t.World);

        // Values of a column that say nothing here, each once.
        List<string> Strange(int column, Func<string, bool> known) =>
            column < 0 ? [] : [.. lying.Select(p => layer.Of(p.Part, column)).Distinct(StringComparer.OrdinalIgnoreCase).Where(v => !known(v)).Select(v => v.Length == 0 ? Tr("nothing") : v)];
        string? Say(List<string> strange, string what, string then) =>
            strange.Count == 0 ? null : $"{what}: {string.Join(", ", strange.Take(3))}{(strange.Count > 3 ? Tr($" and {strange.Count - 3} more") : "")}{then}";

        switch (job.Use)
        {
            case ShapeUse.Heights:
                return (lying.Count(p => IsOutside(p.Part)), ActiveHeightLayer is { } h && (h.Locked || !h.Visible || h.Strength <= 0) ? Tr($"Height layer {h.Name} is {(h.Locked ? Tr("locked") : Tr("hidden"))}")
                    : Say(Strange(job.Height.Column, v => ShapeTable.Number(v) is not null), Tr("No height"), job.Way == AreaWay.Level ? Tr(", the average of the edge is taken") : Tr(", left as it is")));
            case ShapeUse.Ground:
                if (Mask is not { } mask) return (0, Tr("The surfaces of the ground are not known"));
                var ground = lying.Where(p => IsOutside(p.Part)).ToList();
                return (ground.Count(p => SurfaceNamed(mask, Value(job.Surface, layer, p.Part)) >= 0), Say(Strange(job.Surface.Column, v => SurfaceNamed(mask, v) >= 0), Tr("No surface"), Tr(", left out")));
            case ShapeUse.Zones:
                return (lying.Count, Say(Strange(job.Recipe.Column, v => v.Length == 0 || FindRecipe(v) is not null), Tr("No recipe"), Tr(", stays empty")));
            case ShapeUse.Lines:
                return (lying.Count, Say(Strange(job.Recipe.Column, v => FindLineRecipe(v) is not null), Tr("No recipe"), ", " + (LineRecipeInUse.Name is { Length: > 0 } n ? n : Tr("the one in use")) + Tr(" is taken")));
            case ShapeUse.Roads:
                return (lying.Count, Say(Strange(job.RoadType.Column, v => ShapeTable.Number(v) is { } k && (RoadTypes.ContainsKey((int)k) || (LibraryBeside(layer)?.ContainsKey((int)k) ?? false))), Tr("No road type"), ""));
            case ShapeUse.Objects:
                if (job.Model.Column < 0) return job.Model.All.Length == 0 ? (0, Tr("Choose a model")) : (lying.Count, null);
                var missing = TbObjectExchange.ResolveNames(world, lying.Select(p => layer.Of(p.Part, job.Model.Column))).Missing.ToHashSet(StringComparer.OrdinalIgnoreCase);
                return (lying.Count(p => !missing.Contains(layer.Of(p.Part, job.Model.Column))), Say([.. missing.Select(m => m.Length == 0 ? Tr("nothing") : m)], Tr("No model"), Tr(", left out")));
            default:
                int unnamed = job.Name < 0 ? lying.Count : lying.Count(p => layer.Of(p.Part, job.Name).Length == 0);
                return (lying.Count - unnamed, job.Name < 0 ? Tr("Choose the column with the names") : unnamed > 0 ? Tr($"{unnamed:N0} without a name, left out") : null);
        }
    }

    /// <summary>About how many objects the zones of a file get.</summary>
    public double ShapesFillEstimate(ShapeJob job, ShapeOrigin origin)
    {
        double all = 0;
        foreach (var (part, points) in Lying(job, origin))
            if (IsOutside(part) && FindRecipe(Value(job.Recipe, job.Layer, part)) is { } recipe) all += ZoneEstimate(new Zone { Id = 0, Points = points, Recipe = recipe });
        return all;
    }

    private static bool IsOutside(ShapePart p) => p.Clockwise >= 0;
    private static string Value(ShapeValue<string> v, ShapeLayer layer, ShapePart p) => v.Column < 0 ? v.All : layer.Of(p, v.Column);
    private static int SurfaceNamed(SurfaceMask m, string name) => name.Length == 0 ? -1 : m.Surfaces.FindIndex(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) is >= 0 and var k ? k
        : m.Surfaces.FindIndex(s => string.Equals(Nice(s.Name, m), name, StringComparison.OrdinalIgnoreCase));
    private static IReadOnlyDictionary<int, RoadType>? LibraryBeside(ShapeLayer layer)
    {
        try { return RoadShapes.FindLibrary(layer.File); }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The shapes of all files go into the terrain as one undo step.</summary>
    public async Task<bool> ImportShapesAsync(IReadOnlyList<ShapeJob> jobs, ShapeOrigin origin)
    {
        if (Terrain is not { } t || History is null || jobs.Count == 0) return false;
        var world = t.World;
        jobs = [.. jobs.OrderBy(j => j.Use)];
        if (jobs.Any(j => j.Use == ShapeUse.Ground) && !await EnsureMaskAsync()) { Warn(Tr("The surfaces of the ground could not be read.")); return false; }

        if (jobs.Any(j => j.Use == ShapeUse.Zones && j.FillZones) && readingMask is { } reading) await reading; // recipes can ask for surfaces

        // Models that are not in use yet: their sizes are read first.
        var models = new Dictionary<ShapeJob, Dictionary<string, string>>();
        foreach (var j in jobs.Where(j => j.Use == ShapeUse.Objects))
            models[j] = j.Model.Column < 0 ? new() { [""] = j.Model.All } : TbObjectExchange.ResolveNames(world, j.Layer.Parts.Select(p => j.Layer.Of(p, j.Model.Column))).Paths;
        var fresh = await ReadModelsAsync(models.Values.SelectMany(m => m.Values).Where(p => !world.Models.TryGetIndex(p, out _)).Distinct(StringComparer.OrdinalIgnoreCase));
        if (Terrain != t || History is null) return false; // closed meanwhile
        AddModels(fresh);

        FinishPending();
        PrepareLines(LineList.Select(l => l.Recipe).Concat(jobs.Where(j => j.Use == ShapeUse.Lines).SelectMany(j => j.Layer.Parts.Select(p => LineRecipeOf(j, p)).Distinct())));
        var made = new List<string>();
        var newest = Array.Empty<int>();
        recordingArea = true;
        try
        {
            Record(jobs.Count == 1 ? Tr("Import ") + jobs[0].Layer.Name : Tr($"Import {jobs.Count} shapefiles"), steps =>
            {
                foreach (var j in jobs)
                {
                    var lying = Lying(j, origin);
                    if (j.Layer.Parts.Count > lying.Count) Warn(Tr($"{j.Layer.Parts.Count - lying.Count:N0} shapes of {j.Layer.Name} lie outside the terrain and were left out."));
                    if (lying.Count == 0) continue;
                    if (j.Use is ShapeUse.Heights or ShapeUse.Ground && lying.Count(p => !IsOutside(p.Part)) is > 0 and var holes) Warn(Tr($"{j.Layer.Name} has {holes:N0} holes in its areas; they are filled as well."));
                    if (j.Use switch
                    {
                        ShapeUse.Zones => ZonesOf(steps, world, j, lying),
                        ShapeUse.Heights or ShapeUse.Ground => AreasOf(steps, world, j, lying),
                        ShapeUse.Lines => LinesOf(steps, world, j, lying),
                        ShapeUse.Roads => RoadsOf(steps, world, j, lying),
                        ShapeUse.Objects => ObjectsOf(steps, world, j, lying, models[j], out newest),
                        _ => PlacesOf(steps, world, j, lying),
                    } is { } said) made.Add(said);
                }
            });
        }
        finally { recordingArea = false; }
        if (made.Count == 0) { Warn(Tr("Nothing was imported.")); return false; }
        TakeArea(area?.Id ?? 0);
        AreasChanged?.Invoke();
        Info(Tr($"Imported {string.Join(", ", made)} from {(jobs.Count == 1 ? jobs[0].Layer.Name : Tr($"{jobs.Count} shapefiles"))}."));
        if (jobs.Select(j => j.Use).Distinct().Count() == 1) ShowImported(jobs[0].Use, newest);
        return true;
    }

    /// <summary>The tool that works on what was just imported.</summary>
    private void ShowImported(ShapeUse use, int[] objects)
    {
        switch (use)
        {
            case ShapeUse.Heights: SetHeightTool(HeightTool.Area); break;
            case ShapeUse.Ground: SetSurfaceTool(SurfaceTool.Area); break;
            case ShapeUse.Roads: Tool = EditTool.Roads; break;
            case ShapeUse.Lines: Tool = EditTool.Line; break;
            case ShapeUse.Zones: Tool = EditTool.Zone; break;
            case ShapeUse.Places: Tool = EditTool.Names; break;
            default: Select(objects); break;
        }
    }

    private static string Some(int n, string one, string? many = null) => Texts.Some(n, one, many);

    /// <summary>The name a shape has in the file, else the file's own with a number.</summary>
    private static string NameOf(ShapeJob j, ShapePart p, int number) => j.Layer.Of(p, j.Name) is { Length: > 0 } name ? name : $"{Path.GetFileNameWithoutExtension(j.Layer.File)} {number}";

    private string? ZonesOf(Steps steps, TerrainWorld world, ShapeJob j, List<(ShapePart Part, Vector2[] Points)> lying)
    {
        var added = new List<Zone>();
        int id = world.NewZoneId(), clear = j.Layer.Table.Find("CLEARING");
        foreach (var (part, points) in lying)
        {
            bool hole = !IsOutside(part) || ShapeTable.Number(j.Layer.Of(part, clear)) is > 0;
            int number = added.Count(a => a.KeepClear == hole) + 1;
            var recipe = hole ? null : FindRecipe(Value(j.Recipe, j.Layer, part));
            added.Add(new Zone
            {
                Id = id++, Points = points, KeepClear = hole, Seed = (ulong)Random.Shared.Next(1, 1000), Recipe = recipe?.Copy() ?? new ZoneRecipe(),
                Name = hole && j.Layer.Of(part, j.Name).Length == 0 ? Tr($"{Path.GetFileNameWithoutExtension(j.Layer.File)} clearing {number}") : NameOf(j, part, number),
            });
        }
        steps.Do(new ChangeZones("", world.Zones.ToArray(), [.. world.Zones, .. added]));
        int placed = 0;
        string? problem = null;
        if (j.FillZones)
            foreach (var z in added.Where(z => !z.KeepClear && z.Recipe.Layers.Count > 0))
            {
                var filler = Filler(world);
                foreach (var l in z.Recipe.Layers) SurfacesKnown(l.Fill);
                if (filler.Problem(z) is { } why) { problem ??= why; continue; }
                var fill = filler.Fill(z);
                steps.Add(fill);
                placed += fill.Placed;
            }
        if (problem is not null) Warn(problem + ".");
        var clearings = added.Count(z => z.KeepClear);
        return Some(added.Count - clearings, "zone") + (clearings > 0 ? Tr(" and ") + Some(clearings, "clearing") : "") + (placed > 0 ? Tr($" with {Some(placed, "object")}") : "");
    }

    private string? AreasOf(Steps steps, TerrainWorld world, ShapeJob j, List<(ShapePart Part, Vector2[] Points)> lying)
    {
        var kind = j.Use == ShapeUse.Heights ? AreaKind.Height : AreaKind.Surface;
        HeightLayer? create = kind == AreaKind.Height && ActiveHeightLayer is null ? new HeightLayer { Id = world.HeightLayers.Select(l => l.Id).DefaultIfEmpty().Max() + 1, Name = Tr("By hand") } : null;
        int id = world.FilledAreas.Select(a => a.Id).DefaultIfEmpty().Max() + 1;
        var added = new List<FilledArea>();
        foreach (var (part, points) in lying.Where(p => IsOutside(p.Part)))
        {
            var a = new FilledArea { Id = id, Kind = kind, Points = points, Name = NameOf(j, part, added.Count + 1) };
            if (kind == AreaKind.Height)
            {
                var kept = Settings.HeightFill;
                float? value = j.Height.Column < 0 ? j.Height.All : (float?)ShapeTable.Number(j.Layer.Of(part, j.Height.Column));
                a = a with { Way = j.Way, Border = kept.Border, Protection = kept.Protection, ObjectsFollow = kept.ObjectsFollow, Layer = create?.Id ?? ActiveHeightLayer!.Id };
                if (j.Way == AreaWay.Level) a = a with { Height = value ?? 0, OwnHeight = value is not null };
                else if (j.Way == AreaWay.Raise) { if (value is null) continue; a = a with { By = value.Value }; }
            }
            else
            {
                if (SurfaceNamed(world.Mask!, Value(j.Surface, j.Layer, part)) is not (>= 0 and var surface)) continue;
                a = a with { Surface = world.Mask!.Surfaces[surface].Name, Uneven = j.Uneven };
            }
            added.Add(a.Clamped());
            id++;
        }
        if (added.Count == 0) return null;
        if (FillProblem(added[0], create) is { } problem) { Warn(problem + "."); return null; }
        new AreaWork(world, Index, steps.Do, steps.Done).Change([.. world.FilledAreas, .. added], added.Select(a => a.Id).ToHashSet(), create: create);
        int full = added.Count(a => world.FilledAreas.First(o => o.Id == a.Id).Full.Count > 0);
        if (full > 0) Warn(Tr($"{Some(full, "area")} of {j.Layer.Name} could not be painted everywhere: tiles there have their 6 surfaces already."));
        return Some(added.Count, kind == AreaKind.Height ? j.Way switch { AreaWay.Level => "levelled area", AreaWay.Raise => "raised area", _ => "evened area" } : "painted area");
    }

    private LineRecipe LineRecipeOf(ShapeJob j, ShapePart p) => FindLineRecipe(Value(j.Recipe, j.Layer, p)) ?? LineRecipeInUse;

    private string? LinesOf(Steps steps, TerrainWorld world, ShapeJob j, List<(ShapePart Part, Vector2[] Points)> lying)
    {
        var into = (uint)ActiveLayer < (uint)world.Layers.Count ? world.Layers[ActiveLayer] : null;
        int made = 0;
        string? problem = null;
        foreach (var (part, all) in lying)
        {
            var recipe = LineRecipeOf(j, part);
            var points = all;
            bool closed = points.Length > 3 && Vector2.Distance(points[0], points[^1]) < 0.05f && recipe.Kind != LineKind.Wired;
            if (closed) points = points[..^1];
            if (j.WholePieces && LengthsOf(recipe) is { } known)
            {
                points = (Vector2[])points.Clone();
                for (int i = 1; i < points.Length; i++) points[i] = known.Pieces.Corner(points[i], (points[i - 1], 0), closed && i == points.Length - 1 ? (points[0], 0) : null);
            }
            var line = LineWork.Beside(world, new ObjectLine
            {
                Id = world.NewZoneId(), Points = points, Closed = closed, Recipe = recipe, Seed = (ulong)Random.Shared.Next(1, 1000), Into = into?.Name, Target = into,
                Name = UniqueLineName(j.Layer.Of(part, j.Name) is { Length: > 0 } name ? name : recipe.Name.Length > 0 ? recipe.Name : Tr("Line")),
            });
            var work = Worker(steps);
            if (work.Problem(line) is { } why) { problem ??= why; continue; }
            work.Set(line);
            made++;
        }
        if (problem is not null) Warn(problem + ".");
        return made == 0 ? null : Some(made, "line");
    }

    private string? RoadsOf(Steps steps, TerrainWorld world, ShapeJob j, List<(ShapePart Part, Vector2[] Points)> lying)
    {
        var library = LibraryBeside(j.Layer);
        int id = NewRoadId(), order = j.Layer.Table.Find("ORDER");
        var (before, typesBefore) = (world.RoadList, world.RoadTypes);
        var made = new List<Road>();
        foreach (var (part, points) in lying)
        {
            int type = j.RoadType.Column < 0 ? j.RoadType.All : (int)(ShapeTable.Number(j.Layer.Of(part, j.RoadType.Column)) ?? 0);
            // The order in the file belongs to the kinds in the file.
            int over = j.RoadType.Column >= 0 && ShapeTable.Number(j.Layer.Of(part, order)) is { } said ? (int)said : type;
            made.Add(new Road { Id = id++, Name = j.Layer.Of(part, j.Name), Type = type, Order = over, Points = points });
        }
        if (j.Join > 0) Join(made, j.ReplaceRoads ? [] : before, j.Join);
        var unknown = made.Select(r => r.Type).Distinct().Where(k => !typesBefore.ContainsKey(k)).ToList();
        Dictionary<int, RoadType>? types = null;
        if (library is not null && unknown.Any(library.ContainsKey) && RoadTypesProblem() is null)
        {
            types = new(typesBefore);
            foreach (int k in unknown) if (library.TryGetValue(k, out var kind)) types[k] = kind;
        }
        IReadOnlyList<Road> after = j.ReplaceRoads ? made : [.. before, .. made];
        new RoadWork(world, Index).Change(RoadWork.Follow(before, after), steps.Do, steps.Done, types, refit: false);
        LinesAfterRoads(steps, before, typesBefore);
        var strange = unknown.Where(k => !world.RoadTypes.ContainsKey(k)).Order().ToList();
        if (strange.Count > 0) Warn(Tr($"This terrain has no road type {string.Join(", ", strange)}: roadslib.cfg does not name it."));
        return Some(made.Count, "road");
    }

    /// <summary>Ends that lie near another road go onto it: to its end, if that is near as well, else to the nearest place on its line.</summary>
    internal static void Join(List<Road> made, IReadOnlyList<Road> there, float within)
    {
        // Ends to ends first: a road whose end moves takes its line along, and what meets it on the way has to find it there.
        foreach (bool ends in (bool[])[true, false])
            for (int i = 0; i < made.Count; i++)
                foreach (bool last in (bool[])[false, true])
                {
                    var points = made[i].Points;
                    int at = last ? points.Length - 1 : 0;
                    var (best, near) = ((Vector2?)null, within);
                    foreach (var line in made.Where((_, k) => k != i).Concat(there).Select(o => o.Line).Where(l => l.Length > 1))
                        if (ends)
                        {
                            foreach (var p in (Vector2[])[line[0], line[^1]])
                                if (Vector2.Distance(p, points[at]) is var d && d <= near) (best, near) = (p, d);
                        }
                        else if (RoadLines.Nearest(line, points[at]) is var on && on.Distance <= near) (best, near) = (on.At, on.Distance);
                    // Not where it would leave nothing of the road.
                    if (best is not { } to || to == points[at] || points.Length == 2 && Vector2.Distance(to, points[1 - at]) <= 1) continue;
                    points = (Vector2[])points.Clone();
                    points[at] = to;
                    made[i] = made[i] with { Points = points };
                }
    }

    private string? ObjectsOf(Steps steps, TerrainWorld world, ShapeJob j, List<(ShapePart Part, Vector2[] Points)> lying, Dictionary<string, string> models, out int[] made)
    {
        made = [];
        int layer = world.Layers.FindIndex(l => string.Equals(l.Name, j.Into, StringComparison.OrdinalIgnoreCase));
        if (layer >= 0 && world.Layers[layer].Locked) { Warn(Tr($"Layer {world.Layers[layer].Name} is locked.")); return null; }
        var objects = new List<WorldObject>();
        int at = layer >= 0 ? layer : world.Layers.Count;
        foreach (var (part, points) in lying)
        {
            if (!models.TryGetValue(j.Model.Column < 0 ? "" : j.Layer.Of(part, j.Model.Column), out var path)) continue;
            int m = world.Models.GetOrAdd(path);
            float turned = (j.Turned.Column < 0 ? j.Turned.All : (float?)(ShapeTable.Number(j.Layer.Of(part, j.Turned.Column)) ?? 0)) ?? Random.Shared.NextSingle() * 360;
            float size = j.Size.Column < 0 ? float.Lerp(j.Size.All.From, j.Size.All.To, Random.Shared.NextSingle()) : (float)(ShapeTable.Number(j.Layer.Of(part, j.Size.Column)) ?? 1);
            var stands = new Vector3(points[0].X, world.Heights.SurfaceHeight(points[0].X, points[0].Y), points[0].Y);
            var upright = ObjectRotation.Compose(Vector3.Zero, turned, 0, 0, size is > 0.01f and < 100 ? size : 1);
            objects.Add(new WorldObject(world.NewObjectId(), m, Placement.WithZeroPoint(upright, world.Models[m].Center ?? Vector3.Zero, stands), at));
        }
        if (lying.Count > objects.Count) Warn(Tr($"{Some(lying.Count - objects.Count, "point")} of {j.Layer.Name} left out: no template or model in use has that name."));
        if (objects.Count == 0) return null;
        if (layer < 0) steps.Do(new AddLayer(new ObjectLayer(UniqueLayerName(j.Into.Length > 0 ? j.Into : Path.GetFileNameWithoutExtension(j.Layer.File)))));
        var add = new AddObjects("", objects.ToArray());
        steps.Do(add);
        made = [.. Enumerable.Range(add.First, add.Count)];
        return Some(objects.Count, "object");
    }

    private static string? PlacesOf(Steps steps, TerrainWorld world, ShapeJob j, List<(ShapePart Part, Vector2[] Points)> lying)
    {
        int radiusA = j.Layer.Table.Find("RADIUSA"), radiusB = j.Layer.Table.Find("RADIUSB"), angle = j.Layer.Table.Find("ANGLE"), made = 0;
        foreach (var (part, points) in lying)
        {
            if (j.Layer.Of(part, j.Name) is not { Length: > 0 } name) continue;
            string type = Value(j.Kind, j.Layer, part);
            var kind = PlaceKind.All.FirstOrDefault(k => string.Equals(k.Title, type, StringComparison.OrdinalIgnoreCase))?.Type ?? (PlaceKind.Of(type)?.Type ?? "NameLocal");
            var place = NewPlace(world, name, kind, points[0]);
            if (ShapeTable.Number(j.Layer.Of(part, radiusA)) is > 0 and var a && ShapeTable.Number(j.Layer.Of(part, radiusB)) is > 0 and var b) place = place with { RadiusA = (float)a, RadiusB = (float)b };
            if (ShapeTable.Number(j.Layer.Of(part, angle)) is { } turned) place = place with { Angle = (float)turned };
            steps.Do(ChangePlaces.Set("", world, place));
            made++;
        }
        return made == 0 ? null : Some(made, "place name");
    }

    // ---- Out ----

    /// <summary>What a shapefile of these things holds.</summary>
    public ShapesOut ShapesOf(ShapeOutput what)
    {
        var world = Terrain!.World;
        static string N(double v, int digits = 2) => Math.Round(v, digits).ToString("0.######", CultureInfo.InvariantCulture);
        static string Id(int i) => (i + 1).ToString(CultureInfo.InvariantCulture);
        switch (what)
        {
            case ShapeOutput.Zones:
                return new(ShapeKind.Areas, [.. world.Zones.Select(z => new[] { z.Points })], new([new("ID", 'N'), new("NAME", 'C'), new("RECIPE", 'C'), new("CLEARING", 'N')],
                    [.. world.Zones.Select((z, i) => new[] { Id(i), z.Name, z.KeepClear ? "" : z.Recipe.Name, z.KeepClear ? "1" : "0" })]));
            case ShapeOutput.Lines:
                var lines = world.Lines.Where(l => l.Way.Length > 1).ToList();
                return new(ShapeKind.Lines, [.. lines.Select(l => new[] { l.Way })], new([new("ID", 'N'), new("NAME", 'C'), new("RECIPE", 'C'), new("LENGTH_M", 'N')],
                    [.. lines.Select((l, i) => new[] { Id(i), l.Name, l.Recipe.Name, N(l.Length) })]));
            case ShapeOutput.Roads:
                var roads = world.RoadList.Where(r => r.Line.Length > 1).ToList();
                return new(ShapeKind.Lines, [.. roads.Select(r => new[] { r.Line })], RoadShapes.TableOf(roads));
            case ShapeOutput.Places:
                return new(ShapeKind.Points, [.. world.Places.Select(p => new[] { new[] { new Vector2(p.X, p.Z) } })], new([new("ID", 'N'), new("NAME", 'C'), new("TYPE", 'C'), new("RADIUSA", 'N'), new("RADIUSB", 'N'), new("ANGLE", 'N')],
                    [.. world.Places.Select((p, i) => new[] { Id(i), p.Name, p.Type, N(p.RadiusA), N(p.RadiusB), N(p.Angle) })]));
            case ShapeOutput.Selection:
                var picked = selection.Where(k => !world.Objects[k].Deleted).Order().ToList();
                var rows = new List<string[]>();
                var at = new List<Vector2[][]>();
                foreach (int k in picked)
                {
                    var (o, m) = (world.Objects[k], world.Models[world.Objects[k].ModelIndex]);
                    var (heading, pitch, roll, scale) = ObjectRotation.Angles(o.Transform);
                    var zero = Placement.ZeroPoint(o.Transform, CenterOf(k));
                    at.Add([[new(zero.X, zero.Z)]]);
                    rows.Add([Id(rows.Count), m.Name, m.Path, (uint)o.Layer < (uint)world.Layers.Count ? world.Layers[o.Layer].Name : "", N(Placement.HeightAboveGround(o.Transform, CenterOf(k), world.Heights)), N(heading), N(pitch), N(roll), N(scale, 4)]);
                }
                return new(ShapeKind.Points, at, new([new("ID", 'N'), new("MODEL", 'C'), new("FILE", 'C'), new("LAYER", 'C'), new("HEIGHT", 'N'), new("HEADING", 'N'), new("PITCH", 'N'), new("ROLL", 'N'), new("SCALE", 'N')], rows));
            default:
                float s = world.SizeMeters;
                return new(ShapeKind.Areas, [[[new(0, 0), new(0, s), new(s, s), new(s, 0)]]], new([new("ID", 'N'), new("NAME", 'C'), new("SIZE_M", 'N')], [["1", world.Name, N(s)]]));
        }
    }

    public string ShapeFileName(ShapeOutput what) => Terrain!.World.Name + what switch
    {
        ShapeOutput.Zones => "_zones.shp", ShapeOutput.Lines => "_lines.shp", ShapeOutput.Roads => "_roads.shp", ShapeOutput.Places => "_names.shp", ShapeOutput.Selection => "_selection.shp", _ => "_frame.shp",
    };

    /// <summary>Writes shapefiles into a folder; those of the same names there are replaced.</summary>
    public async Task<bool> ExportShapesAsync(string folder, IReadOnlyList<ShapeOutput> what, bool fromCorner)
    {
        if (Terrain is not { } t || what.Count == 0) return false;
        FinishPending();
        var (easting, northing) = fromCorner ? (0.0, 0.0) : (t.World.Mapframe.Easting, t.World.Mapframe.Northing);
        try
        {
            var made = what.Select(w => (File: Path.Combine(folder, ShapeFileName(w)), Shapes: ShapesOf(w))).ToList();
            await Task.Run(() =>
            {
                foreach (var (file, shapes) in made)
                    ShapeFile.Save(file, shapes.Kind, [.. shapes.Records.Select(r => r.Select(p => p.Select(q => (q.X + easting, q.Y + northing)).ToArray()).ToArray())], shapes.Table, fromCorner ? null : RoadShapes.Projection);
            });
            Info(Tr($"Exported {Some(made.Count, "shapefile")} to {folder}."));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            Error(Tr($"Could not export the shapefiles: {e.Message}"));
            return false;
        }
    }
}
