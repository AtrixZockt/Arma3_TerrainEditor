using System.Diagnostics;
using System.Numerics;
using DiGii.TerrainStudio.Formats.Heightmaps;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.TerrainBuilder;

/// <summary>What an import found, for the log and for tests.</summary>
public sealed record TbImportReport
{
    public string HeightSource { get; init; } = "";
    public int Layers { get; init; }
    public int Objects { get; init; }
    public int Libraries { get; init; }
    public int Templates { get; init; }

    /// <summary>Objects whose template no library holds; they are left out.</summary>
    public int UnknownObjects { get; init; }

    /// <summary>The exported WRP the transforms were checked against, if one was found.</summary>
    public string? ExportedWrp { get; init; }

    /// <summary>Objects that took their exact transform and object id from the exported WRP.</summary>
    public int FromWrp { get; init; }

    /// <summary>Objects of the exported WRP that no layer object matched (deleted or moved since the export).</summary>
    public int WrpUnmatched { get; init; }

    public List<string> Log { get; } = new();
}

/// <summary>
/// Brings a Terrain Builder project over: mapframe, the project's own heightfield, template
/// libraries, every object layer with its objects, and the surfaces of the exported WRP. Objects
/// are placed with <see cref="TbPlacement"/>; where the project's exported WRP holds the same object
/// (same model, same attitude, within the formula's tolerance) its exact transform and id are taken,
/// so what was seen in the game stays where it was. Reads only; never writes to the project.
/// </summary>
public static class TbProjectImporter
{
    public static (TerrainWorld World, TbImportReport Report) Import(string tv4pPath, ProjectDrive? drive, IProgress<string>? progress = null, bool useExportedWrp = true)
    {
        var sw = Stopwatch.StartNew();
        progress?.Report(Tr("Reading ") + Path.GetFileName(tv4pPath));
        var project = TbProject.Read(tv4pPath);
        var frame = project.Mapframe;
        var log = new List<string>();
        if (frame.GridSize <= 0 || frame.SizeMeters <= 0)
            throw new InvalidDataException(Tr("The project has no mapframe with a size."));
        log.Add(Tr($"{Path.GetFileName(tv4pPath)}: Terrain Builder project v{project.Version}, mapframe {frame.Name} {frame.SizeMeters:0} m, {frame.GridSize} × {frame.GridSize} heights"));

        // The exported WRP: surfaces, a height fallback and exact transforms.
        string? addonFolder = ResolveDrivePath(frame.WrpExportFolder, drive);
        string? wrpPath = useExportedWrp ? FindWrp(addonFolder, frame.Name, project.Name) : null;
        TerrainWorld? exported = null;
        if (wrpPath is not null)
        {
            progress?.Report(Tr("Reading the exported ") + Path.GetFileName(wrpPath));
            try
            {
                exported = WrpImporter.Load(wrpPath);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or FormatException)
            {
                log.Add(Tr($"Exported WRP {wrpPath} could not be read: {e.Message}"));
            }
        }

        progress?.Report(Tr("Reading heights"));
        var (heights, heightSource) = ReadHeights(project, exported, log);

        var world = new TerrainWorld(frame.Name.Length > 0 ? frame.Name : project.Name, heights)
        {
            SourcePath = project.Path,
            SourceFormat = Tr($"Terrain Builder project v{project.Version}"),
            Mapframe = new Mapframe
            {
                GridSize = frame.GridSize,
                CellSize = frame.SizeMeters / frame.GridSize,
                LandRange = frame.TextureLayerSize > 0 ? (int)Math.Round(frame.SizeMeters / frame.TextureLayerSize) : Mapframe.SuggestedLandRange(frame.SizeMeters, frame.GridSize),
                SatelliteResolution = frame.SatelliteResolution > 0 ? frame.SatelliteResolution : 1,
                TileSize = frame.TileSize > 0 ? frame.TileSize : 512,
                DesiredOverlap = frame.DesiredOverlap,
                Easting = frame.X0,
                Northing = frame.Z0,
            },
        };
        if (drive is not null && addonFolder is not null)
        {
            world.AddonPath = TerrainLoader.RelativeToDrive(addonFolder, drive);
            var layersFolder = Path.Combine(addonFolder, "data", "layers");
            if (Directory.Exists(layersFolder)) world.LayersFolder = layersFolder;
        }
        if (exported?.Surfaces is { } surfaces && surfaces.CellsX == world.Mapframe.LandRange)
            world.Surfaces = surfaces;
        else
            log.Add(Tr("Surfaces: none (they come from the exported WRP; painting from the mask comes with milestone 3)"));

        // Template libraries, first one wins for a hash, as in Terrain Builder.
        progress?.Report(Tr("Reading template libraries"));
        var byHash = new Dictionary<int, ObjectTemplate>();
        int templates = 0;
        foreach (var libPath in project.Libraries)
        {
            if (!File.Exists(libPath))
            {
                log.Add(Tr("Template library not found: ") + libPath);
                continue;
            }
            var lib = LibraryStore.Load(world, libPath);
            world.Libraries.Add(lib);
            templates += lib.Templates.Count;
            foreach (var t in lib.Templates)
                byHash.TryAdd(t.Hash, t);
        }

        // Layers and objects.
        world.Layers.Clear();
        var files = project.LayerFiles;
        if (files.Count == 0)
            log.Add(Tr("No object layers found") + (project.LayersFolder is null ? Tr($" ({project.Name}.Layers is missing)") : ""));
        var layers = new List<(ObjectLayer Layer, List<TbLayerObject> Objects)>();
        foreach (var file in files)
        {
            progress?.Report(Tr("Reading layer ") + Path.GetFileNameWithoutExtension(file));
            var alb = AlbFile.Read(file);
            var r = alb.Root;
            var layer = new ObjectLayer(r.String("mname") is { Length: > 0 } n ? n : Path.GetFileNameWithoutExtension(file))
            {
                Visible = r.Bool("mbVisible") ?? true,
                Locked = r.Bool("mbLocked") ?? false,
                Priority = r.Int("mnPriority") ?? 0,
            };
            layers.Add((layer, alb.Objects));
        }
        if (layers.Count == 0)
            layers.Add((new ObjectLayer(ObjectLayer.DefaultName), new List<TbLayerObject>()));
        layers = layers.OrderBy(l => l.Layer.Priority).ThenBy(l => l.Layer.Name, StringComparer.OrdinalIgnoreCase).ToList();

        progress?.Report(Tr("Placing objects"));
        var pairing = exported is not null ? new WrpPairing(exported) : null;
        var unknown = new Dictionary<int, int>();
        var pending = new List<WorldObject>();
        var needsId = new List<int>();
        int fromWrp = 0;
        for (int li = 0; li < layers.Count; li++)
        {
            var (layer, objects) = layers[li];
            world.Layers.Add(layer);
            foreach (var o in objects.OrderBy(o => o.Id))
            {
                if (!byHash.TryGetValue(o.TemplateHash, out var template))
                {
                    unknown[o.TemplateHash] = unknown.GetValueOrDefault(o.TemplateHash) + 1;
                    continue;
                }
                int model = world.Models.GetOrAdd(template.File);
                var center = TbPlacement.Center(template);
                var transform = TbPlacement.ToTransform(o, frame.X0, frame.Z0, center, heights);
                int id = 0;
                if (pairing?.Take(world.Models[model].Path, transform, Tolerance(center, o.Scale, transform)) is { } match)
                {
                    transform = match.Transform;
                    id = match.Id;
                    fromWrp++;
                }
                else
                {
                    needsId.Add(pending.Count);
                }
                pending.Add(new WorldObject(id, model, transform, li));
            }
        }
        // Objects the WRP did not give an id get fresh ones above every id in use.
        int next = Math.Max(pending.Count == 0 ? 0 : pending.Max(p => p.Id), pairing?.MaxId ?? 0) + 1;
        foreach (int i in needsId)
        {
            var p = pending[i];
            p.Id = next++;
            pending[i] = p;
        }
        world.Objects.AddRange(pending);

        int unknownCount = unknown.Values.Sum();
        log.Add(Tr($"Layers: {world.Layers.Count}, objects: {world.Objects.Count:N0}") + (project.TotalObjectCount > 0 && project.TotalObjectCount != world.Objects.Count + unknownCount ? Tr($" (the project says {project.TotalObjectCount:N0})") : ""));
        log.Add(Tr($"Template libraries: {world.Libraries.Count} of {project.Libraries.Count}, {templates} templates"));
        if (unknownCount > 0)
            log.Add(Tr($"{unknownCount:N0} objects left out: their template is in no library ({unknown.Count} template hashes, e.g. {unknown.Keys.First()})"));
        if (pairing is not null)
        {
            log.Add(Tr($"Exported WRP {Path.GetFileName(wrpPath)}: {fromWrp:N0} of {world.Objects.Count:N0} objects take its exact transform and id; {world.Objects.Count - fromWrp:N0} placed by Terrain Builder's formula"));
            if (pairing.Unused > 0)
                log.Add(Tr($"{pairing.Unused:N0} objects of the exported WRP match no layer object (changed since that export, in Terrain Builder or in the WRP); Terrain Builder's own places are used for them"));
        }
        else
        {
            log.Add(Tr("No exported WRP found beside the addon: every object placed by Terrain Builder's formula (steeply tilted rocks can differ by a few centimetres)"));
        }
        log.Add(Tr($"Imported in {sw.ElapsedMilliseconds} ms"));

        var report = new TbImportReport
        {
            HeightSource = heightSource,
            Layers = world.Layers.Count,
            Objects = world.Objects.Count,
            Libraries = world.Libraries.Count,
            Templates = templates,
            UnknownObjects = unknownCount,
            ExportedWrp = pairing is not null ? wrpPath : null,
            FromWrp = fromWrp,
            WrpUnmatched = pairing?.Unused ?? 0,
        };
        report.Log.AddRange(log);
        return (world, report);
    }

