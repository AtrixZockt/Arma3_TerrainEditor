using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Terrain;

/// <summary>A rectangle of height samples, both ends included. Empty when an end lies before its start.</summary>
public readonly record struct GridArea(int X0, int Z0, int X1, int Z1)
{
    public static readonly GridArea Empty = new(int.MaxValue, int.MaxValue, int.MinValue, int.MinValue);

    public bool IsEmpty => X1 < X0 || Z1 < Z0;

    public GridArea With(GridArea o) => o.IsEmpty ? this : IsEmpty ? o
        : new(Math.Min(X0, o.X0), Math.Min(Z0, o.Z0), Math.Max(X1, o.X1), Math.Max(Z1, o.Z1));

    public static GridArea Whole(HeightField h) => new(0, 0, h.SamplesX - 1, h.SamplesZ - 1);

    /// <summary>The samples of a terrain within <paramref name="reach"/> metres of a rectangle on the map.</summary>
    public static GridArea Around(HeightField h, float minX, float minZ, float maxX, float maxZ, float reach) => new(
        Math.Max(0, (int)MathF.Ceiling((minX - reach) / h.CellSize)), Math.Max(0, (int)MathF.Ceiling((minZ - reach) / h.CellSize)),
        Math.Min(h.SamplesX - 1, (int)MathF.Floor((maxX + reach) / h.CellSize)), Math.Min(h.SamplesZ - 1, (int)MathF.Floor((maxZ + reach) / h.CellSize)));
}

/// <summary>
/// 64 × 64 samples of a height layer. Each says what the layer makes of the height below it: Keep · height + Add.
/// Raising only adds, so it rides on whatever ground lies below; flattening lets go of the ground (Keep falls to 0)
/// and puts its own height there, so a platform stays level when the heights below are imported again.
/// </summary>
public sealed class HeightTile
{
    public const int Size = 64;

    public HeightTile()
    {
        Keep = new float[Size * Size];
        Add = new float[Size * Size];
        Array.Fill(Keep, 1f);
    }

    public HeightTile(float[] keep, float[] add) => (Keep, Add) = (keep, add);

    public float[] Keep { get; }
    public float[] Add { get; }

    public HeightTile Copy() => new((float[])Keep.Clone(), (float[])Add.Clone());

    /// <summary>True when it leaves every height as it is.</summary>
    public bool DoesNothing => !Keep.AsSpan().ContainsAnyExcept(1f) && !Add.AsSpan().ContainsAnyExcept(0f);
}

/// <summary>
/// Changes to the heights that stay apart from the imported ones. A layer in <see cref="TerrainWorld.HeightLayers"/>
/// is never changed, only replaced by a changed copy (<see cref="Editing.ChangeHeights"/>), so undo can go back to it.
/// </summary>
public sealed record HeightLayer
{
    public required int Id { get; init; }
    public string Name { get; init; } = Tr("Heights");
    public bool Visible { get; init; } = true;
    public bool Locked { get; init; }

    /// <summary>The ground fitted to the roads. No brush works on this layer: it follows the roads.</summary>
    public bool OfRoads { get; init; }

    /// <summary>The beds of the rivers. No brush works on this layer either: it follows the rivers.</summary>
    public bool OfRivers { get; init; }

    /// <summary>It is made from something else, and lies above the layers that are worked on.</summary>
    public bool Follows => OfRoads || OfRivers;

    /// <summary>How much of the layer counts, 0 to 1.</summary>
    public float Strength { get; init; } = 1;

    /// <summary>The parts that were worked on, by tile number (column + row · columns).</summary>
    public IReadOnlyDictionary<int, HeightTile> Tiles { get; init; } = new Dictionary<int, HeightTile>();

    public bool Counts => Visible && Strength > 0 && Tiles.Count > 0;

