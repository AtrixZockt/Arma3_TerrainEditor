using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Layers;

/// <summary>What was written, and what the owner of the terrain should know about it.</summary>
/// <param name="Backup">Where the files that were replaced lie now; null when there were none.</param>
public sealed record LayerReport(int MaskTiles, int SatelliteTiles, int Materials, int Removed, IReadOnlyList<string> Notes, string? Backup, TimeSpan Time)
{
    /// <summary>The satellite tiles written, with their fingerprints; for <see cref="SurfaceMask.ShownFiles"/>.</summary>
    public IReadOnlyDictionary<string, string> SatelliteFiles { get; init; } = new Dictionary<string, string>();
}

/// <summary>What has to be written so the tiles of a terrain show its ground.</summary>
public sealed class LayerPlan
{
    internal LayerPlan() { }

    public required string Folder { get; init; }
    public required string GamePath { get; init; }

    /// <summary>It goes into the terrain's own folder, from which the editor and the packer read.</summary>
    public required bool Own { get; init; }

    /// <summary>The material of every ground cell, for the WRP that goes with these tiles. The terrain's own one when nothing changes.</summary>
    public required SurfaceGrid Grid { get; init; }
    public required IReadOnlyList<string> Notes { get; init; }

    internal LayerWriter.Tile[] Tiles { get; init; } = null!;
    internal List<(LayerWriter.Tile Tile, string File)> Materials { get; init; } = null!;
    internal List<string> Gone { get; init; } = null!;
    internal List<LayerWriter.SurfaceLook> Looks { get; init; } = null!;
    internal ProjectDrive Drive { get; init; } = null!;
    internal TerrainWorld World { get; init; } = null!;
    internal SurfaceMask Mask { get; init; } = null!;
    internal LayerOptions Options { get; init; } = null!;

    /// <summary>The terrain the tiles are made from.</summary>
    public TerrainWorld WrittenFrom => World;

    /// <summary>The mask the tiles were made from, which knows after <see cref="Written"/> what the satellite picture shows.</summary>
    public SurfaceMask Shown => Mask;

    /// <summary>The tiles are the terrain's own now: notes in the mask what the satellite picture shows.</summary>
    public void Written(LayerReport report)
    {
        if (Options.ColourSatellite || MakesSatellite) Mask.ShowPainted();
        foreach (var (file, print) in report.SatelliteFiles) Mask.ShownFiles[file] = print;
    }

    public int MaskTiles => Tiles.Count(t => t.WriteMask);
    public int SatelliteTiles => Tiles.Count(t => t.WriteSatellite);
    public int MaterialFiles => Materials.Count;

    /// <summary>Tiles of which anything is written.</summary>
    public int Changed => Tiles.Count(t => t.WriteMask || t.WriteSatellite);
    public IEnumerable<(int Column, int Row)> SatelliteWritten => Tiles.Where(t => t.WriteSatellite).Select(t => (t.C, t.R));

    /// <summary>The satellite picture has to be made up from the colours of the surfaces, for the terrain has none.</summary>
    public bool MakesSatellite => World.Satellite is null && NewPicture is null;

    /// <summary>A satellite picture made or imported here goes into the tiles.</summary>
    public PixelSheet? NewPicture => World.NewSatellite?.Sheet;
    public bool Nothing => Changed + Materials.Count + Gone.Count == 0;
}

public sealed record LayerOptions
{
    /// <summary>What was painted takes on, in the satellite picture, the colour its surface has elsewhere.</summary>
    public bool ColourSatellite { get; init; } = true;

    /// <summary>Writes tiles too that are as they should be, for example after a surface got another texture.</summary>
    public bool Everything { get; init; }

    /// <summary>The colour of each surface in the satellite picture (0 to 1).</summary>
    public IReadOnlyList<Vector3?> Colours { get; init; } = [];

    /// <summary>Files that are replaced or no longer fit go here; null leaves them out of it, for an empty folder.</summary>
    public string? BackupFolder { get; init; }

    /// <summary>How many of those copies stay, beside the first one.</summary>
    public int KeepBackups { get; init; } = 5;
}

