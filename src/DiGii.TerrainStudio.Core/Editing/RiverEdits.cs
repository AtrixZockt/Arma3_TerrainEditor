using System.Numerics;
using DiGii.TerrainStudio.Areas;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rivers;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>A river added, changed or deleted: another list of rivers. The rivers in both lists stay as they are.</summary>
public sealed class ChangeRivers(string name, IReadOnlyList<River> before, IReadOnlyList<River> after) : IEdit
{
    public string Name => name;
    public ObjectChange Apply(TerrainWorld world) => Set(world, after);
    public ObjectChange Revert(TerrainWorld world) => Set(world, before);

    private static ObjectChange Set(TerrainWorld world, IReadOnlyList<River> rivers)
    {
        world.Rivers.Clear();
        world.Rivers.AddRange(rivers);
        return new ObjectChange([], Rivers: true);
    }
}

/// <summary>Brings deleted objects back at another height: the ground may have moved since they went.</summary>
public sealed class RestoreAt((int Index, float Height)[] objects) : IEdit
{
    private float[] before = [];
    public string Name => Tr($"Restore {objects.Length:N0} objects");

    public ObjectChange Apply(TerrainWorld world)
    {
        before = [.. objects.Select(o => world.Objects[o.Index].Transform.M42)];
        return Set(world, false, i => objects[i].Height);
    }

    public ObjectChange Revert(TerrainWorld world) => Set(world, true, i => before[i]);

    private ObjectChange Set(TerrainWorld world, bool deleted, Func<int, float> height)
    {
        for (int i = 0; i < objects.Length; i++)
        {
            var o = world.Objects[objects[i].Index];
            o.Deleted = deleted;
            var t = o.Transform;
            t.M42 = height(i);
            o.Transform = t;
            world.Objects[objects[i].Index] = o;
        }
        return new ObjectChange([.. objects.Select(o => o.Index)], Structure: true);
    }
}

/// <summary>
/// Changes rivers together with what follows them: the bed dug into the ground, the plants and rocks taken out of the way, the
/// surfaces painted on bed and banks, and the stones in the dry part.
/// </summary>
/// <param name="model">What is known of a model by its path; null when it cannot be placed.</param>
/// <param name="apply">Applies an edit; called for one after the other. It has to tell the index.</param>
/// <param name="done">Takes an edit that is in the terrain already.</param>
public sealed class RiverWork(TerrainWorld world, ObjectIndex index, Func<string, ModelInfo?> model, Action<IEdit> apply, Action<IEdit, ObjectChange> done)
{
    private const int N = HeightTile.Size;

    /// <summary>Metres beside the bed that are kept clear of trees; bushes may come half as near.</summary>
    public const float Beside = 2;

    /// <summary>The object layer the stones go into.</summary>
    public static string LayerName => Tr("Rivers");

    /// <summary>Plants and rocks that stay in the way, because their layer is locked or hidden.</summary>
    public int Kept { get; private set; }

    /// <summary>The stones could not be set: why.</summary>
    public string? NoStones { get; private set; }

    /// <summary>Tiles of the mask that had no room for the surfaces.</summary>
    public int FullTiles { get; private set; }

