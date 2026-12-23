using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Checks;

/// <summary>What a check looks for, in the order it is shown.</summary>
public enum CheckKind
{
    /// <summary>The model's file is not on the project drive.</summary>
    MissingModel,
    /// <summary>Outside the terrain.</summary>
    OutsideTerrain,
    /// <summary>The same model twice in one spot.</summary>
    Duplicate,
    /// <summary>A plant inside the walls of a building.</summary>
    PlantInBuilding,
    /// <summary>A plant or rock on a road.</summary>
    PlantOnRoad,
    /// <summary>A building that reaches onto a road.</summary>
    BuildingOnRoad,
    /// <summary>A building whose foundation does not reach the ground somewhere.</summary>
    BuildingGap,
    /// <summary>Over the ground with nothing under it.</summary>
    InTheAir,
    /// <summary>A land plant under the sea.</summary>
    UnderWater,
    /// <summary>Wholly under the ground: nobody sees it.</summary>
    Buried,
    /// <summary>Anything else on a road; often meant, like a road block.</summary>
    ObjectOnRoad,
}

public enum CheckLevel { Hint, Warning, Error }

/// <summary>Something a check found.</summary>
/// <param name="Other">The object it is about besides <paramref name="Object"/> (the building a plant stands in, the twin of a duplicate); -1 for none.</param>
/// <param name="Amount">Metres: how deep inside, how far on the road, how wide a gap.</param>
public readonly record struct Finding(CheckKind Kind, int Object, int Other, float Amount)
{
    public CheckLevel Level => LevelOf(Kind);

    /// <summary>An error breaks the terrain in the game or its packing; a warning is most likely a mistake; a hint may be meant.</summary>
    public static CheckLevel LevelOf(CheckKind kind) => kind switch
    {
        CheckKind.MissingModel or CheckKind.OutsideTerrain => CheckLevel.Error,
        CheckKind.ObjectOnRoad => CheckLevel.Hint,
        _ => CheckLevel.Warning,
    };

    /// <summary>
    /// Metres from which something is worth telling. Set so that the game's own maps, which are finished, show few:
    /// of 164,000 objects on Stratis about 140, of 1.78 million on Altis about 2,800.
    /// </summary>
    public static float From(CheckKind kind) => kind switch
    {
        CheckKind.PlantInBuilding => 0.25f,
        CheckKind.PlantOnRoad => 0.25f,
        CheckKind.BuildingOnRoad => 0.5f,
        CheckKind.ObjectOnRoad => 1f,
        CheckKind.BuildingGap => 0.2f,
        CheckKind.InTheAir => 0.3f,
        CheckKind.UnderWater => 0.2f,
        CheckKind.Buried => 0.1f,
        _ => 0,
    };
}

/// <summary>Goes through a terrain's objects and finds what is likely a mistake.</summary>
/// <param name="plan">The wall plan of a model by its number; null when its file cannot be read.</param>
public sealed class TerrainChecker(TerrainWorld world, ObjectIndex index, Func<int, WallPlan?> plan)
{
    private readonly Dictionary<int, WallPlan> plans = new();

    public List<Finding> Run(IProgress<double>? progress = null, CancellationToken stop = default)
    {
        var found = new List<Finding>();
        for (int k = 0; k < world.Objects.Count; k++)
        {
            if ((k & 1023) == 0) { stop.ThrowIfCancellationRequested(); progress?.Report((double)k / world.Objects.Count); }
            Look(k, found);
        }
        return found;
    }

    /// <summary>Only some objects, after they changed (<see cref="Around"/> tells which others to look at with them).</summary>
    public List<Finding> Run(IEnumerable<int> objects)
    {
        var found = new List<Finding>();
        foreach (int k in objects) Look(k, found);
        return found;
    }

    /// <summary>The place an object takes: others there may have a finding because of it.</summary>
    public readonly record struct Spot(float X, float Z, float Reach);

    public static Spot SpotOf(TerrainWorld world, int k)
    {
        var o = world.Objects[k];
        var m = world.Models[o.ModelIndex];
        return new Spot(o.Transform.M41, o.Transform.M43, ObjectBrush.IsPlant(m) ? 0.1f : Footprint.Of(m, o.Transform).Radius); // nothing stands on a plant
    }

    /// <summary>
    /// Adds the objects a finding may be about because of one that is, or was, at a place: its twins, what stands in it
    /// and on it, the building it stands in.
    /// </summary>
    public void Around(in Spot spot, ISet<int> into) => index.Near(spot.X, spot.Z, spot.Reach, other => { into.Add(other); return true; });

