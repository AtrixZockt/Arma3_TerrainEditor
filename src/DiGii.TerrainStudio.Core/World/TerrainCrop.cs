using System.Numerics;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.World;

/// <summary>What is made where the new terrain reaches beyond the old one.</summary>
public enum NewGround { Sea, LikeEdge }

/// <summary>A square cut out of a terrain, or laid around it, that becomes a terrain of its own.</summary>
/// <param name="West">Its western edge, metres from that of the old terrain; below 0 it reaches beyond it.</param>
/// <param name="South">Its southern edge.</param>
public sealed record CropSettings(string Name, string? AddonPath, Mapframe Frame, double West, double South)
{
    public NewGround Ground { get; init; }

    /// <summary>Metres the new sea is deep.</summary>
    public float Depth { get; init; } = 60;

    /// <summary>Metres over which the old edge goes over into the new ground.</summary>
    public float Blend { get; init; } = 200;

    public bool Objects { get; init; } = true;
    public bool Roads { get; init; } = true;
    public bool Places { get; init; } = true;

    public double Size => Frame.SizeMeters;
    public bool ReachesBeyond(TerrainWorld world) => West < 0 || South < 0 || West + Size > world.SizeMeters || South + Size > world.SizeMeters;
}

/// <summary>What lies in a square of the terrain.</summary>
/// <param name="CutRoads">Roads that go on beyond its edge.</param>
/// <param name="Land">Square metres above the sea.</param>
/// <param name="NearEdge">Places closer to its edge than <see cref="TerrainCrop.TooNear"/>.</param>
public sealed record CropCounts(int Objects, double RoadMetres, int CutRoads, int Places, double Land, float Highest, IReadOnlyList<string> NearEdge);

/// <summary>Makes a smaller or larger terrain out of one. The old one is only read.</summary>
public static class TerrainCrop
{
    public const float TooNear = 200;

    /// <summary>The largest satellite picture a graphics card draws the mask of.</summary>
    private const int MostPixels = 16_384;

    // ---- Its size ----

    /// <summary>
    /// The layout of a terrain of about this size, with heights about as far apart as they are now, or twice
    /// (<paramref name="finer"/> 1) or half as fine (-1), and the pixels of the satellite picture as large as they are.
    /// </summary>
    public static Mapframe FrameFor(TerrainWorld world, double size, int finer = 0)
    {
        double now = world.Heights.CellSize;
        int grid = GridFor(world, size, finer);
        // The cell of the old terrain needs no rounding: with it the heights are taken over point by point.
        double cell = Math.Abs(size / grid - now) < 0.06 ? now : Mapframe.CellFor(size, grid);
        if (Layout(world, grid, cell) is { } exact) return exact;
        // Not every size can be cut into whole pixels and tiles: the nearest one that can.
        for (int k = 1; k <= 64; k++)
            foreach (double other in (double[])[cell - k * 0.125, cell + k * 0.125])
                if (other > 0 && Layout(world, grid, other) is { } near) return near;
        return Mapframe.Suggest(grid * cell) with { Easting = world.Mapframe.Easting, Northing = world.Mapframe.Northing };
    }

    private static Mapframe? Layout(TerrainWorld world, int grid, double cell)
    {
        double size = grid * cell, resolution = world.Mapframe.SatelliteResolution > 0 ? world.Mapframe.SatelliteResolution : 1;
        while (size / resolution > MostPixels + 0.5) resolution *= 2;
        double ground = world.Mapframe.TextureLayerSize is > 0 and var t ? t : 40;
        var frame = new Mapframe { GridSize = grid, CellSize = cell, Easting = world.Mapframe.Easting, Northing = world.Mapframe.Northing };
        for (; resolution > 0.2 && size / resolution <= MostPixels + 0.5; resolution /= 2)
        {
            int tile = size / resolution > 15_000 ? 1024 : 512;
            var fits = Enumerable.Range(5, 9).Select(p => frame with { LandRange = 1 << p, SatelliteResolution = resolution, TileSize = tile })
                .Where(f => f.LandRange <= grid && !f.Check().Any(p => p.IsError)).OrderBy(f => Math.Abs(Math.Log(f.TextureLayerSize / ground))).FirstOrDefault();
            if (fits is not null && fits.TextureLayerSize < 85) return fits;
        }
        return null;
    }