    /// <param name="after">All rivers as they are to be.</param>
    /// <param name="again">Digs all of them anew, not only those that differ: the ground below them is another one.</param>
    public void Change(IReadOnlyList<River> after, bool again = false)
    {
        var before = world.Rivers.ToArray();
        var old = before.ToDictionary(r => r.Id);
        var list = after.ToArray();
        bool Differs(River r) => again ? r.Dug : !old.TryGetValue(r.Id, out var o) ? r.Dug : (o.Dug || r.Dug) && !o.DigsAs(r);
        var changed = list.Where(Differs).Select(r => r.Id).ToHashSet();
        var gone = before.Where(b => b.Dug && !list.Any(r => r.Id == b.Id)).Select(b => b.Id).ToList();

        // What digging did is known to the terrain, whatever the copy worked on says.
        for (int i = 0; i < list.Length; i++)
            if (!changed.Contains(list[i].Id)) list[i] = list[i] with { Cleared = old.GetValueOrDefault(list[i].Id)?.Cleared ?? [], Paint = old.GetValueOrDefault(list[i].Id)?.Paint };

        // Plants go before the ground does, so those that stay out keep the height they had.
        var back = new List<ClearedPlant>();
        var away = new List<int>();
        for (int i = 0; i < list.Length; i++) if (changed.Contains(list[i].Id)) list[i] = Clear(list[i], old.GetValueOrDefault(list[i].Id)?.Cleared ?? [], back, away);
        foreach (int id in gone) back.AddRange(old[id].Cleared);
        if (away.Count > 0) apply(new DeleteObjects([.. away.Distinct()]));
        int[] stones = [.. changed.Concat(gone).SelectMany(id => ObjectZones.Of(world, id))];
        if (stones.Length > 0) apply(new DeleteObjects(stones));

        var below = HeightLayers.WithoutRivers(world);
        IReadOnlySet<int> moved = new HashSet<int>();
        if (changed.Count + gone.Count > 0) moved = Dig(list, below);
        Paint(before, list, changed, gone);
        apply(new ChangeRivers("", before, list));
        Roads(moved);
        Restore(back);
        foreach (var r in list) if (changed.Contains(r.Id) && r.Dug) SetStones(r, below);
    }

    /// <summary>
    /// Takes a river out of the list and leaves all it made: its bed becomes an ordinary height layer, its stones ordinary objects.
    /// </summary>
    public void Release(River river)
    {
        var before = world.Rivers.ToArray();
        River[] rest = [.. before.Where(r => r.Id != river.Id)];
        var own = ObjectZones.Of(world, river.Id);
        int at = HeightLayers.OfRivers(world);
        if (river.Dug && at >= 0)
        {
            var h = world.Heights;
            var below = HeightLayers.WithoutRivers(world);
            var mine = Tiles([river], below, out _);
            var layers = world.HeightLayers.ToList();
            var bed = new HeightLayer { Id = layers.Max(l => l.Id) + 1, Name = river.Name, Tiles = mine };
            // The others are dug into the ground with this one in it.
            var so = layers.Where(l => !l.Follows).Append(bed).ToList();
            var ground = below.Copy();
            var area = bed.Area(h);
            if (!area.IsEmpty)
            {
                var values = new float[(area.X1 - area.X0 + 1) * (area.Z1 - area.Z0 + 1)];
                HeightLayers.Read(h, world.BaseHeights is { } b ? b : h.Heights, so, so.Count - 1, area, values);
                int width = area.X1 - area.X0 + 1;
                for (int j = area.Z0; j <= area.Z1; j++) values.AsSpan((j - area.Z0) * width, width).CopyTo(ground.HeightsMutable[(area.X0 + j * h.SamplesX)..]);
            }
            var others = Tiles([.. rest.Where(r => r.Dug)], ground, out _);
            if (others.Count > 0) so.Add(layers[at] with { Tiles = others });
            so.AddRange(layers.Where(l => l.OfRoads));
            if (mine.Count > 0) apply(ChangeHeights.To(world, "", so, area.With(layers[at].Area(h))));
        }
        apply(new ChangeRivers("", before, rest));
        if (own.Length > 0) apply(new ReleaseObjects("", own));
    }

    // ---- Plants and rocks ----

    /// <summary>How near to the edge of the bed an object may not stand; null for what is never cleared.</summary>
    private static float? Near(TerrainWorld world, int k)
    {
        var o = world.Objects[k];
        var m = world.Models[o.ModelIndex];
        return m.Category switch
        {
            ObjectCategory.Tree => Beside,
            ObjectCategory.Bush => Beside / 2,
            ObjectCategory.Rock => Beside + Footprint.Of(m, o.Transform).Radius * 0.7f,
            _ => null,
        };
    }

    private static bool InTheWay(TerrainWorld world, River r, int k) =>
        Near(world, k) is { } beside && r.Way.Covers(new(world.Objects[k].Transform.M41, world.Objects[k].Transform.M43), beside);

    /// <summary>A river that keeps its way clear would not have this object there.</summary>
    internal static bool Blocks(TerrainWorld world, int k) => world.Rivers.Any(r => r is { Dug: true, Clear: true } && InTheWay(world, r, k));