    /// <summary>
    /// How far Terrain Builder's own export may lie from the formula: float precision for upright
    /// objects, growing with tilt and the size of the centre offset (measured worst case: |c| s (1 - cos tilt)).
    /// </summary>
    private static float Tolerance(Vector3 center, float scale, Matrix4x4 transform)
    {
        float upY = transform.M22 / scale; // cosine of the tilt
        return 0.02f + 2f * center.Length() * scale * Math.Max(0, 1 - upY);
    }

    private static (HeightField Heights, string Source) ReadHeights(TbProject project, TerrainWorld? exported, List<string> log)
    {
        var frame = project.Mapframe;
        float cell = (float)(frame.SizeMeters / frame.GridSize);

        if (project.HeightfieldContent is { } content && project.ContentFile(content) is { } v4d)
        {
            try
            {
                var (info, values) = V4dRaster.ReadHeights(v4d);
                if (info.Width == frame.GridSize && info.Height == frame.GridSize)
                {
                    log.Add(Tr($"Heights: the project's own heightfield ({Path.GetFileName(v4d)}), {values.Min():0.##} to {values.Max():0.##} m"));
                    return (new HeightField(info.Width, info.Height, cell, values), Tr("project heightfield ") + Path.GetFileName(v4d));
                }
                log.Add(Tr($"Heights: {Path.GetFileName(v4d)} is {info.Width} × {info.Height}, the mapframe {frame.GridSize}; not used"));
            }
            catch (Exception e) when (e is IOException or InvalidDataException)
            {
                log.Add(Tr($"Heights: {Path.GetFileName(v4d)} could not be read ({e.Message})"));
            }
        }

        if (exported is not null && exported.Heights.SamplesX == frame.GridSize && exported.Heights.SamplesZ == frame.GridSize)
        {
            log.Add(Tr("Heights: from the exported WRP (the project's own heightfield was not found)"));
            return (new HeightField(frame.GridSize, frame.GridSize, cell, exported.Heights.Heights.ToArray()), Tr("exported WRP"));
        }

        foreach (var c in project.Contents.Where(c => c.Type == 0 && c.FileName.Length > 0))
        {
            if (!File.Exists(c.FileName)) continue;
            try
            {
                var raster = HeightmapReader.Read(c.FileName);
                var mapframe = new Mapframe { GridSize = frame.GridSize, CellSize = cell, Easting = frame.X0, Northing = frame.Z0 };
                var (hf, _) = HeightmapFitter.Fit(raster, mapframe);
                log.Add(Tr($"Heights: from the imported {Path.GetFileName(c.FileName)} (the project's own heightfield and the exported WRP were not found; edits made in Terrain Builder are missing)"));
                return (hf, Path.GetFileName(c.FileName));
            }
            catch (Exception e) when (e is IOException or InvalidDataException or FormatException)
            {
                log.Add(Tr($"Heights: {c.FileName} could not be read ({e.Message})"));
            }
        }

        log.Add(Tr("Heights: none found, the terrain starts flat at 0 m"));
        return (new HeightField(frame.GridSize, frame.GridSize, cell, new float[frame.GridSize * frame.GridSize]), Tr("flat"));
    }