    /// <summary>The height grid for a size, see <see cref="FrameFor"/>.</summary>
    public static int GridFor(TerrainWorld world, double size, int finer) =>
        1 << Math.Clamp((int)Math.Round(Math.Log2(Math.Max(1, size / world.Heights.CellSize))) + finer, 8, 13);

    /// <summary>
    /// Steps an edge is moved in: whole height cells that are whole pixels of the satellite picture too, so neither is blurred.
    /// </summary>
    public static double Step(TerrainWorld world)
    {
        double cell = world.Heights.CellSize, pixel = world.Mapframe.SatelliteResolution > 0 ? world.Mapframe.SatelliteResolution : 1;
        for (int k = 1; k <= 16; k++)
            if (cell * k / pixel is var p && Math.Abs(p - Math.Round(p)) < 1e-6) return cell * k;
        return cell;
    }

    public static double Snap(TerrainWorld world, double at) => Step(world) is var s ? Math.Round(at / s) * s : at;

    /// <summary>Every height point inside is taken over as it is.</summary>
    public static bool KeepsPoints(TerrainWorld world, CropSettings s)
    {
        double cell = world.Heights.CellSize;
        return Math.Abs(s.Frame.CellSize - cell) < 1e-6 && Whole(s.West / cell) && Whole(s.South / cell);
        static bool Whole(double v) => Math.Abs(v - Math.Round(v)) < 1e-6;
    }

    /// <summary>The smallest square with all land in it and some sea around, or null when there is no sea to leave out.</summary>
    public static (double West, double South, double Size)? AroundLand(TerrainWorld world, double margin = 250)
    {
        var h = world.Heights;
        int x0 = int.MaxValue, x1 = -1, z0 = int.MaxValue, z1 = -1;
        for (int j = 0; j < h.SamplesZ; j++)
        {
            var row = h.Heights.Slice(j * h.SamplesX, h.SamplesX);
            int a = 0, b = row.Length - 1;
            while (a <= b && row[a] <= 0) a++;
            if (a > b) continue;
            while (row[b] <= 0) b--;
            (x0, x1, z0, z1) = (Math.Min(x0, a), Math.Max(x1, b), Math.Min(z0, j), j);
        }
        if (x1 < 0) return null;
        double size = Math.Max(x1 - x0, z1 - z0) * h.CellSize + 2 * margin;
        return size >= world.SizeMeters ? null : ((x0 + x1) * h.CellSize / 2 - size / 2, (z0 + z1) * h.CellSize / 2 - size / 2, size);
    }

    // ---- What is in it ----