    private River Clear(River r, IReadOnlyList<ClearedPlant> was, List<ClearedPlant> back, List<int> away)
    {
        if (!r.Dug || !r.Clear) { back.AddRange(was); return r with { Cleared = [] }; }
        var still = new List<ClearedPlant>();
        foreach (var c in was) if (world.Objects[c.Index].Deleted) (InTheWay(world, r, c.Index) ? still : back).Add(c);
        var rivers = world.Rivers.Select(o => o.Id).Append(r.Id).ToHashSet();
        var seen = new HashSet<int>();
        var way = r.Way;
        int step = Math.Max(1, (int)(MathF.Max(8, way.MostHalf) / RiverWay.Station));
        for (int i = 0; i < way.At.Length; i = i == way.At.Length - 1 ? i + 1 : Math.Min(i + step, way.At.Length - 1))
            index.Near(way.At[i].X, way.At[i].Y, way.MostHalf + Beside + step * RiverWay.Station, k =>
            {
                if (!seen.Add(k) || rivers.Contains(world.Objects[k].Zone) || !InTheWay(world, r, k)) return true; // stones of a river stay
                int layer = world.Objects[k].Layer;
                if ((uint)layer < (uint)world.Layers.Count && (world.Layers[layer].Locked || !world.Layers[layer].Visible)) { Kept++; return true; }
                still.Add(new(k, Placement.HeightAboveGround(world.Objects[k].Transform, Centre(k), world.Heights)));
                away.Add(k);
                return true;
            });
        return r with { Cleared = still };
    }

    private Vector3 Centre(int k) => world.Models[world.Objects[k].ModelIndex].Center ?? Vector3.Zero;

    private void Restore(List<ClearedPlant> cleared)
    {
        // What one river gives back another, a road or a wall may still want gone.
        var held = world.RoadList.SelectMany(r => r.Cleared).Concat(world.Lines.SelectMany(l => l.Cleared)).Concat(world.Rivers.SelectMany(r => r.Cleared.Select(c => c.Index))).ToHashSet();
        var back = cleared.Where(c => !held.Contains(c.Index) && world.Objects[c.Index].Deleted && RoadClearing.IsFree(world, index, c.Index) && !LineWork.Blocks(world, c.Index)
                && !world.RoadList.Any(r => r.Clear && RoadClearing.Blocks(world, c.Index, r.Line, world.WidthOf(r.Type), r.Beside))).DistinctBy(c => c.Index)
            .Select(c => (c.Index, Placement.SetHeightAboveGround(world.Objects[c.Index].Transform, Centre(c.Index), c.Over, world.Heights).M42)).ToArray();
        if (back.Length > 0) apply(new RestoreAt(back));
    }

    // ---- The ground ----

    /// <returns>The height tiles in which the bed changed.</returns>
    private HashSet<int> Dig(River[] list, HeightField below)
    {
        var h = world.Heights;
        int at = HeightLayers.OfRivers(world), columns = HeightLayers.Columns(h);
        var layer = at >= 0 ? world.HeightLayers[at] : new HeightLayer { Id = world.HeightLayers.Count == 0 ? 1 : world.HeightLayers.Max(l => l.Id) + 1, Name = Tr("Rivers"), OfRivers = true };
        // All of them anew: where two meet the deeper one counts, and it takes no longer than finding out which others come near.
        var tiles = Tiles([.. list.Where(r => r.Dug)], below, out _);
        var moved = new HashSet<int>();
        var area = GridArea.Empty;
        foreach (int t in tiles.Keys.Union(layer.Tiles.Keys))
        {
            var (now, was) = (tiles.GetValueOrDefault(t) ?? new(), layer.Tiles.GetValueOrDefault(t) ?? new());
            for (int s = 0; s < N * N; s++)
            {
                if (now.Keep[s] == was.Keep[s] && now.Add[s] == was.Add[s]) continue;
                moved.Add(t);
                int i = t % columns * N + s % N, j = t / columns * N + s / N;
                area = area.With(new GridArea(i, j, i, j));
            }
        }
        if (area.IsEmpty) return moved;
        var layers = world.HeightLayers.Where(l => !l.Follows).ToList();
        if (tiles.Count > 0) layers.Add(layer with { Tiles = tiles });
        layers.AddRange(world.HeightLayers.Where(l => l.OfRoads));
        apply(ChangeHeights.To(world, "", layers, area, stays: k => world.Models[world.Objects[k].ModelIndex].Category == ObjectCategory.Road)); // bridges stay up
        return moved;
    }

