using System.Numerics;
using System.Text.Json.Serialization;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>One model in a brush's mix, with the parts of its template the brush uses.</summary>
public sealed record BrushItem
{
    public required string Name { get; init; }

    /// <summary>Model path on the project drive.</summary>
    public required string Path { get; init; }

    /// <summary>How often it comes, against the other items' shares.</summary>
    public float Share { get; set; } = 50;

    public float Scale { get; init; } = 1;
    public float ScaleRandMin { get; init; }
    public float ScaleRandMax { get; init; }
    public float YawRandMin { get; init; }
    public float YawRandMax { get; init; }
    public float PitchRandMin { get; init; }
    public float PitchRandMax { get; init; }
    public float RollRandMin { get; init; }
    public float RollRandMax { get; init; }

    /// <summary>Laid along the slope instead of standing upright (Terrain Builder's placement "slopelandcontact").</summary>
    public bool WithSlope { get; init; }

    /// <summary>Least distance in metres to other plants and to what the same mix places; 0 goes by the crowns alone.</summary>
    public float Distance { get; set; }

    /// <summary>Random height over the ground in metres; below zero sinks it in, as for stones.</summary>
    public float HeightMin { get; set; }
    public float HeightMax { get; set; }

    public static BrushItem From(ObjectTemplate t) => new()
    {
        Name = t.Name,
        Path = t.ModelPath,
        Scale = t.Scale > 0 ? t.Scale : 1,
        ScaleRandMin = t.ScaleRandMin, ScaleRandMax = t.ScaleRandMax,
        YawRandMin = t.YawRandMin, YawRandMax = t.YawRandMax,
        PitchRandMin = t.PitchRandMin, PitchRandMax = t.PitchRandMax,
        RollRandMin = t.RollRandMin, RollRandMax = t.RollRandMax,
        WithSlope = t.FollowsSlope,
    };
}

/// <summary>
/// A brush: what it paints and where it may. The defaults come from Stratis and Altis: their plants stand upright
/// with a small lean in any direction (half of the trees under 2 to 3 degrees, whatever the slope).
/// </summary>
public sealed class BrushSettings
{
    public const float MinRadius = 1, MaxRadius = 200, MinDensity = 1, MaxDensity = 2000;

    public string Name { get; set; } = "";
    public List<BrushItem> Items { get; set; } = new();

    /// <summary>Metres.</summary>
    public float Radius { get; set; } = 15;

    /// <summary>Objects per hectare (100 × 100 m).</summary>
    public float Density { get; set; } = 80;

    /// <summary>A random heading on top of what each template asks for.</summary>
    public bool RandomTurn { get; set; } = true;