    /// <summary>Quick enough to follow the mouse.</summary>
    public static CropCounts Count(TerrainWorld world, double west, double south, double size)
    {
        var box = new Box(west, south, size);
        int objects = 0, cut = 0, places = 0;
        foreach (var o in world.Objects) if (!o.Deleted && box.Has(o.Transform.M41, o.Transform.M43)) objects++;
        double metres = 0;
        foreach (var r in world.RoadList)
        {
            var line = r.Line;
            if (line.Length < 2) continue;
            var parts = box.Inside(line);
            if (parts.Count == 0) continue;
            metres += parts.Sum(Length);
            if (parts.Count > 1 || !line.All(p => box.Has(p.X, p.Y))) cut++;
        }
        var near = new List<string>();
        foreach (var p in world.Places)
        {
            if (!box.Has(p.X, p.Z)) continue;
            places++;
            // Beside the old terrain's own edge there is nothing the new one would cut off.
            if (p.X - west < TooNear && west > 0 || west + size - p.X < TooNear && west + size < world.SizeMeters
                || p.Z - south < TooNear && south > 0 || south + size - p.Z < TooNear && south + size < world.SizeMeters) near.Add(p.Name);
        }
        var h = world.Heights;
        // The area from some of the points; the summit has to be found exactly.
        int step = Math.Max(1, (int)(size / h.CellSize / 400)), land = 0;
        float highest = float.MinValue;
        int From(double v) => Math.Max(0, (int)Math.Ceiling(v / h.CellSize));
        int To(double v) => Math.Min(h.SamplesX - 1, (int)Math.Ceiling(v / h.CellSize) - 1);
        var (i0, i1, j0, j1) = (From(west), To(west + size), From(south), To(south + size));
        for (int j = j0; j <= j1 && i0 <= i1; j++)
        {
            var row = h.Heights.Slice(j * h.SamplesX + i0, i1 - i0 + 1);
            foreach (float y in row) if (y > highest) highest = y;
            if ((j - j0) % step == 0) for (int i = 0; i < row.Length; i += step) if (row[i] > 0) land++;
        }
        return new(objects, metres, cut, places, land * Math.Pow(step * h.CellSize, 2), highest == float.MinValue ? 0 : highest, near);
    }

    private static double Length(Vector2[] line) => line.Zip(line.Skip(1), Vector2.Distance).Sum();

    /// <summary>The square on the old map.</summary>
    internal readonly record struct Box(double West, double South, double Size)
    {
        public double East => West + Size;
        public double North => South + Size;
        public bool Has(double x, double z) => x >= West && x < East && z >= South && z < North;
        public Vector2 Moved(Vector2 p) => new((float)(p.X - West), (float)(p.Y - South));

        /// <summary>The parts of a line inside, the cut ends exactly on the edge.</summary>
        public List<Vector2[]> Inside(IReadOnlyList<Vector2> line)
        {
            var (made, now) = (new List<Vector2[]>(), new List<Vector2>());
            for (int i = 1; i < line.Count; i++)
            {
                if (Cut(line[i - 1], line[i]) is not var (a, b, ends)) { End(); continue; }
                if (now.Count == 0 || Vector2.Distance(now[^1], a) > 0.01f) { End(); now.Add(a); }
                if (Vector2.Distance(now[^1], b) > 0) now.Add(b);
                if (ends) End();
            }
            End();
            return made;

            void End()
            {
                if (now.Count > 1) made.Add([.. now]);
                now.Clear();
            }
        }

        private (Vector2 A, Vector2 B, bool Ends)? Cut(Vector2 a, Vector2 b)
        {
            double t0 = 0, t1 = 1, dx = b.X - (double)a.X, dy = b.Y - (double)a.Y;
            if (!Clip(-dx, a.X - West) || !Clip(dx, East - a.X) || !Clip(-dy, a.Y - South) || !Clip(dy, North - a.Y) || t1 <= t0) return null;
            Vector2 At(double t) => new((float)(a.X + dx * t), (float)(a.Y + dy * t));
            return (t0 == 0 ? a : At(t0), t1 == 1 ? b : At(t1), t1 < 1);

            bool Clip(double p, double q)
            {
                if (p == 0) return q >= 0;
                double r = q / p;
                if (p < 0) { if (r > t1) return false; t0 = Math.Max(t0, r); }
                else { if (r < t0) return false; t1 = Math.Min(t1, r); }
                return true;
            }
        }

        /// <summary>An outline with what is outside cut off.</summary>
        public Vector2[] Clipped(Vector2[] outline)
        {
            var now = outline.ToList();
            var box = this;
            now = Half(now, p => p.X - box.West);
            now = Half(now, p => box.East - p.X);
            now = Half(now, p => p.Y - box.South);
            return [.. Half(now, p => box.North - p.Y)];

            static List<Vector2> Half(List<Vector2> of, Func<Vector2, double> inside)
            {
                var made = new List<Vector2>();
                for (int i = 0; i < of.Count; i++)
                {
                    var (a, b) = (of[i], of[(i + 1) % of.Count]);
                    double da = inside(a), db = inside(b);
                    if (da >= 0) made.Add(a);
                    if (da >= 0 != db >= 0) made.Add(Vector2.Lerp(a, b, (float)(da / (da - db))));
                }
                return made;
            }
        }
    }

