using System.Numerics;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>A line added, changed or deleted: another list of lines. The lines in both lists stay as they are.</summary>
public sealed class ChangeLines(string name, IReadOnlyList<ObjectLine> before, IReadOnlyList<ObjectLine> after) : IEdit
{
    /// <summary>One line replaced by a changed copy, at its place in the list; one the list does not have yet is added.</summary>
    public static ChangeLines Set(string name, TerrainWorld world, ObjectLine line)
    {
        var after = world.Lines.ToList();
        int k = after.FindIndex(l => l.Id == line.Id);
        if (k >= 0) after[k] = line;
        else after.Add(line);
        return new ChangeLines(name, world.Lines.ToArray(), after);
    }

    public static ChangeLines Remove(TerrainWorld world, int id) => new("", world.Lines.ToArray(), world.Lines.Where(l => l.Id != id).ToArray());

    public string Name => name;
    public ObjectChange Apply(TerrainWorld world) => Set(world, after);
    public ObjectChange Revert(TerrainWorld world) => Set(world, before);

    private static ObjectChange Set(TerrainWorld world, IReadOnlyList<ObjectLine> lines)
    {
        world.Lines.Clear();
        world.Lines.AddRange(lines);
        return new ObjectChange([], Lines: true);
    }
}

/// <summary>
/// Changes a line together with its objects and the plants and rocks it clears. What the line set before is replaced; what was moved
/// by hand does not belong to it any more and stays.
/// </summary>
/// <param name="model">What is known of a model by its path; null when it cannot be placed.</param>
/// <param name="ends">The ends of a model that is set in rows.</param>
/// <param name="apply">Applies an edit; called for one after the other. It has to tell the index.</param>
/// <param name="done">Takes an edit that is in the terrain already.</param>
public sealed class LineWork(TerrainWorld world, ObjectIndex index, Func<string, ModelInfo?> model, Func<ModelInfo, PieceEnds.Ends?> ends, Action<IEdit> apply, Action<IEdit, ObjectChange> done)
{
    /// <summary>Half the width a line takes on the ground, before what is asked for beside it.</summary>
    private const float HalfWidth = 0.4f;

    /// <summary>What was set last.</summary>
    public LineResult? Result { get; private set; }

    /// <summary>Plants and rocks that are out of the way of the line set last.</summary>
    public int Cleared { get; private set; }

    /// <summary>Those that stay, because their layer is locked or hidden.</summary>
    public int Kept { get; private set; }

    /// <summary>Why the objects of the line cannot be set now, or null.</summary>
    public string? Problem(ObjectLine line)
    {
        if (line.Points.Length < 2 && line.Follow is null) return Tr("A line needs at least two points");
        if (line.Recipe.Kind != LineKind.Wired && line.Recipe.Pieces.Count == 0) return Tr($"{line.Name} has no pieces: drag models from Assets into it");
        var used = Own(line.Id).Select(k => world.Objects[k].Layer).Distinct().Where(l => (uint)l < (uint)world.Layers.Count).Select(l => world.Layers[l]).ToHashSet();
        if (Target(line) is { } into) used.Add(into);
        return used.FirstOrDefault(l => l.Locked) is { } locked ? Tr($"Layer {locked.Name} is locked") : null;
    }

    private int[] Own(int id) => ObjectZones.Of(world, id);

    /// <summary>The object layer a line goes into, when the terrain has it.</summary>
    public static ObjectLayer? TargetOf(TerrainWorld world, ObjectLine line) =>
        line.Target is { } t && world.Layers.Contains(t) ? t : world.Layers.FirstOrDefault(l => string.Equals(l.Name, line.Into, StringComparison.OrdinalIgnoreCase));
    private ObjectLayer? Target(ObjectLine line) => TargetOf(world, line);

