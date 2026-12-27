using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Checks;

/// <summary>What can be done about a finding.</summary>
public enum CheckFix { Delete, Replace, MoveOffRoad, ToGround, Lower }

/// <summary>The fixes for each kind of finding, and where they put the object.</summary>
public static class CheckFixes
{
    /// <summary>Metres kept between a road and what was moved off it.</summary>
    private const float Beside = 0.5f;

    /// <summary>What helps with a kind of finding, the likeliest first.</summary>
    public static IReadOnlyList<CheckFix> For(CheckKind kind) => kind switch
    {
        CheckKind.MissingModel => [CheckFix.Replace, CheckFix.Delete],
        CheckKind.PlantOnRoad => [CheckFix.Delete, CheckFix.MoveOffRoad],
        CheckKind.BuildingOnRoad or CheckKind.ObjectOnRoad => [CheckFix.MoveOffRoad],
        CheckKind.BuildingGap => [CheckFix.Lower],
        CheckKind.InTheAir => [CheckFix.ToGround, CheckFix.Delete],
        CheckKind.Buried => [CheckFix.Delete, CheckFix.ToGround],
        _ => [CheckFix.Delete],
    };

    /// <summary>Where a fix puts the object of a finding; null when there is no such place (between two roads, at the edge of the terrain).</summary>
    public static Matrix4x4? Place(TerrainWorld world, in Finding finding, CheckFix fix, WallPlan? walls)
    {
        var o = world.Objects[finding.Object];
        var m = world.Models[o.ModelIndex];
        var center = m.Center ?? Vector3.Zero;
        switch (fix)
        {
            case CheckFix.ToGround:
                return Placement.SetHeightAboveGround(o.Transform, center, 0, world.Heights);
            case CheckFix.Lower:
                var lower = o.Transform;
                lower.M42 -= finding.Amount;
                return lower;
            case CheckFix.MoveOffRoad:
                return OffTheRoads(world, o.Transform, center, finding.Kind == CheckKind.BuildingOnRoad ? walls : null);
            default:
                throw new ArgumentException($"{fix} does not move anything.");
        }
    }

    /// <summary>
    /// Moves an object the shortest way off the road it stands on, to the side its zero point is on already, and on from
    /// the next road if it lands on one. A building goes until all of its walls are clear.
    /// </summary>
    private static Matrix4x4? OffTheRoads(TerrainWorld world, Matrix4x4 t, Vector3 center, WallPlan? walls)
    {
        if (world.Roads is not { } roads) return null;
        var points = new List<Vector2>();
        for (int step = 0; step < 12; step++)
        {
            var zero = Placement.ZeroPoint(t, center);
            var at = new Vector2(zero.X, zero.Z);
            points.Clear();
            if (walls is { IsEmpty: false })
                foreach (var f in walls.Feet)
                {
                    var p = Vector3.Transform(new Vector3(f.X, f.Bottom - center.Y, f.Z), t);
                    points.Add(new Vector2(p.X, p.Z));
                }
            else points.Add(at);

            // The piece of road that something stands on deepest.
            float deepest = 0;
            (Vector2 A, Vector2 B, float Half) piece = default;
            foreach (var p in points)
                foreach (var s in roads.Near(p.X, p.Y, 0))
                    if (s.Half - MathF.Sqrt(Terrain.RoadNetwork.DistanceSquared(p, s.A, s.B)) is var d && d > deepest) (deepest, piece) = (d, s);
            if (deepest <= 0) return step == 0 ? null : t;

            var along = piece.B - piece.A;
            if (along.LengthSquared() < 1e-6f) return null;
            along = Vector2.Normalize(along);
            var side = new Vector2(-along.Y, along.X);
            if (Vector2.Dot(at - piece.A, side) < 0) side = -side;
            float nearest = float.PositiveInfinity; // of what stands beside this piece, how far it is out on that side
            foreach (var p in points)
                if (Terrain.RoadNetwork.DistanceSquared(p, piece.A, piece.B) < piece.Half * piece.Half) nearest = MathF.Min(nearest, Vector2.Dot(p - piece.A, side));
            var by = side * (piece.Half + Beside - nearest);
            t = Placement.MoveBy(t, center, new Vector3(by.X, 0, by.Y), world.Heights, onGround: true, tiltWithSlope: false);
            var now = Placement.ZeroPoint(t, center);
            if (now.X < 0 || now.Z < 0 || now.X >= world.Heights.SizeX || now.Z >= world.Heights.SizeZ) return null;
        }
        return null;
    }
}

/// <summary>A finding that is meant to be so, by the object's id: it is not reported again. Saved with the terrain.</summary>
public readonly record struct IgnoredFinding(int ObjectId, CheckKind Kind);

/// <summary>Ignores findings, or reports them again.</summary>
public sealed class IgnoreFindings : IEdit
{
    private readonly IgnoredFinding[] changed;
    private readonly bool ignore;

    public IgnoreFindings(TerrainWorld world, IEnumerable<IgnoredFinding> findings, bool ignore)
    {
        this.ignore = ignore;
        changed = findings.Distinct().Where(f => world.IgnoredFindings.Contains(f) != ignore).ToArray();
        Name = $"{(ignore ? Tr("Ignore") : Tr("Report"))} {(changed.Length == 1 ? Tr("finding") : Tr($"{changed.Length:N0} findings"))}";
    }

    public string Name { get; }
    public int Count => changed.Length;

    public ObjectChange Apply(TerrainWorld world) => Set(world, ignore);
    public ObjectChange Revert(TerrainWorld world) => Set(world, !ignore);

    private ObjectChange Set(TerrainWorld world, bool on)
    {
        foreach (var f in changed)
            if (on) world.IgnoredFindings.Add(f);
            else world.IgnoredFindings.Remove(f);
        return new ObjectChange(Array.Empty<int>());
    }
}
