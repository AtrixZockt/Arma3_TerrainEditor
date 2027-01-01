using System.Collections.Concurrent;
using System.Numerics;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Layers;

/// <summary>
/// Puts the surface mask together from the tiles Terrain Builder generated. A mask tile (M_ccc_rrr_lca) has six colours,
/// black, red, green, blue, blue half see-through, blue see-through, for the up to six surfaces of the tile; which these
/// are stands in the names of its materials (P_ccc-rrr_L03_L06_N_...). The alpha of other colours means nothing: it is
/// spread there against the noise of the compression.
/// </summary>
public static partial class SurfaceMaskReader
{
    [GeneratedRegex(@"^P_(\d+)-(\d+)_(.+)\.rvmat$", RegexOptions.IgnoreCase)]
    private static partial Regex MaterialName();

    /// <summary>The mask of a terrain, or null when it has no tiles. Files are only read.</summary>
    public static SurfaceMask? Read(TerrainWorld world, ProjectDrive drive, List<string> log)
    {
        if (world.Satellite is not { } tiles || world.LayersFolder is not { } folder || !Directory.Exists(folder)) return null;

        var slots = new int[tiles.Columns, tiles.Rows, SurfaceMask.MostPerTile];
        for (int c = 0; c < tiles.Columns; c++) for (int r = 0; r < tiles.Rows; r++) for (int k = 0; k < SurfaceMask.MostPerTile; k++) slots[c, r, k] = -1;
        var example = new Dictionary<int, (string File, int Slot)>();
        foreach (var file in Directory.EnumerateFiles(folder, "P_*.rvmat"))
        {
            if (MaterialName().Match(Path.GetFileName(file)) is not { Success: true } m) continue;
            int c = int.Parse(m.Groups[1].Value), r = int.Parse(m.Groups[2].Value), k = 0;
            if (c >= tiles.Columns || r >= tiles.Rows) continue;
            foreach (var part in m.Groups[3].Value.Split('_').Take(SurfaceMask.MostPerTile))
            {
                if (part.Length > 1 && int.TryParse(part.AsSpan(1), out int s) && s < SurfaceMask.MostSurfaces)
                {
                    slots[c, r, k] = s;
                    example.TryAdd(s, (file, k));
                }
                k++;
            }
        }
        if (example.Count == 0) return null;
        var surfaces = Surfaces(folder, example, log);

        int px = 0;
        SurfaceMask? mask = null;
        var problems = new ConcurrentBag<string>();
        var jobs = new BlockingCollection<(int C, int R, byte[] Data, bool Png)>(64);
        var reading = Task.Run(() =>
        {
            try
            {
                for (int c = 0; c < tiles.Columns; c++) // one file after another, which a hard disk likes best
                    for (int r = 0; r < tiles.Rows; r++)
                    {
                        if (tiles.MaskPaths[c, r] is not { } path) continue;
                        // The picture is exact, the game's own copy of it compressed.
                        var png = drive.Resolve(Path.ChangeExtension(path, ".png"));
                        var file = File.Exists(png) ? png : drive.Resolve(Path.ChangeExtension(path, ".paa"));
                        try { jobs.Add((c, r, File.ReadAllBytes(file), file == png)); }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problems.Add($"{path}: {e.Message}"); }
                    }
            }
            finally { jobs.CompleteAdding(); }
        });
        var gate = new object();
        Task.WaitAll(Enumerable.Range(0, Math.Max(2, Environment.ProcessorCount - 2)).Select(_ => Task.Run(() =>
        {
            foreach (var (c, r, data, isPng) in jobs.GetConsumingEnumerable())
            {
                try
                {
                    var (width, height, rgba) = isPng ? PngReader.ReadRgba(new MemoryStream(data), Tr($"mask tile {c}, {r}")) : FromPaa(data);
                    if (width != height) throw new InvalidDataException(Tr($"{width} x {height} pixels"));
                    lock (gate)
                    {
                        if (mask is null)
                        {
                            px = width;
                            float metres = tiles.TileWorldSize / px;
                            int step = (int)MathF.Round(tiles.TileStep / metres), size = (int)MathF.Round(world.SizeMeters / metres);
                            mask = new SurfaceMask(size, metres, new TileLayout(px, px - step, step, tiles.Columns, 0), surfaces) { Source = Tr($"{tiles.Columns * tiles.Rows} tiles of {Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(folder)))}\\{Path.GetFileName(folder)}"), FromTiles = true };
                        }
                    }
                    if (width != px) throw new InvalidDataException(Tr($"{width} pixels wide, the others are {px}"));
                    // Each tile writes its inner part only, so no two write the same pixel.
                    var (l, inset) = (mask.Tiles, mask.Tiles.OverlapPx / 2);
                    int x0 = c * l.StepPx, y0 = r * l.StepPx;
                    for (int y = y0; y < Math.Min(mask.Size, y0 + l.StepPx); y++)
                        for (int x = x0; x < Math.Min(mask.Size, x0 + l.StepPx); x++)
                        {
                            int i = (x - x0 + inset + (y - y0 + inset) * px) * 4;
                            int k = PlaceOf(rgba.AsSpan(i, 4));
                            mask.Pixels[x + y * mask.Size] = (byte)Math.Max(0, slots[c, r, k]);
                        }
                }
                catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or ArgumentException) { problems.Add(Tr($"mask tile {c}, {r}: {e.Message}")); }
            }
        })).Append(reading).ToArray());
        foreach (var p in problems.Order().Take(10)) log.Add("  " + p);
        mask?.Count();
        return mask;
    }

    /// <summary>Which of the six places the colour of a mask pixel means.</summary>
    internal static int PlaceOf(ReadOnlySpan<byte> rgba) => rgba[2] > 127 ? rgba[3] >= 192 ? 3 : rgba[3] > 64 ? 4 : 5 : rgba[1] > 127 ? 2 : rgba[0] > 127 ? 1 : 0;

    private static (int, int, byte[]) FromPaa(byte[] data)
    {
        var paa = PaaImage.Read(new MemoryStream(data));
        if (paa.Format == PaaFormat.Unsupported || paa.Mips.Count == 0) throw new InvalidDataException(Tr("not DXT1 or DXT5"));
        return (paa.Width, paa.Height, BlockColours.Decode(paa.Mips[0], paa.Width, paa.Height, paa.Format == PaaFormat.Dxt1 ? BlockFormat.Bc1 : BlockFormat.Bc3));
    }

    /// <summary>Names and colours from layers.cfg, in its order; without one from the tile materials.</summary>
    private static List<GroundSurface> Surfaces(string folder, Dictionary<int, (string File, int Slot)> example, List<string> log)
    {
        var cfg = FindLayersCfg(folder);
        var made = cfg is null ? [] : ReadLayersCfg(cfg);
        int named = made.Count; // surfaces added here are in the tiles, and perhaps not in layers.cfg
        for (int s = made.Count; s <= example.Keys.Max(); s++) made.Add(new GroundSurface($"L{s:00}", Red: (byte)(s * 67 + 60), Green: (byte)(s * 151 + 90), Blue: (byte)(s * 211 + 30)));
        foreach (var (s, (file, slot)) in example)
        {
            // Stages 3 and 4 are the relief and the picture of the first surface, 5 and 6 those of the second.
            var texture = ConfigParser.Parse(File.ReadAllText(file)).Class("Stage" + (4 + 2 * slot))?.GetString("texture");
            var known = made[s] with { Texture = texture?.TrimStart('\\') };
            made[s] = s >= named && texture is not null ? known with { Name = Regex.Replace(Path.GetFileNameWithoutExtension(texture), "^gdt_|_co$", "", RegexOptions.IgnoreCase) } : known;
        }
        log.Add(Tr($"Surfaces: {made.Count} from {(cfg is null ? Tr("the tile materials") : cfg)}"));
        return made;
    }

    /// <summary>The layers.cfg beside the tiles, as terrains usually have it: in data, data\gdt or source.</summary>
    internal static string? FindLayersCfg(string layersFolder)
    {
        var data = Path.GetDirectoryName(Path.GetFullPath(layersFolder));
        foreach (var place in new[] { data, Path.GetDirectoryName(data) })
            if (place is not null)
                foreach (var sub in new[] { "", "gdt", "source" })
                    if (Path.Combine(place, sub, "layers.cfg") is var f && File.Exists(f)) return f;
        return null;
    }

    public static List<GroundSurface> ReadLayersCfg(string path)
    {
        var root = ConfigParser.ParseFile(path);
        var colours = root.Class("Legend")?.Class("Colors");
        return (root.Class("Layers")?.Classes ?? []).Take(SurfaceMask.MostSurfaces).Select(l =>
        {
            var c = (colours?.GetArray(l.Name) is [List<object> first, ..] ? first : []).OfType<double>().Select(v => (byte)Math.Clamp(v, 0, 255)).ToArray();
            return new GroundSurface(l.Name, (l.GetString("material") ?? l.GetString("texture"))?.TrimStart('\\'), null, c.ElementAtOrDefault(0), c.ElementAtOrDefault(1), c.ElementAtOrDefault(2));
        }).ToList();
    }

    /// <summary>The pictures of the surfaces for the 3D view.</summary>
    public static SurfaceTextures? ReadTextures(SurfaceMask mask, ProjectDrive drive)
    {
        var problems = new List<string>();
        var images = mask.Surfaces.Select(s =>
        {
            if (s.Texture is null || !drive.Exists(s.Texture)) { if (s.Texture is not null) problems.Add(Tr($"{s.Texture}: missing")); return null; }
            try
            {
                var i = PaaImage.Load(drive.Resolve(s.Texture));
                if (i.Format == PaaFormat.Dxt1 && i.Width == i.Height && i.Mips.Count > 0) return i;
                problems.Add(Tr($"{s.Texture}: {i.Width} x {i.Height} {i.Format}, not drawn"));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException) { problems.Add($"{s.Texture}: {e.Message}"); }
            return null;
        }).ToList();
        int size = images.Where(i => i is not null).Select(i => i!.Width).DefaultIfEmpty(0).GroupBy(w => w).MaxBy(g => g.Count())!.Key;
        if (size == 0) return null;
        // Larger ones start at a smaller level of theirs, smaller ones are made larger.
        var data = images.Select(i => i is null ? null : i.Width < size ? Larger(i, size) : i.Mips.Skip((int)Math.Log2(i.Width / size)).ToArray()).ToList();
        int mips = data.Where(d => d is not null).Min(d => d!.Length);
        var mean = images.Select((i, s) => i is null ? new Vector3(mask.Surfaces[s].Red, mask.Surfaces[s].Green, mask.Surfaces[s].Blue) / 255 : BlockColours.Mean(i.Mips[^1], i.Width >> (i.Mips.Count - 1), i.Height >> (i.Mips.Count - 1), BlockFormat.Bc1)).ToList();
        return new SurfaceTextures(size, mips, data, mean, problems) { Reliefs = ReadReliefs(mask, drive) };
    }

    /// <summary>Larger reliefs are read from a smaller level of theirs: on 4 m of ground that is still a pixel every 4 mm.</summary>
    private const int MostRelief = 1024;

    private static SurfaceReliefs? ReadReliefs(SurfaceMask mask, ProjectDrive drive)
    {
        var images = mask.Surfaces.Select(s =>
        {
            if (s.Texture is null || SurfaceMaskFiles.ReliefOf(s.Texture, drive) is var file && file.StartsWith('#')) return null;
            try { return PaaImage.Load(drive.Resolve(file)) is { Format: PaaFormat.Dxt5, Mips.Count: > 0 } i && i.Width == i.Height ? i : null; }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or IndexOutOfRangeException) { return null; } // drawn level
        }).ToList();
        if (images.All(i => i is null)) return null;
        int size = Math.Min(MostRelief, images.Min(i => i?.Width ?? int.MaxValue));
        var data = images.Select(i => i?.Mips.Skip((int)Math.Log2(i.Width / size)).ToArray()).ToList();
        int mips = data.Min(d => d?.Length ?? int.MaxValue);
        return mips == 0 ? null : new(size, mips, data);
    }

    private static byte[][] Larger(PaaImage image, int size)
    {
        int own = image.Width;
        var levels = image.Mips.ToList();
        var rgba = BlockColours.Decode(image.Mips[0], own, own, BlockFormat.Bc1);
        for (; own < size; own *= 2)
        {
            var (from, wide, to) = (rgba, own, new byte[own * own * 16]);
            // Between two pixels their mean, across the edges too: the picture is repeated.
            Parallel.For(0, wide * 2, y =>
            {
                for (int x = 0; x < wide * 2; x++)
                {
                    int x0 = x / 2, y0 = y / 2 * wide, x1 = (x0 + x % 2) % wide, y1 = (y / 2 + y % 2) % wide * wide, o = (y * wide * 2 + x) * 4;
                    for (int k = 0; k < 4; k++) to[o + k] = (byte)((from[(y0 + x0) * 4 + k] + from[(y0 + x1) * 4 + k] + from[(y1 + x0) * 4 + k] + from[(y1 + x1) * 4 + k] + 2) / 4);
                }
            });
            rgba = to;
            levels.Insert(0, BlockEncoder.Encode(rgba, wide * 2, wide * 2, BlockFormat.Bc1));
        }
        return [.. levels];
    }
}