    private Dictionary<int, HeightTile> Tiles(IReadOnlyList<River> rivers, HeightField below, out GridArea area)
    {
        var tiles = new Dictionary<int, HeightTile>();
        area = GridArea.Empty;
        if (rivers.Count == 0) return tiles;
        var guard = new HeightGuard(world, index, new HeightProtection { Buildings = true, BuildingMargin = 0, Walls = false, Bridges = false, Roads = false });
        int nx = below.SamplesX, columns = HeightLayers.Columns(below);
        float cell = below.CellSize;
        var made = new Dictionary<int, (float Height, float Keep)>();
        foreach (var r in rivers)
        {
            var bed = RiverBed.Of(r, below);
            float reach = bed.Reach(cell);
            var way = new RoadBed.SegmentIndex(r.Way.At, reach);
            foreach (int k in way.Samples(nx, below.SamplesZ, cell).ToHashSet())
            {
                var p = new Vector2(k % nx * cell, k / nx * cell);
                float ground = below[k % nx, k / nx];
                var cut = way.Nearest(p) is { } n && n.Distance <= reach ? bed.Cut(n, ground, cell, reach) : (ground, 1);
                if (cut.Item1 >= ground - 0.002f) continue;
                made[k] = made.TryGetValue(k, out var o) ? (MathF.Min(o.Height, cut.Item1), MathF.Min(o.Keep, cut.Item2)) : cut;
            }
        }
        foreach (var (k, cut) in made)
        {
            int i = k % nx, j = k / nx;
            float free = guard[i, j], ground = below[i, j];
            if (free <= 0) continue;
            float height = float.Lerp(ground, cut.Height, free), keep = float.Lerp(1, cut.Keep, free);
            int t = i / N + j / N * columns, s = i % N + j % N * N;
            if (!tiles.TryGetValue(t, out var tile)) tiles[t] = tile = new();
            (tile.Keep[s], tile.Add[s]) = (keep, height - keep * ground);
            area = area.With(new GridArea(i, j, i, j));
        }
        return tiles;
    }

    /// <summary>Roads the ground is fitted to are fitted anew where the bed beside or under them changed.</summary>
    private void Roads(IReadOnlySet<int> moved)
    {
        if (moved.Count == 0) return;
        int columns = HeightLayers.Columns(world.Heights);
        float side = N * world.Heights.CellSize;
        var near = world.RoadList.Where(r => r.Fit && r.Line.Length > 1 && RoadCurve.Every(r.Line, 20).Points.Any(p => moved.Contains((int)(p.X / side) + (int)(p.Y / side) * columns))).Select(r => r.Id).ToHashSet();
        if (near.Count > 0) new RoadWork(world, index).Change(world.RoadList, apply, done, also: near);
    }

    // ---- The surfaces ----