    // ---- Making it ----

    /// <summary>
    /// The new terrain without its satellite picture. What the old one has in files of its own (tiles, roads.shp, config.cpp) it
    /// starts without: they are written for it anew.
    /// </summary>
    /// <param name="world">A snapshot of the old terrain.</param>
    /// <param name="mask">Its mask, or null when it has none.</param>
    /// <param name="notes">What did not come along as it was.</param>
    public static TerrainWorld Make(TerrainWorld world, SurfaceMask? mask, CropSettings s, List<string> notes, IProgress<string>? progress = null)
    {
        var box = new Box(s.West, s.South, s.Size);
        progress?.Report(Tr("Taking over the heights"));
        // A river that is cut becomes ordinary ground before the heights are taken over; the others stay what they are.
        bool Whole(Rivers.River r) => s.Objects && r.Points.All(p => box.Has(p.X, p.Y));
        Rivers.River[] rivers = [.. world.Rivers.Where(Whole)];
        if (rivers.Length < world.Rivers.Count)
        {
            int cut = world.Rivers.Count(r => !Whole(r) && r.Dug && r.Points.Any(p => box.Has(p.X, p.Y)));
            var release = new RiverWork(world, new ObjectIndex(world), _ => null, e => e.Apply(world), (_, _) => { });
            foreach (var r in world.Rivers.Where(r => !Whole(r)).ToArray()) release.Release(r);
            if (cut > 0) notes.Add(Tr($"{(cut == 1 ? Tr("A river is") : Tr($"{cut} rivers are"))} ordinary ground in the part: as dug, but no longer to be changed as a river."));
        }
        var layers = world.HeightLayers.Where(l => s.Roads || !l.OfRoads).ToList();
        var made = Heights(world, layers, s);
        made.Mapframe = s.Frame;
        (made.AddonPath, made.SourceFormat, made.HeightSource, made.Game, made.PictureColours, made.Folders) = (s.AddonPath, Tr("part of ") + world.Name, world.Name, world.Game is { } g ? g with { Title = null } : null, world.PictureColours, world.Folders);
        made.Plants = world.Plants;
        made.Materials = world.Materials;
        made.Layers.Clear();
        made.Layers.AddRange(world.Layers.Select(l => l.Copy()));
        made.Libraries.AddRange(world.Libraries);
        foreach (var (file, print) in world.LibraryFiles) made.LibraryFiles[file] = print;
        // The selections go by the objects' ids, which stay; the views move with the ground.
        made.SavedViews = [.. world.SavedViews.Where(v => box.Has(v.X, v.Z)).Select(v => v with { X = (float)(v.X - s.West), Z = (float)(v.Z - s.South) })];
        if (s.Places) made.Places = [.. world.Places.Where(p => box.Has(p.X, p.Z)).Select(p => p with { X = (float)(p.X - s.West), Z = (float)(p.Z - s.South) })];
        made.Airfields = [.. world.Airfields.Where(f => box.Has(f.Start.X, f.Start.Y) && box.Has(f.End.X, f.End.Y)).Select(f => f.MovedBy(new((float)-s.West, (float)-s.South)))];
        made.Rivers.AddRange(rivers.Select(r => r with { Points = [.. r.Points.Select(box.Moved)], Cleared = [], Paint = null }));
        var whole = s.Roads ? Roads(world, made, box) : [];
        if (s.Objects)
        {
            progress?.Report(Tr("Taking over the objects"));
            Objects(world, made, box, whole, notes);
        }
        if (mask is not null)
        {
            progress?.Report(Tr("Taking over the surfaces of the ground"));
            made.Mask = Mask(world, mask, made, s);
        }
        return made;
    }

