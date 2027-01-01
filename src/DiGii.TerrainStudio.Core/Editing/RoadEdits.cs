using System.Numerics;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>Roads drawn, moved, changed or deleted: another list of roads, perhaps with other kinds. The roads in both lists stay as they are.</summary>
public sealed class ChangeRoads(string name, IReadOnlyList<Road> after, IReadOnlyDictionary<int, RoadType>? types = null) : IEdit
{
    private IReadOnlyList<Road>? before;
    private IReadOnlyDictionary<int, RoadType>? typesBefore;

    public string Name => name;

    public ObjectChange Apply(TerrainWorld world)
    {
        (before, typesBefore) = (world.RoadList, world.RoadTypes);
        world.SetRoads(after, types);
        world.RoadsAreOwn = true; // and stay it: roads.shp may have been written meanwhile
        return new ObjectChange([], Roads: true);
    }

    public ObjectChange Revert(TerrainWorld world)
    {
        world.SetRoads(before!, types is null ? null : typesBefore);
        return new ObjectChange([], Roads: true);
    }
}

/// <summary>
/// Changes roads together with what follows them: the ground fitted to them, the plants and rocks cleared away, and the surface
/// painted beside them. Only the roads that differ are looked at.
/// </summary>
public sealed class RoadWork(TerrainWorld world, ObjectIndex index)
{
    /// <summary>Plants and rocks taken out by the roads that changed, in all.</summary>
    public int Cleared { get; private set; }

    /// <summary>Plants and rocks that stay in the way, because their layer is locked or hidden.</summary>
    public int Kept { get; private set; }

    /// <summary>The ground was changed.</summary>
    public bool Fitted { get; private set; }

    /// <summary>Tiles of the mask that had no room for the surface beside the road.</summary>
    public int FullTiles { get; private set; }

    /// <param name="after">All roads as they are to be.</param>
    /// <param name="apply">Applies an edit; called for one after the other.</param>
    /// <param name="done">Takes an edit that is in the terrain already.</param>
    /// <param name="refit">Fits the ground to all roads anew, not only to those that differ.</param>
    /// <param name="also">The ids of roads to fit anew besides: the ground around them changed.</param>
    public void Change(IReadOnlyList<Road> after, Action<IEdit> apply, Action<IEdit, ObjectChange> done, IReadOnlyDictionary<int, RoadType>? types = null, bool refit = false, IReadOnlySet<int>? also = null)
    {
        var before = world.RoadList;
        var was = before.ToDictionary(r => r.Id);
        var kinds = types ?? world.RoadTypes;
        float Width(Road r) => kinds.TryGetValue(r.Type, out var t) ? t.Width : RoadType.UnknownWidth;

        var list = after.ToArray();
        var restored = new List<int>();
        var gone = new List<int>();
        for (int i = 0; i < list.Length; i++)
        {
            var (r, old) = (list[i], was.GetValueOrDefault(list[i].Id));
            bool moved = old is null || !SameLine(old, r) || world.WidthOf(old.Type) != Width(r);
            if (moved || old!.Clear != r.Clear || old.Beside != r.Beside) list[i] = Clear(r, Width(r), restored, gone);
            Cleared += r != list[i] || moved ? list[i].Cleared.Count : 0;
        }
        foreach (var old in before) if (!after.Any(r => r.Id == old.Id)) restored.AddRange(old.Cleared);
        // What one road gives back another may still want gone.
        var held = list.SelectMany(r => r.Cleared).Concat(world.Lines.SelectMany(l => l.Cleared)).Concat(world.Rivers.SelectMany(r => r.Cleared.Select(c => c.Index))).ToHashSet();
        var back = restored.Where(k => !held.Contains(k) && world.Objects[k].Deleted && RoadClearing.IsFree(world, index, k) && !LineWork.Blocks(world, k) && !RiverWork.Blocks(world, k)).Distinct().ToArray();
        var away = gone.Distinct().ToArray();

        var paint = new List<(IEdit, ObjectChange)>();
        if (world.Mask is { } mask) Paint(mask, before, list, Width, paint);

        var ground = Ground(before, list, Width, r => refit || also?.Contains(r.Id) == true);
        apply(new ChangeRoads("", list, types));
        if (ground is not null) { apply(ground); Fitted = true; }
        if (back.Length > 0) apply(new RestoreObjects(back));
        if (away.Length > 0) apply(new DeleteObjects(away));
        foreach (var (edit, change) in paint) done(edit, change);
    }

