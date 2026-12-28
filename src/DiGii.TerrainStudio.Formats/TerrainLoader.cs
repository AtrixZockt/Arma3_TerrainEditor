using System.Diagnostics;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Formats.Roads;
using DiGii.TerrainStudio.Formats.Satellite;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats;

/// <summary>A terrain read for the editor, with what was found and what was not.</summary>
public sealed record LoadedTerrain(TerrainWorld World, SatelliteTextures? Satellite, ProjectDrive? Drive, IReadOnlyList<string> Log)
{
    /// <summary>The satellite tiles as the views draw them; others once the layers were generated.</summary>
    public SatelliteTextures? Satellite { get; set; } = Satellite;

    /// <summary>The .dtsproj this terrain is saved in; null until it is saved.</summary>
    public string? ProjectPath { get; init; }

    /// <summary>What a Terrain Builder import found; null for other terrains.</summary>
    public TbImportReport? Import { get; init; }
}

/// <summary>Opens a terrain (WRP, project, or a new one) together with everything around it: model sizes and satellite tiles.</summary>
public static class TerrainLoader
{
    /// <summary>Where read-once data (model sizes) is kept between starts.</summary>
    public static string CacheFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiGii Terrain Studio", "cache");

    public static LoadedTerrain OpenWrp(string wrpPath, string? driveRoot = null, IProgress<string>? progress = null)
    {
        var log = new List<string>();
        var sw = Stopwatch.StartNew();
        var world = WrpImporter.Load(wrpPath, progress);
        log.Add(Tr($"{Path.GetFileName(wrpPath)}: {world.SourceFormat}, {world.SizeMeters:0} m, {world.Objects.Count:N0} objects ({sw.ElapsedMilliseconds} ms)"));

        var drive = driveRoot is not null ? new ProjectDrive(driveRoot) : FindDrive(wrpPath);
        world.Mapframe = new Mapframe
        {
            GridSize = world.Heights.SamplesX,
            CellSize = world.Heights.CellSize,
            LandRange = world.Surfaces?.CellsX ?? Mapframe.SuggestedLandRange(world.SizeMeters, world.Heights.SamplesX),
        };
        if (drive is { IsAvailable: true })
        {
            world.AddonPath = RelativeToDrive(Path.GetDirectoryName(Path.GetFullPath(wrpPath))!, drive);
            world.LayersFolder = FindLayersFolder(wrpPath, world, drive);
        }
        var loaded = Complete(world, drive, log, progress);

        // The tile layout as the WRP's tiles have it: tile size in pixels from the textures.
        if (world.Satellite is { } tiles)
        {
            int px = loaded.Satellite?.Width ?? 512;
            world.Mapframe = world.Mapframe with { TileSize = px, SatelliteResolution = tiles.TileWorldSize / px };
        }
        return loaded;
    }

    /// <summary>Opens a saved project, then reads model sizes and satellite tiles from the project drive.</summary>
    public static LoadedTerrain OpenProject(string path, IProgress<string>? progress = null)
    {
        var log = new List<string>();
        var sw = Stopwatch.StartNew();
        progress?.Report(Tr("Reading ") + Path.GetFileName(path));
        var (world, header) = ProjectFile.Load(path);
        log.Add(Tr($"{Path.GetFileName(path)}: {world.SizeMeters:0} m, {world.Objects.Count:N0} objects ({sw.ElapsedMilliseconds} ms)"));
        log.AddRange(header.Notes);
        ProjectDrive? drive = header.ProjectDrive is { } root && Directory.Exists(root) ? new ProjectDrive(root) : FindDrive(path);
        return Complete(world, drive, log, progress) with { ProjectPath = Path.GetFullPath(path) };
    }