    private void Paint(River[] before, River[] list, HashSet<int> changed, List<int> gone)
    {
        if (world.Mask is not { } mask) return;
        // Those that lie over one that changed go out and come back as well, so each finds below it what was there before.
        var hit = new HashSet<int>();
        var old = before.ToDictionary(r => r.Id, r => r.Paint?.For(mask));
        var work = new HashSet<int>();
        IEnumerable<int> Blocks(River r) => r.Dug && (r.Bed is not null || r.Bank is not null) ? BlocksOf(mask, r) : [];
        foreach (var r in before.Concat(list.Where(l => !old.ContainsKey(l.Id))))
        {
            bool own = changed.Contains(r.Id) || gone.Contains(r.Id);
            if (!own && old.GetValueOrDefault(r.Id)?.Blocks.Keys.Any(hit.Contains) != true) continue;
            work.Add(r.Id);
            hit.UnionWith(old.GetValueOrDefault(r.Id)?.Blocks.Keys ?? []);
            if (list.FirstOrDefault(l => l.Id == r.Id) is { } now) hit.UnionWith(Blocks(now));
        }
        if (work.Count == 0) return;

        var held = new HashSet<int>();
        var back = new SurfaceStroke(world, mask, new SurfaceBrush { Tool = SurfaceTool.Restore });
        foreach (var r in before.Reverse()) if (work.Contains(r.Id) && old[r.Id] is { } was) back.GiveBack(was, held);
        Take(back);
        string[] names = [.. mask.Surfaces.Select(s => s.Name)];
        for (int i = 0; i < list.Length; i++)
        {
            var r = list[i];
            if (!work.Contains(r.Id)) continue;
            var blocks = new Dictionary<int, (byte[] Before, byte[] After)>();
            if (r.Dug)
            {
                // The banks first: the bed goes over their edge.
                Lay(r, r.Bank, r.BankWidth, blocks);
                Lay(r, r.Bed, 0, blocks);
            }
            list[i] = r with { Paint = blocks.Count == 0 ? null : new AreaPaint(mask.Size, names, blocks) };
        }

        void Lay(River r, string? name, float beside, Dictionary<int, (byte[] Before, byte[] After)> blocks)
        {
            int surface = name is null ? -1 : mask.Surfaces.FindIndex(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
            if (surface < 0 || name == r.Bank && beside <= 0 && name != r.Bed) return;
            var stroke = new SurfaceStroke(world, mask, new SurfaceBrush { Tool = SurfaceTool.Area, Surface = (byte)surface, SoftEdge = 0.8f, Grain = 4, GiveWay = 2_000, Seed = r.Id });
            float reach = r.Way.MostHalf + beside + 1;
            stroke.Lay(r.Way.Low - new Vector2(reach), r.Way.High + new Vector2(reach), p => beside - r.Way.FromEdge(p), held);
            FullTiles += stroke.Full.Count;
            if (Take(stroke) is not { } edit) return;
            foreach (var (t, from, to) in edit.Tiles)
            {
                if (!blocks.TryGetValue(t, out var b))
                {
                    b = (new byte[from.Length], new byte[from.Length]);
                    Array.Fill(b.Before, SavedMask.Nothing);
                    Array.Fill(b.After, SavedMask.Nothing);
                    blocks[t] = b;
                }
                for (int k = 0; k < from.Length; k++)
                {
                    if (from[k] == to[k]) continue;
                    if (b.Before[k] == SavedMask.Nothing) b.Before[k] = from[k];
                    b.After[k] = to[k];
                }
            }
        }

        ChangeSurfaces? Take(SurfaceStroke s)
        {
            if (s.Finish() is not { } edit) return null;
            done(edit, edit.Apply(world));
            return edit;
        }
    }

    private static IEnumerable<int> BlocksOf(SurfaceMask mask, River r)
    {
        float reach = r.Way.MostHalf + r.BankWidth + 1, size = mask.Size * mask.Resolution;
        if (r.Way.High.X + reach < 0 || r.Way.High.Y + reach < 0 || r.Way.Low.X - reach > size || r.Way.Low.Y - reach > size) yield break;
        var (x0, y0) = mask.PixelAt(MathF.Max(0, r.Way.Low.X - reach), r.Way.High.Y + reach);
        var (x1, y1) = mask.PixelAt(r.Way.High.X + reach, MathF.Max(0, r.Way.Low.Y - reach));
        int columns = (mask.Size + SurfaceMask.Block - 1) / SurfaceMask.Block;
        for (int y = y0 / SurfaceMask.Block; y <= y1 / SurfaceMask.Block; y++)
            for (int x = x0 / SurfaceMask.Block; x <= x1 / SurfaceMask.Block; x++) yield return x + y * columns;
    }

    // ---- The stones ----

    /// <summary>The models of the stones: how often, and how large they are made.</summary>
    public static IReadOnlyList<(string Path, float Share, float Least, float Most)> ModelsOf(RiverStones kind) => kind switch
    {
        RiverStones.Round => [(@"a3\rocks_f\blunt\bluntstones_erosion.p3d", 0.7f, 0.8f, 1.5f), (@"a3\rocks_f\blunt\bluntstone_01.p3d", 0.15f, 0.25f, 0.55f), (@"a3\rocks_f\blunt\bluntstone_02.p3d", 0.15f, 0.25f, 0.55f)],
        RiverStones.Sharp => [(@"a3\rocks_f\sharp\sharpstones_erosion.p3d", 0.7f, 0.8f, 1.5f), (@"a3\rocks_f\sharp\sharpstone_01.p3d", 0.15f, 0.25f, 0.55f), (@"a3\rocks_f\sharp\sharpstone_02.p3d", 0.15f, 0.25f, 0.55f)],
        _ => [],
    };

    private void SetStones(River r, HeightField below)
    {
        var bed = RiverBed.Of(r, below);
        var kinds = ModelsOf(r.Stones);
        float from = bed.Wet > 0 ? bed.Wet + 5 : 0, dry = bed.Length - from;
        int count = (int)MathF.Round(dry / 100 * r.StonesPer100);
        if (kinds.Count == 0 || dry <= 0 || count == 0) return;
        var models = kinds.Select(k => model(k.Path)).ToArray();
        if (models.Any(m => m is null)) { NoStones = Tr("the models of the stones are not there"); return; }
        var target = world.Layers.FirstOrDefault(l => string.Equals(l.Name, LayerName, StringComparison.OrdinalIgnoreCase));
        if (target is { Locked: true }) { NoStones = Tr($"layer {target.Name} is locked"); return; }

        var random = new Random(r.Id * 7919 + 13);
        var set = new List<(int Kind, Matrix4x4 At)>();
        for (int i = 0; i < count; i++)
        {
            float s = from + dry * (i + random.NextSingle()) / count, aside = random.NextSingle() * 2 - 1, pick = random.NextSingle(), size = random.NextSingle(), turn = random.NextSingle() * 360;
            float along = bed.AlongFromMouth(s);
            int k = Math.Clamp((int)(along / bed.Length * (r.Way.At.Length - 1)), 0, r.Way.At.Length - 1);
            var p = r.Way.At[k] + r.Way.Side(k) * (aside * r.Way.Half[k] * 0.95f);
            if (p.X < 0 || p.Y < 0 || p.X >= world.Heights.SizeX || p.Y >= world.Heights.SizeZ || world.Heights.SurfaceHeight(p.X, p.Y) < 0.05f) continue;
            int kind = 0;
            while (kind < kinds.Count - 1 && (pick -= kinds[kind].Share) >= 0) kind++;
            if (world.Roads?.IsNear(p.X, p.Y, 1) == true || Occupied(p)) continue;
            // They lie half in the ground: the middle of the model at the ground, as the mockup had it.
            set.Add((kind, ObjectRotation.Compose(new(p.X, world.Heights.SurfaceHeight(p.X, p.Y) + 0.1f, p.Y), turn, 0, 0, float.Lerp(kinds[kind].Least, kinds[kind].Most, size))));
        }
        if (set.Count == 0) return;
        if (target is null) apply(new AddLayer(target = new ObjectLayer(LayerName)));
        int first = world.Objects.Count, layer = world.Layers.IndexOf(target);
        foreach (var (kind, t) in set) world.Objects.Add(new WorldObject(world.NewObjectId(), world.Models.Adopt(models[kind]!), t, layer) { Zone = r.Id });
        done(AddObjects.Added("", world, first), new ObjectChange([.. Enumerable.Range(first, set.Count)], Structure: true));

        bool Occupied(Vector2 p)
        {
            bool full = false;
            index.Near(p.X, p.Y, 1, k =>
            {
                var m = world.Models[world.Objects[k].ModelIndex];
                full = m.Category is ObjectCategory.Building or ObjectCategory.Military && Footprint.Of(m, world.Objects[k].Transform).Covers(p.X, p.Y, 0.5f);
                return !full;
            });
            return full;
        }
    }

    /// <summary>The rivers after another mask came below what was painted: what they give back is the new one.</summary>
    public static IReadOnlyList<River> OnMask(IReadOnlyList<River> rivers, SurfaceMask before, SurfaceMask after) => [.. rivers.Select(r => r.Paint is null ? r : r with { Paint = AreaWork.OnMask(r.Paint, before, after) })];
}