    private static TerrainWorld Heights(TerrainWorld world, List<HeightLayer> layers, CropSettings s)
    {
        var old = world.Heights;
        int n = s.Frame.GridSize, last = old.SamplesX - 1;
        double cell = s.Frame.CellSize, was = old.CellSize;
        bool points = KeepsPoints(world, s);
        // Where the points of the new grid lie on the old one.
        double At(double edge, int i)
        {
            double f = points ? Math.Round(edge / was) + i : (edge + i * cell) / was;
            return f > last && f < last + 1 ? last : f; // the old terrain ends a cell behind its last point
        }
        bool In(double f) => f >= 0 && f <= last;

        // The ground below the first layer, then with one more of them each time.
        var whole = GridArea.Whole(old);
        float[] Ground(int upTo)
        {
            var into = new float[old.SamplesX * old.SamplesZ];
            HeightLayers.Read(old, world.BaseHeights is { } b ? b : old.Heights, layers, upTo, whole, into);
            return into;
        }
        float From(float[] v, double fx, double fz)
        {
            int i = Math.Min((int)fx, last - 1), j = Math.Min((int)fz, last - 1);
            double tx = fx - i, tz = fz - j;
            int k = i + j * old.SamplesX;
            if (tx is 0 or 1 && tz is 0 or 1) return v[k + (int)tx + (int)tz * old.SamplesX];
            return HeightField.InCell(tx, tz, v[k], v[k + 1], v[k + old.SamplesX], v[k + old.SamplesX + 1]);
        }

        var below = Ground(-1);
        var made = new float[n * n];
        EdgeRing? ring = null;
        if (s.ReachesBeyond(world))
        {
            var top = layers.Count == 0 ? below : Ground(layers.Count - 1);
            ring = new EdgeRing(last, 1, (x, z, v) => v[0] = top[x + z * old.SamplesX]);
        }
        Parallel.For(0, n, j =>
        {
            double fz = At(s.South, j);
            for (int i = 0; i < n; i++)
            {
                double fx = At(s.West, i);
                made[i + j * n] = In(fx) && In(fz) ? From(below, fx, fz) : Beyond(ring!, fx, fz, was, s);
            }
        });

        var result = new List<HeightLayer>();
        int columns = (n + HeightTile.Size - 1) / HeightTile.Size, oldColumns = HeightLayers.Columns(old);
        for (int l = 0; l < layers.Count; l++)
        {
            var layer = layers[l];
            var above = points || !layer.Counts ? below : Ground(l);
            var tiles = new HeightTile?[columns * columns];
            float strength = Math.Clamp(layer.Strength, 0, 1);
            Parallel.For(0, tiles.Length, t =>
            {
                int x0 = t % columns * HeightTile.Size, z0 = t / columns * HeightTile.Size;
                if (!Touches(layer, At(s.West, x0), At(s.South, z0), At(s.West, x0 + HeightTile.Size), At(s.South, z0 + HeightTile.Size))) return;
                var tile = new HeightTile();
                for (int j = 0; j < HeightTile.Size && z0 + j < n; j++)
                    for (int i = 0; i < HeightTile.Size && x0 + i < n; i++)
                    {
                        double fx = At(s.West, x0 + i), fz = At(s.South, z0 + j);
                        if (!In(fx) || !In(fz)) continue;
                        var (keep, add) = Part(layer, fx, fz);
                        if (!points && layer.Counts && (keep != 1 || add != 0))
                        {
                            // Between the old points the ground shall be what one saw, whatever the layers below it are there.
                            float v = From(below, fx, fz), to = From(above, fx, fz);
                            add = (to - v) / strength + v - keep * v;
                            if (keep == 1 && MathF.Abs(add) < 1e-4f) add = 0;
                        }
                        int k = i + j * HeightTile.Size;
                        (tile.Keep[k], tile.Add[k]) = (keep, add);
                    }
                if (!tile.DoesNothing) tiles[t] = tile;
            });
            result.Add(layer with { Tiles = tiles.Select((t, k) => (t, k)).Where(p => p.t is not null).ToDictionary(p => p.k, p => p.t!) });
            below = above;
        }

        var field = new HeightField(n, n, (float)cell, made);
        var world2 = new TerrainWorld(s.Name, field);
        if (result.Count > 0)
        {
            world2.BaseHeights = (float[])made.Clone();
            world2.HeightLayers.AddRange(result);
            HeightLayers.Compose(world2, GridArea.Whole(field));
            field.RecomputeRange();
        }
        return world2;

        bool Touches(HeightLayer layer, double x0, double z0, double x1, double z1)
        {
            int Tile(double f) => Math.Clamp((int)Math.Floor(f), 0, last) / HeightTile.Size;
            if (x1 < 0 || z1 < 0 || x0 > last || z0 > last) return false;
            for (int tz = Tile(z0); tz <= Tile(z1 + 1); tz++)
                for (int tx = Tile(x0); tx <= Tile(x1 + 1); tx++)
                    if (layer.Tiles.ContainsKey(tx + tz * oldColumns)) return true;
            return false;
        }

        (float Keep, float Add) Part(HeightLayer layer, double fx, double fz)
        {
            int i = Math.Min((int)fx, last - 1), j = Math.Min((int)fz, last - 1);
            double tx = fx - i, tz = fz - j;
            if (tx is 0 or 1 && tz is 0 or 1) return Of(i + (int)tx, j + (int)tz);
            var (a, b, c, d) = (Of(i, j), Of(i + 1, j), Of(i, j + 1), Of(i + 1, j + 1));
            return (HeightField.InCell(tx, tz, a.Keep, b.Keep, c.Keep, d.Keep), HeightField.InCell(tx, tz, a.Add, b.Add, c.Add, d.Add));

            (float Keep, float Add) Of(int x, int z)
            {
                if (!layer.Tiles.TryGetValue(x / HeightTile.Size + z / HeightTile.Size * oldColumns, out var t)) return (1, 0);
                int k = x % HeightTile.Size + z % HeightTile.Size * HeightTile.Size;
                return (t.Keep[k], t.Add[k]);
            }
        }
    }

