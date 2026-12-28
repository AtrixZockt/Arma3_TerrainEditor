using System.Numerics;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Editing;

/// <summary>An airfield added, changed or deleted: another list of airfields.</summary>
public sealed class ChangeAirfields(string name, IReadOnlyList<Airfield> before, IReadOnlyList<Airfield> after) : IEdit
{
    /// <summary>One airfield replaced by a changed copy, at its place in the list; one the list does not have yet is added.</summary>
    public static ChangeAirfields Set(string name, TerrainWorld world, Airfield field)
    {
        var after = world.Airfields.ToList();
        int k = after.FindIndex(f => f.Id == field.Id);
        if (k >= 0) after[k] = field;
        else after.Add(field);
        return new(name, world.Airfields, after);
    }

    public static ChangeAirfields Remove(string name, TerrainWorld world, int id) => new(name, world.Airfields, world.Airfields.Where(f => f.Id != id).ToList());

    /// <summary>The first of the list is the terrain's main airfield.</summary>
    public static ChangeAirfields MakeMain(string name, TerrainWorld world, int id) => new(name, world.Airfields, [.. world.Airfields.OrderBy(f => f.Id == id ? 0 : 1)]);

    public string Name => name;
    public ObjectChange Apply(TerrainWorld world) => Set(world, after);
    public ObjectChange Revert(TerrainWorld world) => Set(world, before);

    private static ObjectChange Set(TerrainWorld world, IReadOnlyList<Airfield> fields)
    {
        world.Airfields = fields;
        return new ObjectChange([], Airfields: true);
    }
}

/// <summary>What levelling an airfield does: square metres, and the most that is cut away and filled up.</summary>
public readonly record struct EarthMoved(double Area, float Cut, float Fill);

/// <summary>
/// Levels the ground of an airfield. It goes into a height layer of its own, so doing it again after the runway was moved starts from
/// the ground as it was.
/// </summary>
public static class AirfieldGround
{
    /// <summary>How much wider than the runway the level ground is on each side, how much longer at each end, and how far it reaches beside a taxiway.</summary>
    public const float Shoulder = 5, Beyond = 30, BesideTaxiway = 12;

    /// <summary>The heights the runway gets: that of its first end, and how it goes up from there for each metre.</summary>
    public static (float Start, float Slope) Fit(Airfield f, Func<float, float, float> height, bool even)
    {
        double sx = 0, sy = 0, sxx = 0, sxy = 0;
        int n = 0, steps = Math.Max(4, (int)(f.Length / 5));
        for (int i = 0; i <= steps; i++)
            for (int k = -2; k <= 2; k++)
            {
                float x = f.Length * i / steps;
                var p = f.At(x, k * f.Width / 4);
                double y = height(p.X, p.Y);
                sx += x; sy += y; sxx += x * (double)x; sxy += x * y; n++;
            }
        double slope = even && f.Length > 1 ? (n * sxy - sx * sy) / (n * sxx - sx * sx) : 0;
        return ((float)((sy - slope * sx) / n), (float)slope);
    }