    private void Look(int k, List<Finding> found)
    {
        void Tell(CheckKind kind, float amount, int other = -1)
        {
            if (amount >= Finding.From(kind)) found.Add(new Finding(kind, k, other, amount));
        }
        var heights = world.Heights;
        var o = world.Objects[k];
        if (o.Deleted) return;
        var m = world.Models[o.ModelIndex];
        if (m.Problem is not null) { Tell(CheckKind.MissingModel, 0); return; }
        if (!m.HasBounds) return;
        var zero = Placement.ZeroPoint(o.Transform, m.Center ?? Vector3.Zero);
        if (zero.X < 0 || zero.Z < 0 || zero.X >= heights.SizeX || zero.Z >= heights.SizeZ) { Tell(CheckKind.OutsideTerrain, 0); return; }
        if (Twin(k, o, m) is >= 0 and { } twin) Tell(CheckKind.Duplicate, 0, twin);

        var (low, high) = Reach(o.Transform, m);
        bool plant = ObjectBrush.IsPlant(m), marine = plant && IsMarine(m);
        float ground = heights.SurfaceHeight(zero.X, zero.Z);
        // A corner of its box says little about a stone or a mound, and the zero point of some things is their middle: both must be off the ground.
        float over = plant ? zero.Y - ground : MathF.Min(zero.Y - MathF.Max(ground, 0), low.Y - MathF.Max(heights.SurfaceHeight(low.X, low.Z), 0)); // boats and buoys lie on the sea
        Tell(CheckKind.Buried, MathF.Min(heights.SurfaceHeight(high.X, high.Z), ground) - high.Y);
        if (plant && !marine) Tell(CheckKind.UnderWater, -zero.Y);
        if (plant && MathF.Abs(over) < 1 && BuildingAt(zero) is { Building: >= 0 } at) Tell(CheckKind.PlantInBuilding, at.Depth, at.Building); // higher ones stand on a balcony

        var walls = IsBuilding(m) ? PlanOf(o.ModelIndex) : WallPlan.None;
        if (!walls.IsEmpty)
        {
            var (gap, onRoad) = Building(k, o, m, walls);
            Tell(CheckKind.BuildingGap, gap);
            Tell(CheckKind.BuildingOnRoad, onRoad);
            return;
        }
        if (over >= Finding.From(CheckKind.InTheAir) && !IsHung(m) && !Stands(k, zero) && (plant || !Stands(k, low))) Tell(CheckKind.InTheAir, over);
        // Not what belongs there or hangs over it: road parts, gates, painted lines, cables.
        if (world.Roads is { } roads && m.Category != ObjectCategory.Road && !IsGate(m) && low.Y - ground < 3 && high.Y - low.Y > 0.2f)
            Tell(plant || m.Category == ObjectCategory.Rock ? CheckKind.PlantOnRoad : CheckKind.ObjectOnRoad, OverEdge(roads, new Vector2(zero.X, zero.Z)));
    }

    /// <summary>The lowest and the highest corner of an object's box in the world.</summary>
    private static (Vector3 Low, Vector3 High) Reach(in Matrix4x4 t, ModelInfo m)
    {
        // The corner that lies lowest has, on each side of the box, the end that points down more.
        var lo = m.BoundsMin!.Value;
        var hi = m.BoundsMax!.Value;
        var low = new Vector3(t.M12 > 0 ? lo.X : hi.X, t.M22 > 0 ? lo.Y : hi.Y, t.M32 > 0 ? lo.Z : hi.Z);
        return (Vector3.Transform(low, t), Vector3.Transform(lo + hi - low, t));
    }

    /// <summary>Plants of the sea floor.</summary>
    private static bool IsMarine(ModelInfo m) => m.Name.StartsWith("bw_", StringComparison.OrdinalIgnoreCase) || m.Path.Contains("underwater", StringComparison.OrdinalIgnoreCase);

    private static bool IsGate(ModelInfo m) => m.Name.Contains("gate", StringComparison.OrdinalIgnoreCase);

    /// <summary>Made to hang: cables between poles.</summary>
    private static bool IsHung(ModelInfo m) => m.Name.Contains("wire", StringComparison.OrdinalIgnoreCase) || m.Name.Contains("cable", StringComparison.OrdinalIgnoreCase);

    /// <summary>Something else reaches up to a point: a pier, a terrace, a table, another rock.</summary>
    private bool Stands(int k, Vector3 p)
    {
        bool on = false;
        index.Near(p.X, p.Z, 0.2f, other =>
        {
            if (other == k) return true;
            var o = world.Objects[other];
            var m = world.Models[o.ModelIndex];
            if (!m.HasBounds || ObjectBrush.IsPlant(m) || IsHung(m) || !Footprint.Of(m, o.Transform).Covers(p.X, p.Z, 0.2f)) return true;
            var (low, high) = Reach(o.Transform, m);
            on = low.Y < p.Y + 0.1f && high.Y > p.Y - 0.3f;
            return !on;
        });
        return on;
    }