    /// <summary>Settings files from before had one switch for turn, size and lean together; read once, never written.</summary>
    [JsonPropertyName("Randomize"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? RandomizeAll { get; set; }

    /// <summary>What the size an object has by its template is multiplied by, at random between the two.</summary>
    public float ScaleMin { get; set; } = 0.85f;
    public float ScaleMax { get; set; } = 1.15f;

    /// <summary>Largest random pitch and roll in degrees.</summary>
    public float Lean { get; set; } = 4;

    public float SlopeMin { get; set; }
    public float SlopeMax { get; set; } = 35;

    public bool AvoidRoads { get; set; } = true;
    public float RoadClearance { get; set; } = 3;

    /// <summary>Keep off what buildings, walls, rocks and other solid objects cover on the map.</summary>
    public bool AvoidObjects { get; set; } = true;
    public float ObjectClearance { get; set; } = 1;

    public bool AvoidWater { get; set; } = true;

    /// <summary>Lowest ground above the sea, with <see cref="AvoidWater"/>.</summary>
    public float WaterClearance { get; set; } = 1;

    /// <summary>Only on ground of <see cref="Surfaces"/>; with none chosen on any.</summary>
    public bool BySurface { get; set; }

    /// <summary>The surfaces it may stand on, by name: a saved brush goes from terrain to terrain.</summary>
    public List<string> Surfaces { get; set; } = [];

    [JsonIgnore] public bool AsksForSurface => BySurface && Surfaces.Count > 0;

    /// <summary>Why the choice of surfaces keeps everything off the ground now, or null.</summary>
    public string? SurfaceProblem(TerrainWorld world) => !AsksForSurface ? null
        : world.Mask is not { } mask ? Tr("The surfaces of the ground are not read yet")
        : mask.Surfaces.Any(s => Surfaces.Contains(s.Name, StringComparer.OrdinalIgnoreCase)) ? null : Tr("This terrain has none of the chosen surfaces");

    private bool SameSurfaces(BrushSettings o) => BySurface == o.BySurface && new HashSet<string>(Surfaces, StringComparer.OrdinalIgnoreCase).SetEquals(o.Surfaces);

    public BrushSettings Copy()
    {
        var c = (BrushSettings)MemberwiseClone();
        c.Surfaces = [.. Surfaces];
        c.Items = Items.Select(i => i with { }).ToList();
        return c;
    }

    /// <summary>
    /// The same mix and settings. The name does not count, nor the radius: that is turned with the mouse wheel
    /// while painting, and a brush is not another one for it.
    /// </summary>
    public bool SameAs(BrushSettings o) =>
        SameMix(o) && Density == o.Density &&
        RandomTurn == o.RandomTurn && ScaleMin == o.ScaleMin && ScaleMax == o.ScaleMax && Lean == o.Lean &&
        SlopeMin == o.SlopeMin && SlopeMax == o.SlopeMax &&
        AvoidRoads == o.AvoidRoads && RoadClearance == o.RoadClearance &&
        AvoidObjects == o.AvoidObjects && ObjectClearance == o.ObjectClearance &&
        AvoidWater == o.AvoidWater && WaterClearance == o.WaterClearance && SameSurfaces(o);

    /// <summary>The same models in the same shares of the whole, whatever the figures add up to.</summary>
    public bool SameMix(BrushSettings o)
    {
        if (Items.Count != o.Items.Count) return false;
        float total = Items.Sum(i => i.Share), totalOther = o.Items.Sum(i => i.Share);
        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i] with { Share = 0 } != o.Items[i] with { Share = 0 }) return false;
            if (!SameShare(Items[i].Share, total, o.Items[i].Share, totalOther)) return false;
        }
        return true;
    }

    /// <summary>Two shares of their totals that differ by less than can be seen or set.</summary>
    public static bool SameShare(float a, float totalA, float b, float totalB) =>
        Math.Abs((totalA > 0 ? a / totalA : 0) - (totalB > 0 ? b / totalB : 0)) < 0.0005f;

    /// <summary>Values a settings file or a text field may hold, brought into range.</summary>
    public void Clamp()
    {
        if (RandomizeAll == false) (RandomTurn, ScaleMin, ScaleMax, Lean) = (false, 1, 1, 0);
        RandomizeAll = null;
        Surfaces ??= [];
        Radius = Fix(Radius, MinRadius, MaxRadius, 15);
        Density = Fix(Density, MinDensity, MaxDensity, 80);
        ScaleMin = Fix(ScaleMin, 0.05f, 20, 0.85f);
        ScaleMax = Math.Max(ScaleMin, Fix(ScaleMax, 0.05f, 20, 1.15f));
        Lean = Fix(Lean, 0, 45, 4);
        SlopeMin = Fix(SlopeMin, 0, 90, 0);
        SlopeMax = Math.Max(SlopeMin, Fix(SlopeMax, 0, 90, 35));
        RoadClearance = Fix(RoadClearance, 0, 100, 3);
        ObjectClearance = Fix(ObjectClearance, 0, 100, 1);
        WaterClearance = Fix(WaterClearance, -1000, 1000, 1);
        foreach (var i in Items)
        {
            i.Share = Fix(i.Share, 0, 100, 50);
            i.Distance = Fix(i.Distance, 0, 100, 0);
            i.HeightMin = Fix(i.HeightMin, -50, 50, 0);
            i.HeightMax = Math.Max(i.HeightMin, Fix(i.HeightMax, -50, 50, 0));
        }

        static float Fix(float v, float lo, float hi, float otherwise) => float.IsFinite(v) ? Math.Clamp(v, lo, hi) : otherwise;
    }
}

/// <summary>An object the brush would place: which item of the mix, where, and how wide it stands.</summary>
public readonly record struct BrushPlacement(int Item, Matrix4x4 Transform, Vector3 Ground, float Radius);

/// <summary>The part of the map something is scattered over.</summary>
public interface IScatterArea
{
    Vector2 Min { get; }
    Vector2 Max { get; }
    bool Contains(Vector2 p);

    /// <summary>What the size of an object at this place is multiplied by.</summary>
    float SizeAt(Vector2 p);

    /// <summary>The part of the objects that would come here that do come: 1 for all.</summary>
    float ChanceAt(Vector2 p);
}