    /// <summary>
    /// A folder as Terrain Builder stores it (usually on P:) on this machine: the drive root replaces
    /// a leading P:\ when the project drive lives elsewhere (e.g. E:\PDrive).
    /// </summary>
    public static string? ResolveDrivePath(string? path, ProjectDrive? drive)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        path = path.Replace('/', '\\');
        // The drive in use first: P: may be mounted as well, and a path through it would not count as being on this drive.
        if (drive is not null && path.Length > 3 && path[1] == ':' && path[2] == '\\' && char.ToUpperInvariant(path[0]) == 'P')
        {
            var onDrive = drive.Resolve(path[3..]);
            if (Directory.Exists(onDrive)) return Path.GetFullPath(onDrive);
        }
        return Directory.Exists(path) ? Path.GetFullPath(path) : null;
    }

    private static string? FindWrp(string? folder, params string[] names)
    {
        if (folder is null || !Directory.Exists(folder)) return null;
        var wrps = Directory.GetFiles(folder, "*.wrp");
        foreach (var name in names.Where(n => n.Length > 0))
        {
            var hit = wrps.FirstOrDefault(w => string.Equals(Path.GetFileNameWithoutExtension(w), name, StringComparison.OrdinalIgnoreCase));
            if (hit is not null) return hit;
        }
        return wrps.Length == 1 ? wrps[0] : null;
    }

    /// <summary>Finds, for a computed object, the object of the exported WRP that is the same one.</summary>
    private sealed class WrpPairing
    {
        private const float Cell = 2f;
        private readonly TerrainWorld wrp;
        private readonly Dictionary<(int, int), List<int>> grid = new();
        private readonly bool[] used;

        public WrpPairing(TerrainWorld wrp)
        {
            this.wrp = wrp;
            used = new bool[wrp.Objects.Count];
            for (int i = 0; i < wrp.Objects.Count; i++)
            {
                var p = wrp.Objects[i].Position;
                var key = ((int)MathF.Floor(p.X / Cell), (int)MathF.Floor(p.Z / Cell));
                if (!grid.TryGetValue(key, out var list)) grid[key] = list = new List<int>();
                list.Add(i);
            }
            MaxId = wrp.Objects.Count == 0 ? 0 : wrp.Objects.Max(o => o.Id);
        }

        public int MaxId { get; }

        public int Unused => used.Count(u => !u);

        public (Matrix4x4 Transform, int Id)? Take(string modelPath, Matrix4x4 computed, float tolerance)
        {
            var p = new Vector3(computed.M41, computed.M42, computed.M43);
            int reach = (int)MathF.Ceiling(tolerance / Cell);
            int cx = (int)MathF.Floor(p.X / Cell), cz = (int)MathF.Floor(p.Z / Cell);
            int best = -1;
            float bestDistance = tolerance;
            for (int dx = -reach; dx <= reach; dx++)
                for (int dz = -reach; dz <= reach; dz++)
                {
                    if (!grid.TryGetValue((cx + dx, cz + dz), out var list)) continue;
                    foreach (int i in list)
                    {
                        if (used[i]) continue;
                        var o = wrp.Objects[i];
                        float d = Vector3.Distance(o.Position, p);
                        if (d > bestDistance || !SameAttitude(o.Transform, computed)) continue;
                        if (!string.Equals(wrp.Models[o.ModelIndex].Path, modelPath, StringComparison.OrdinalIgnoreCase)) continue;
                        best = i;
                        bestDistance = d;
                    }
                }
            if (best < 0) return null;
            used[best] = true;
            return (wrp.Objects[best].Transform, wrp.Objects[best].Id);
        }

        private static bool SameAttitude(Matrix4x4 a, Matrix4x4 b)
        {
            const float e = 1e-4f;
            return MathF.Abs(a.M11 - b.M11) < e && MathF.Abs(a.M12 - b.M12) < e && MathF.Abs(a.M13 - b.M13) < e
                && MathF.Abs(a.M21 - b.M21) < e && MathF.Abs(a.M22 - b.M22) < e && MathF.Abs(a.M23 - b.M23) < e
                && MathF.Abs(a.M31 - b.M31) < e && MathF.Abs(a.M32 - b.M32) < e && MathF.Abs(a.M33 - b.M33) < e;
        }
    }
}