    /// <summary>The height of new ground, at a place in cells of the old grid.</summary>
    private static float Beyond(EdgeRing ring, double fx, double fz, double cell, CropSettings s)
    {
        var (d, at) = ring.Nearest(fx, fz);
        float t = EdgeRing.Smooth(d * cell / Math.Max(1, s.Blend)), edge = ring.Mean(at, 0);
        float even = float.Lerp(edge, ring.Mean(at, d), t);
        return s.Ground == NewGround.Sea ? float.Lerp(even, -s.Depth, t) : even;
    }

    /// <summary>Takes the roads over. Those that came whole are returned: lines can go on following them.</summary>
    private static HashSet<int> Roads(TerrainWorld world, TerrainWorld made, Box box)
    {
        var (roads, whole) = (new List<Road>(), new HashSet<int>());
        int next = world.RoadList.Select(r => r.Id).DefaultIfEmpty(0).Max() + 1;
        foreach (var r in world.RoadList)
        {
            var fresh = r with { Cleared = [], Painted = new Dictionary<int, byte>() };
            if (r.Line.All(p => box.Has(p.X, p.Y)) && r.Points.All(p => box.Has(p.X, p.Y)))
            {
                roads.Add(fresh with { Points = [.. r.Points.Select(box.Moved)] });
                whole.Add(r.Id);
                continue;
            }
            bool first = true;
            foreach (var part in box.Inside(r.Line))
            {
                if (Length(part) < 5) continue;
                roads.Add(fresh with { Id = first ? r.Id : next++, Smooth = false, Points = [.. part.Select(box.Moved)] });
                first = false;
            }
        }
        // Kinds from a file of the old terrain are this one's own: it has no such file yet.
        var kinds = world.HasOwnRoadTypes || world.FileRoadTypes is not null ? world.RoadTypes : null;
        if (roads.Count > 0 || kinds is not null) made.SetRoads(roads, kinds);
        made.RoadsAreOwn = true;
        return whole;
    }