    private static bool SameLine(Road a, Road b) => a.Smooth == b.Smooth && (a.Points == b.Points || a.Points.AsSpan().SequenceEqual(b.Points));

    // ---- Plants and rocks ----

    private Road Clear(Road r, float width, List<int> restored, List<int> gone)
    {
        if (!r.Clear) { restored.AddRange(r.Cleared); return r with { Cleared = [] }; }
        var still = r.Cleared.Where(k => world.Objects[k].Deleted && RoadClearing.Blocks(world, k, r.Line, width, r.Beside)).ToList();
        restored.AddRange(r.Cleared.Except(still));
        foreach (int k in RoadClearing.InTheWay(world, index, r.Line, width, r.Beside))
        {
            int layer = world.Objects[k].Layer;
            if ((uint)layer < (uint)world.Layers.Count && (world.Layers[layer].Locked || !world.Layers[layer].Visible)) { Kept++; continue; }
            still.Add(k);
            gone.Add(k);
        }
        return r with { Cleared = still };
    }

    // ---- The surface beside it ----

    private void Paint(SurfaceMask mask, IReadOnlyList<Road> before, Road[] list, Func<Road, float> width, List<(IEdit, ObjectChange)> edits)
    {
        int Surface(string? name) => name is null ? -1 : mask.Surfaces.FindIndex(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        void Strip(Road? now, Road? old, Action<IReadOnlyDictionary<int, byte>> keep)
        {
            var earlier = old?.Painted ?? new Dictionary<int, byte>();
            int surface = Surface(now?.Paint);
            if (surface < 0 && earlier.Count == 0) return;
            var stroke = new SurfaceStroke(world, mask, new SurfaceBrush { Tool = SurfaceTool.Roads, Surface = (byte)Math.Max(0, surface), SoftEdge = 0.5f, Grain = 3 });
            keep(stroke.Strip(surface < 0 ? [] : now!.Line, surface < 0 ? 0 : width(now!) / 2 + now!.PaintBeside, earlier, Surface(old?.Paint)));
            FullTiles += stroke.Full.Count;
            if (stroke.Finish() is { } edit) edits.Add((edit, edit.Apply(world)));
        }
        foreach (var old in before) if (!list.Any(r => r.Id == old.Id)) Strip(null, old, _ => { });
        for (int i = 0; i < list.Length; i++)
        {
            var (r, old) = (list[i], before.FirstOrDefault(b => b.Id == list[i].Id));
            if (old is null ? r.Paint is null : SameLine(old, r) && old.Paint == r.Paint && old.PaintBeside == r.PaintBeside && world.WidthOf(old.Type) == width(r)) continue;
            Strip(r, old, p => list[i] = r with { Painted = p });
        }
    }

    // ---- The ground ----

    private IEdit? Ground(IReadOnlyList<Road> before, Road[] list, Func<Road, float> width, Func<Road, bool> again)
    {
        var fitted = list.Where(r => r.Fit).OrderByDescending(width).ThenBy(r => r.Id).ToList(); // where two end together, the wider one decides
        var old = before.ToDictionary(r => r.Id);
        bool Same(Road a, Road b) => a.Fit == b.Fit && SameLine(a, b) && a.Bed == b.Bed && world.WidthOf(a.Type) == width(b);
        var changed = Enumerable.Range(0, fitted.Count).Where(i => again(fitted[i]) || !old.TryGetValue(fitted[i].Id, out var o) || !Same(o, fitted[i])).ToList();
        var now = list.ToDictionary(r => r.Id);
        var gone = before.Where(o => o.Fit && (again(o) || !now.TryGetValue(o.Id, out var r) || !Same(o, r))).Select(o => (o.Line, world.WidthOf(o.Type), o.Bed)).ToList();
        if (changed.Count == 0 && gone.Count == 0) return null;

        var h = HeightLayers.WithoutRoads(world);
        var others = new RoadNetwork([.. list.Where(r => !r.Fit).Select(r => new RoadLine(r.Line, 2, r.Type))]);
        var guard = new HeightGuard(world, index, new HeightProtection { Buildings = true, BuildingMargin = 0, Walls = false, Roads = false });
        // A road that crosses a river runs on as if there was none, and leaves the river its bed: it gets a bridge, not a dam.
        var rivers = HeightLayers.OfRivers(world) is >= 0 and var w ? world.HeightLayers[w] : null;
        float Free(int i, int j) => guard[i, j] * (rivers is not null && rivers.Tiles.TryGetValue(i / HeightTile.Size + j / HeightTile.Size * HeightLayers.Columns(h), out var t) ? Math.Clamp(t.Keep[i % HeightTile.Size + j % HeightTile.Size * HeightTile.Size], 0, 1) : 1);
        int at = HeightLayers.OfRoads(world);
        var layer = at >= 0 ? world.HeightLayers[at] : new HeightLayer { Id = world.HeightLayers.Count == 0 ? 1 : world.HeightLayers.Max(l => l.Id) + 1, Name = Tr("Roads"), OfRoads = true };
        var tiles = RoadBed.Renew(h, [.. fitted.Select(r => (r.Line, width(r), r.Bed))], changed, gone, layer.Tiles, out var area,
            p => others.IsNear(p.X, p.Y, 0) ? h.Sample(p.X, p.Y) : null, Free, rivers is null ? null : HeightLayers.WithoutRivers(world));
        if (area.IsEmpty) return null;
        var layers = world.HeightLayers.Where(l => !l.OfRoads).ToList();
        if (tiles.Count > 0) layers.Add(layer with { Tiles = tiles });
        return ChangeHeights.To(world, "", layers, area);
    }

    /// <summary>
    /// The height profile a road gets. Where it ends on another road, it has the height of that one.
    /// </summary>
    /// <param name="h">The ground without the roads (<see cref="HeightLayers.WithoutRoads"/>).</param>
    public static RoadProfile Profile(TerrainWorld world, HeightField h, Road road)
    {
        var others = world.RoadList.Where(r => r.Id != road.Id).Select(r => r.Line).ToList();
        return RoadBed.Profile(h, road.Line, road.Bed, road.Fit, p => others.Any(l => RoadLines.Nearest(l, p).Distance < 1.5f) ? world.Heights.Sample(p.X, p.Y) : null);
    }

    /// <summary>
    /// Roads that ended on one that moved end on it again. A road stays where it is when its end did not lie on another, or lies on
    /// one that is new: the other half of a road that was cut.
    /// </summary>
    public static IReadOnlyList<Road> Follow(IReadOnlyList<Road> before, IReadOnlyList<Road> after)
    {
        const float On = 0.6f;
        var old = before.ToDictionary(r => r.Id);
        var moved = after.Where(r => old.TryGetValue(r.Id, out var o) && !SameLine(o, r)).Select(r => (Was: old[r.Id].Line, Now: r.Line, r.Id)).ToList();
        if (moved.Count == 0) return after;
        var made = after.Where(r => !old.ContainsKey(r.Id)).ToList();
        return [.. after.Select(r =>
        {
            if (moved.Any(m => m.Id == r.Id) || made.Contains(r)) return r;
            Vector2? Of(Vector2 end)
            {
                if (made.Any(n => RoadLines.Nearest(n.Line, end).Distance <= On)) return null;
                foreach (var (from, to, _) in moved)
                {
                    if (RoadLines.Nearest(from, end).Distance > On || RoadLines.Nearest(to, end).Distance <= On) continue;
                    if (Vector2.Distance(from[0], end) <= On) return to[0];
                    if (Vector2.Distance(from[^1], end) <= On) return to[^1];
                    return RoadLines.Nearest(to, end).At;
                }
                return null;
            }
            var (first, last) = (Of(r.Line[0]), Of(r.Line[^1]));
            if (first is null && last is null) return r;
            var points = r.Handles.ToArray();
            if (first is { } f) points[0] = f;
            if (last is { } l) points[^1] = l;
            return r.With(points);
        })];
    }
}
