using System.Numerics;
using System.Text.Json.Serialization;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;

namespace DiGii.TerrainStudio.Areas;

public enum AreaKind { Height, Surface }

/// <summary>What filling does to the heights of an area.</summary>
public enum AreaWay
{
    /// <summary>All of it at one height.</summary>
    Level,
    /// <summary>Up or down, keeping its shape.</summary>
    Raise,
    /// <summary>Stretched from edge to edge: bumps and hollows go, the edge stays.</summary>
    Even,
}

/// <summary>
/// An outline filled with a height or with a surface, which can still be changed later. It remembers what lay there before, so
/// filling it anew starts from that. Like a zone, one in <see cref="TerrainWorld.FilledAreas"/> is never changed, only replaced by
/// a changed copy (<see cref="AreaWork"/>); its corners are never written to.
/// </summary>
public sealed record FilledArea
{
    public required int Id { get; init; }
    public string Name { get; init; } = "";
    public AreaKind Kind { get; init; }

    /// <summary>Corners on the map (X east, Y north, metres), closed from the last to the first.</summary>
    [JsonIgnore] public Vector2[] Points { get; init; } = [];

    // ---- A height

    /// <summary>The id of the height layer it goes into.</summary>
    public int Layer { get; init; }
    public AreaWay Way { get; init; }

    /// <summary>Level: the height. Without <see cref="OwnHeight"/> it is the average of the edge, worked out when it is filled.</summary>
    public float Height { get; init; }
    public bool OwnHeight { get; init; }

    /// <summary>Raise: metres, below 0 down.</summary>
    public float By { get; init; } = 3;

    /// <summary>Metres outside the outline over which the ground passes into what is around.</summary>
    public float Border { get; init; } = 10;
    public HeightProtection Protection { get; init; } = new();
    public bool ObjectsFollow { get; init; } = true;

    // ---- A surface

    /// <summary>By name: another version of the terrain may have it in another place of its list.</summary>
    public string Surface { get; init; } = "";

    /// <summary>Metres by which the edge may leave the outline; 0 follows it exactly.</summary>
    public float Uneven { get; init; }

    /// <summary>Share of the ground that is covered, in patches.</summary>
    public float Cover { get; init; } = 1;
    public SurfaceWhere Where { get; init; } = new();

    /// <summary>In a full tile the rarest surface gives way when it covers no more square metres than this; 0 for never.</summary>
    public float GiveWay { get; init; } = 10_000;

    /// <summary>What gave way, and the tiles that had no room, when it was filled last.</summary>
    public IReadOnlyList<GoneSurface> Gone { get; init; } = [];
    public IReadOnlyList<FullTile> Full { get; init; } = [];

    /// <summary>Tiles that held more surfaces than the game draws before this area was filled. Taken back, they do so again.</summary>
    public IReadOnlyList<FullTile> WasFull { get; init; } = [];

    // ---- What filling did

    /// <summary>It was changed since it was filled.</summary>
    public bool Stale { get; init; }
    [JsonIgnore] public AreaGround? Ground { get; init; }
    [JsonIgnore] public AreaPaint? Paint { get; init; }
    [JsonIgnore] public bool IsFilled => Ground is not null || Paint is not null;

    [JsonIgnore] public double Size => new Zone { Id = 0, Points = Points }.Area;

    /// <summary>Brings values from a file written by hand or by another version into their ranges.</summary>
    public FilledArea Clamped() => this with
    {
        Way = Enum.IsDefined(Way) ? Way : AreaWay.Level, Height = Math.Clamp(Height, -1000, 9000), By = Math.Clamp(By, -2000, 2000), Border = Math.Clamp(Border, 0, 500),
        Uneven = Math.Clamp(Uneven, 0, 100), Cover = Math.Clamp(Cover, 0.01f, 1), GiveWay = Math.Clamp(GiveWay, 0, 100_000), Where = (Where ?? new()).Clamped(),
        Protection = (Protection ?? new()) with { BuildingMargin = Math.Clamp(Protection?.BuildingMargin ?? 2, 0, 100), RoadMargin = Math.Clamp(Protection?.RoadMargin ?? 2, 0, 100) },
    };

    /// <summary>The same outline and settings, whatever it is called and whatever filling did.</summary>
    public bool FillsAs(FilledArea o) => Points.AsSpan().SequenceEqual(o.Points) && Where.Same(o.Where) &&
        this with { Name = o.Name, Points = o.Points, Where = o.Where, Gone = o.Gone, Full = o.Full, WasFull = o.WasFull, Stale = o.Stale, Ground = o.Ground, Paint = o.Paint, Height = OwnHeight ? Height : o.Height } == o;
}

/// <summary>A surface that had to give way in full tiles.</summary>
public sealed record GoneSurface(string Surface, float SquareMetres);

/// <summary>A tile that had no room for a seventh surface.</summary>
public sealed record FullTile(int Column, int Row);

/// <summary>
/// What an area did to its height layer: the layer's tiles before and after. Samples that are the same in both were left alone.
/// </summary>
public sealed record AreaGround(IReadOnlyDictionary<int, HeightTile> Before, IReadOnlyDictionary<int, HeightTile> After);