    private static void Objects(TerrainWorld world, TerrainWorld made, Box box, HashSet<int> wholeRoads, List<string> notes)
    {
        // Zones and lines first: whose objects stay theirs depends on them.
        var kept = new HashSet<int>();
        int cutLines = 0;
        foreach (var z in world.Zones)
        {
            var points = box.Clipped(z.Points);
            if (points.Length < 3) continue;
            var copy = z.Copy();
            copy.Points = [.. points.Select(box.Moved)];
            if (copy.Area < 1) continue;
            copy.Kept = [.. copy.Kept.Where(k => box.Has(k.At.X, k.At.Y)).Select(k => k with { At = box.Moved(k.At) })];
            foreach (var l in copy.Recipe.Layers) l.Into = l.Into; // by name: the object layers here are others
            made.Zones.Add(copy);
            kept.Add(z.Id);
        }
        foreach (var l in world.Lines)
        {
            if (!l.Points.All(p => box.Has(p.X, p.Y)))
            {
                if (l.Points.Any(p => box.Has(p.X, p.Y))) cutLines++;
                continue;
            }
            made.Lines.Add(l with { Points = [.. l.Points.Select(box.Moved)], Into = l.Into, Cleared = [], Follow = l.Follow is { } f && wholeRoads.Contains(f.Road) ? f : null });
            kept.Add(l.Id);
        }
        kept.UnionWith(made.Rivers.Select(r => r.Id));
        if (cutLines > 0) notes.Add(Tr($"{(cutLines == 1 ? Tr("A line crosses") : Tr($"{cutLines} lines cross"))} the edge: what is inside stays as single objects."));
        int filled = world.FilledAreas.Count(a => a.IsFilled && a.Points.Any(p => box.Has(p.X, p.Y)));
        if (filled > 0) notes.Add(Tr($"{(filled == 1 ? Tr("The filled area is") : Tr($"The {filled} filled areas are"))} ordinary ground in the part: as filled, but no longer to be changed as an area."));

        var models = new Dictionary<int, int>();
        var (ground, below) = (made.Heights, world.Heights);
        var shift = new Vector3((float)box.West, 0, (float)box.South);
        foreach (var o in world.Objects)
        {
            if (o.Deleted || !box.Has(o.Transform.M41, o.Transform.M43)) continue;
            var model = world.Models[o.ModelIndex];
            if (!models.TryGetValue(o.ModelIndex, out int index)) models[o.ModelIndex] = index = made.Models.Adopt(model);
            var copy = o;
            copy.ModelIndex = index;
            if (!kept.Contains(o.Zone)) copy.Zone = 0;
            var zero = Placement.ZeroPoint(o.Transform, model.Center ?? Vector3.Zero);
            float floor = below.SurfaceHeight(zero.X, zero.Z);
            float by = ground.SurfaceHeight(zero.X - box.West, zero.Z - box.South) - floor;
            // Piers, boats and bridges stand by the water, not by the sea floor.
            if (MathF.Abs(by) > 1e-3f && !(floor < 0 && zero.Y > floor + 1)) copy.Transform.M42 += by;
            copy.Transform.M41 -= shift.X;
            copy.Transform.M43 -= shift.Z;
            made.Objects.Add(copy);
        }
        var groups = made.Objects.Select(o => o.Group).ToHashSet();
        made.PlacedPrefabs = [.. world.PlacedPrefabs.Where(p => groups.Contains(p.Id))];
        var ids = made.Objects.Select(o => o.Id).ToHashSet();
        made.SavedSelections = [.. world.SavedSelections.Select(s => s with { Ids = [.. s.Ids.Where(ids.Contains)] }).Where(s => s.Ids.Count > 0)];
        made.IgnoredFindings.UnionWith(world.IgnoredFindings.Where(f => ids.Contains(f.ObjectId)));
    }

