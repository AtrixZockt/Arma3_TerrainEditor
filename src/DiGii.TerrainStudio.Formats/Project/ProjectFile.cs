using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using DiGii.TerrainStudio.Areas;
using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Prefabs;
using DiGii.TerrainStudio.Rivers;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Zones;
using Microsoft.Data.Sqlite;

namespace DiGii.TerrainStudio.Formats.Project;

/// <summary>Settings of a project that are not terrain data, stored as JSON in the project file.</summary>
public sealed record ProjectHeader
{
    public string Name { get; init; } = "";
    public string? AddonPath { get; init; }
    public string? LayersFolder { get; init; }
    public string? ProjectDrive { get; init; }
    public string? SourcePath { get; init; }
    public string? SourceFormat { get; init; }
    public Mapframe Mapframe { get; init; } = new();
    public int SamplesX { get; init; }
    public int SamplesZ { get; init; }
    public float CellSize { get; init; }
    public string? HeightSource { get; init; }
    public GameSettings? Game { get; init; }

    /// <summary>The plants on the ground, as far as they are not the game's.</summary>
    public PlantSettings? Plants { get; init; }

    /// <summary>What the ground materials were made from; folders beside the project without the way there.</summary>
    public IReadOnlyList<GroundMaterial>? Materials { get; init; }

    /// <summary>The project keeps the roads; else they are those of roads.shp.</summary>
    public bool OwnRoads { get; init; }
    public string? RoadsPrint { get; init; }

    /// <summary>The names on the map, and those the terrain's config had when it was last read or written.</summary>
    public IReadOnlyList<PlaceName> Places { get; init; } = [];
    public IReadOnlyList<PlaceName>? FilePlaces { get; init; }

    /// <summary>The airfields, the main one first, and those the terrain's config had when it was last read or written.</summary>
    public IReadOnlyList<Airfield>? Airfields { get; init; }
    public IReadOnlyList<Airfield>? FileAirfields { get; init; }

    /// <summary>The folders of the layer list, empty ones too.</summary>
    public IReadOnlyList<string>? Folders { get; init; }

    /// <summary>The colours painted on the satellite picture.</summary>
    public IReadOnlyList<string>? PictureColours { get; init; }

    /// <summary>Selections and camera views kept under names.</summary>
    public IReadOnlyList<PackedSelection>? Selections { get; init; }
    public IReadOnlyList<SavedView>? Views { get; init; }

    /// <summary>What to tell about reading it. Not part of the file.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public List<string> Notes { get; } = new();
}

/// <summary>A saved selection with its ids in ascending order, each as what it is above the one before, compressed.</summary>
public sealed record PackedSelection(string Name, byte[] Ids)
{
    public static PackedSelection Of(SavedSelection s)
    {
        var ids = s.Ids.Order().ToArray();
        for (int i = ids.Length - 1; i > 0; i--) ids[i] -= ids[i - 1];
        using var into = new MemoryStream();
        using (var z = new DeflateStream(into, CompressionLevel.Optimal)) z.Write(MemoryMarshal.AsBytes(ids.AsSpan()));
        return new(s.Name, into.ToArray());
    }

    public SavedSelection Unpacked()
    {
        using var from = new DeflateStream(new MemoryStream(Ids), CompressionMode.Decompress);
        using var all = new MemoryStream();
        from.CopyTo(all);
        var ids = MemoryMarshal.Cast<byte, int>(all.ToArray()).ToArray();
        for (int i = 1; i < ids.Length; i++) ids[i] += ids[i - 1];
        return new(Name, ids);
    }
}

/// <summary>
/// A Terrain Studio project: one SQLite file (<c>.dtsproj</c>) with the settings, the imported heights in
/// compressed 256 x 256 tiles, the height layers over them, the surface grid, what was painted on the surface mask, the model list, the object layers, the template
/// libraries (path, plus a copy for when the file is gone), the linked prefabs with the versions they follow, the filled areas with what lay under them and every object as the WRP stores it.
/// Format 1 (no layers, no libraries), 2 (no zones), 3 (no ignored findings), 4 (libraries only as in their files)
/// 5 (no height layers), 6 (no mask), 7 (nothing written into the satellite tiles), 8 (no new satellite picture), 9 (no roads), 10 (no lines) 11 (names only in the config), 13 (nothing painted on the satellite picture) 14 (no filled areas) 15 (no plants on the ground) and 16 (no rivers) still open.
/// Saving writes a new file next to the old one and swaps it in, so a crash never leaves half a project.
/// </summary>
public static class ProjectFile
{
    public const string Extension = ".dtsproj";
    public const int FormatVersion = 17;
    private const int ApplicationId = 0x44545331; // "DTS1"
    private const int Tile = 256;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static void Save(string path, TerrainWorld world, string? projectDrive)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".saving";
        if (File.Exists(temp)) File.Delete(temp);