/// <summary>What an area did to the mask, by block of it; <see cref="SavedMask.Nothing"/> where it left the pixel alone.</summary>
/// <param name="Size">Pixels per side of the mask.</param>
/// <param name="Surfaces">The names the pixels index.</param>
public sealed record AreaPaint(int Size, IReadOnlyList<string> Surfaces, IReadOnlyDictionary<int, (byte[] Before, byte[] After)> Blocks)
{
    /// <summary>The same for a mask as it is now, whose surfaces may have other numbers; null when it has another size.</summary>
    public AreaPaint? For(SurfaceMask mask)
    {
        if (Size != mask.Size) return null;
        if (Surfaces.Count <= mask.Surfaces.Count && !Surfaces.Where((n, i) => !Same(n, mask.Surfaces[i].Name)).Any()) return this;
        var to = Surfaces.Select(n => mask.Surfaces.FindIndex(s => Same(s.Name, n)) is >= 0 and var i ? (byte)i : SavedMask.Nothing).ToArray();
        var blocks = new Dictionary<int, (byte[], byte[])>();
        foreach (var (b, (before, after)) in Blocks)
        {
            var (was, now) = (new byte[before.Length], new byte[after.Length]);
            for (int i = 0; i < was.Length; i++)
            {
                (was[i], now[i]) = (To(before[i]), To(after[i]));
                if (was[i] == SavedMask.Nothing || now[i] == SavedMask.Nothing) was[i] = now[i] = SavedMask.Nothing;
            }
            blocks[b] = (was, now);
        }
        return new(Size, [.. mask.Surfaces.Select(s => s.Name)], blocks);

        byte To(byte s) => s < to.Length ? to[s] : SavedMask.Nothing;
        static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What lay where the area is covered now, the commonest first: the surface's name and its pixels.</summary>
    public IReadOnlyList<(string Surface, int Pixels)> Was(string surface)
    {
        var counts = new int[256];
        foreach (var (before, after) in Blocks.Values)
            for (int i = 0; i < before.Length; i++)
                if (after[i] < Surfaces.Count && string.Equals(Surfaces[after[i]], surface, StringComparison.OrdinalIgnoreCase)) counts[before[i]]++;
        return [.. Enumerable.Range(0, Surfaces.Count).Where(s => counts[s] > 0).OrderByDescending(s => counts[s]).Select(s => (Surfaces[s], counts[s]))];
    }
}

/// <summary>How far the points of a grid lie inside an outline.</summary>
public static class AreaRaster
{
    /// <summary>
    /// Metres from the edge for each point, row by row: above 0 inside, below 0 outside, never more than <paramref name="reach"/>
    /// either way. Points are at x0 + i · dx, z0 + j · dz. Where the outline crosses itself, parts enclosed twice are outside.
    /// </summary>
    public static float[] Inside(Vector2[] points, float x0, float z0, float dx, float dz, int width, int height, float reach)
    {
        var made = new float[width * height];
        Array.Fill(made, -reach);
        if (points.Length < 3) return made;
        Parallel.For(0, height, () => new List<float>(), (j, _, cuts) =>
        {
            float z = z0 + j * dz;
            cuts.Clear();
            for (int i = 0, k = points.Length - 1; i < points.Length; k = i++)
            {
                var (a, b) = (points[i], points[k]);
                if (a.Y > z != b.Y > z) cuts.Add((b.X - a.X) * (z - a.Y) / (b.Y - a.Y) + a.X);
            }
            cuts.Sort();
            for (int c = 0; c + 1 < cuts.Count; c += 2)
            {
                int from = Math.Max(0, (int)MathF.Ceiling((cuts[c] - x0) / dx)), to = Math.Min(width - 1, (int)MathF.Floor((cuts[c + 1] - x0) / dx));
                for (int i = from; i <= to; i++) made[i + j * width] = reach;
            }
            return cuts;
        }, _ => { });
        for (int i = 0, k = points.Length - 1; i < points.Length; k = i++)
        {
            var (a, b) = (points[i], points[k]);
            int i0 = Math.Max(0, (int)MathF.Floor((MathF.Min(a.X, b.X) - reach - x0) / dx)), i1 = Math.Min(width - 1, (int)MathF.Ceiling((MathF.Max(a.X, b.X) + reach - x0) / dx));
            float ja = (MathF.Min(a.Y, b.Y) - reach - z0) / dz, jb = (MathF.Max(a.Y, b.Y) + reach - z0) / dz;
            int j0 = Math.Max(0, (int)MathF.Floor(MathF.Min(ja, jb))), j1 = Math.Min(height - 1, (int)MathF.Ceiling(MathF.Max(ja, jb)));
            Parallel.For(j0, j1 + 1, j =>
            {
                for (int n = i0; n <= i1; n++)
                {
                    float d = MathF.Sqrt(RoadNetwork.DistanceSquared(new(x0 + n * dx, z0 + j * dz), a, b));
                    ref float v = ref made[n + j * width];
                    if (d < MathF.Abs(v)) v = v < 0 ? -d : d;
                }
            });
        }
        return made;
    }
}