    private static SurfaceMask Mask(TerrainWorld world, SurfaceMask mask, TerrainWorld made, CropSettings s)
    {
        var frame = s.Frame;
        int size = frame.ImageSizePx, edge = mask.Size - 1;
        double resolution = frame.SizeMeters / size, north = mask.Size * (double)mask.Resolution;
        var pixels = new byte[size * size];
        // Beyond the edge: what is commonest along the nearest stretch of it, and at the bottom of the new sea what lies there now.
        const int Stretch = 128;
        byte[] along = [];
        byte? sea = null;
        EdgeRing? ring = null;
        if (s.ReachesBeyond(world))
        {
            ring = new EdgeRing(edge, 1, (x, y, v) => v[0] = mask[x, y]);
            along = new byte[(ring.Count + Stretch - 1) / Stretch];
            for (int k = 0; k < along.Length; k++)
                along[k] = Commonest(Enumerable.Range(k * Stretch, Math.Min(Stretch, ring.Count - k * Stretch)).Select(p => (byte)ring.Mean(p, 0)))!.Value;
            int step = Math.Max(1, mask.Size / 500);
            var deep = new List<byte>();
            for (int y = 0; y < mask.Size; y += step)
                for (int x = 0; x < mask.Size; x += step)
                    if (mask.WorldAt(x, y) is var (wx, wz) && world.Heights.Sample(wx, wz) < -5) deep.Add(mask[x, y]);
            sea = Commonest(deep);
        }
        Parallel.For(0, size, y =>
        {
            double z = s.South + s.Size - (y + 0.5) * resolution, oy = (north - z) / mask.Resolution - 0.5;
            for (int x = 0; x < size; x++)
            {
                double ox = (s.West + (x + 0.5) * resolution) / mask.Resolution - 0.5;
                if (ox >= -0.5 && ox < mask.Size - 0.5 && oy >= -0.5 && oy < mask.Size - 0.5)
                {
                    pixels[x + y * size] = mask[Math.Clamp((int)Math.Round(ox), 0, edge), Math.Clamp((int)Math.Round(oy), 0, edge)];
                    continue;
                }
                float height = made.Heights.Sample((float)((x + 0.5) * resolution), (float)(s.Size - (y + 0.5) * resolution));
                pixels[x + y * size] = height < -2 && sea is { } bottom ? bottom : along[(int)(Math.Clamp(ring!.Nearest(ox, oy).At, 0, ring.Count - 1) / Stretch)];
            }
        });
        // Its surfaces are its own: no layers.cfg names them yet.
        return new SurfaceMask(size, (float)resolution, frame.Tiles, mask.Surfaces.Select(x => x with { Own = true }), pixels) { Source = world.Name };

        static byte? Commonest(IEnumerable<byte> of)
        {
            var counts = new int[256];
            foreach (byte b in of) counts[b]++;
            int most = counts.Max();
            return most == 0 ? null : (byte)Array.IndexOf(counts, most);
        }
    }

    /// <summary>Tiles of a mask with more surfaces than the game draws.</summary>
    public static int Overfull(SurfaceMask mask)
    {
        int n = 0;
        for (int r = 0; r < mask.Tiles.Count; r++)
            for (int c = 0; c < mask.Tiles.Count; c++) if (mask.SurfacesIn(c, r) > SurfaceMask.MostPerTile) n++;
        return n;
    }
}