/// <summary>The ground a round brush passes over on its way from one point to another.</summary>
public readonly record struct StrokeArea(Vector2 From, Vector2 To, float Radius) : IScatterArea
{
    public Vector2 Min => Vector2.Min(From, To) - new Vector2(Radius);
    public Vector2 Max => Vector2.Max(From, To) + new Vector2(Radius);
    public bool Contains(Vector2 p) => Terrain.RoadNetwork.DistanceSquared(p, From, To) <= Radius * Radius;
    public float SizeAt(Vector2 p) => 1;
    public float ChanceAt(Vector2 p) => 1;
}

/// <summary>What a zone's layer asks for beyond a brush's settings.</summary>
/// <param name="GroupMin">Fewest objects standing together; with 1 and 1 they stand singly.</param>
/// <param name="GroupRadius">How far the objects of a group stand from its middle, in metres.</param>
/// <param name="OneKind">All objects of a group are of one model.</param>
/// <param name="FromTrees">Least distance to the trunk of any tree, in metres: undergrowth in the gaps.</param>
/// <param name="Zone">The zone being filled: what it placed so far does not count as "stands here already".</param>
/// <param name="Swap">Another item in place of the one drawn: gets the place, the item and two random numbers. It may name one with a share of 0.</param>
public readonly record struct ScatterOptions(int GroupMin, int GroupMax, float GroupRadius, bool OneKind, float FromTrees, int Zone, Func<Vector2, int, float, float, int>? Swap = null)
{
    public static readonly ScatterOptions None = new(1, 1, 0, false, 0, 0);
}

/// <summary>
/// Scatters the models of a mix over an area: the brush's circle or a zone. The map is divided into squares, each
/// as large as the ground one object (or one group) has at the chosen density; each square gets one at a random
/// place in it. So the result is even without rows, a square that already holds an object of the mix gets no
/// second one (painting twice over the same ground fills gaps instead of piling up), and the same seed gives the
/// same objects: the preview under the mouse is exactly what a click places.
/// </summary>
public sealed class ObjectBrush(TerrainWorld world, ObjectIndex index)
{
    /// <summary>
    /// Plants stand at least this part of their two crown radii apart. On Stratis and Altis 5 % of them stand
    /// closer than 0.25 to 0.30 of it, so crowns may overlap but trunks don't meet.
    /// </summary>
    public const float PlantSpacing = 0.25f;

    private const int Tries = 6;

    private bool[]? ground; // which surfaces objects may stand on; null = all

    /// <summary>Side of the square one object has to itself at a density (objects per hectare).</summary>
    public static float CellFor(float density) => MathF.Sqrt(10_000f / Math.Clamp(density, BrushSettings.MinDensity, BrushSettings.MaxDensity));

    /// <summary>
    /// The objects a brush places while it moves from one point of the map to another (or stands still, both the same).
    /// </summary>
    /// <param name="models">The model of each item of the mix; null leaves that item out.</param>
    /// <param name="done">Squares this stroke has dealt with already; those of this step are added.</param>
    public List<BrushPlacement> Fill(BrushSettings s, IReadOnlyList<ModelInfo?> models, Vector2 from, Vector2 to, ulong seed, HashSet<(int, int)>? done = null) =>
        Fill(s, models, new StrokeArea(from, to, s.Radius), seed, ScatterOptions.None, done);