    /// <summary>
    /// Brings a Terrain Builder project (.tv4p) over: mapframe, heights, layers, libraries and objects,
    /// then model sizes and satellite tiles as for any terrain. The project is only read.
    /// </summary>
    public static LoadedTerrain ImportTerrainBuilder(string tv4pPath, string? driveRoot = null, IProgress<string>? progress = null)
    {
        var drive = driveRoot is not null ? new ProjectDrive(driveRoot) : FindDrive(tv4pPath);
        var (world, report) = TbProjectImporter.Import(tv4pPath, drive is { IsAvailable: true } ? drive : null, progress);
        var log = new List<string>(report.Log);
        return Complete(world, drive, log, progress) with { Import = report };
    }

    /// <summary>A terrain made in the editor: heights and mapframe, no objects yet.</summary>
    public static LoadedTerrain CreateNew(string name, string? addonPath, Mapframe frame, HeightField heights, string? driveRoot)
    {
        var world = new TerrainWorld(name, heights) { Mapframe = frame, AddonPath = addonPath, SourceFormat = Tr("new terrain") };
        var drive = driveRoot is not null ? new ProjectDrive(driveRoot) : ProjectDrive.Default;
        var log = new List<string> { Tr($"New terrain {name}: {frame.SizeMeters:0} m, {frame.GridSize} × {frame.GridSize} heights at {frame.CellSize:0.###} m") };
        return new LoadedTerrain(world, null, drive.IsAvailable ? drive : null, log);
    }