    /// <summary>Puts a line into the terrain, new or changed, and sets its objects. Call <see cref="Problem"/> first.</summary>
    public void Set(ObjectLine line)
    {
        line = Beside(world, line);
        var target = Target(line);
        if (target is null) apply(new AddLayer(target = new ObjectLayer(line.Into ?? line.Name)));
        line = line with { Target = target };

        var own = Own(line.Id);
        if (own.Length > 0) apply(new DeleteObjects(own));

        // Plants: those that still are in the way stay away, the others come back, new ones go.
        var before = world.Lines.Find(l => l.Id == line.Id);
        var was = before?.Cleared ?? [];
        var still = new List<int>();
        var gone = new List<int>();
        Kept = 0;
        if (Clears(line))
        {
            still.AddRange(was.Where(k => world.Objects[k].Deleted && RoadClearing.Blocks(world, k, line.Way, HalfWidth * 2, line.Recipe.ClearBeside)));
            foreach (int k in RoadClearing.InTheWay(world, index, line.Way, HalfWidth * 2, line.Recipe.ClearBeside))
            {
                var o = world.Objects[k];
                if (o.Zone != 0 && world.Lines.Any(l => l.Id == o.Zone)) continue; // a row of trees that was set
                if ((uint)o.Layer < (uint)world.Layers.Count && (world.Layers[o.Layer].Locked || !world.Layers[o.Layer].Visible)) { Kept++; continue; }
                still.Add(k);
                gone.Add(k);
            }
        }
        Cleared = still.Count;
        line = line with { Cleared = still };
        apply(ChangeLines.Set("", world, line));
        Restore(was.Except(still));
        if (gone.Count > 0) apply(new DeleteObjects([.. gone]));

        Result = new LinePlacer(world.Heights, model, ends, world.Roads, InBuilding).Place(line.Recipe, line.Way, line.Gaps, line.Seed);
        if (Result.Objects.Count == 0) return;
        int first = world.Objects.Count, layer = world.Layers.IndexOf(target);
        foreach (var o in Result.Objects) world.Objects.Add(new WorldObject(world.NewObjectId(), world.Models.Adopt(model(o.Path)!), o.Transform, layer) { Zone = line.Id });
        done(AddObjects.Added("", world, first), new ObjectChange([.. Enumerable.Range(first, Result.Objects.Count)], Structure: true));
    }

    /// <summary>Takes a line out with its objects, and brings back what it cleared.</summary>
    public void Remove(ObjectLine line)
    {
        var own = Own(line.Id);
        var was = world.Lines.Find(l => l.Id == line.Id)?.Cleared ?? [];
        apply(ChangeLines.Remove(world, line.Id));
        if (own.Length > 0) apply(new DeleteObjects(own));
        Restore(was);
    }

    /// <summary>Takes the line out and leaves its objects: they are ordinary ones from now on.</summary>
    public void Release(ObjectLine line)
    {
        var own = Own(line.Id);
        apply(ChangeLines.Remove(world, line.Id));
        if (own.Length > 0) apply(new ReleaseObjects("", own));
    }

    private static bool Clears(ObjectLine line) => line.Recipe.Clear && line.Recipe.Kind != LineKind.Spaced;

    private void Restore(IEnumerable<int> cleared)
    {
        var held = world.RoadList.SelectMany(r => r.Cleared).Concat(world.Lines.SelectMany(l => l.Cleared)).Concat(world.Rivers.SelectMany(r => r.Cleared.Select(c => c.Index))).ToHashSet();
        var back = cleared.Where(k => !held.Contains(k) && world.Objects[k].Deleted && RoadClearing.IsFree(world, index, k) && !RiverWork.Blocks(world, k)
            && !Blocks(world, k) && !world.RoadList.Any(r => r.Clear && RoadClearing.Blocks(world, k, r.Line, world.WidthOf(r.Type), r.Beside))).Distinct().ToArray();
        if (back.Length > 0) apply(new RestoreObjects(back));
    }

    /// <summary>A line that clears its way would not have this object there.</summary>
    internal static bool Blocks(TerrainWorld world, int k) => world.Lines.Any(l => Clears(l) && RoadClearing.Blocks(world, k, l.Way, HalfWidth * 2, l.Recipe.ClearBeside));

    /// <summary>No pole and no lamp stands in a house.</summary>
    private bool InBuilding(Vector2 p)
    {
        bool inside = false;
        index.Near(p.X, p.Y, 1, k =>
        {
            var o = world.Objects[k];
            var m = world.Models[o.ModelIndex];
            inside = m.Category == ObjectCategory.Building && Footprint.Of(m, o.Transform).Covers(p.X, p.Y, 0.3f);
            return !inside;
        });
        return inside;
    }

    // ---- Lines beside roads ----