/// <summary>
/// Generates the ground of a terrain as Terrain Builder's "Generate layers" does: for each tile a satellite picture (S_ccc_rrr_lco),
/// a mask of up to six colours (M_ccc_rrr_lca), and a material for every combination of surfaces that a ground cell of the tile
/// holds (P_ccc-rrr_L03_N_L06.rvmat). Only what differs from the files that are there is written.
/// </summary>
public static partial class LayerWriter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [GeneratedRegex(@"^P_(\d+)-(\d+)((?:_(?:N|L\d+))+)\.rvmat$", RegexOptions.IgnoreCase)]
    private static partial Regex MaterialName();

    /// <summary>The colours of the six places in a mask tile, as the game reads them.</summary>
    private static readonly (byte R, byte G, byte B, byte A)[] Places = [(0, 0, 0, 255), (255, 0, 0, 255), (0, 255, 0, 255), (0, 0, 255, 255), (0, 0, 255, 128), (0, 0, 255, 0)];

    /// <summary>How far the alpha of a see-through blue pixel spreads over its neighbours, so mixing them makes no fourth colour.</summary>
    private const int Spread = 8;

    /// <summary>What a tile needs: which surface each place has, and what of its files to write.</summary>
    internal sealed class Tile
    {
        public required int C, R;
        public int[] Slots = [];
        /// <summary>The surfaces of the tile with its overlap, as its mask file will show them.</summary>
        public byte[] Ground = [];
        public bool WriteMask, WriteSatellite, Colour;
        public HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase);
        public string Id => $"{C:000}_{R:000}";
    }

    internal sealed class Old
    {
        public int[] Slots = [];
        public readonly Dictionary<string, int[]> Files = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The game path of a terrain's tiles: z\tag\addons\name\data\layers.</summary>
    public static string LayersPath(string addonPath) => addonPath.Trim('\\') + @"\data\layers";

    /// <summary>
    /// Finds out what has to be written into <paramref name="folder"/>: the terrain's own data\layers, or any other. In the own
    /// folder tiles that are as they should be stay untouched; into another one everything goes. Nothing is written yet.
    /// </summary>
    /// <param name="mask">A copy, so painting can go on.</param>
    public static LayerPlan Plan(TerrainWorld world, SurfaceMask mask, ProjectDrive drive, string folder, LayerOptions options, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        folder = Path.GetFullPath(folder);
        var gamePath = world.AddonPath is { } addon ? LayersPath(addon) : throw new InvalidOperationException(Tr("The terrain has no addon path, which its materials have to name."));
        var ownFolder = world.LayersFolder is { } l ? Path.GetFullPath(l) : null;
        bool own = ownFolder is not null && string.Equals(ownFolder.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase), all = !own || options.Everything;

        var layout = mask.Tiles;
        int n = layout.Count, size = layout.TileSizePx, half = layout.OverlapPx / 2, land = world.Surfaces?.CellsX ?? world.Mapframe.LandRange;
        double cellMetres = (double)world.SizeMeters / land, cellPx = cellMetres / mask.Resolution, cells = layout.StepPx / cellPx;
        if (Math.Abs(cellPx - Math.Round(cellPx)) > 1e-3 || Math.Abs(cells - Math.Round(cells)) > 1e-3)
            throw new InvalidOperationException(Tr($"A ground cell of {cellMetres:0.###} m is {cellPx:0.###} pixels of the mask and a tile {cells:0.###} cells; both have to be whole numbers."));
        int cell = (int)Math.Round(cellPx), perTile = (int)Math.Round(cells);

        var sheet = world.NewSatellite?.Sheet;
        if (sheet is not null && sheet.Width != mask.Size)
            throw new InvalidOperationException(Tr($"The new satellite picture has {sheet.Width} pixels a side, the terrain's tiles {mask.Size}. Make it again."));

        // What the tiles show that are there.
        var there = ownFolder is null ? [] : Existing(ownFolder);
        var has = new byte[]?[n * n];
        int done = 0;
        var parallel = new ParallelOptions { CancellationToken = cancel };
        Parallel.For(0, n * n, parallel, t =>
        {
            if (there.TryGetValue((t % n, t / n), out var old)) has[t] = ReadMask(Path.Combine(ownFolder!, $"M_{t % n:000}_{t / n:000}_lca"), size, old.Slots);
            if (Interlocked.Increment(ref done) % 40 == 0) progress?.Report(Tr($"Comparing tile {done} of {n * n}"));
        });
        int OnDisk(int x, int y)
        {
            int c = Math.Min(n - 1, x / layout.StepPx), r = Math.Min(n - 1, y / layout.StepPx);
            return has[c + r * n] is { } h ? h[x - c * layout.StepPx + half + (y - r * layout.StepPx + half) * size] : -1;
        }

        var tiles = new Tile[n * n];
        var swapped = new ConcurrentBag<string>();
        Parallel.For(0, n * n, parallel, t =>
        {
            var tile = new Tile { C = t % n, R = t / n };
            there.TryGetValue((tile.C, tile.R), out var old);
            var cut = Cut(mask, tile.C, tile.R);
            var counts = new int[256];
            foreach (byte s in cut) counts[s]++;
            tile.Ground = (byte[])cut.Clone();
            Fit(mask, tile, counts, swapped);
            if (has[t] is { } h && !Differs(h))
            {
                tile.Ground = h;
                tile.Slots = old!.Slots;
                tile.WriteMask = all;
            }
            else
            {
                tile.Slots = Assign(counts, old?.Slots);
                tile.WriteMask = true;
            }
            var satellite = Path.Combine(folder, $"S_{tile.Id}_lco");
            tile.WriteSatellite = all || !File.Exists(satellite + ".paa") && !File.Exists(satellite + ".png")
                || sheet?.Touches(tile.C * layout.StepPx - half, tile.R * layout.StepPx - half, size, size) == true;
            tiles[t] = tile;

            // Whether the tile that is there shows other ground than it should. In the overlap only ground that has changed counts:
            // there Terrain Builder has sometimes swapped a surface for want of a place, which is no reason to write the tile anew.
            bool Differs(byte[] h)
            {
                int x0 = tile.C * layout.StepPx - half, y0 = tile.R * layout.StepPx - half;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        int i = x + y * size;
                        if (tile.Ground[i] == h[i]) continue;
                        int mx = x0 + x, my = y0 + y;
                        if (mx < 0 || my < 0 || mx >= mask.Size || my >= mask.Size) continue;
                        if (x >= half && x < half + layout.StepPx && y >= half && y < half + layout.StepPx || OnDisk(mx, my) != cut[i]) return true;
                    }
                return false;
            }
        });
        if (options.ColourSatellite)
            foreach (var a in mask.ColouredBlocks)
                for (int y = a.Y0; y <= a.Y1; y++)
                    for (int x = a.X0; x <= a.X1; x++)
                    {
                        if (mask[x, y] == mask.Shown(x, y)) continue;
                        // Its neighbours take on a little of it too: hence one pixel further.
                        for (int r = From(y - 1); r <= To(y + 1); r++)
                            for (int c = From(x - 1); c <= To(x + 1); c++) tiles[c + r * n].Colour = tiles[c + r * n].WriteSatellite = true;
                    }
        // The first and last tile whose picture, with its overlap, holds a row or column of pixels.
        int From(int p) => Math.Max(0, (int)Math.Ceiling((p + 1 - half - layout.StepPx) / (double)layout.StepPx));
        int To(int p) => Math.Min(n - 1, (p + half) / layout.StepPx);

        // The material of every ground cell. One that has all the surfaces of its cell stays, though it may name more.
        var known = world.Surfaces;
        var names = known is null ? [""] : known.MaterialNames.ToList();
        var index = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        for (int i = names.Count - 1; i > 0; i--) if (names[i] is { Length: > 0 } name) index[name] = (ushort)i;
        var grid = new ushort[land * land];
        var used = new HashSet<ushort>();
        for (int j = 0; j < land; j++)
            for (int i = 0; i < land; i++)
            {
                int row = land - 1 - j, c = Math.Min(n - 1, i / perTile), r = Math.Min(n - 1, row / perTile), bits = 0;
                var tile = tiles[c + r * n];
                for (int y = row * cell; y < Math.Min(mask.Size, (row + 1) * cell); y++)
                    for (int x = i * cell; x < Math.Min(mask.Size, (i + 1) * cell); x++)
                        if (Array.IndexOf(tile.Slots, tile.Ground[x - c * layout.StepPx + half + (y - r * layout.StepPx + half) * size]) is >= 0 and var k) bits |= 1 << k;
                if (known is not null && known.MaterialIndex[i + j * land] is var was && was > 0 && was < known.MaterialNames.Length
                    && Bits(known.MaterialNames[was], tile, there) is int old && (old & bits) == bits)
                {
                    grid[i + j * land] = was;
                    used.Add(was);
                    tile.Names.Add(FileOf(known.MaterialNames[was]));
                    continue;
                }
                var name = $"P_{tile.C:000}-{tile.R:000}" + string.Concat(tile.Slots.Select((s, k) => (bits >> k & 1) != 0 ? $"_L{s:00}" : "_N")) + ".rvmat";
                tile.Names.Add(name);
                var full = gamePath + "\\" + name;
                if (!index.TryGetValue(full, out ushort at))
                {
                    if (names.Count > ushort.MaxValue) throw new InvalidOperationException(Tr($"The ground needs more than {ushort.MaxValue:N0} materials."));
                    index[full] = at = (ushort)names.Count;
                    names.Add(full);
                }
                grid[i + j * land] = at;
                used.Add(at);
            }
        bool same = known is not null && grid.AsSpan().SequenceEqual(known.MaterialIndex);
        if (!same && names.Count - 1 > used.Count)
        {
            // Materials no cell uses any longer leave the list.
            var to = new ushort[names.Count];
            var kept = new List<string> { "" };
            for (int i = 1; i < names.Count; i++) if (used.Contains((ushort)i)) { to[i] = (ushort)kept.Count; kept.Add(names[i]); }
            for (int i = 0; i < grid.Length; i++) grid[i] = to[grid[i]];
            names = kept;
        }

        var looks = mask.Surfaces.Select(s => Look(s, drive)).ToList();
        var write = new List<(Tile, string)>();
        var gone = new List<string>();
        foreach (var tile in tiles)
        {
            there.TryGetValue((tile.C, tile.R), out var old);
            // Materials that are there stay, unless they name a surface that was changed here.
            bool changed = tile.Slots.Any(s => s >= 0 && mask.Surfaces[s].Own);
            foreach (var name in tile.Names)
                if (all || old is null || !old.Files.ContainsKey(name)
                    || changed && File.ReadAllText(Path.Combine(folder, name)) != Material(mask, tile, name, gamePath, Extension(world, tile), looks)) write.Add((tile, name));
            // Names given when the places had other surfaces would say the wrong thing now.
            if (own && tile.WriteMask && old is not null)
                foreach (var (file, slots) in old.Files)
                    if (!tile.Names.Contains(file) && slots.Where((s, k) => s >= 0 && (k >= tile.Slots.Length || tile.Slots[k] != s)).Any()) gone.Add(file);
        }
        var notes = swapped.Order().Take(10).ToList();
        if (swapped.Count > 10) notes.Add(Tr($"... and {swapped.Count - 10} more tiles."));
        return new LayerPlan
        {
            Folder = folder, GamePath = gamePath, Own = own, Tiles = tiles, Looks = looks, Drive = drive, Materials = write, Gone = gone, Notes = notes, World = world, Mask = mask, Options = options,
            Grid = same ? known! : new SurfaceGrid(land, land, (float)cellMetres, grid, [.. names]),
        };
    }

    /// <summary>
    /// Writes what the plan says: first everything beside the old files, then the old ones make room, with a copy kept.
    /// If anything goes wrong before that, nothing has changed.
    /// </summary>
    public static LayerReport Write(LayerPlan plan, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var (world, mask, options, folder, drive, looks) = (plan.World, plan.Mask, plan.Options, plan.Folder, plan.Drive, plan.Looks);
        int size = mask.Tiles.TileSizePx, plain = 0, done = 0;
        var notes = plan.Notes.ToList();
        for (int s = 0; s < looks.Count; s++)
            if (looks[s].Picture is null && plan.Tiles.Any(t => t.Slots.Contains(s))) notes.Add(Tr($"The surface {mask.Surfaces[s].Name} has no picture: the ground will have no texture there."));
        Directory.CreateDirectory(folder);
        var ready = new ConcurrentBag<string>(); // names, still with .saving behind them
        var prints = new ConcurrentDictionary<string, string>();
        var parallel = new ParallelOptions { CancellationToken = cancel, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) };
        var pictures = plan.Tiles.Where(t => t.WriteMask || t.WriteSatellite).ToList();
        try
        {
            Parallel.ForEach(pictures, parallel, tile =>
            {
                if (tile.WriteMask)
                {
                    var rgba = Paint(tile.Ground, tile.Slots, size);
                    Save($"M_{tile.Id}_lca.png", f => PngWriter.WriteRgba(f, rgba, size, size));
                    Save($"M_{tile.Id}_lca.paa", f => File.WriteAllBytes(f, PaaWriter.Encode(rgba, size, alpha: true)));
                }
                if (tile.WriteSatellite)
                {
                    var rgba = SatelliteTile(world, plan.NewPicture, mask, drive, mask.Tiles, tile.C, tile.R, options.Colours, tile.Colour, () => Interlocked.Increment(ref plain))!;
                    Save($"S_{tile.Id}_lco.png", f => PngWriter.WriteRgb(f, size, size, (y, row) =>
                    {
                        for (int x = 0; x < size; x++) rgba.AsSpan((x + y * size) * 4, 3).CopyTo(row.AsSpan(x * 3));
                    }));
                    Save($"S_{tile.Id}_lco.paa", f => File.WriteAllBytes(f, PaaWriter.Encode(rgba, size, alpha: false)));
                    prints[$"S_{tile.Id}_lco.png"] = Print(Path.Combine(folder, $"S_{tile.Id}_lco.png.saving"))!;
                }
                if (Interlocked.Increment(ref done) % 10 == 0) progress?.Report(Tr($"Writing tile {done} of {pictures.Count}"));
            });
            Parallel.ForEach(plan.Materials, parallel, m => Save(m.File, f => File.WriteAllText(f, Material(mask, m.Tile, m.File, plan.GamePath, Extension(world, m.Tile), looks))));

            // Everything is there: the old files make room.
            var replaced = ready.Where(f => File.Exists(Path.Combine(folder, f))).Concat(plan.Gone).ToList();
            string? backup = null;
            if (replaced.Count > 0 && options.BackupFolder is { } to)
            {
                progress?.Report(Tr($"Keeping a copy of {replaced.Count} files"));
                var place = Path.Combine(to, $"{world.Name}_layers_{DateTime.Now:yyyyMMdd_HHmmss}");
                backup = place;
                for (int k = 2; Directory.Exists(backup); k++) backup = $"{place}_{k}";
                Directory.CreateDirectory(backup);
                foreach (var f in replaced) File.Copy(Path.Combine(folder, f), Path.Combine(backup, f));
                // The oldest copy holds the tiles as they were before this program; of the later ones the newest few stay.
                var copies = Directory.GetDirectories(to, world.Name + "_layers_????????_??????*").Order(StringComparer.Ordinal).ToList();
                foreach (var old in copies.Skip(1).SkipLast(Math.Max(1, options.KeepBackups))) Directory.Delete(old, recursive: true);
            }
            Swap(folder, [.. ready], plan.Gone);

            if (plain > 0) notes.Add(Tr($"{plain} tile{(plain == 1 ? " has" : "s have")} no satellite picture yet: made in the colours of the surfaces."));
            return new LayerReport(plan.MaskTiles, plan.SatelliteTiles, plan.Materials.Count, plan.Gone.Count, notes, backup, clock.Elapsed) { SatelliteFiles = prints };
        }
        finally
        {
            foreach (var f in ready) TryDelete(Path.Combine(folder, f + ".saving"));
        }

        void Save(string name, Action<string> write)
        {
            ready.Add(name);
            write(Path.Combine(folder, name + ".saving"));
        }
    }

    /// <summary>
    /// The new files take the place of the old ones, all or none: when one is held open by another program (the packer,
    /// Terrain Builder), those already moved go back.
    /// </summary>
    private static void Swap(string folder, IReadOnlyList<string> fresh, IReadOnlyList<string> gone)
    {
        const string aside = ".before";
        var away = new List<string>();
        var here = new List<string>();
        try
        {
            foreach (var f in fresh.Where(f => File.Exists(Path.Combine(folder, f))).Concat(gone))
            {
                File.Move(Path.Combine(folder, f), Path.Combine(folder, f + aside), overwrite: true);
                away.Add(f);
            }
            foreach (var f in fresh)
            {
                File.Move(Path.Combine(folder, f + ".saving"), Path.Combine(folder, f));
                here.Add(f);
            }
        }
        catch
        {
            foreach (var f in here) TryDelete(Path.Combine(folder, f));
            foreach (var f in away) File.Move(Path.Combine(folder, f + aside), Path.Combine(folder, f), overwrite: true);
            throw;
        }
        foreach (var f in away) TryDelete(Path.Combine(folder, f + aside));
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a leftover the packer does not take
    }

    private static string FileOf(string gamePath) => gamePath[(gamePath.LastIndexOf('\\') + 1)..];

    /// <summary>A fingerprint of a file, or null when it is not there.</summary>
    public static string? Print(string file) => File.Exists(file) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file))) : null;

    // ---- What is there already ----

    private static Dictionary<(int, int), Old> Existing(string folder)
    {
        var made = new Dictionary<(int, int), Old>();
        if (!Directory.Exists(folder)) return made;
        foreach (var file in Directory.EnumerateFiles(folder, "P_*.rvmat"))
        {
            if (Parse(file) is not { } p) continue;
            if (!made.TryGetValue((p.C, p.R), out var old)) made[(p.C, p.R)] = old = new Old();
            old.Files[Path.GetFileName(file)] = p.Slots;
            if (p.Slots.Length > old.Slots.Length) old.Slots = [.. old.Slots, .. Enumerable.Repeat(-1, p.Slots.Length - old.Slots.Length)];
            for (int k = 0; k < p.Slots.Length; k++) if (p.Slots[k] >= 0) old.Slots[k] = p.Slots[k];
        }
        return made;
    }

    private static (int C, int R, int[] Slots)? Parse(string file) =>
        MaterialName().Match(Path.GetFileName(file)) is { Success: true } m
            ? (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), [.. m.Groups[3].Value.Split('_', StringSplitOptions.RemoveEmptyEntries).Take(SurfaceMask.MostPerTile).Select(p => p is "N" or "n" ? -1 : int.Parse(p.AsSpan(1)))])
            : null;

    /// <summary>The places a material names, when it still says the right thing for its tile.</summary>
    private static int? Bits(string material, Tile tile, Dictionary<(int, int), Old> there)
    {
        if (Parse(material) is not { } p || (p.C, p.R) != (tile.C, tile.R) || !there.TryGetValue((p.C, p.R), out var old) || !old.Files.ContainsKey(Path.GetFileName(material))) return null;
        int bits = 0;
        for (int k = 0; k < p.Slots.Length; k++)
        {
            if (p.Slots[k] < 0) continue;
            if (tile.Slots.ElementAtOrDefault(k) != p.Slots[k] || k >= tile.Slots.Length) return null;
            bits |= 1 << k;
        }
        return bits;
    }

    /// <summary>The surfaces of a mask tile that is there, or null when it cannot be read.</summary>
    private static byte[]? ReadMask(string file, int size, int[] slots)
    {
        try
        {
            if (ReadPicture(file) is not { } p || p.Width != size || p.Height != size) return null;
            var made = new byte[size * size];
            for (int i = 0; i < made.Length; i++) made[i] = (byte)Math.Max(0, slots.ElementAtOrDefault(SurfaceMaskReader.PlaceOf(p.Rgba.AsSpan(i * 4, 4))));
            return made;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or ArgumentException) { return null; }
    }

    /// <summary>A tile picture: the exact PNG, else the PAA beside it.</summary>
    private static (int Width, int Height, byte[] Rgba)? ReadPicture(string file)
    {
        if (File.Exists(file + ".png"))
        {
            using var png = new MemoryStream(File.ReadAllBytes(file + ".png"));
            return PngReader.ReadRgba(png, Path.GetFileName(file));
        }
        if (!File.Exists(file + ".paa")) return null;
        var paa = PaaImage.Load(file + ".paa");
        if (paa.Format == PaaFormat.Unsupported || paa.Mips.Count == 0) throw new InvalidDataException(Tr("not DXT1 or DXT5"));
        return (paa.Width, paa.Height, BlockColours.Decode(paa.Mips[0], paa.Width, paa.Height, paa.Format == PaaFormat.Dxt1 ? BlockFormat.Bc1 : BlockFormat.Bc3));
    }

    /// <summary>
    /// A satellite tile as it should be: the one there is, or the colours of the surfaces, with the new picture over it.
    /// Null when neither says anything about it.
    /// </summary>
    /// <param name="colour">Gives what was painted since the colour of its surface.</param>
    /// <param name="missing">Called when it had to be made from the colours of the surfaces.</param>
    internal static byte[]? SatelliteTile(TerrainWorld world, PixelSheet? sheet, SurfaceMask? mask, ProjectDrive? drive, TileLayout l, int c, int r, IReadOnlyList<Vector3?> colours, bool colour = false, Action? missing = null)
    {
        int size = l.TileSizePx, x0 = c * l.StepPx - l.OverlapPx / 2, y0 = r * l.StepPx - l.OverlapPx / 2;
        var tile = new Tile { C = c, R = r };
        bool whole = sheet?.Covers(x0, y0, size, size) == true;
        var picture = whole ? new byte[size * size * 4] : drive is null ? null : ReadSatellite(world, drive, c, r, size);
        bool made = picture is null; // from the surfaces as they are painted
        if (made)
        {
            if (mask is null) return null;
            missing?.Invoke();
            picture = Plain(mask, tile, colours);
        }
        sheet?.Lay(x0, y0, size, size, picture!);
        if (colour && mask is not null && (!made || sheet is not null)) Colour(mask, x0, y0, size, picture!, colours);
        return picture;
    }

    private static byte[]? ReadSatellite(TerrainWorld world, ProjectDrive drive, int c, int r, int size)
    {
        if (world.Satellite is not { } set || c >= set.Columns || r >= set.Rows || set.SatellitePaths[c, r] is not { } path) return null;
        return ReadPicture(Path.ChangeExtension(drive.Resolve(path), null)) is { } p && p.Width == size && p.Height == size ? p.Rgba : null;
    }

    // ---- One tile ----

    /// <summary>The surfaces of a tile with its overlap; beyond the edge of the terrain the outermost ones go on.</summary>
    private static byte[] Cut(SurfaceMask mask, int c, int r)
    {
        var l = mask.Tiles;
        var made = new byte[l.TileSizePx * l.TileSizePx];
        int x0 = c * l.StepPx - l.OverlapPx / 2, y0 = r * l.StepPx - l.OverlapPx / 2;
        for (int y = 0; y < l.TileSizePx; y++)
        {
            int sy = Math.Clamp(y0 + y, 0, mask.Size - 1);
            for (int x = 0; x < l.TileSizePx; x++) made[x + y * l.TileSizePx] = mask[Math.Clamp(x0 + x, 0, mask.Size - 1), sy];
        }
        return made;
    }

    /// <summary>
    /// The game has six places. When a tile holds more surfaces, those that lie only in its overlap give way first, which
    /// nobody sees, for the neighbour draws that ground; then the rarest, which is told.
    /// </summary>
    private static void Fit(SurfaceMask mask, Tile tile, int[] counts, ConcurrentBag<string> swapped)
    {
        var want = tile.Ground;
        int over = counts.Count(n => n > 0) - SurfaceMask.MostPerTile;
        if (over <= 0) return;
        var l = mask.Tiles;
        int a = l.OverlapPx / 2, b = a + l.StepPx;
        var inner = new int[256];
        for (int y = a; y < b; y++) for (int x = a; x < b; x++) inner[want[x + y * l.TileSizePx]]++;
        var leave = Enumerable.Range(0, 256).Where(s => counts[s] > 0).OrderBy(s => inner[s] > 0).ThenBy(s => inner[s]).ThenBy(s => counts[s]).ThenBy(s => s).Take(over).ToHashSet();
        foreach (int s in leave.Where(s => inner[s] > 0))
            swapped.Add(Tr($"Tile {tile.C}, {tile.R} holds more than {SurfaceMask.MostPerTile} surfaces: {inner[s] * mask.Resolution * mask.Resolution:0} m² of {mask.Surfaces[s].Name} became what lies beside."));
        // The neighbours grow over them, pixel by pixel.
        while (true)
        {
            var set = new List<(int At, byte To)>();
            for (int y = 0; y < l.TileSizePx; y++)
                for (int x = 0; x < l.TileSizePx; x++)
                {
                    int i = x + y * l.TileSizePx;
                    if (!leave.Contains(want[i])) continue;
                    if (x > 0 && !leave.Contains(want[i - 1])) set.Add((i, want[i - 1]));
                    else if (x < l.TileSizePx - 1 && !leave.Contains(want[i + 1])) set.Add((i, want[i + 1]));
                    else if (y > 0 && !leave.Contains(want[i - l.TileSizePx])) set.Add((i, want[i - l.TileSizePx]));
                    else if (y < l.TileSizePx - 1 && !leave.Contains(want[i + l.TileSizePx])) set.Add((i, want[i + l.TileSizePx]));
                }
            if (set.Count == 0) break;
            foreach (var (at, to) in set) { counts[want[at]]--; counts[to]++; want[at] = to; }
        }
    }

    /// <summary>Which surface has which place. Surfaces keep the place they have; new ones take the first that is free.</summary>
    private static int[] Assign(int[] counts, int[]? old)
    {
        var made = new List<int>(old ?? []);
        for (int k = 0; k < made.Count; k++) if (made[k] >= 0 && counts[made[k]] == 0) made[k] = -1;
        foreach (int s in Enumerable.Range(0, 256).Where(s => counts[s] > 0 && !made.Contains(s)).OrderByDescending(s => counts[s]).ThenBy(s => s))
        {
            int free = made.IndexOf(-1);
            if (free < 0) made.Add(s);
            else made[free] = s;
        }
        while (made.Count > 1 && made[^1] < 0) made.RemoveAt(made.Count - 1);
        return [.. made];
    }

    /// <summary>The mask tile in the colours of its places.</summary>
    private static byte[] Paint(byte[] cut, int[] slots, int size)
    {
        var place = new byte[256];
        for (int k = 0; k < slots.Length; k++) if (slots[k] >= 0) place[slots[k]] = (byte)k;
        var rgba = new byte[size * size * 4];
        bool half = false, clear = false;
        for (int i = 0; i < cut.Length; i++)
        {
            int k = place[cut[i]];
            half |= k == 4; clear |= k == 5;
            (rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2], rgba[i * 4 + 3]) = Places[k];
        }
        if (half) SpreadAlpha(4);
        if (clear) SpreadAlpha(5);
        return rgba;

        void SpreadAlpha(int of)
        {
            // Within a square around each such pixel: along the rows first, then down the columns.
            var near = new bool[cut.Length];
            for (int y = 0; y < size; y++)
                for (int x = 0, last = -999; x < size + Spread; x++)
                {
                    if (x < size && place[cut[x + y * size]] == of) last = x;
                    int at = x - Spread;
                    if (at >= 0 && last >= at - Spread) near[at + y * size] = true;
                }
            for (int x = 0; x < size; x++)
                for (int y = 0, last = -999; y < size + Spread; y++)
                {
                    if (y < size && near[x + y * size]) last = y;
                    int at = y - Spread;
                    if (at < 0 || last < at - Spread) continue;
                    int i = x + at * size;
                    // The three places without blue are told by their colour alone.
                    if (place[cut[i]] < 3 && rgba[i * 4 + 3] == 255) rgba[i * 4 + 3] = Places[of].A;
                }
        }
    }

    /// <summary>Gives what was painted, and the satellite tile does not show yet, the colour of its surface. The light and dark spots stay.</summary>
    internal static void Colour(SurfaceMask mask, int x0, int y0, int size, byte[] rgba, IReadOnlyList<Vector3?> colours)
    {
        int coarse = 32, m = size / coarse;
        static float Grey(byte[] p, int i) => p[i] * 0.3f + p[i + 1] * 0.6f + p[i + 2] * 0.1f;
        var mean = new float[m * m];
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++) mean[x / coarse + y / coarse * m] += Grey(rgba, (x + y * size) * 4) / (coarse * coarse);
        float Around(int x, int y)
        {
            float u = Math.Clamp((x + 0.5f) / coarse - 0.5f, 0, m - 1), v = Math.Clamp((y + 0.5f) / coarse - 0.5f, 0, m - 1);
            int i = Math.Min((int)u, Math.Max(0, m - 2)), j = Math.Min((int)v, Math.Max(0, m - 2)), i1 = Math.Min(i + 1, m - 1), j1 = Math.Min(j + 1, m - 1);
            return float.Lerp(float.Lerp(mean[i + j * m], mean[i1 + j * m], u - i), float.Lerp(mean[i + j1 * m], mean[i1 + j1 * m], u - i), v - j);
        }
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int mx = Math.Clamp(x0 + x, 0, mask.Size - 1), my = Math.Clamp(y0 + y, 0, mask.Size - 1);
                Vector3 sum = default;
                float weight = 0;
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        int px = Math.Clamp(mx + i, 0, mask.Size - 1), py = Math.Clamp(my + j, 0, mask.Size - 1);
                        byte s = mask[px, py];
                        if (s == mask.Shown(px, py) || colours.ElementAtOrDefault(s) is not { } colour) continue;
                        float w = (2 - Math.Abs(i)) * (2 - Math.Abs(j)) / 16f;
                        sum += colour * w;
                        weight += w;
                    }
                if (weight == 0) continue;
                int at = (x + y * size) * 4;
                float spots = Math.Clamp(Grey(rgba, at) / Math.Max(Around(x, y), 5), 0.65f, 1.45f);
                sum *= 255 * spots / weight;
                rgba[at] = Mix(rgba[at], sum.X);
                rgba[at + 1] = Mix(rgba[at + 1], sum.Y);
                rgba[at + 2] = Mix(rgba[at + 2], sum.Z);
                byte Mix(byte was, float to) => (byte)Math.Clamp(MathF.Round(was + (to - was) * weight), 0, 255);
            }
    }

    /// <summary>A satellite tile for a terrain that has none: the colours of the surfaces, with softly lighter and darker ground.</summary>
    private static byte[] Plain(SurfaceMask mask, Tile tile, IReadOnlyList<Vector3?> colours)
    {
        var l = mask.Tiles;
        int size = l.TileSizePx, x0 = tile.C * l.StepPx - l.OverlapPx / 2, y0 = tile.R * l.StepPx - l.OverlapPx / 2;
        var rgba = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int mx = Math.Clamp(x0 + x, 0, mask.Size - 1), my = Math.Clamp(y0 + y, 0, mask.Size - 1);
                Vector3 sum = default;
                for (int j = -1; j <= 1; j++)
                    for (int i = -1; i <= 1; i++)
                    {
                        byte s = mask[Math.Clamp(mx + i, 0, mask.Size - 1), Math.Clamp(my + j, 0, mask.Size - 1)];
                        sum += (colours.ElementAtOrDefault(s) ?? new Vector3(0.35f, 0.33f, 0.25f)) * ((2 - Math.Abs(i)) * (2 - Math.Abs(j)) / 16f);
                    }
                float wx = mx * mask.Resolution, wy = my * mask.Resolution;
                sum *= 255 * (1 + 0.10f * (Noise(wx / 60, wy / 60) - 0.5f) + 0.12f * (Noise(wx / 11, wy / 11) - 0.5f) + 0.08f * (Noise(wx / 3, wy / 3) - 0.5f));
                int at = (x + y * size) * 4;
                (rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]) = ((byte)Math.Clamp(sum.X, 0, 255), (byte)Math.Clamp(sum.Y, 0, 255), (byte)Math.Clamp(sum.Z, 0, 255), 255);
            }
        return rgba;
    }

    internal static float Noise(float x, float y)
    {
        int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y);
        float u = x - i, v = y - j;
        (u, v) = (u * u * (3 - 2 * u), v * v * (3 - 2 * v));
        static float At(int a, int b)
        {
            uint h = (uint)(a * 374761393 + b * 668265263);
            h = (h ^ h >> 13) * 1274126177;
            return ((h ^ h >> 16) & 0xFFFF) / 65535f;
        }
        return float.Lerp(float.Lerp(At(i, j), At(i + 1, j), u), float.Lerp(At(i, j + 1), At(i + 1, j + 1), u), v);
    }

    // ---- Materials ----

    /// <summary>How a surface looks close up: its relief, its picture, and how often both repeat in a ground cell.</summary>
    internal sealed record SurfaceLook(string? Relief, string? Picture, double Repeat);

    private static SurfaceLook Look(GroundSurface s, ProjectDrive drive)
    {
        if (s.Material is { } material && drive.Exists(material))
        {
            try
            {
                var root = ConfigParser.Parse(File.ReadAllText(drive.Resolve(material)));
                var picture = root.Class("Stage2")?.GetString("texture")?.TrimStart('\\');
                if (picture is not null)
                    return new(root.Class("Stage1")?.GetString("texture")?.TrimStart('\\') ?? SurfaceMaskFiles.ReliefOf(picture, drive), picture, root.Class("Stage2")?.Class("uvTransform")?.GetNumbers("aside") is [> 0 and var repeat, ..] ? repeat : 10);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or FormatException) { }
        }
        return new(s.Texture is null ? null : SurfaceMaskFiles.ReliefOf(s.Texture, drive), s.Texture, 10);
    }

    /// <summary>The kind of picture the materials name: Terrain Builder's name the PNG, those of other tools the PAA.</summary>
    private static string Extension(TerrainWorld world, Tile tile) =>
        world.Satellite is { } s && tile.C < s.Columns && tile.R < s.Rows && s.SatellitePaths[tile.C, tile.R] is { } path ? Path.GetExtension(path).ToLowerInvariant() : ".png";

    private static string Material(SurfaceMask mask, Tile tile, string name, string gamePath, string extension, List<SurfaceLook> looks)
    {
        var l = mask.Tiles;
        double size = l.TileSizePx * (double)mask.Resolution, west = (tile.C * l.StepPx - l.OverlapPx / 2.0) * mask.Resolution, north = (mask.Size - tile.R * l.StepPx + l.OverlapPx / 2.0) * mask.Resolution;
        static string F(double v) => ((float)v).ToString("G8", CultureInfo.InvariantCulture).Replace("E", "e");
        var path = gamePath.ToLowerInvariant();
        var slots = Parse(name)!.Value.Slots;
        double repeat = slots.Where(s => s >= 0).Select(s => looks[s].Repeat).DefaultIfEmpty(10).First();
        var t = new StringBuilder(2400);
        t.Append("ambient[]={0.89999998,0.89999998,0.89999998,1};\r\ndiffuse[]={0.89999998,0.89999998,0.89999998,1};\r\nforcedDiffuse[]={0.02,0.02,0.02,1};\r\nemmisive[]={0,0,0,0};\r\nspecular[]={0,0,0,0};\r\nspecularPower=0;\r\n");
        Stage(0, $"{path}\\s_{tile.Id}_lco{extension}", 3);
        Stage(1, $"{path}\\m_{tile.Id}_lca{extension}", 4);
        var place = $"\t\taside[]={{{F(1 / size)},0,0}};\r\n\t\tup[]={{0,0,{F(1 / size)}}};\r\n\t\tdir[]={{0,{F(-1 / size)},0}};\r\n\t\tpos[]={{{F(west == 0 ? 0 : -west / size)},{F(north / size)},0}};\r\n";
        Gen(3, "worldPos", place);
        Gen(4, "worldPos", place);
        Gen(0, "tex", Times(1));
        Gen(1, "tex", Times(repeat));
        Gen(2, "tex", Times(repeat));
        t.Append("PixelShaderID=\"TerrainX\";\r\nVertexShaderID=\"Terrain\";\r\n");
        Stage(2, "#(rgb,1,1,1)color(0.5,0.5,0.5,1,cdt)", 0);
        for (int k = 0; k < slots.Length; k++)
        {
            Stage(3 + 2 * k, slots[k] < 0 ? "" : looks[slots[k]].Relief ?? "", 1);
            Stage(4 + 2 * k, slots[k] < 0 ? "" : looks[slots[k]].Picture ?? "", 2);
        }
        return t.ToString();

        void Stage(int n, string texture, int gen) => t.Append($"class Stage{n}\r\n{{\r\n\ttexture=\"{texture}\";\r\n\ttexGen={gen};\r\n}};\r\n");
        void Gen(int n, string source, string transform) => t.Append($"class TexGen{n}\r\n{{\r\n\tuvSource=\"{source}\";\r\n\tclass uvTransform\r\n\t{{\r\n{transform}\t}};\r\n}};\r\n");
        static string Times(double v) => $"\t\taside[]={{{F(v)},0,0}};\r\n\t\tup[]={{0,{F(v)},0}};\r\n\t\tdir[]={{0,0,{F(v)}}};\r\n\t\tpos[]={{0,0,0}};\r\n";
    }
}