    private WallPlan PlanOf(int model)
    {
        if (!plans.TryGetValue(model, out var p)) plans[model] = p = plan(model) ?? WallPlan.None;
        return p;
    }

    /// <summary>What can have walls to stand in: no plant, rock, wall or road, larger than a shed, and no quay or wreck.</summary>
    public static bool IsBuilding(ModelInfo m)
    {
        if (!m.HasBounds || m.Category is ObjectCategory.Tree or ObjectCategory.Bush or ObjectCategory.Rock or ObjectCategory.Wall or ObjectCategory.Road) return false;
        var size = m.BoundsMax!.Value - m.BoundsMin!.Value;
        if (size.X <= 2 || size.Z <= 2 || size.Y <= 2) return false;
        foreach (var other in new[] { "pier", "sea_wall", "canal", "wreck", "quay" })
            if (m.Name.Contains(other, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>An earlier object of the same model in the same spot; -1 for none.</summary>
    private int Twin(int k, in WorldObject o, ModelInfo m)
    {
        var t = o.Transform;
        int model = o.ModelIndex, twin = -1;
        index.Near(t.M41, t.M43, 0.05f, other =>
        {
            if (other >= k) return true;
            var b = world.Objects[other];
            if (b.ModelIndex != model || Vector3.Distance(b.Transform.Translation, t.Translation) > 0.05f) return true;
            // Two wall pieces may turn a corner about one point; two trees in one spot are one too many however they are turned.
            if (!ObjectBrush.IsPlant(m) && Vector3.Distance(Vector3.Normalize(new(b.Transform.M31, b.Transform.M32, b.Transform.M33)), Vector3.Normalize(new(t.M31, t.M32, t.M33))) > 0.05f) return true;
            twin = other;
            return false;
        });
        return twin;
    }

    /// <summary>The building whose walls a point on the ground lies in, and how deep.</summary>
    private (int Building, float Depth) BuildingAt(Vector3 p)
    {
        float deepest = 0;
        int building = -1;
        index.Near(p.X, p.Z, 0, other =>
        {
            var b = world.Objects[other];
            var m = world.Models[b.ModelIndex];
            if (!IsBuilding(m) || !Footprint.Of(m, b.Transform).Covers(p.X, p.Z, 0) || !Matrix4x4.Invert(b.Transform, out var inverse)) return true;
            var local = Vector3.Transform(p, inverse);
            if (local.Y > m.BoundsMax!.Value.Y || local.Y < m.BoundsMin!.Value.Y - 1) return true; // a cliff house over it, or under it
            float d = PlanOf(b.ModelIndex).Depth(local.X, local.Z);
            if (d > deepest) (deepest, building) = (d, other);
            return true;
        });
        return (building, deepest);
    }

    /// <summary>Metres from the edge of the road a point lies on; 0 off the roads.</summary>
    private static float OverEdge(Terrain.RoadNetwork roads, Vector2 p)
    {
        float on = 0;
        foreach (var (a, b, half) in roads.Near(p.X, p.Y, 0)) on = MathF.Max(on, half - MathF.Sqrt(Terrain.RoadNetwork.DistanceSquared(p, a, b)));
        return on;
    }

    /// <summary>Along the outer walls: the widest gap under the foundation, beyond what the model has on level ground, and how far they reach onto a road.</summary>
    private (float Gap, float OnRoad) Building(int k, in WorldObject o, ModelInfo m, WallPlan walls)
    {
        var t = o.Transform;
        var center = m.Center ?? Vector3.Zero;
        float gap = 0, onRoad = 0;
        var roads = world.Roads is { } r && r.Near(t.M41, t.M43, Footprint.Of(m, t).Radius).Count > 0 ? r : null;
        foreach (var f in walls.Feet)
        {
            var p = Vector3.Transform(new Vector3(f.X, f.Bottom - center.Y, f.Z), t);
            if (roads is not null) onRoad = MathF.Max(onRoad, OverEdge(roads, new Vector2(p.X, p.Z)));
            if (p.X < 0 || p.Z < 0 || p.X >= world.Heights.SizeX || p.Z >= world.Heights.SizeZ) continue;
            float ground = world.Heights.SurfaceHeight(p.X, p.Z), open = p.Y - ground - MathF.Max(0, f.Bottom);
            if (open <= gap || ground < 0) continue; // nobody looks under a house in the sea
            if (open >= Finding.From(CheckKind.BuildingGap) && Stands(k, p)) continue; // on another container, on a terrace
            gap = open;
        }
        return (gap, onRoad);
    }
}