    /// <summary>The line with its way worked out anew beside the road it follows. When that road is gone it stays where it was.</summary>
    public static ObjectLine Beside(TerrainWorld world, ObjectLine line)
    {
        if (line.Follow is not { } f) return line;
        if (world.RoadList.FirstOrDefault(r => r.Id == f.Road) is not { } road || road.Line.Length < 2) return LetGo(line);
        float length = road.Length, to = MathF.Min(f.To ?? length, length), from = Math.Clamp(f.From, 0, MathF.Max(0, to - 1));
        var way = LinePlacer.Beside(Part(road.Line, from, to), world.WidthOf(road.Type), line.Recipe.FromRoad, f.Side);
        return way.Length < 2 ? line : line with { Points = way };
    }

    /// <summary>The part of a line between two distances from its start.</summary>
    public static Vector2[] Part(IReadOnlyList<Vector2> line, float from, float to)
    {
        var part = new List<Vector2> { ObjectLine.On(line, from) };
        float at = 0;
        for (int i = 1; i < line.Count; i++)
        {
            at += Vector2.Distance(line[i - 1], line[i]);
            if (at > from + 0.05f && at < to - 0.05f) part.Add(line[i]);
        }
        part.Add(ObjectLine.On(line, to));
        return [.. part];
    }

    /// <summary>The line on its own, with the few corners that make the same way.</summary>
    public static ObjectLine LetGo(ObjectLine line) => line.Follow is null ? line : (line with { Follow = null }).Moved(RoadRoute.Fewer(line.Points, 0.3f));

    /// <summary>
    /// The lines that have to be set again after roads were changed: those that follow one of them, and walls that open where a road
    /// crosses them. One whose road was deleted or cut short lets go of it.
    /// </summary>
    public static List<ObjectLine> After(TerrainWorld world, IReadOnlyList<Road> before, IReadOnlyDictionary<int, RoadType> typesBefore)
    {
        float Was(Road r) => typesBefore.TryGetValue(r.Type, out var t) ? t.Width : RoadType.UnknownWidth;
        var old = before.ToDictionary(r => r.Id);
        var now = world.RoadList.ToDictionary(r => r.Id);
        bool Same(Road a, Road b) => Was(a) == world.WidthOf(b.Type) && a.Line.AsSpan().SequenceEqual(b.Line);
        var changed = world.RoadList.Where(r => !old.TryGetValue(r.Id, out var o) || !Same(o, r)).Select(r => (r.Id, r.Line, Width: world.WidthOf(r.Type)))
            .Concat(before.Where(o => !now.TryGetValue(o.Id, out var r) || !Same(o, r)).Select(o => (o.Id, o.Line, Width: Was(o)))).ToList();
        var found = new List<ObjectLine>();
        if (changed.Count == 0) return found;
        foreach (var line in world.Lines)
        {
            if (line.Follow is { } f)
            {
                if (!changed.Any(c => c.Id == f.Road)) { if (Crossed(line)) found.Add(line); continue; }
                // Cut in two: a new road goes on where this one ends now.
                bool cut = now.TryGetValue(f.Road, out var road) && old.TryGetValue(f.Road, out var was) && (f.To ?? was.Length) > road.Length + 0.5f
                    && world.RoadList.Any(r => !old.ContainsKey(r.Id) && r.Line.Length > 1 && Vector2.Distance(r.Line[0], road.Line[^1]) < 0.1f);
                found.Add(cut || road is null ? LetGo(line) : line);
            }
            else if (Crossed(line)) found.Add(line);
        }
        return found;

        bool Crossed(ObjectLine line)
        {
            if (!line.Recipe.OffRoads || line.Way is not { Length: > 1 } way) return false;
            var (low, high) = (way.Aggregate(Vector2.Min), way.Aggregate(Vector2.Max));
            foreach (var (_, road, width) in changed)
            {
                float reach = width / 2 + 4;
                for (int i = 1; i < road.Length; i++)
                {
                    var (a, b) = (Vector2.Min(road[i - 1], road[i]), Vector2.Max(road[i - 1], road[i]));
                    if (b.X < low.X - reach || a.X > high.X + reach || b.Y < low.Y - reach || a.Y > high.Y + reach) continue;
                    int steps = Math.Max(1, (int)(Vector2.Distance(road[i - 1], road[i]) / 2));
                    for (int k = 0; k <= steps; k++)
                        if (RoadLines.Nearest(way, Vector2.Lerp(road[i - 1], road[i], k / (float)steps)).Distance < reach) return true;
                }
            }
            return false;
        }
    }
}