    /// <summary>Model sizes and satellite tiles from the project drive, for any terrain.</summary>
    private static LoadedTerrain Complete(TerrainWorld world, ProjectDrive? drive, List<string> log, IProgress<string>? progress)
    {
        if (drive is null || !drive.IsAvailable)
        {
            log.Add(Tr("Project drive not found: objects are shown as 1 m boxes and without satellite image. Set it in Settings."));
            return new LoadedTerrain(world, WithNew(world, null, null, log, progress), null, log);
        }
        log.Add(Tr("Project drive ") + drive.Root);

        var sw = Stopwatch.StartNew();
        if (world.Models.Count > 0)
        {
            progress?.Report(Tr($"Reading {world.Models.Count} model sizes"));
            ModelBoundsReader.ReadAll(world.Models, drive, Path.Combine(CacheFolder, "model-bounds.tsv"));
            int missing = world.Models.Models.Count(m => !m.HasBounds);
            log.Add(Tr($"Model sizes: {world.Models.Count - missing} of {world.Models.Count} read ({sw.ElapsedMilliseconds} ms)") + (missing > 0 ? Tr($", {missing} not found") : ""));
        }

        try
        {
            var shape = RoadShapes.FileOf(world, drive);
            var print = shape is null ? null : RoadShapes.Print(shape);
            if (world.RoadsAreOwn)
            {
                // The project's roads count. What kinds there are, the file beside roads.shp says.
                if (shape is not null && RoadShapes.FindLibrary(shape) is { } kinds) world.FileRoadTypes = kinds;
                world.SetRoads(world.RoadList);
                log.Add(Tr($"Roads: {world.RoadList.Count:N0} from the project"));
                if (print is not null && print != world.RoadsPrint) log.Add(Tr($"  {shape} was changed by another program since. The project keeps its own roads; Import shapefile in the Road panel takes the others over."));
            }
            else
            {
                world.Roads = RoadShapes.Find(world, drive);
                if (world.Roads is { } roads) log.Add(Tr($"Roads: {roads.Roads.Count:N0} from {roads.SourcePath}"));
                else if (shape is not null && RoadShapes.FindLibrary(shape) is { } kinds) world.FileRoadTypes = kinds;
            }
            world.RoadsPrint = print;
        }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException)
        {
            log.Add(Tr("Roads could not be read: ") + e.Message);
        }
        try
        {
            PlaceNames.Refresh(world, drive, out var both);
            if (both.Count > 0) log.Add(Tr($"Place names changed here and in the terrain's config too, kept as they are here: {string.Join(", ", both)}"));
            if (world.Places.Count > 0) log.Add(Tr($"Place names: {world.Places.Count:N0}"));
        }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException)
        {
            log.Add(Tr("The place names in config.cpp could not be read: ") + e.Message);
        }
        try
        {
            AirfieldConfig.Refresh(world, drive, out bool both);
            if (both) log.Add(Tr("The airfields were changed here and in the terrain's config too, kept as they are here"));
            if (world.Airfields.Count > 0) log.Add(Tr($"Airfields: {world.Airfields.Count:N0}"));
        }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException)
        {
            log.Add(Tr("The airfields in config.cpp could not be read: ") + e.Message);
        }

        SatelliteTextures? satellite = null;
        var layers = world.LayersFolder;
        if (layers is null || !Directory.Exists(layers))
        {
            if (world.NewSatellite?.Sheet is null && (world.Objects.Count > 0 || layers is not null))
                log.Add(Tr("No data\\layers folder with tile materials found: no satellite image."));
        }
        else
        {
            sw.Restart();
            progress?.Report(Tr("Reading satellite tiles"));
            var tiles = SatelliteTileScanner.Scan(layers, progress);
            world.Satellite = tiles;
            if (tiles is not null)
            {
                (satellite, var problems) = SatelliteTextureLoader.Load(tiles, drive, progress);
                log.Add(satellite is null
                    ? Tr($"Satellite: none of {tiles.Columns * tiles.Rows} tiles could be read ({sw.ElapsedMilliseconds} ms)")
                    : Tr($"Satellite: {satellite.LoadedTiles} of {tiles.Columns * tiles.Rows} tiles, {satellite.Width} px, {satellite.Format} ({sw.ElapsedMilliseconds} ms)"));
                foreach (var p in problems.Take(10))
                    log.Add("  " + p);
                if (problems.Count > 10)
                    log.Add(Tr($"  ... and {problems.Count - 10} more"));
            }
        }
        return new LoadedTerrain(world, WithNew(world, satellite, drive, log, progress), drive, log);
    }

    /// <summary>The satellite picture with what the project has of it and the tiles do not hold yet.</summary>
    private static SatelliteTextures? WithNew(TerrainWorld world, SatelliteTextures? tiles, ProjectDrive? drive, List<string> log, IProgress<string>? progress)
    {
        if (world.NewSatellite is not { } made) return tiles;
        if (made.Sheet is null) return made.Textures = tiles; // the tiles hold it; the project only knows what was under the painting
        var sw = Stopwatch.StartNew();
        made.Textures = SatelliteMaker.Textures(world, made, null, drive, tiles, [], progress);
        log.Add(Tr($"Satellite: the new picture of this project, not yet written into the tiles ({sw.ElapsedMilliseconds} ms)"));
        return made.Textures;
    }

    /// <summary>A folder as the game names it: relative to the project drive, e.g. z\arm\addons\Meravos.</summary>
    public static string? RelativeToDrive(string folder, ProjectDrive drive)
    {
        var rel = Path.GetRelativePath(Path.GetFullPath(drive.Root), Path.GetFullPath(folder));
        return rel.StartsWith("..") || Path.IsPathRooted(rel) ? null : rel;
    }

    /// <summary>
    /// The project drive a file lies on: the nearest folder above it that holds the game data
    /// (an <c>a3</c> folder), e.g. E:\PDrive for E:\PDrive\z\arm\addons\Meravos\Meravos.wrp.
    /// </summary>
    public static ProjectDrive? FindDrive(string filePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir, "a3")))
                return new ProjectDrive(dir);
            dir = Path.GetDirectoryName(dir);
        }
        var p = ProjectDrive.Default;
        return p.IsAvailable ? p : null;
    }

    private static string? FindLayersFolder(string wrpPath, TerrainWorld world, ProjectDrive drive)
    {
        var beside = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(wrpPath))!, "data", "layers");
        if (Directory.Exists(beside))
            return beside;
        // Otherwise where the WRP's own materials point.
        var material = world.Surfaces?.MaterialNames.FirstOrDefault(m => !string.IsNullOrEmpty(m));
        if (material is null) return null;
        var folder = Path.GetDirectoryName(drive.Resolve(material));
        return folder is not null && Directory.Exists(folder) ? folder : null;
    }
}