    /// <summary>
    /// This layer and the one below it as one, which makes the same ground: each is Keep · height + Add, also with less
    /// than full strength. A hidden layer counts as doing nothing.
    /// </summary>
    public HeightLayer MergedInto(HeightLayer below)
    {
        var tiles = new Dictionary<int, HeightTile>();
        foreach (int t in Tiles.Keys.Union(below.Tiles.Keys))
        {
            var (low, high) = (Part(below, t), Part(this, t));
            var made = new HeightTile();
            for (int s = 0; s < made.Keep.Length; s++)
            {
                made.Keep[s] = high.Keep[s] * low.Keep[s];
                made.Add[s] = high.Keep[s] * low.Add[s] + high.Add[s];
            }
            if (!made.DoesNothing) tiles[t] = made;
        }
        return below with { Tiles = tiles, Strength = 1 };

        static HeightTile Part(HeightLayer l, int t)
        {
            if (!l.Counts || !l.Tiles.TryGetValue(t, out var tile)) return new HeightTile();
            if (l.Strength >= 1) return tile;
            var part = new HeightTile();
            for (int s = 0; s < part.Keep.Length; s++)
            {
                part.Keep[s] = 1 + (tile.Keep[s] - 1) * l.Strength;
                part.Add[s] = tile.Add[s] * l.Strength;
            }
            return part;
        }
    }

    /// <summary>How many samples the layer changes.</summary>
    public int CountSamples()
    {
        int n = 0;
        foreach (var t in Tiles.Values)
            for (int s = 0; s < t.Keep.Length; s++)
                if (t.Keep[s] != 1 || t.Add[s] != 0) n++;
        return n;
    }

    /// <summary>All samples the layer may change.</summary>
    public GridArea Area(HeightField h)
    {
        var area = GridArea.Empty;
        int columns = HeightLayers.Columns(h);
        foreach (int t in Tiles.Keys)
        {
            int x = t % columns * HeightTile.Size, z = t / columns * HeightTile.Size;
            area = area.With(new(x, z, Math.Min(h.SamplesX, x + HeightTile.Size) - 1, Math.Min(h.SamplesZ, z + HeightTile.Size) - 1));
        }
        return area;
    }
}

/// <summary>Works out the terrain's heights from the imported ones and the layers over them.</summary>
public static class HeightLayers
{
    public static int Columns(HeightField h) => (h.SamplesX + HeightTile.Size - 1) / HeightTile.Size;

    /// <summary>Writes the heights of an area anew into <see cref="TerrainWorld.Heights"/>.</summary>
    public static void Compose(TerrainWorld world, GridArea area)
    {
        if (area.IsEmpty || world.BaseHeights is null) return;
        int width = area.X1 - area.X0 + 1;
        var values = new float[width * (area.Z1 - area.Z0 + 1)];
        Read(world, world.HeightLayers.Count - 1, area, values);
        var to = world.Heights.HeightsMutable;
        for (int j = area.Z0; j <= area.Z1; j++)
            values.AsSpan((j - area.Z0) * width, width).CopyTo(to.Slice(area.X0 + j * world.Heights.SamplesX, width));
    }

    /// <summary>The index of the layer with the ground of the roads, or -1. It is always the topmost.</summary>
    public static int OfRoads(TerrainWorld world) => world.HeightLayers.FindIndex(l => l.OfRoads);

    /// <summary>The index of the layer with the beds of the rivers, or -1. Only the one of the roads lies above it.</summary>
    public static int OfRivers(TerrainWorld world) => world.HeightLayers.FindIndex(l => l.OfRivers);

    /// <summary>Where a new layer goes: on top, but below those that follow roads and rivers.</summary>
    public static int Top(IReadOnlyList<HeightLayer> layers)
    {
        int k = layers.Count;
        while (k > 0 && layers[k - 1].Follows) k--;
        return k;
    }

    /// <summary>The ground without what the roads made of it.</summary>
    public static HeightField WithoutRoads(TerrainWorld world) => Below(world, OfRoads(world));