    /// <summary>The objects the mix puts into an area.</summary>
    public List<BrushPlacement> Fill<TArea>(BrushSettings s, IReadOnlyList<ModelInfo?> models, TArea area, ulong seed, ScatterOptions options, HashSet<(int, int)>? done = null) where TArea : IScatterArea
    {
        var placed = new List<BrushPlacement>();
        float total = 0;
        for (int i = 0; i < s.Items.Count; i++) if (models[i] is not null) total += Math.Max(0, s.Items[i].Share);
        if (total <= 0 || s.SurfaceProblem(world) is not null) return placed;
        ground = s.AsksForSurface ? [.. world.Mask!.Surfaces.Select(g => s.Surfaces.Contains(g.Name, StringComparer.OrdinalIgnoreCase))] : null;

        var inMix = new HashSet<int>();
        float reach = 0.5f; // the farthest two objects of the mix can ask to stand apart
        for (int i = 0; i < s.Items.Count; i++)
        {
            if (models[i] is not { } m) continue;
            if (world.Models.TryGetIndex(m.Path, out int known)) inMix.Add(known);
            var item = s.Items[i];
            reach = MathF.Max(reach, MathF.Max(item.Distance, 2 * HalfWidth(m) * (item.Scale + MathF.Max(0, item.ScaleRandMax)) * s.ScaleMax));
        }

        int groupMin = Math.Max(1, options.GroupMin), groupMax = Math.Max(groupMin, options.GroupMax);
        float cell = CellFor(s.Density) * MathF.Sqrt((groupMin + groupMax) / 2f);
        var near = new Dictionary<(int, int), List<int>>(); // what was placed so far, in squares of the reach
        Vector2 lo = area.Min, hi = area.Max;
        for (int cz = (int)MathF.Floor(lo.Y / cell); cz <= (int)MathF.Floor(hi.Y / cell); cz++)
            for (int cx = (int)MathF.Floor(lo.X / cell); cx <= (int)MathF.Floor(hi.X / cell); cx++)
            {
                if (done is not null && done.Contains((cx, cz))) continue;
                var random = new CellRandom(seed, cx, cz);
                var middle = new Vector2((cx + random.Next()) * cell, (cz + random.Next()) * cell);
                if (!area.Contains(middle)) continue; // may come under the brush later
                done?.Add((cx, cz));
                // Random numbers of its own, so thinning leaves the objects that stay where they are.
                if (area.ChanceAt(middle) is < 1 and var chance && new CellRandom(~seed, cx, cz).Next() >= chance) continue;
                if (Holds(inMix, cx * cell, cz * cell, cell, options.Zone)) continue;

                int count = groupMin == groupMax ? groupMin : groupMin + (int)(random.Next() * (groupMax - groupMin + 1));
                int kind = -1;
                for (int g = 0; g < count; g++)
                {
                    float draw = random.Next() * total;
                    if (g == 0 || !options.OneKind)
                    {
                        kind = Pick(s.Items, models, draw);
                        if (options.Swap is { } swap)
                        {
                            var other = new CellRandom(seed ^ 0x5A17E5B1E4D5UL + (ulong)g, cx, cz); // its own numbers: the objects stay where they are
                            kind = swap(middle, kind, other.Next(), other.Next());
                        }
                    }
                    var item = s.Items[kind];
                    var model = models[kind]!;
                    var turn = Turn(s, item, ref random);

                    // The first place decides whether there is an object at all, so ground that is left out does
                    // not crowd its edges; the next ones only look for room between neighbours.
                    for (int k = 0; k < Tries; k++)
                    {
                        var p = groupMax > 1 ? middle + Around(options.GroupRadius, ref random)
                            : k == 0 ? middle : new Vector2((cx + random.Next()) * cell, (cz + random.Next()) * cell);
                        var sized = turn with { Scale = turn.Scale * area.SizeAt(p) };
                        float half = HalfWidth(model) * (float)sized.Scale;
                        bool allowed = area.Contains(p) && Allowed(s, p, IsPlant(model) ? 0 : half) && !(options.Zone != 0 && InRiver(p, IsPlant(model) ? 0 : half));
                        if (!allowed && k == 0) break;
                        if (!allowed || !HasRoom(model, half, item.Distance, p, inMix, options.FromTrees) || !HasRoomAmong(placed, near, reach, s.Items, models, model, half, item.Distance, p)) continue;
                        var square = ((int)MathF.Floor(p.X / reach), (int)MathF.Floor(p.Y / reach));
                        if (!near.TryGetValue(square, out var there)) near[square] = there = new();
                        there.Add(placed.Count);
                        placed.Add(new BrushPlacement(kind, Stand(item, model, p, sized), new Vector3(p.X, world.Heights.SurfaceHeight(p.X, p.Y), p.Y), half));
                        break;
                    }
                }
            }
        return placed;
    }

    /// <summary>The item of the mix that a random part of the shares' sum falls on.</summary>
    private static int Pick(List<BrushItem> items, IReadOnlyList<ModelInfo?> models, float draw)
    {
        int item = -1;
        for (int i = 0; i < items.Count; i++)
        {
            if (models[i] is null || items[i].Share <= 0) continue;
            item = i;
            draw -= items[i].Share;
            if (draw < 0) break;
        }
        return item;
    }

    /// <summary>A random step from the middle of a group, closer ones more often per square metre.</summary>
    private static Vector2 Around(float radius, ref CellRandom random)
    {
        float r = radius * random.Next(), a = MathF.Tau * random.Next();
        return new Vector2(r * MathF.Cos(a), r * MathF.Sin(a));
    }