        using (var db = Open(temp, create: true))
        {
            Exec(db, $"PRAGMA application_id = {ApplicationId}; PRAGMA user_version = {FormatVersion}; PRAGMA journal_mode = OFF; PRAGMA synchronous = OFF;");
            Exec(db, """
                CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);
                CREATE TABLE height_tiles(tx INTEGER NOT NULL, tz INTEGER NOT NULL, data BLOB NOT NULL, PRIMARY KEY(tx, tz)) WITHOUT ROWID;
                CREATE TABLE height_layers(id INTEGER PRIMARY KEY, content TEXT NOT NULL);
                CREATE TABLE height_layer_tiles(layer INTEGER NOT NULL, tile INTEGER NOT NULL, data BLOB NOT NULL, PRIMARY KEY(layer, tile)) WITHOUT ROWID;
                CREATE TABLE surface(id INTEGER PRIMARY KEY, cells_x INTEGER NOT NULL, cells_z INTEGER NOT NULL, cell_size REAL NOT NULL, names TEXT NOT NULL, data BLOB NOT NULL);
                CREATE TABLE mask(id INTEGER PRIMARY KEY, content TEXT NOT NULL, data BLOB);
                CREATE TABLE mask_painted(block INTEGER PRIMARY KEY, data BLOB NOT NULL);
                CREATE TABLE mask_shown(block INTEGER PRIMARY KEY, data BLOB NOT NULL);
                CREATE TABLE satellite(id INTEGER PRIMARY KEY, content TEXT NOT NULL);
                CREATE TABLE satellite_blocks(block INTEGER PRIMARY KEY, data BLOB NOT NULL);
                CREATE TABLE satellite_under(block INTEGER PRIMARY KEY, painted INTEGER NOT NULL, data BLOB NOT NULL);
                CREATE TABLE models(id INTEGER PRIMARY KEY, path TEXT NOT NULL);
                CREATE TABLE layers(id INTEGER PRIMARY KEY, name TEXT NOT NULL, visible INTEGER NOT NULL, locked INTEGER NOT NULL, priority INTEGER NOT NULL, folder TEXT);
                CREATE TABLE libraries(id INTEGER PRIMARY KEY, path TEXT, content TEXT NOT NULL, file TEXT);
                CREATE TABLE zones(id INTEGER PRIMARY KEY, points BLOB NOT NULL, content TEXT NOT NULL);
                CREATE TABLE lines(id INTEGER PRIMARY KEY, points BLOB NOT NULL, content TEXT NOT NULL);
                CREATE TABLE areas(id INTEGER PRIMARY KEY, points BLOB NOT NULL, content TEXT NOT NULL);
                CREATE TABLE area_ground(area INTEGER NOT NULL, tile INTEGER NOT NULL, data BLOB NOT NULL, PRIMARY KEY(area, tile)) WITHOUT ROWID;
                CREATE TABLE area_paint(area INTEGER NOT NULL, block INTEGER NOT NULL, data BLOB NOT NULL, PRIMARY KEY(area, block)) WITHOUT ROWID;
                CREATE TABLE rivers(id INTEGER PRIMARY KEY, points BLOB NOT NULL, content TEXT NOT NULL);
                CREATE TABLE river_paint(river INTEGER NOT NULL, block INTEGER NOT NULL, data BLOB NOT NULL, PRIMARY KEY(river, block)) WITHOUT ROWID;
                CREATE TABLE river_cleared(river INTEGER NOT NULL, object_id INTEGER NOT NULL, model INTEGER NOT NULL, transform BLOB NOT NULL, layer INTEGER NOT NULL, zone INTEGER NOT NULL, above REAL NOT NULL, PRIMARY KEY(river, object_id)) WITHOUT ROWID;
                CREATE TABLE roads(id INTEGER PRIMARY KEY, points BLOB NOT NULL, content TEXT NOT NULL);
                CREATE TABLE road_types(id INTEGER PRIMARY KEY, content TEXT NOT NULL);
                CREATE TABLE ignored(object_id INTEGER NOT NULL, kind TEXT NOT NULL, PRIMARY KEY(object_id, kind)) WITHOUT ROWID;
                CREATE TABLE objects(object_id INTEGER NOT NULL, model INTEGER NOT NULL, transform BLOB NOT NULL, layer INTEGER NOT NULL, zone INTEGER NOT NULL DEFAULT 0);
                CREATE TABLE prefab_versions(id INTEGER PRIMARY KEY, content TEXT NOT NULL);
                CREATE TABLE placed_prefabs(id INTEGER PRIMARY KEY, version INTEGER NOT NULL, own TEXT NOT NULL, left_at TEXT);
                CREATE TABLE prefab_objects(object_id INTEGER PRIMARY KEY, placed INTEGER NOT NULL, part INTEGER NOT NULL);
                """);
            using var tx = db.BeginTransaction();

            var hf = world.Heights;
            var header = new ProjectHeader
            {
                Name = world.Name, AddonPath = world.AddonPath, LayersFolder = world.LayersFolder, ProjectDrive = projectDrive,
                SourcePath = world.SourcePath, SourceFormat = world.SourceFormat, Mapframe = world.Mapframe,
                SamplesX = hf.SamplesX, SamplesZ = hf.SamplesZ, CellSize = hf.CellSize, HeightSource = world.HeightSource, Game = world.Game, Plants = world.Plants,
                Materials = world.Materials.Count == 0 ? null : [.. world.Materials.Select(m => m with { Folder = Beside(path, m.Folder) })],
                OwnRoads = world.RoadsAreOwn, RoadsPrint = world.RoadsPrint, Places = world.Places, FilePlaces = world.FilePlaces, Airfields = world.Airfields.Count > 0 ? world.Airfields : null, FileAirfields = world.FileAirfields, Folders = world.Folders, PictureColours = world.PictureColours,
                Selections = world.SavedSelections.Count > 0 ? [.. world.SavedSelections.Select(PackedSelection.Of)] : null, Views = world.SavedViews.Count > 0 ? world.SavedViews : null,
            };
            using (var cmd = Command(db, tx, "INSERT INTO meta(key, value) VALUES($k, $v)", "$k", "$v"))
            {
                void Meta(string k, string v) { cmd.Parameters[0].Value = k; cmd.Parameters[1].Value = v; cmd.ExecuteNonQuery(); }
                Meta("format", "DiGii Terrain Studio project");
                Meta("version", FormatVersion.ToString());
                Meta("saved", DateTime.UtcNow.ToString("O"));
                Meta("terrain", JsonSerializer.Serialize(header, Json));
            }

            using (var cmd = Command(db, tx, "INSERT INTO height_tiles(tx, tz, data) VALUES($x, $z, $d)", "$x", "$z", "$d"))
            {
                var tiles = new List<(int X, int Z)>();
                for (int tz = 0; tz * Tile < hf.SamplesZ; tz++)
                    for (int tx2 = 0; tx2 * Tile < hf.SamplesX; tx2++)
                        tiles.Add((tx2, tz));
                var blobs = new byte[tiles.Count][];
                Parallel.For(0, tiles.Count, k => blobs[k] = PackTile(world.BaseHeights is { } b ? b : hf.Heights, hf.SamplesX, hf.SamplesZ, tiles[k].X, tiles[k].Z));
                for (int k = 0; k < tiles.Count; k++)
                {
                    cmd.Parameters[0].Value = tiles[k].X;
                    cmd.Parameters[1].Value = tiles[k].Z;
                    cmd.Parameters[2].Value = blobs[k];
                    cmd.ExecuteNonQuery();
                }
            }

            using (var layer = Command(db, tx, "INSERT INTO height_layers(id, content) VALUES($i, $c)", "$i", "$c"))
            using (var cmd = Command(db, tx, "INSERT INTO height_layer_tiles(layer, tile, data) VALUES($l, $t, $d)", "$l", "$t", "$d"))
                for (int i = 0; i < world.HeightLayers.Count; i++)
                {
                    var l = world.HeightLayers[i];
                    layer.Parameters[0].Value = i; // their order, the lowest first; the layer's own id is in the content
                    layer.Parameters[1].Value = JsonSerializer.Serialize(new HeightLayerHeader(l.Id, l.Name, l.Visible, l.Locked, l.Strength, l.OfRoads, l.OfRivers), Json);
                    layer.ExecuteNonQuery();
                    var parts = l.Tiles.ToArray();
                    var blobs = new byte[parts.Length][];
                    Parallel.For(0, parts.Length, k => blobs[k] = Pack([.. parts[k].Value.Keep, .. parts[k].Value.Add]));
                    for (int k = 0; k < parts.Length; k++)
                    {
                        cmd.Parameters[0].Value = i;
                        cmd.Parameters[1].Value = parts[k].Key;
                        cmd.Parameters[2].Value = blobs[k];
                        cmd.ExecuteNonQuery();
                    }
                }

            if (world.Surfaces is { } s)
            {
                using var cmd = Command(db, tx, "INSERT INTO surface(id, cells_x, cells_z, cell_size, names, data) VALUES(0, $x, $z, $c, $n, $d)", "$x", "$z", "$c", "$n", "$d");
                cmd.Parameters[0].Value = s.CellsX;
                cmd.Parameters[1].Value = s.CellsZ;
                cmd.Parameters[2].Value = s.CellSize;
                cmd.Parameters[3].Value = JsonSerializer.Serialize(s.MaterialNames);
                cmd.Parameters[4].Value = Deflate(MemoryMarshal.AsBytes(s.MaterialIndex.AsSpan()));
                cmd.ExecuteNonQuery();
            }

            // A mask that was not read this time is kept as it came.
            if ((world.Mask is { NeedsSaving: true } painted ? painted.Saved() : world.Mask is null ? world.SavedMask : null) is { } mask)
            {
                using (var cmd = Command(db, tx, "INSERT INTO mask(id, content, data) VALUES(0, $c, $d)", "$c", "$d"))
                {
                    cmd.Parameters[0].Value = JsonSerializer.Serialize(new MaskHeader(mask.Size, mask.Resolution, mask.Tiles.TileSizePx, mask.Tiles.OverlapPx, mask.Tiles.StepPx, mask.Tiles.Count, mask.Source, mask.Surfaces, mask.ShownFiles), Json);
                    cmd.Parameters[1].Value = mask.Pixels is { } pixels ? Deflate(pixels) : DBNull.Value;
                    cmd.ExecuteNonQuery();
                }
                foreach (var (table, blocks) in new[] { ("mask_painted", mask.Painted), ("mask_shown", mask.Shown ?? new Dictionary<int, byte[]>()) })
                {
                    using var cmd = Command(db, tx, $"INSERT INTO {table}(block, data) VALUES($b, $d)", "$b", "$d");
                    foreach (var (block, data) in blocks)
                    {
                        cmd.Parameters[0].Value = block;
                        cmd.Parameters[1].Value = Deflate(data);
                        cmd.ExecuteNonQuery();
                    }
                }
            }

            // A satellite picture made or painted here, until the terrain's tiles hold it, and what was under the painting.
            if (world.NewSatellite is { } picture && (picture.Sheet ?? picture.Under) is { } any)
            {
                var l = picture.Tiles;
                using (var cmd = Command(db, tx, "INSERT INTO satellite(id, content) VALUES(0, $c)", "$c"))
                {
                    cmd.Parameters[0].Value = JsonSerializer.Serialize(new PictureHeader(any.Width, picture.Resolution, l.TileSizePx, l.OverlapPx, l.StepPx, l.Count), Json);
                    cmd.ExecuteNonQuery();
                }
                using var blocks = Command(db, tx, "INSERT INTO satellite_blocks(block, data) VALUES($b, $d)", "$b", "$d");
                foreach (int block in picture.Sheet?.Blocks.Order() ?? Enumerable.Empty<int>())
                {
                    blocks.Parameters[0].Value = block;
                    blocks.Parameters[1].Value = picture.Sheet!.Packed(block);
                    blocks.ExecuteNonQuery();
                }
                using var under = Command(db, tx, "INSERT INTO satellite_under(block, painted, data) VALUES($b, $n, $d)", "$b", "$n", "$d");
                foreach (int block in picture.Under?.Blocks.Order() ?? Enumerable.Empty<int>())
                {
                    under.Parameters[0].Value = block;
                    under.Parameters[1].Value = picture.Painted.GetValueOrDefault(block);
                    under.Parameters[2].Value = picture.Under!.Packed(block);
                    under.ExecuteNonQuery();
                }
            }

            using (var cmd = Command(db, tx, "INSERT INTO models(id, path) VALUES($i, $p)", "$i", "$p"))
                for (int i = 0; i < world.Models.Count; i++)
                {
                    cmd.Parameters[0].Value = i;
                    cmd.Parameters[1].Value = world.Models[i].Path;
                    cmd.ExecuteNonQuery();
                }

            using (var cmd = Command(db, tx, "INSERT INTO layers(id, name, visible, locked, priority, folder) VALUES($i, $n, $v, $l, $p, $f)", "$i", "$n", "$v", "$l", "$p", "$f"))
                for (int i = 0; i < world.Layers.Count; i++)
                {
                    var l = world.Layers[i];
                    cmd.Parameters[0].Value = i;
                    cmd.Parameters[1].Value = l.Name;
                    cmd.Parameters[2].Value = l.Visible ? 1 : 0;
                    cmd.Parameters[3].Value = l.Locked ? 1 : 0;
                    cmd.Parameters[4].Value = l.Priority;
                    cmd.Parameters[5].Value = (object?)l.Folder ?? DBNull.Value;
                    cmd.ExecuteNonQuery();
                }

            using (var cmd = Command(db, tx, "INSERT INTO libraries(id, path, content, file) VALUES($i, $p, $c, $f)", "$i", "$p", "$c", "$f"))
                for (int i = 0; i < world.Libraries.Count; i++)
                {
                    var lib = world.Libraries[i];
                    cmd.Parameters[0].Value = i;
                    cmd.Parameters[1].Value = (object?)lib.Path ?? DBNull.Value;
                    cmd.Parameters[2].Value = TmlFile.Write(lib);
                    cmd.Parameters[3].Value = lib.Path is { } file && world.LibraryFiles.TryGetValue(file, out var print) ? print : DBNull.Value;
                    cmd.ExecuteNonQuery();
                }

            using (var cmd = Command(db, tx, "INSERT INTO zones(id, points, content) VALUES($i, $p, $c)", "$i", "$p", "$c"))
                for (int i = 0; i < world.Zones.Count; i++)
                {
                    cmd.Parameters[0].Value = i; // their order; the zone's own id is in the content
                    cmd.Parameters[1].Value = MemoryMarshal.AsBytes(world.Zones[i].Points.AsSpan()).ToArray();
                    cmd.Parameters[2].Value = JsonSerializer.Serialize(world.Zones[i], Json);
                    cmd.ExecuteNonQuery();
                }

            using (var cmd = Command(db, tx, "INSERT INTO lines(id, points, content) VALUES($i, $p, $c)", "$i", "$p", "$c"))
                for (int i = 0; i < world.Lines.Count; i++)
                {
                    cmd.Parameters[0].Value = i;
                    cmd.Parameters[1].Value = MemoryMarshal.AsBytes(world.Lines[i].Points.AsSpan()).ToArray();
                    cmd.Parameters[2].Value = JsonSerializer.Serialize(world.Lines[i], Json);
                    cmd.ExecuteNonQuery();
                }

            SaveAreas(db, tx, world);
            SaveRivers(db, tx, world);

            if (world.RoadsAreOwn)
            {
                using var cmd = Command(db, tx, "INSERT INTO roads(id, points, content) VALUES($i, $p, $c)", "$i", "$p", "$c");
                for (int i = 0; i < world.RoadList.Count; i++)
                {
                    var r = world.RoadList[i];
                    cmd.Parameters[0].Value = i; // their order; the road's own id is in the content
                    cmd.Parameters[1].Value = MemoryMarshal.AsBytes(r.Points.AsSpan()).ToArray();
                    cmd.Parameters[2].Value = JsonSerializer.Serialize(new RoadHeader(r.Id, r.Name, r.Type, r.Order, r.Smooth, r.Fit, r.Bed, r.Clear, r.Beside, r.Paint, r.PaintBeside), Json);
                    cmd.ExecuteNonQuery();
                }
            }
            if (world.HasOwnRoadTypes)
            {
                using var cmd = Command(db, tx, "INSERT INTO road_types(id, content) VALUES($i, $c)", "$i", "$c");
                foreach (var t in world.RoadTypes.Values)
                {
                    cmd.Parameters[0].Value = t.Id;
                    cmd.Parameters[1].Value = JsonSerializer.Serialize(t, Json);
                    cmd.ExecuteNonQuery();
                }
            }

            using (var cmd = Command(db, tx, "INSERT INTO ignored(object_id, kind) VALUES($i, $k)", "$i", "$k"))
                foreach (var f in world.IgnoredFindings)
                {
                    cmd.Parameters[0].Value = f.ObjectId;
                    cmd.Parameters[1].Value = f.Kind.ToString();
                    cmd.ExecuteNonQuery();
                }

            SavePlacedPrefabs(db, tx, world);

            using (var cmd = Command(db, tx, "INSERT INTO objects(object_id, model, transform, layer, zone) VALUES($i, $m, $t, $l, $z)", "$i", "$m", "$t", "$l", "$z"))
            {
                var buffer = new byte[48];
                cmd.Parameters[2].Value = buffer;
                foreach (var o in world.Objects)
                {
                    if (o.Deleted) continue; // kept only for undo
                    WriteTransform(o.Transform, buffer);
                    cmd.Parameters[0].Value = o.Id;
                    cmd.Parameters[1].Value = o.ModelIndex;
                    cmd.Parameters[3].Value = o.Layer;
                    cmd.Parameters[4].Value = o.Zone;
                    cmd.ExecuteNonQuery();
                }
            }
            tx.Commit();
        }
        File.Move(temp, path, overwrite: true);
    }

    private sealed record StoredPrefab(string Name, string Id, string? Author, ulong? WorkshopId, string? Composition, IReadOnlyList<PrefabItem> Items);

    /// <summary>The linked prefabs with the versions they follow, so the project is whole on a computer that does not have them.</summary>
    private static void SavePlacedPrefabs(SqliteConnection db, SqliteTransaction tx, TerrainWorld world)
    {
        var objects = world.Objects.Where(o => !o.Deleted && o.Group != 0).ToList();
        if (objects.Count == 0) return;
        var there = objects.Select(o => o.Group).ToHashSet();
        var versions = new List<Prefab>();
        using (var cmd = Command(db, tx, "INSERT INTO placed_prefabs(id, version, own, left_at) VALUES($i, $v, $o, $l)", "$i", "$v", "$o", "$l"))
            foreach (var p in world.PlacedPrefabs)
            {
                if (!there.Contains(p.Id)) continue; // gone, kept only for undo
                int v = versions.FindIndex(o => ReferenceEquals(o, p.Of) || o.Id == p.Of.Id && o.Name == p.Of.Name && o.SameItems(p.Of));
                if (v < 0) { v = versions.Count; versions.Add(p.Of); }
                cmd.Parameters[0].Value = p.Id;
                cmd.Parameters[1].Value = v;
                cmd.Parameters[2].Value = JsonSerializer.Serialize(p.Own);
                cmd.Parameters[3].Value = (object?)p.Left ?? DBNull.Value;
                cmd.ExecuteNonQuery();
            }
        using (var cmd = Command(db, tx, "INSERT INTO prefab_versions(id, content) VALUES($i, $c)", "$i", "$c"))
            for (int v = 0; v < versions.Count; v++)
            {
                var p = versions[v];
                cmd.Parameters[0].Value = v;
                cmd.Parameters[1].Value = JsonSerializer.Serialize(new StoredPrefab(p.Name, p.Id, p.Author, p.WorkshopId, p.Composition, p.Items));
                cmd.ExecuteNonQuery();
            }
        using (var cmd = Command(db, tx, "INSERT OR IGNORE INTO prefab_objects(object_id, placed, part) VALUES($i, $p, $n)", "$i", "$p", "$n"))
            foreach (var o in objects)
            {
                cmd.Parameters[0].Value = o.Id;
                cmd.Parameters[1].Value = o.Group;
                cmd.Parameters[2].Value = o.Part;
                cmd.ExecuteNonQuery();
            }
    }

    /// <summary>After the objects were read.</summary>
    private static void LoadPlacedPrefabs(SqliteConnection db, TerrainWorld world)
    {
        if (Convert.ToInt32(Scalar(db, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'prefab_objects'")) == 0) return;
        var versions = new Dictionary<int, Prefab>();
        using (var cmd = new SqliteCommand("SELECT id, content FROM prefab_versions", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                var p = JsonSerializer.Deserialize<StoredPrefab>(r.GetString(1))!;
                versions[r.GetInt32(0)] = new Prefab { Name = p.Name, Id = p.Id, Author = p.Author, WorkshopId = p.WorkshopId, Composition = p.Composition, Items = [.. p.Items] };
            }
        var placed = new List<PlacedPrefab>();
        using (var cmd = new SqliteCommand("SELECT id, version, own, left_at FROM placed_prefabs ORDER BY id", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                if (versions.TryGetValue(r.GetInt32(1), out var of))
                    placed.Add(new PlacedPrefab(r.GetInt32(0), of) { Own = JsonSerializer.Deserialize<PrefabItem[]>(r.GetString(2)) ?? [], Left = r.IsDBNull(3) ? null : r.GetString(3) });
        world.PlacedPrefabs = placed;
        if (placed.Count == 0) return;
        var known = placed.Select(p => p.Id).ToHashSet();
        var parts = new Dictionary<int, (int Group, int Part)>();
        using (var cmd = new SqliteCommand("SELECT object_id, placed, part FROM prefab_objects", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                if (known.Contains(r.GetInt32(1))) parts[r.GetInt32(0)] = (r.GetInt32(1), r.GetInt32(2));
        for (int k = 0; k < world.Objects.Count; k++)
        {
            var o = world.Objects[k];
            if (!parts.TryGetValue(o.Id, out var of)) continue;
            (o.Group, o.Part) = of;
            world.Objects[k] = o;
        }
    }

    /// <summary>A folder below that of the project as the way from there, so both can move together; any other as it is.</summary>
    private static string Beside(string project, string folder)
    {
        var way = Path.GetRelativePath(Path.GetDirectoryName(project)!, folder);
        return Path.IsPathRooted(way) || way.StartsWith("..") ? folder : way;
    }

    /// <summary>Reads a project; the returned world has no model sizes or satellite yet (see TerrainLoader).</summary>
    public static (TerrainWorld World, ProjectHeader Header) Load(string path)
    {
        using var db = Open(path, create: false);
        int app = Convert.ToInt32(Scalar(db, "PRAGMA application_id"));
        int version = Convert.ToInt32(Scalar(db, "PRAGMA user_version"));
        if (app != ApplicationId)
            throw new InvalidDataException(Tr($"{Path.GetFileName(path)} is not a Terrain Studio project."));
        if (version > FormatVersion)
            throw new InvalidDataException(Tr($"{Path.GetFileName(path)} was saved by a newer Terrain Studio (format {version}); update to open it."));

        var json = (string?)Scalar(db, "SELECT value FROM meta WHERE key = 'terrain'") ?? throw new InvalidDataException(Tr("The project has no terrain settings."));
        var header = JsonSerializer.Deserialize<ProjectHeader>(json, Json) ?? throw new InvalidDataException(Tr("The terrain settings cannot be read."));

        var heights = new float[header.SamplesX * header.SamplesZ];
        using (var cmd = new SqliteCommand("SELECT tx, tz, data FROM height_tiles", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                UnpackTile(heights, header.SamplesX, header.SamplesZ, r.GetInt32(0), r.GetInt32(1), (byte[])r[2]);

        var world = new TerrainWorld(header.Name, new HeightField(header.SamplesX, header.SamplesZ, header.CellSize, heights))
        {
            AddonPath = header.AddonPath,
            LayersFolder = header.LayersFolder,
            SourcePath = path,
            SourceFormat = Tr("Terrain Studio project"),
            Mapframe = header.Mapframe,
            HeightSource = header.HeightSource,
            Game = header.Game,
            Plants = header.Plants,
            Materials = [.. (header.Materials ?? []).Select(m => m with { Folder = Path.GetFullPath(m.Folder, Path.GetDirectoryName(Path.GetFullPath(path))!) })],
            Places = header.Places,
            FilePlaces = header.FilePlaces,
            Airfields = header.Airfields ?? [],
            FileAirfields = header.FileAirfields,
        };

        if (version >= 6) LoadHeightLayers(db, world);

        using (var cmd = new SqliteCommand("SELECT cells_x, cells_z, cell_size, names, data FROM surface WHERE id = 0", db))
        using (var r = cmd.ExecuteReader())
            if (r.Read())
            {
                int cx = r.GetInt32(0), cz = r.GetInt32(1);
                var index = new ushort[cx * cz];
                Inflate((byte[])r[4], MemoryMarshal.AsBytes(index.AsSpan()));
                world.Surfaces = new SurfaceGrid(cx, cz, (float)r.GetDouble(2), index, JsonSerializer.Deserialize<string[]>(r.GetString(3)) ?? []);
            }

        if (version >= 7) world.SavedMask = LoadMask(db, version >= 8);
        if (version >= 9) world.NewSatellite = LoadPicture(db, version >= 14);

        using (var cmd = new SqliteCommand("SELECT path FROM models ORDER BY id", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                world.Models.GetOrAdd(r.GetString(0));

        if (version >= 2)
        {
            using (var cmd = new SqliteCommand($"SELECT name, visible, locked, priority, {(version >= 13 ? "folder" : "NULL")} FROM layers ORDER BY id", db))
            using (var r = cmd.ExecuteReader())
            {
                var layers = new List<ObjectLayer>();
                while (r.Read())
                    layers.Add(new ObjectLayer(r.GetString(0)) { Visible = r.GetInt32(1) != 0, Locked = r.GetInt32(2) != 0, Priority = r.GetInt32(3), Folder = r.IsDBNull(4) ? null : r.GetString(4) });
                if (layers.Count > 0)
                {
                    world.Layers.Clear();
                    world.Layers.AddRange(layers);
                    world.Folders = header.Folders ?? [];
                    world.PictureColours = header.PictureColours ?? [];
                    world.SavedSelections = [.. (header.Selections ?? []).Select(s => s.Unpacked())];
                    world.SavedViews = header.Views ?? [];
                }
            }
            using (var cmd = new SqliteCommand($"SELECT path, content, {(version >= 5 ? "file" : "NULL")} FROM libraries ORDER BY id", db))
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                    LoadLibrary(world, r.IsDBNull(0) ? null : r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), header.Notes);
        }

        if (version >= 3)
        {
            using var cmd = new SqliteCommand("SELECT points, content FROM zones ORDER BY id", db);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var zone = JsonSerializer.Deserialize<Zone>(r.GetString(1), Json)!;
                zone.Points = MemoryMarshal.Cast<byte, Vector2>((byte[])r[0]).ToArray();
                zone.Recipe.Clamp();
                foreach (var l in zone.Recipe.Layers) // so a layer that is renamed now stays the one meant
                    l.Target = world.Layers.FirstOrDefault(o => string.Equals(o.Name, l.Into ?? l.Name, StringComparison.OrdinalIgnoreCase));
                world.Zones.Add(zone);
            }
        }

        if (version >= 10) LoadRoads(db, world, header);
        if (version >= 15) LoadAreas(db, world);
        if (version >= 11)
        {
            using var cmd = new SqliteCommand("SELECT points, content FROM lines ORDER BY id", db);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var line = JsonSerializer.Deserialize<ObjectLine>(r.GetString(1), Json)!;
                line = line with { Points = MemoryMarshal.Cast<byte, Vector2>((byte[])r[0]).ToArray(), Recipe = line.Recipe.Clamped() };
                world.Lines.Add(line with { Target = LineWork.TargetOf(world, line) });
            }
        }

        if (version >= 4)
        {
            using var cmd = new SqliteCommand("SELECT object_id, kind FROM ignored", db);
            using var r = cmd.ExecuteReader();
            while (r.Read())
                if (Enum.TryParse<Checks.CheckKind>(r.GetString(1), out var kind)) world.IgnoredFindings.Add(new(r.GetInt32(0), kind));
        }

        int count = Convert.ToInt32(Scalar(db, "SELECT COUNT(*) FROM objects"));
        world.Objects.Capacity = count;
        string select = $"SELECT object_id, model, transform, {(version >= 2 ? "layer" : "0")}, {(version >= 3 ? "zone" : "0")} FROM objects ORDER BY rowid";
        using (var cmd = new SqliteCommand(select, db))
        using (var r = cmd.ExecuteReader())
        {
            var buffer = new byte[48];
            int layers = world.Layers.Count;
            while (r.Read())
            {
                r.GetBytes(2, 0, buffer, 0, 48);
                int layer = r.GetInt32(3);
                world.Objects.Add(new WorldObject(r.GetInt32(0), r.GetInt32(1), ReadTransform(buffer), (uint)layer < (uint)layers ? layer : 0) { Zone = r.GetInt32(4) });
            }
        }
        LoadPlacedPrefabs(db, world);
        if (version >= 17) LoadRivers(db, world); // after the objects: what the rivers took out comes behind them
        return (world, header);
    }

    private sealed record PictureHeader(int Size, float Resolution, int TileSize, int Overlap, int Step, int Tiles);

    private static NewSatellite? LoadPicture(SqliteConnection db, bool hasUnder)
    {
        if ((string?)Scalar(db, "SELECT content FROM satellite WHERE id = 0") is not { } content) return null;
        var head = JsonSerializer.Deserialize<PictureHeader>(content, Json)!;
        var sheet = new PixelSheet(head.Size, head.Size);
        using var cmd = new SqliteCommand("SELECT block, data FROM satellite_blocks", db);
        using var r = cmd.ExecuteReader();
        while (r.Read()) sheet.PutPacked(r.GetInt32(0), (byte[])r[1]);
        var made = new NewSatellite(sheet.Blocks.Count > 0 ? sheet : null, new TileLayout(head.TileSize, head.Overlap, head.Step, head.Tiles, 0), head.Resolution, null);
        if (!hasUnder) return made;
        var (under, painted) = (new PixelSheet(head.Size, head.Size), new Dictionary<int, int>());
        using var cmd2 = new SqliteCommand("SELECT block, painted, data FROM satellite_under", db);
        using var r2 = cmd2.ExecuteReader();
        while (r2.Read())
        {
            under.PutPacked(r2.GetInt32(0), (byte[])r2[2]);
            if (r2.GetInt32(1) > 0) painted[r2.GetInt32(0)] = r2.GetInt32(1);
        }
        if (under.Blocks.Count > 0) (made.Under, made.Painted) = (under, painted);
        return made;
    }

    private sealed record MaskHeader(int Size, float Resolution, int TileSize, int Overlap, int Step, int Tiles, string? Source, IReadOnlyList<GroundSurface> Surfaces, IReadOnlyDictionary<string, string>? ShownFiles = null);

    private static SavedMask? LoadMask(SqliteConnection db, bool hasShown)
    {
        MaskHeader head;
        byte[]? pixels = null;
        using (var cmd = new SqliteCommand("SELECT content, data FROM mask WHERE id = 0", db))
        using (var r = cmd.ExecuteReader())
        {
            if (!r.Read()) return null;
            head = JsonSerializer.Deserialize<MaskHeader>(r.GetString(0), Json)!;
            if (!r.IsDBNull(1)) Inflate((byte[])r[1], pixels = new byte[(long)head.Size * head.Size]);
        }
        Dictionary<int, byte[]> Blocks(string table)
        {
            var made = new Dictionary<int, byte[]>();
            using var cmd = new SqliteCommand($"SELECT block, data FROM {table}", db);
            using var r = cmd.ExecuteReader();
            while (r.Read()) Inflate((byte[])r[1], made[r.GetInt32(0)] = new byte[SurfaceMask.Block * SurfaceMask.Block]);
            return made;
        }
        return new(head.Size, head.Resolution, new TileLayout(head.TileSize, head.Overlap, head.Step, head.Tiles, 0), head.Surfaces, head.Source, pixels, Blocks("mask_painted"), hasShown ? Blocks("mask_shown") : null, head.ShownFiles);
    }

    private sealed record RoadHeader(int Id, string Name, int Type, int Order, bool Smooth, bool Fit, BedSettings Bed, bool Clear, float Beside, string? Paint, float PaintBeside);

    private static void LoadRoads(SqliteConnection db, TerrainWorld world, ProjectHeader header)
    {
        world.RoadsPrint = header.RoadsPrint;
        var types = new Dictionary<int, RoadType>();
        using (var cmd = new SqliteCommand("SELECT content FROM road_types ORDER BY id", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) if (JsonSerializer.Deserialize<RoadType>(r.GetString(0), Json) is { } t) types[t.Id] = t;
        if (types.Count > 0) world.RoadTypes = types;
        if (!header.OwnRoads) return;
        var roads = new List<Road>();
        using (var cmd = new SqliteCommand("SELECT points, content FROM roads ORDER BY id", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                var h = JsonSerializer.Deserialize<RoadHeader>(r.GetString(1), Json)!;
                roads.Add(new Road
                {
                    Id = h.Id, Name = h.Name, Type = h.Type, Order = h.Order, Smooth = h.Smooth, Fit = h.Fit, Bed = h.Bed, Clear = h.Clear, Beside = h.Beside, Paint = h.Paint, PaintBeside = h.PaintBeside,
                    Points = MemoryMarshal.Cast<byte, Vector2>((byte[])r[0]).ToArray(),
                });
            }
        world.RoadsAreOwn = true;
        world.SetRoads(roads);
    }

    /// <param name="Filled">It is filled, even when that changed nothing.</param>
    /// <param name="Size">Of the mask its pixels are for.</param>
    private sealed record AreaHeader(FilledArea Area, bool Filled, int Size, IReadOnlyList<string>? Surfaces);

    private static void SaveAreas(SqliteConnection db, SqliteTransaction tx, TerrainWorld world)
    {
        using var area = Command(db, tx, "INSERT INTO areas(id, points, content) VALUES($i, $p, $c)", "$i", "$p", "$c");
        using var ground = Command(db, tx, "INSERT INTO area_ground(area, tile, data) VALUES($a, $t, $d)", "$a", "$t", "$d");
        using var paint = Command(db, tx, "INSERT INTO area_paint(area, block, data) VALUES($a, $t, $d)", "$a", "$t", "$d");
        for (int i = 0; i < world.FilledAreas.Count; i++)
        {
            var a = world.FilledAreas[i];
            area.Parameters[0].Value = i; // their order; the area's own id is in the content
            area.Parameters[1].Value = MemoryMarshal.AsBytes(a.Points.AsSpan()).ToArray();
            area.Parameters[2].Value = JsonSerializer.Serialize(new AreaHeader(a, a.IsFilled, a.Paint?.Size ?? 0, a.Paint?.Surfaces), Json);
            area.ExecuteNonQuery();
            foreach (var (t, after) in a.Ground?.After ?? new Dictionary<int, HeightTile>())
            {
                var before = a.Ground!.Before[t];
                ground.Parameters[0].Value = i;
                ground.Parameters[1].Value = t;
                ground.Parameters[2].Value = Pack([.. before.Keep, .. before.Add, .. after.Keep, .. after.Add]);
                ground.ExecuteNonQuery();
            }
            foreach (var (t, (before, after)) in a.Paint?.Blocks ?? new Dictionary<int, (byte[], byte[])>())
            {
                paint.Parameters[0].Value = i;
                paint.Parameters[1].Value = t;
                paint.Parameters[2].Value = Deflate([.. before, .. after]);
                paint.ExecuteNonQuery();
            }
        }
    }

    private static void LoadAreas(SqliteConnection db, TerrainWorld world)
    {
        const int n = HeightTile.Size * HeightTile.Size, m = SurfaceMask.Block * SurfaceMask.Block;
        var ground = new Dictionary<int, (Dictionary<int, HeightTile> Before, Dictionary<int, HeightTile> After)>();
        using (var cmd = new SqliteCommand("SELECT area, tile, data FROM area_ground", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                if (!ground.TryGetValue(r.GetInt32(0), out var of)) ground[r.GetInt32(0)] = of = ([], []);
                var all = Unpack((byte[])r[2], 4 * n);
                of.Before[r.GetInt32(1)] = new HeightTile(all[..n], all[n..(2 * n)]);
                of.After[r.GetInt32(1)] = new HeightTile(all[(2 * n)..(3 * n)], all[(3 * n)..]);
            }
        var paint = new Dictionary<int, Dictionary<int, (byte[], byte[])>>();
        using (var cmd = new SqliteCommand("SELECT area, block, data FROM area_paint", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                if (!paint.TryGetValue(r.GetInt32(0), out var of)) paint[r.GetInt32(0)] = of = [];
                var both = new byte[2 * m];
                Inflate((byte[])r[2], both);
                of[r.GetInt32(1)] = (both[..m], both[m..]);
            }
        using (var cmd = new SqliteCommand("SELECT id, points, content FROM areas ORDER BY id", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                int i = r.GetInt32(0);
                var h = JsonSerializer.Deserialize<AreaHeader>(r.GetString(2), Json)!;
                var marks = ground.GetValueOrDefault(i);
                world.FilledAreas.Add(h.Area with
                {
                    Points = MemoryMarshal.Cast<byte, Vector2>((byte[])r[1]).ToArray(),
                    Ground = h.Filled && h.Area.Kind == AreaKind.Height ? new(marks.Before ?? [], marks.After ?? []) : null,
                    Paint = h.Filled && h.Area.Kind == AreaKind.Surface ? new(h.Size, h.Surfaces ?? [], paint.GetValueOrDefault(i) ?? []) : null,
                });
            }
    }

    private sealed record RiverHeader(River River, int Size, IReadOnlyList<string>? Surfaces);

    private static void SaveRivers(SqliteConnection db, SqliteTransaction tx, TerrainWorld world)
    {
        if (world.Rivers.Count == 0) return;
        using var river = Command(db, tx, "INSERT INTO rivers(id, points, content) VALUES($i, $p, $c)", "$i", "$p", "$c");
        using var paint = Command(db, tx, "INSERT INTO river_paint(river, block, data) VALUES($r, $b, $d)", "$r", "$b", "$d");
        using var cleared = Command(db, tx, "INSERT INTO river_cleared(river, object_id, model, transform, layer, zone, above) VALUES($r, $i, $m, $t, $l, $z, $a)", "$r", "$i", "$m", "$t", "$l", "$z", "$a");
        var buffer = new byte[48];
        cleared.Parameters[3].Value = buffer;
        for (int i = 0; i < world.Rivers.Count; i++)
        {
            var r = world.Rivers[i];
            river.Parameters[0].Value = i; // their order; the river's own id is in the content
            river.Parameters[1].Value = MemoryMarshal.AsBytes(r.Points.AsSpan()).ToArray();
            river.Parameters[2].Value = JsonSerializer.Serialize(new RiverHeader(r, r.Paint?.Size ?? 0, r.Paint?.Surfaces), Json);
            river.ExecuteNonQuery();
            foreach (var (b, (before, after)) in r.Paint?.Blocks ?? new Dictionary<int, (byte[], byte[])>())
            {
                paint.Parameters[0].Value = i;
                paint.Parameters[1].Value = b;
                paint.Parameters[2].Value = Deflate([.. before, .. after]);
                paint.ExecuteNonQuery();
            }
            foreach (var c in r.Cleared)
            {
                var o = world.Objects[c.Index];
                if (!o.Deleted) continue;
                WriteTransform(o.Transform, buffer);
                cleared.Parameters[0].Value = i;
                cleared.Parameters[1].Value = o.Id;
                cleared.Parameters[2].Value = o.ModelIndex;
                cleared.Parameters[4].Value = o.Layer;
                cleared.Parameters[5].Value = o.Zone;
                cleared.Parameters[6].Value = c.Over;
                cleared.ExecuteNonQuery();
            }
        }
    }

    private static void LoadRivers(SqliteConnection db, TerrainWorld world)
    {
        const int m = SurfaceMask.Block * SurfaceMask.Block;
        var paint = new Dictionary<int, Dictionary<int, (byte[], byte[])>>();
        using (var cmd = new SqliteCommand("SELECT river, block, data FROM river_paint", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                if (!paint.TryGetValue(r.GetInt32(0), out var of)) paint[r.GetInt32(0)] = of = [];
                var both = new byte[2 * m];
                Inflate((byte[])r[2], both);
                of[r.GetInt32(1)] = (both[..m], both[m..]);
            }
        // The plants a river took out are kept as deleted objects, so they can come back; two rivers may have taken out the same.
        var cleared = new Dictionary<int, List<ClearedPlant>>();
        var known = new Dictionary<int, int>();
        using (var cmd = new SqliteCommand("SELECT river, object_id, model, transform, layer, zone, above FROM river_cleared", db))
        using (var r = cmd.ExecuteReader())
        {
            var buffer = new byte[48];
            while (r.Read())
            {
                if (!known.TryGetValue(r.GetInt32(1), out int k))
                {
                    if ((uint)r.GetInt32(2) >= (uint)world.Models.Count) continue;
                    r.GetBytes(3, 0, buffer, 0, 48);
                    known[r.GetInt32(1)] = k = world.Objects.Count;
                    world.Objects.Add(new WorldObject(r.GetInt32(1), r.GetInt32(2), ReadTransform(buffer), (uint)r.GetInt32(4) < (uint)world.Layers.Count ? r.GetInt32(4) : 0) { Zone = r.GetInt32(5), Deleted = true });
                }
                if (!cleared.TryGetValue(r.GetInt32(0), out var of)) cleared[r.GetInt32(0)] = of = [];
                of.Add(new(k, r.GetFloat(6)));
            }
        }
        using (var cmd = new SqliteCommand("SELECT id, points, content FROM rivers ORDER BY id", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                int i = r.GetInt32(0);
                var h = JsonSerializer.Deserialize<RiverHeader>(r.GetString(2), Json)!;
                var points = MemoryMarshal.Cast<byte, Vector2>((byte[])r[1]).ToArray();
                if (points.Length < 2) continue;
                world.Rivers.Add((h.River with
                {
                    Points = points, Cleared = cleared.GetValueOrDefault(i) ?? [],
                    Paint = paint.GetValueOrDefault(i) is { } blocks ? new AreaPaint(h.Size, h.Surfaces ?? [], blocks) : null,
                }).Clamped());
            }
    }

    private sealed record HeightLayerHeader(int Id, string Name, bool Visible, bool Locked, float Strength, bool OfRoads = false, bool OfRivers = false);

    private static void LoadHeightLayers(SqliteConnection db, TerrainWorld world)
    {
        var heads = new List<(int Row, HeightLayerHeader Head)>();
        using (var cmd = new SqliteCommand("SELECT id, content FROM height_layers ORDER BY id", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read()) heads.Add((r.GetInt32(0), JsonSerializer.Deserialize<HeightLayerHeader>(r.GetString(1), Json)!));
        if (heads.Count == 0) return;

        var tiles = heads.ToDictionary(h => h.Row, _ => new Dictionary<int, HeightTile>());
        using (var cmd = new SqliteCommand("SELECT layer, tile, data FROM height_layer_tiles", db))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                const int n = HeightTile.Size * HeightTile.Size;
                var both = Unpack((byte[])r[2], 2 * n);
                if (tiles.TryGetValue(r.GetInt32(0), out var of)) of[r.GetInt32(1)] = new HeightTile(both[..n], both[n..]);
            }
        foreach (var (row, h) in heads)
            world.HeightLayers.Add(new HeightLayer { Id = h.Id, Name = h.Name, Visible = h.Visible, Locked = h.Locked, Strength = h.Strength, OfRoads = h.OfRoads, OfRivers = h.OfRivers, Tiles = tiles[row] });
        world.BaseHeights = world.Heights.Heights.ToArray();
        HeightLayers.Compose(world, GridArea.Whole(world.Heights));
        world.Heights.RecomputeRange();
    }

    /// <summary>
    /// A library from its file when it is still there and was not changed here (it may have been edited in Terrain
    /// Builder since), else the project's own copy with what was changed.
    /// </summary>
    /// <param name="print">What the file held when the project was saved; null in projects before format 5, which could not change libraries.</param>
    private static void LoadLibrary(TerrainWorld world, string? path, string content, string? print, List<string> notes)
    {
        var own = TmlFile.Parse(System.Xml.Linq.XDocument.Parse(content));
        own.Path = path;
        if (path is null) { world.Libraries.Add(own); return; }

        var file = LibraryStore.OnDisk(path);
        string mine = LibraryStore.Fingerprint(own);
        bool changedHere = print is not null && print != mine;
        if (file is null)
        {
            world.LibraryFiles[path] = print ?? mine;
            world.Libraries.Add(own);
            return;
        }
        string theirs = LibraryStore.Fingerprint(file);
        if (!changedHere || theirs == mine)
        {
            world.LibraryFiles[path] = theirs;
            world.Libraries.Add(file);
            return;
        }
        world.LibraryFiles[path] = print!; // when the file is another one by now, saving to it asks first
        world.Libraries.Add(own);
        if (theirs != print) notes.Add(Tr($"Template library {own.Name}: both this project and {Path.GetFileName(path)} were changed since. The project's version is used; saving it asks before it writes over the file."));
    }

    private static SqliteConnection Open(string path, bool create)
    {
        if (!create && !File.Exists(path)) throw new FileNotFoundException(Tr("Project not found."), path);
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadOnly,
            Pooling = false, // the file is moved right after saving
        };
        var db = new SqliteConnection(cs.ToString());
        db.Open();
        return db;
    }

    private static void Exec(SqliteConnection db, string sql)
    {
        using var cmd = new SqliteCommand(sql, db);
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection db, string sql)
    {
        using var cmd = new SqliteCommand(sql, db);
        return cmd.ExecuteScalar();
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction tx, string sql, params string[] names)
    {
        var cmd = new SqliteCommand(sql, db, tx);
        foreach (var n in names) cmd.Parameters.Add(new SqliteParameter(n, null));
        cmd.Prepare();
        return cmd;
    }

    private static void WriteTransform(in Matrix4x4 m, byte[] b)
    {
        Span<float> f = [m.M11, m.M12, m.M13, m.M21, m.M22, m.M23, m.M31, m.M32, m.M33, m.M41, m.M42, m.M43];
        MemoryMarshal.AsBytes(f).CopyTo(b);
    }

    private static Matrix4x4 ReadTransform(byte[] b)
    {
        var f = MemoryMarshal.Cast<byte, float>(b.AsSpan(0, 48));
        return new Matrix4x4(f[0], f[1], f[2], 0, f[3], f[4], f[5], 0, f[6], f[7], f[8], 0, f[9], f[10], f[11], 1);
    }

    /// <summary>Values for the file: bytes regrouped by their position in the float (compresses far better), then deflated.</summary>
    private static byte[] Pack(float[] floats)
    {
        var raw = MemoryMarshal.AsBytes(floats.AsSpan());
        var shuffled = new byte[raw.Length];
        int n = floats.Length;
        for (int k = 0; k < n; k++)
            for (int b = 0; b < 4; b++)
                shuffled[b * n + k] = raw[k * 4 + b];
        return Deflate(shuffled);
    }

    private static float[] Unpack(byte[] blob, int n)
    {
        var shuffled = new byte[n * 4];
        Inflate(blob, shuffled);
        var floats = new float[n];
        var raw = MemoryMarshal.AsBytes(floats.AsSpan());
        for (int k = 0; k < n; k++)
            for (int b = 0; b < 4; b++)
                raw[k * 4 + b] = shuffled[b * n + k];
        return floats;
    }

    private static byte[] PackTile(ReadOnlySpan<float> heights, int samplesX, int samplesZ, int tx, int tz)
    {
        int w = Math.Min(Tile, samplesX - tx * Tile), h = Math.Min(Tile, samplesZ - tz * Tile);
        var floats = new float[w * h];
        for (int j = 0; j < h; j++)
            heights.Slice((tz * Tile + j) * samplesX + tx * Tile, w).CopyTo(floats.AsSpan(j * w, w));
        return Pack(floats);
    }

    private static void UnpackTile(float[] heights, int samplesX, int samplesZ, int tx, int tz, byte[] blob)
    {
        int w = Math.Min(Tile, samplesX - tx * Tile), h = Math.Min(Tile, samplesZ - tz * Tile);
        var floats = Unpack(blob, w * h);
        for (int j = 0; j < h; j++)
            floats.AsSpan(j * w, w).CopyTo(heights.AsSpan((tz * Tile + j) * samplesX + tx * Tile, w));
    }

    private static byte[] Deflate(ReadOnlySpan<byte> data)
    {
        using var ms = new MemoryStream();
        using (var z = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true))
            z.Write(data);
        return ms.ToArray();
    }

    private static void Inflate(byte[] blob, Span<byte> into)
    {
        using var z = new ZLibStream(new MemoryStream(blob), CompressionMode.Decompress);
        z.ReadExactly(into);
    }
}
