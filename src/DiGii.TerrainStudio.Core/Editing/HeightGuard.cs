using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>Ground the height brushes leave as it is.</summary>
public sealed record HeightProtection
{
    public bool Buildings { get; init; } = true;
    public float BuildingMargin { get; init; } = 2;

    /// <summary>Walls, fences and poles hold the ground as buildings do; else they go up and down with it.</summary>
    public bool Walls { get; init; } = true;

    /// <summary>Bridges and other parts of roads hold the ground as well; a river goes through under them.</summary>
    public bool Bridges { get; init; } = true;
    public bool Roads { get; init; } = true;
    public float RoadMargin { get; init; } = 2;

    /// <summary>Land stays land and sea stays sea: no brush moves the water line.</summary>
    public bool Shore { get; init; }
}

/// <summary>
/// How much of a brush reaches each height sample: 0 where the ground carries a protected building or road, rising to
/// 1 over the next two cells so no step forms around it. Worked out tile by tile, where a stroke first comes by.
/// </summary>
public sealed class HeightGuard(TerrainWorld world, ObjectIndex index, HeightProtection protection)
{
    /// <summary>Smaller things (lamps, benches, signs) go up and down with the ground instead of holding it.</summary>
    private const float SmallestRadius = 1.5f;

    private readonly Dictionary<int, float[]?> tiles = new();
    private readonly int columns = HeightLayers.Columns(world.Heights);

    public float this[int i, int j]
    {
        get
        {
            int t = i / HeightTile.Size + j / HeightTile.Size * columns;
            if (!tiles.TryGetValue(t, out var tile)) tiles[t] = tile = Make(t);
            return tile is null ? 1 : tile[i % HeightTile.Size + j % HeightTile.Size * HeightTile.Size];
        }
    }

    public static bool Holds(ModelInfo m, float radius) => radius >= SmallestRadius &&
        m.Category is ObjectCategory.Building or ObjectCategory.Infrastructure or ObjectCategory.Military or ObjectCategory.Road;

    private float[]? Make(int t)
    {
        float cell = world.Heights.CellSize, side = HeightTile.Size * cell;
        int left = t % columns * HeightTile.Size, low = t / columns * HeightTile.Size;
        float x0 = left * cell, z0 = low * cell, midX = x0 + side / 2, midZ = z0 + side / 2, half = side * 0.7072f;
        float[]? tile = null;

        if (protection.Buildings)
            index.Near(midX, midZ, half + protection.BuildingMargin + 3 * cell, k =>
            {
                var o = world.Objects[k];
                var m = world.Models[o.ModelIndex];
                var f = Footprint.Of(m, o.Transform);
                if (!Holds(m, f.Radius) || !protection.Walls && m.Category == ObjectCategory.Infrastructure || !protection.Bridges && m.Category == ObjectCategory.Road) return true;
                // All samples whose cells reach under it: one cell further than the footprint itself.
                float held = protection.BuildingMargin + cell;
                Lower(o.Transform.M41, o.Transform.M43, f.Radius + held + 2 * cell, (x, z) =>
                    f.Covers(x, z, held) ? 0 : f.Covers(x, z, held + cell) ? 1 / 3f : f.Covers(x, z, held + 2 * cell) ? 2 / 3f : 1);
                return true;
            });

        if (protection.Roads && world.Roads is { } roads)
            foreach (var (a, b, halfWidth) in roads.Near(midX, midZ, half + protection.RoadMargin + 3 * cell))
            {
                float held = halfWidth + protection.RoadMargin + cell;
                var mid = (a + b) / 2;
                Lower(mid.X, mid.Y, (a - b).Length() / 2 + held + 2 * cell, (x, z) =>
                    Math.Clamp((MathF.Sqrt(RoadNetwork.DistanceSquared(new(x, z), a, b)) - held) / (2 * cell), 0, 1));
            }
        return tile;

        void Lower(float x, float z, float reach, Func<float, float, float> weight)
        {
            int i0 = Math.Max(0, (int)((x - reach - x0) / cell)), i1 = Math.Min(HeightTile.Size - 1, (int)MathF.Ceiling((x + reach - x0) / cell));
            int j0 = Math.Max(0, (int)((z - reach - z0) / cell)), j1 = Math.Min(HeightTile.Size - 1, (int)MathF.Ceiling((z + reach - z0) / cell));
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    float w = weight(x0 + i * cell, z0 + j * cell);
                    if (w >= 1) continue;
                    if (tile is null) { tile = new float[HeightTile.Size * HeightTile.Size]; Array.Fill(tile, 1f); }
                    ref float v = ref tile[i + j * HeightTile.Size];
                    v = MathF.Min(v, w);
                }
        }
    }
}