    /// <summary>The objects whose zero point lies under the brush and that <paramref name="wanted"/> accepts, for erasing.</summary>
    public List<int> Covered(float radius, Vector2 from, Vector2 to, Func<WorldObject, bool> wanted)
    {
        var found = new List<int>();
        var middle = (from + to) / 2;
        index.Near(middle.X, middle.Y, radius + Vector2.Distance(from, to) / 2, k =>
        {
            var o = world.Objects[k];
            if (wanted(o) && Terrain.RoadNetwork.DistanceSquared(Zero(o), from, to) <= radius * radius) found.Add(k);
            return true;
        });
        return found;
    }

    /// <summary>Trees and bushes: their box is their crown, which others may stand under.</summary>
    public static bool IsPlant(ModelInfo m) => m.Category is ObjectCategory.Tree or ObjectCategory.Bush;

    /// <summary>Half the narrower side of a model (a crown's radius).</summary>
    public static float HalfWidth(ModelInfo m) => m.HasBounds
        ? MathF.Min(m.BoundsMax!.Value.X - m.BoundsMin!.Value.X, m.BoundsMax.Value.Z - m.BoundsMin.Value.Z) / 2
        : 0.5f;

    private Vector2 Zero(in WorldObject o)
    {
        var z = Placement.ZeroPoint(o.Transform, world.Models[o.ModelIndex].Center ?? Vector3.Zero);
        return new Vector2(z.X, z.Z);
    }

    /// <summary>An object of the mix stands in this square of the map already.</summary>
    private bool Holds(HashSet<int> models, float x, float z, float cell, int zone)
    {
        if (models.Count == 0) return false;
        bool found = false;
        index.Near(x + cell / 2, z + cell / 2, cell * 0.7072f, k =>
        {
            var o = world.Objects[k];
            if (!models.Contains(o.ModelIndex) || zone != 0 && o.Zone == zone) return true;
            var p = Zero(o);
            found = p.X >= x && p.Y >= z && p.X < x + cell && p.Y < z + cell;
            return !found;
        });
        return found;
    }

    /// <summary>The ground takes objects here: on the map, slope and height in range, off the roads and off solid objects.</summary>
    private bool Allowed(BrushSettings s, Vector2 p, float half)
    {
        var h = world.Heights;
        if (p.X < 0 || p.Y < 0 || p.X >= h.SizeX || p.Y >= h.SizeZ) return false;
        if (ground is not null && world.Mask is { } mask && mask.PixelAt(p.X, p.Y) is var (mx, my) && !(mask[mx, my] < ground.Length && ground[mask[mx, my]])) return false;
        if (s.AvoidWater && h.SurfaceHeight(p.X, p.Y) < s.WaterClearance) return false;
        double slope = Math.Acos(Math.Clamp(h.Normal(p.X, p.Y).Y, -1f, 1f)) * 180 / Math.PI;
        if (slope < s.SlopeMin || slope > s.SlopeMax) return false;
        if (s.AvoidRoads && world.Roads is { } roads && roads.IsNear(p.X, p.Y, s.RoadClearance + half)) return false;
        if (!s.AvoidObjects) return true;
        bool free = true;
        float margin = s.ObjectClearance + half;
        index.Near(p.X, p.Y, margin, k =>
        {
            var o = world.Objects[k];
            var m = world.Models[o.ModelIndex];
            if (!IsPlant(m) && Footprint.Of(m, o.Transform).Covers(p.X, p.Y, margin)) free = false;
            return free;
        });
        return free;
    }

    /// <summary>In the way of a river that keeps its way clear. Zones are filled around it; a brush may paint there.</summary>
    private bool InRiver(Vector2 p, float half)
    {
        foreach (var r in world.Rivers) if (r is { Dug: true, Clear: true } && r.Way.Covers(p, RiverWork.Beside + half)) return true;
        return false;
    }