    /// <summary>The ground without what the roads and the rivers made of it.</summary>
    public static HeightField WithoutRivers(TerrainWorld world) => Below(world, OfRivers(world) is >= 0 and var k ? k : OfRoads(world));

    /// <summary>The ground without the layer with this index and those above it.</summary>
    private static HeightField Below(TerrainWorld world, int k)
    {
        if (k < 0 || !world.HeightLayers.Skip(k).Any(l => l.Counts)) return world.Heights;
        var made = world.Heights.Heights.ToArray();
        var h = world.Heights;
        var area = world.HeightLayers.Skip(k).Aggregate(GridArea.Empty, (a, l) => a.With(l.Area(h)));
        int width = area.X1 - area.X0 + 1;
        var values = new float[width * (area.Z1 - area.Z0 + 1)];
        Read(world, k - 1, area, values);
        for (int j = area.Z0; j <= area.Z1; j++) values.AsSpan((j - area.Z0) * width, width).CopyTo(made.AsSpan(area.X0 + j * h.SamplesX, width));
        return new HeightField(h.SamplesX, h.SamplesZ, h.CellSize, made);
    }

    /// <summary>What the ground at a place is with the layers up to <paramref name="last"/>; -1 for the imported heights.</summary>
    public static float HeightAt(TerrainWorld world, int last, float x, float z)
    {
        var h = world.Heights;
        double fx = x / h.CellSize, fz = z / h.CellSize;
        int i = Math.Clamp((int)Math.Floor(fx), 0, h.SamplesX - 2), j = Math.Clamp((int)Math.Floor(fz), 0, h.SamplesZ - 2);
        Span<float> v = stackalloc float[4];
        Read(world, last, new(i, j, i + 1, j + 1), v);
        return HeightField.InCell(Math.Clamp(fx - i, 0, 1), Math.Clamp(fz - j, 0, 1), v[0], v[1], v[2], v[3]);
    }

    /// <summary>The heights of an area with the layers up to <paramref name="last"/>; -1 for the imported ones.</summary>
    public static void Read(TerrainWorld world, int last, GridArea area, Span<float> into) =>
        Read(world.Heights, world.BaseHeights is { } b ? b : world.Heights.Heights, world.HeightLayers, last, area, into);

    internal static void Read(HeightField h, ReadOnlySpan<float> from, IReadOnlyList<HeightLayer> layers, int last, GridArea area, Span<float> into)
    {
        int width = area.X1 - area.X0 + 1, columns = Columns(h);
        for (int j = area.Z0; j <= area.Z1; j++)
            from.Slice(area.X0 + j * h.SamplesX, width).CopyTo(into[((j - area.Z0) * width)..]);

        for (int k = 0; k <= last; k++)
        {
            var layer = layers[k];
            if (!layer.Counts) continue;
            float part = Math.Clamp(layer.Strength, 0, 1);
            for (int tz = area.Z0 / HeightTile.Size; tz <= area.Z1 / HeightTile.Size; tz++)
                for (int tx = area.X0 / HeightTile.Size; tx <= area.X1 / HeightTile.Size; tx++)
                {
                    if (!layer.Tiles.TryGetValue(tx + tz * columns, out var tile)) continue;
                    int left = tx * HeightTile.Size, low = tz * HeightTile.Size;
                    int x0 = Math.Max(area.X0, left), x1 = Math.Min(area.X1, left + HeightTile.Size - 1);
                    for (int j = Math.Max(area.Z0, low); j <= Math.Min(area.Z1, low + HeightTile.Size - 1); j++)
                        for (int i = x0; i <= x1; i++)
                        {
                            ref float v = ref into[i - area.X0 + (j - area.Z0) * width];
                            int s = i - left + (j - low) * HeightTile.Size;
                            float made = tile.Keep[s] * v + tile.Add[s];
                            v = part >= 1 ? made : v + (made - v) * part;
                        }
                }
        }
    }
}