    /// <summary>The step that levels an airfield, and the airfield as it is then. The step does not change the airfield itself.</summary>
    /// <param name="layerName">What a new height layer is called.</param>
    public static (ChangeHeights Edit, Airfield Field, EarthMoved Moved) Level(TerrainWorld world, Airfield f, string layerName, bool objectsFollow = true)
    {
        var h = world.Heights;
        var layers = world.HeightLayers.ToList();
        int at = f.GroundLayer > 0 ? layers.FindIndex(l => l.Id == f.GroundLayer) : -1;
        var was = GridArea.Empty;
        if (at >= 0) was = layers[at].Area(h);
        else
        {
            var made = new HeightLayer { Id = layers.Select(l => l.Id).DefaultIfEmpty(0).Max() + 1, Name = layerName };
            at = layers.Count > 0 && layers[^1].OfRoads ? layers.Count - 1 : layers.Count; // the ground of the roads stays above it
            layers.Insert(at, made);
            f = f with { GroundLayer = made.Id };
        }

        var points = f.Corners.Concat(f.LevelTaxiways ? f.TaxiOff.Concat(f.TaxiIn) : []).ToArray();
        float reach = f.Border + Beyond + BesideTaxiway;
        var area = GridArea.Around(h, points.Min(p => p.X), points.Min(p => p.Y), points.Max(p => p.X), points.Max(p => p.Y), reach);
        var (tiles, moved) = (new Dictionary<int, HeightTile>(), default(EarthMoved));
        if (!area.IsEmpty)
        {
            int width = area.X1 - area.X0 + 1, columns = HeightLayers.Columns(h);
            var ground = new float[width * (area.Z1 - area.Z0 + 1)];
            var under = layers.Take(at).ToArray();
            HeightLayers.Read(h, world.BaseHeights is { } b ? b : h.Heights, under, under.Length - 1, area, ground);
            // The runway may reach over the edge of the terrain: there the nearest height counts.
            float Ground(float x, float z)
            {
                double fx = Math.Clamp(x / h.CellSize, area.X0, Math.Max(area.X0, area.X1 - 0.001)), fz = Math.Clamp(z / h.CellSize, area.Z0, Math.Max(area.Z0, area.Z1 - 0.001));
                int i = Math.Min((int)fx, Math.Max(area.X0, area.X1 - 1)), j = Math.Min((int)fz, Math.Max(area.Z0, area.Z1 - 1));
                float V(int a, int c) => ground[Math.Min(a, area.X1) - area.X0 + (Math.Min(c, area.Z1) - area.Z0) * width];
                return HeightField.InCell(fx - i, fz - j, V(i, j), V(i + 1, j), V(i, j + 1), V(i + 1, j + 1));
            }
            var (start, slope) = Fit(f, Ground, f.EvenSlope);
            double samples = 0;
            for (int j = area.Z0; j <= area.Z1; j++)
                for (int i = area.X0; i <= area.X1; i++)
                {
                    var p = new Vector2(i * h.CellSize, j * h.CellSize);
                    float w = Weight(f, p);
                    if (w <= 0) continue;
                    float from = ground[i - area.X0 + (j - area.Z0) * width], to = start + slope * f.Local(p).X;
                    int t = i / HeightTile.Size + j / HeightTile.Size * columns, s = i % HeightTile.Size + j % HeightTile.Size * HeightTile.Size;
                    if (!tiles.TryGetValue(t, out var tile)) tiles[t] = tile = new HeightTile();
                    (tile.Keep[s], tile.Add[s]) = (1 - w, to * w);
                    float by = (to - from) * w;
                    if (MathF.Abs(by) > 0.02f) samples++;
                    moved = new(0, MathF.Max(moved.Cut, -by), MathF.Max(moved.Fill, by));
                }
            moved = moved with { Area = samples * h.CellSize * h.CellSize };
        }
        layers[at] = layers[at] with { Tiles = tiles, Visible = true, Strength = 1 };
        return (ChangeHeights.To(world, "", layers, area.With(was), objectsFollow: objectsFollow), f, moved);
    }

    /// <summary>What the levelled ground of an airfield does to the ground below it; null when it has none.</summary>
    public static EarthMoved? Moved(TerrainWorld world, Airfield f)
    {
        int at = f.GroundLayer > 0 ? world.HeightLayers.FindIndex(l => l.Id == f.GroundLayer) : -1;
        if (at < 0 || !world.HeightLayers[at].Counts) return null;
        var h = world.Heights;
        var layer = world.HeightLayers[at];
        var area = layer.Area(h);
        int width = area.X1 - area.X0 + 1;
        var (under, over) = (new float[width * (area.Z1 - area.Z0 + 1)], new float[width * (area.Z1 - area.Z0 + 1)]);
        HeightLayers.Read(world, at - 1, area, under);
        HeightLayers.Read(world, at, area, over);
        var (samples, cut, fill) = (0, 0f, 0f);
        for (int k = 0; k < under.Length; k++)
        {
            float by = over[k] - under[k];
            if (MathF.Abs(by) > 0.02f) samples++;
            (cut, fill) = (MathF.Max(cut, -by), MathF.Max(fill, by));
        }
        return samples == 0 ? null : new((double)samples * h.CellSize * h.CellSize, cut, fill);
    }

    /// <summary>How much a place on the map is levelled: 1 on the runway, less over the border.</summary>
    private static float Weight(Airfield f, Vector2 p)
    {
        var q = f.Local(p);
        float ends = MathF.Max(0, MathF.Max(-Beyond - q.X, q.X - f.Length - Beyond)), sides = MathF.Max(0, MathF.Abs(q.Y) - f.Width / 2 - Shoulder);
        float d = MathF.Sqrt(ends * ends + sides * sides);
        if (f.LevelTaxiways && d > 0) d = MathF.Min(d, MathF.Max(0, MathF.Min(Airfield.FarFrom(f.TaxiOff, p), Airfield.FarFrom(f.TaxiIn, p)) - BesideTaxiway));
        if (d <= 0) return 1;
        float w = f.Border <= 0 ? 0 : Math.Clamp(1 - d / f.Border, 0, 1);
        return w * w * (3 - 2 * w);
    }
}