    /// <summary>Not too close to a plant that stands there already, nor to a tree's trunk when that is asked for.</summary>
    private bool HasRoom(ModelInfo model, float half, float distance, Vector2 p, HashSet<int> inMix, float fromTrees)
    {
        bool room = true;
        index.Near(p.X, p.Y, MathF.Max(half, MathF.Max(distance, fromTrees)), k =>
        {
            var o = world.Objects[k];
            var m = world.Models[o.ModelIndex];
            bool plant = IsPlant(m);
            if (!plant && !(distance > 0 && inMix.Contains(o.ModelIndex))) return true;
            float apart = distance;
            if (plant) apart = MathF.Max(apart, Spacing(IsPlant(model), half, true, HalfWidth(m) * new Vector3(o.Transform.M11, o.Transform.M12, o.Transform.M13).Length()));
            if (m.Category == ObjectCategory.Tree) apart = MathF.Max(apart, fromTrees);
            room = Vector2.Distance(Zero(o), p) >= apart;
            return room;
        });
        return room;
    }

    /// <summary>Not too close to what this step has placed so far (which the index does not hold yet).</summary>
    private static bool HasRoomAmong(List<BrushPlacement> placed, Dictionary<(int, int), List<int>> near, float reach, List<BrushItem> items, IReadOnlyList<ModelInfo?> models, ModelInfo model, float half, float distance, Vector2 p)
    {
        int cx = (int)MathF.Floor(p.X / reach), cz = (int)MathF.Floor(p.Y / reach);
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                if (!near.TryGetValue((cx + dx, cz + dz), out var there)) continue;
                foreach (int i in there)
                {
                    var q = placed[i];
                    float apart = MathF.Max(MathF.Max(distance, items[q.Item].Distance), Spacing(IsPlant(model), half, IsPlant(models[q.Item]!), q.Radius));
                    if (Vector2.Distance(new Vector2(q.Ground.X, q.Ground.Z), p) < apart) return false;
                }
            }
        return true;
    }

    private static float Spacing(bool plantA, float a, bool plantB, float b) =>
        (plantA ? PlantSpacing * a : a) + (plantB ? PlantSpacing * b : b);

    private readonly record struct Turned(double Heading, double Pitch, double Roll, double Scale, double Height);

    private static Turned Turn(BrushSettings s, BrushItem item, ref CellRandom random)
    {
        // Always the same number of draws, so ticking a box does not move the objects about.
        float r1 = random.Next(), r2 = random.Next(), r3 = random.Next(), r4 = random.Next();
        float t1 = random.Next(), t2 = random.Next(), t3 = random.Next(), t4 = random.Next(), t5 = random.Next();
        double heading = Lerp(item.YawRandMin, item.YawRandMax, t1);
        double scale = item.Scale + Lerp(item.ScaleRandMin, item.ScaleRandMax, t2);
        double pitch = Lerp(item.PitchRandMin, item.PitchRandMax, t3), roll = Lerp(item.RollRandMin, item.RollRandMax, t4);
        if (scale <= 0.01) scale = item.Scale;
        if (s.RandomTurn) heading += 360.0 * r1;
        scale *= Lerp(s.ScaleMin, s.ScaleMax, r2);
        pitch += Lerp(-s.Lean, s.Lean, r3);
        roll += Lerp(-s.Lean, s.Lean, r4);
        return new Turned(heading, pitch, roll, scale, Lerp(item.HeightMin, item.HeightMax, t5));

        static double Lerp(double a, double b, double t) => a + (b - a) * t;
    }

    /// <summary>The object's transform with its zero point on the ground at a place.</summary>
    private Matrix4x4 Stand(BrushItem item, ModelInfo model, Vector2 p, Turned turn)
    {
        double pitch = turn.Pitch, roll = turn.Roll;
        if (item.WithSlope)
        {
            var (slopePitch, slopeRoll) = ObjectRotation.Along(world.Heights.Normal(p.X, p.Y));
            pitch += slopePitch;
            roll += slopeRoll;
        }
        var t = ObjectRotation.Compose(Vector3.Zero, turn.Heading, pitch, roll, turn.Scale);
        t.Translation = new Vector3(p.X, world.Heights.SurfaceHeight(p.X, p.Y) + (float)turn.Height, p.Y) + Vector3.Transform(model.Center ?? Vector3.Zero, t);
        return t;
    }
}

/// <summary>Random numbers that depend only on the seed and the square (SplitMix64).</summary>
internal struct CellRandom(ulong seed, int cx, int cz)
{
    private ulong state = Mix(seed ^ Mix((uint)cx | (ulong)(uint)cz << 32));

    /// <summary>0 (included) to 1 (not included).</summary>
    public float Next()
    {
        state += 0x9E3779B97F4A7C15;
        return (Mix(state) >> 40) / (float)(1 << 24);
    }

    public static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EB;
        return z ^ (z >> 31);
    }
}
