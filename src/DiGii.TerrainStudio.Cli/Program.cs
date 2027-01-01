using DiGii.TerrainStudio.Editing;
using DiGii.TerrainStudio.Lines;
using DiGii.TerrainStudio.Checks;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Arma;
using DiGii.TerrainStudio.Formats.Compositions;
using DiGii.TerrainStudio.Formats.Layers;
using DiGii.TerrainStudio.Formats.Models;
using DiGii.TerrainStudio.Formats.Wrp;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Heightmaps;
using DiGii.TerrainStudio.Formats.Prefabs;
using DiGii.TerrainStudio.Formats.Satellite;
using DiGii.TerrainStudio.Formats.Project;
using DiGii.TerrainStudio.Formats.TerrainBuilder;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Rendering;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
Console.OutputEncoding = System.Text.Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

if (args.Length < 2 && args is not ["compositions"])
{
    Console.WriteLine("""
        DiGii Terrain Studio command line

          dts wrp <file.wrp> [--pdrive P:\] [--models]   summary of a WRP (8WVR or OPRW)
          dts tiles <data\layers folder>                  where the satellite tiles lie, from the tile RVMATs
          dts heights <file>                              what a heightmap holds (ASC, XYZ, GeoTIFF, PNG, RAW, WRP)
          dts tb <project.tv4p> [--pdrive P:\] [--save out.dtsproj] [--check]
                                                         imports a Terrain Builder project (read only); --check
                                                         compares Terrain Builder's placement formula with its exported WRP
          dts new <Name> <out.dtsproj> [--heights file] [--size m] [--low m --high m] [--addon z\tag\addons\name]
                                                         a new terrain project, flat or from a heightmap
          dts render <file.wrp|.dtsproj|.tv4p> <out.png> [--pdrive P:\] [--size 1600x900]
                     [--at x,z | --start] [--heading deg] [--pitch deg] [--distance m] [--grid]
                     [--boxes] [--detail px]
                                                         a view of the terrain in 3D, without the editor
          dts map <file.wrp|.dtsproj|.tv4p> <out.png> [--pdrive P:\] [--size 1200x800] [--at x,z] [--metres m]
                  [--looks "satellite;height contours;slope grid shapes;satellite noobjects"] [--labels out.tsv]
                                                         the terrain from straight above, one picture for each look
          dts models <file.wrp|.dtsproj|.tv4p> [--pdrive P:\] [--texture px]
                                                         reads every model and texture of a terrain, reports problems
          dts thumbs <file.wrp|.dtsproj|.tv4p|.tml|model.p3d> <out folder> [--size 128] [--filter text] [--max n]
                                                         thumbnails of the models as the asset browser shows them
          dts check <file.wrp|.dtsproj|.tv4p> [--kind plantinbuilding] [--max 20] [--pdrive P:\]
                                                         what the editor's checks find
          dts find <file.wrp|.dtsproj|.tv4p> "Model=pinus; Kind=Tree; Road=Near; RoadDistance=5; SlopeMin=20" [--max 12] [--pdrive P:\]
                                                         the objects that fit, as the editor's Find does
          dts used <file.wrp|.dtsproj|.tv4p> [--unpack folder [--whole]] [--pdrive P:\]
          dts layers <file.wrp|.dtsproj|.tv4p> <out folder> [--dry] [--pdrive P:\]
                                                        generates the satellite tiles, mask tiles and materials of the ground
          dts quality <file.wrp|.dtsproj|.tv4p> <out folder> --views "name|x,z heading pitch distance;…" [--size 1600x900] [--pdrive P:\]
                                                        each preset of the graphics settings: pictures, frame time and memory
          dts crop <file.wrp|.dtsproj|.tv4p> <out.dtsproj> --west m --south m --size m [--finer -1|1] [--edge]
                                                        a smaller or larger terrain of its own; without an addon folder,
                                                        so nothing is written to the project drive
          dts compositions [--filter name|workshop number] [--save folder] [--pictures folder] [--pdrive P:\]
                                                         the compositions of Arma's own editor on this computer (profiles and
                                                         Workshop), what they need; --save writes them as prefabs
        """);
    return 1;
}

var pdrive = new ProjectDrive(Option("--pdrive") ?? "P:\\");

switch (args[0])
{
    case "wrp":
    {
        var sw = Stopwatch.StartNew();
        var world = WrpImporter.Load(args[1]);
        var h = world.Heights;
        Console.WriteLine($"File         {args[1]}");
        Console.WriteLine($"Format       {world.SourceFormat}   (read in {sw.ElapsedMilliseconds} ms)");
        Console.WriteLine($"Size         {world.SizeMeters:0} m");
        Console.WriteLine($"Height grid  {h.SamplesX} x {h.SamplesZ}, cell {h.CellSize:0.###} m, heights {h.MinHeight:0.00} .. {h.MaxHeight:0.00} m");
        if (world.Surfaces is { } s)
            Console.WriteLine($"Land grid    {s.CellsX} x {s.CellsZ}, cell {s.CellSize:0.###} m, {s.MaterialNames.Length - 1} materials, {s.CellsWithoutMaterial()} cells without material");
        Console.WriteLine($"Objects      {world.Objects.Count:N0} using {world.Models.Count:N0} models");

        foreach (var g in world.Objects.GroupBy(o => world.Models[o.ModelIndex].Category).OrderByDescending(g => g.Count()))
            Console.WriteLine($"  {g.Key,-15} {g.Count(),9:N0}");

        if (HasFlag("--models"))
        {
            sw.Restart();
            ModelBoundsReader.ReadAll(world.Models, pdrive);
            var missing = world.Models.Models.Where(m => !m.HasBounds).ToList();
            Console.WriteLine($"Model boxes  read {world.Models.Count - missing.Count} of {world.Models.Count} from {pdrive.Root} in {sw.ElapsedMilliseconds} ms");
            foreach (var m in missing.Take(15))
                Console.WriteLine($"  missing    {m.Path}: {m.Problem}");
        }

        Console.WriteLine("Most used models:");
        foreach (var g in world.Objects.GroupBy(o => o.ModelIndex).OrderByDescending(g => g.Count()).Take(12))
        {
            var m = world.Models[g.Key];
            var size = m.HasBounds ? $"{(m.BoundsMax!.Value - m.BoundsMin!.Value):0.0}" : "";
            Console.WriteLine($"  {g.Count(),8:N0}  {m.Path}  {size}");
        }

        var first = world.Objects.FirstOrDefault();
        if (world.Objects.Count > 0)
        {
            var p = first.Position;
            Console.WriteLine($"First object {world.Models[first.ModelIndex].Name} at {p.X:0.00} / {p.Z:0.00}, Y {p.Y:0.00}, ground {h.Sample(p.X, p.Z):0.00}");
        }
        return 0;
    }
    case "tiles":
    {
        var set = SatelliteTileScanner.Scan(args[1]);
        if (set is null)
        {
            Console.WriteLine("No tile RVMATs (P_*.rvmat) with a satellite stage found.");
            return 2;
        }
        Console.WriteLine($"Tiles        {set.Columns} x {set.Rows}, {set.MissingTiles()} missing");
        Console.WriteLine($"Tile         {set.TileWorldSize:0.###} m wide, starts every {set.TileStep:0.###} m, used part inset {set.Inset:0.###} m");
        Console.WriteLine($"Column 0     west edge at x = {set.FirstTileWest:0.###}");
        Console.WriteLine($"Row 0        north edge at z = {set.FirstTileNorth:0.###}");
        Console.WriteLine($"Tile [0,0]   {set.SatellitePaths[0, 0]}");
        Console.WriteLine($"Tile [1,0]   {(set.Columns > 1 ? set.SatellitePaths[1, 0] : "-")}");
        Console.WriteLine($"Tile [0,1]   {(set.Rows > 1 ? set.SatellitePaths[0, 1] : "-")}");
        return 0;
    }
    case "map":
    {
        if (args.Length < 3) { Console.WriteLine("dts map <file.wrp|.dtsproj|.tv4p> <out.png>"); return 1; }
        var loaded = args[1].EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) ? TerrainLoader.OpenProject(args[1], null)
            : args[1].EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase) ? TerrainLoader.ImportTerrainBuilder(args[1], Option("--pdrive"), null)
            : TerrainLoader.OpenWrp(args[1], Option("--pdrive"), null);
        foreach (var line in loaded.Log) Console.WriteLine(line);
        var heights = loaded.World.Heights;
        var size = (Option("--size") ?? "1200x800").Split('x').Select(int.Parse).ToArray();
        var at = Option("--at")?.Split(',').Select(float.Parse).ToArray() ?? [heights.SizeX / 2, heights.SizeZ / 2];
        var camera = new Camera();
        camera.LookDown(at[0], at[1], float.Parse(Option("--metres") ?? (heights.SizeZ * 1.04f).ToString()));
        float perPixel = camera.MapHeight / size[1];

        using var gpu = GpuDevice.Create();
        using var scene = new TerrainScene(gpu, loaded.World, loaded.Satellite, loaded.Drive is { } drive ? new ModelAssetReader(drive) : null);
        using var renderer = new SceneRenderer(gpu);
        using var target = RenderTarget.Create(gpu, size[0], size[1]);
        var looks = (Option("--looks") ?? "satellite").Split(';', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < looks.Length; i++)
        {
            var words = looks[i].Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var view = new ViewSettings
            {
                Ground = words.Contains("height") ? GroundColour.Height : words.Contains("slope") ? GroundColour.Slope : GroundColour.Satellite,
                ShowGrid = words.Contains("grid"),
                ShowObjects = !words.Contains("noobjects"),
                MapShapes = words.Contains("shapes"),
                ContourStep = words.Contains("contours") ? GroundStop.ContourStepFor(perPixel) : 0,
                SunDirection = ViewSettings.MapSun,
                SkyColor = new(0.12f, 0.12f, 0.12f),
            };
            view.GroundStops = view.Ground == GroundColour.Slope ? GroundStop.Slopes : GroundStop.Heights(heights.MinHeight, heights.MaxHeight);
            view.ShowWater = view.Ground == GroundColour.Satellite;
            renderer.Render(target, camera, scene, view);
            scene.Objects.Models.LoadWanted();
            renderer.Render(target, camera, scene, view);
            scene.Objects.Models.LoadWanted();
            var frames = Stopwatch.StartNew();
            for (int n = 0; n < 20; n++) renderer.Render(target, camera, scene, view);
            var pixels = target.ReadPixels(gpu);
            var file = looks.Length == 1 ? args[2] : Path.ChangeExtension(args[2], null) + "-" + looks[i].Replace(' ', '-') + ".png";
            Console.WriteLine($"{file}: {perPixel:0.##} m a pixel, {scene.Objects.LastDrawn:N0} objects ({scene.Objects.LastBoxes:N0} as shapes), {frames.ElapsedMilliseconds / 20.0:0.0} ms a frame");
            PngWriter.WriteBgra(file, pixels, size[0], size[1]);
        }
        if (Option("--labels") is { } labels)
        {
            var found = ContourLabels.Find(heights, at[0] - size[0] * perPixel / 2, at[1] + size[1] * perPixel / 2, perPixel, size[0], size[1], GroundStop.ContourStepFor(perPixel) * 5);
            File.WriteAllLines(labels, found.Select(l => FormattableString.Invariant($"contour\t{l.At.X:0.0}\t{l.At.Y:0.0}\t{l.Height:0}\t{l.Angle:0.0}"))
                .Concat(loaded.World.Places.Select(p => FormattableString.Invariant($"place\t{(p.X - at[0]) / perPixel + size[0] / 2f:0.0}\t{(at[1] - p.Z) / perPixel + size[1] / 2f:0.0}\t{p.Name}\t{p.Type}")))
                .Concat((loaded.World.Roads?.Roads ?? []).Select(r => FormattableString.Invariant($"road\t{r.Width / perPixel:0.0}\t{r.Type}\t")
                    + string.Join(' ', r.Points.Select(p => FormattableString.Invariant($"{(p.X - at[0]) / perPixel + size[0] / 2f:0.0},{(at[1] - p.Y) / perPixel + size[1] / 2f:0.0}"))))));
        }
        return 0;
    }

    case "models":
    {
        // Reads every model of a terrain with its textures, as the 3D view does, and reports what fails.
        var world = args[1].EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase)
            ? ProjectFile.Load(args[1]).World
            : args[1].EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase)
                ? TbProjectImporter.Import(args[1], pdrive.IsAvailable ? pdrive : null).World
                : WrpImporter.Load(args[1]);
        var reader = new ModelAssetReader(pdrive);
        ModelBoundsReader.ReadAll(world.Models, pdrive);
        int maxTexture = int.Parse(Option("--texture") ?? "1024");
        var uses = world.Objects.GroupBy(o => o.ModelIndex).ToDictionary(g => g.Key, g => g.Count());
        var sw = Stopwatch.StartNew();
        long vertexBytes = 0, textureBytes = 0, lod0Tris = 0;
        int failed = 0, lodCount = 0, sectionCount = 0;
        var textures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var formats = new Dictionary<string, int>();
        var textureProblems = new List<string>();
        var worst = new List<(string Name, int Tris, int Lods, int Uses)>();
        for (int m = 0; m < world.Models.Count; m++)
        {
            var model = world.Models[m];
            try
            {
                var mesh = reader.LoadMesh(model.Path);
                vertexBytes += mesh.VertexBytes;
                lodCount += mesh.Lods.Count;
                sectionCount += mesh.Lods.Sum(l => l.Sections.Length);
                int tris = mesh.Lods.Count > 0 ? mesh.Lods[0].Triangles : 0;
                lod0Tris += tris;
                worst.Add((model.Name, tris, mesh.Lods.Count, uses.GetValueOrDefault(m)));
                foreach (var p in mesh.MissingParts) Console.WriteLine($"  part not on the drive: {p}, of {model.Path}");
                if (mesh.Lods.Count == 0) Console.WriteLine($"  no visual LOD: {model.Path}");
                else
                {
                    var plain = mesh.Lods[0].Sections.Where(x => x.Texture is null && x.Layers is null).ToList();
                    int plainTris = plain.Sum(x => x.IndexCount / 3);
                    if (plainTris > mesh.Lods[0].Triangles / 4)
                        Console.WriteLine($"  untextured {plainTris * 100 / Math.Max(1, mesh.Lods[0].Triangles)}% ({uses.GetValueOrDefault(m)} placed): {model.Path}  {string.Join(", ", plain.Select(x => x.Material).Distinct())}");
                }
                if (model.HasBounds && mesh.Lods.Count > 0)
                {
                    // The drawn LODs must lie inside the header's box (which also holds the LODs not drawn).
                    var outside = Vector3Max(System.Numerics.Vector3.Max(model.BoundsMin!.Value - mesh.BoundsMin, System.Numerics.Vector3.Zero),
                        System.Numerics.Vector3.Max(mesh.BoundsMax - model.BoundsMax!.Value, System.Numerics.Vector3.Zero));
                    if (outside > 0.05f) Console.WriteLine($"  drawn LODs reach {outside:0.00} m outside the model's box: {model.Path}");
                }
                foreach (var t in mesh.Textures)
                {
                    if (!textures.Add(t)) continue;
                    try
                    {
                        var img = reader.LoadTexture(t, maxTexture);
                        textureBytes += img.Bytes;
                        formats[img.Format.ToString()] = formats.GetValueOrDefault(img.Format.ToString()) + 1;
                    }
                    catch (Exception e)
                    {
                        textureProblems.Add($"{t}: {e.Message}");
                    }
                }
            }
            catch (Exception e)
            {
                failed++;
                Console.WriteLine($"  FAILED {model.Path}: {e.Message}");
            }
        }
        Console.WriteLine($"Models       {world.Models.Count - failed} of {world.Models.Count} read in {sw.ElapsedMilliseconds} ms, {lodCount} visual LODs, {sectionCount} sections");
        Console.WriteLine($"Meshes       {vertexBytes / 1048576.0:0.0} MB of vertices and indices, finest LODs {lod0Tris:N0} triangles in all");
        Console.WriteLine($"Textures     {textures.Count - textureProblems.Count} of {textures.Count} read, {textureBytes / 1048576.0:0.0} MB at most {maxTexture} px: " +
            string.Join(", ", formats.Select(f => $"{f.Value} {f.Key}")));
        foreach (var p in textureProblems.Take(15)) Console.WriteLine("  texture problem: " + p);
        if (textureProblems.Count > 15) Console.WriteLine($"  ... and {textureProblems.Count - 15} more");
        Console.WriteLine("Heaviest finest LODs:");
        foreach (var x in worst.OrderByDescending(x => x.Tris).Take(10))
            Console.WriteLine($"  {x.Tris,8:N0} triangles  {x.Lods,2} LODs  {x.Uses,7:N0} placed  {x.Name}");
        Console.WriteLine("Most placed:");
        foreach (var x in worst.OrderByDescending(x => x.Uses).Take(8))
            Console.WriteLine($"  {x.Uses,7:N0} placed  {x.Tris,8:N0} triangles  {x.Lods,2} LODs  {x.Name}");
        return failed == 0 ? 0 : 2;

        static float Vector3Max(System.Numerics.Vector3 a, System.Numerics.Vector3 b) => MathF.Max(MathF.Max(MathF.Max(a.X, a.Y), MathF.Max(a.Z, b.X)), MathF.Max(b.Y, b.Z));
    }
    case "find":
    {
        if (args.Length < 3) { Console.WriteLine("dts find <file.wrp|.dtsproj|.tv4p> \"Model=pinus; Kind=Tree\""); return 1; }
        var opened = args[1].EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) ? TerrainLoader.OpenProject(args[1])
            : args[1].EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase) ? TerrainLoader.ImportTerrainBuilder(args[1], Option("--pdrive"))
            : TerrainLoader.OpenWrp(args[1], Option("--pdrive"));
        var world = opened.World;
        if (args[2].Contains("Surface") && opened.Drive is { } drive) world.Mask = SurfaceMaskReader.Read(world, drive, []);
        foreach (var asked in args[2].Split('|'))
        {
            var query = Query(asked);
            var sw = Stopwatch.StartNew();
            var found = query.Find(world);
            if (Option("--at")?.Split(',').Select(float.Parse).ToArray() is [var east, var north] && Option("--within") is { } within)
                found = [.. found.Where(k => new System.Numerics.Vector2(world.Objects[k].Position.X - east, world.Objects[k].Position.Z - north).Length() < float.Parse(within))];
            Console.WriteLine($"{found.Count,8:N0} of {world.LiveObjectCount:N0} in {sw.Elapsed.TotalMilliseconds:0} ms: {asked.Trim()}");
            foreach (var g in found.GroupBy(k => world.Objects[k].ModelIndex).OrderByDescending(g => g.Count()).Take(int.Parse(Option("--max") ?? "12")))
                Console.WriteLine($"          {g.Count(),7:N0}  {world.Models[g.Key].Name,-34} e.g. {world.Objects[g.First()].Position.X:0}, {world.Objects[g.First()].Position.Z:0}");
        }
        return 0;
    }
    case "check":
    {
        // What the editor's checks find: plants in buildings and on roads, doubles, gaps under houses ... Only reads.
        if (args.Length < 2) { Console.WriteLine("dts check <file.wrp|.dtsproj|.tv4p> [--kind plantinbuilding] [--max 20]"); return 1; }
        var sw = Stopwatch.StartNew();
        var root = Option("--pdrive"); // else the drive the file lies on, as in the editor: its roads are found by its path there
        var opened = args[1].EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) ? TerrainLoader.OpenProject(args[1])
            : args[1].EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase) ? TerrainLoader.ImportTerrainBuilder(args[1], root)
            : TerrainLoader.OpenWrp(args[1], root);
        var world = opened.World;
        if (opened.Drive is not { IsAvailable: true } drive) { Console.WriteLine("No project drive: the models cannot be read. Name it with --pdrive."); return 1; }
        long loaded = sw.ElapsedMilliseconds;
        sw.Restart();
        var plans = new WallPlanReader(drive);
        var found = new TerrainChecker(world, new ObjectIndex(world), m => plans.Read(world.Models[m])).Run();
        Console.WriteLine($"{world.Name}: {world.LiveObjectCount:N0} objects, {world.Roads?.Roads.Count ?? 0} roads (opened in {loaded} ms, checked in {sw.ElapsedMilliseconds} ms)");
        int max = int.Parse(Option("--max") ?? "8");
        foreach (var kind in Enum.GetValues<CheckKind>())
        {
            if (Option("--kind") is { } only && !kind.ToString().Equals(only, StringComparison.OrdinalIgnoreCase)) continue;
            var list = found.Where(f => f.Kind == kind).OrderByDescending(f => f.Amount).ToList();
            Console.WriteLine($"{list.Count,6}  {Finding.LevelOf(kind),-8} {kind}");
            foreach (var f in list.Take(max))
            {
                var o = world.Objects[f.Object];
                Console.WriteLine($"          {world.Models[o.ModelIndex].Name,-34} {o.Transform.M41,7:0} {o.Transform.M43,7:0}  {(f.Amount > 0 ? $"{f.Amount:0.00} m" : ""),-8} {(f.Other >= 0 ? world.Models[world.Objects[f.Other].ModelIndex].Name : "")}  [{world.Layers[o.Layer].Name}]");
            }
        }
        return found.Any(f => f.Level == CheckLevel.Error) ? 2 : 0;
    }
    case "compositions":
    {
        // The compositions of the game's editor on this computer, what they need, and those named by --filter as prefabs. Only reads the game's files.
        var sw = Stopwatch.StartNew();
        var libraries = ArmaFolders.SteamLibraries();
        var items = ArmaFolders.WorkshopItems(libraries).ToList();
        var problems = new List<string>();
        var found = ArmaFolders.Profiles().SelectMany(p => CompositionFinder.InProfile(p, problems)).Concat(CompositionFinder.InWorkshop(items, problems))
            .Where(f => Option("--filter") is not { } only || f.Composition.Name.Contains(only, StringComparison.OrdinalIgnoreCase) || f.WorkshopId.ToString() == only).ToList();
        long read = sw.ElapsedMilliseconds;
        sw.Restart();
        var classes = GameClasses.Load(ArmaFolders.Game(libraries), items, Path.Combine(TerrainLoader.CacheFolder, "game-classes.bin"));
        Console.WriteLine($"{found.Count} compositions read in {read} ms; {classes.Count:N0} classes of {classes.AddonFiles:N0} addons in {sw.ElapsedMilliseconds} ms ({classes.ReadAnew} read anew)");
        foreach (var p in problems.Concat(classes.Problems)) Console.WriteLine("  problem: " + p);
        var there = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var pictures = Option("--pictures");
        var save = Option("--save");
        using var gpu = pictures is null ? null : GpuDevice.Create();
        using var drawer = gpu is null ? null : new ThumbnailRenderer(gpu, new ModelAssetReader(pdrive), int.Parse(Option("--size") ?? "512"));
        var reports = found.Select(f => (Found: f, Report: new CompositionReport(f.Composition, classes, m => there.TryGetValue(m, out bool t) ? t : there[m] = pdrive.Exists(m)))).ToList();
        var models = new ModelLibrary();
        if (save is not null || pictures is not null)
        {
            foreach (var m in reports.SelectMany(r => r.Report.Models)) models.GetOrAdd(m);
            ModelBoundsReader.ReadAll(models, pdrive);
        }
        Vector3? CenterOf(string m) => models.TryGetIndex(m, out int i) ? models[i].Center : null;
        foreach (var (f, report) in reports)
        {
            Console.WriteLine($"{(f.Profile is { } own ? own.Name : f.WorkshopId.ToString()),-16} {f.Composition.Name,-44} {report.Usable,6:N0} of {f.Composition.Objects.Count,6:N0}  "
                + string.Join(", ", Enum.GetValues<LeftOut>().Where(w => w != LeftOut.No && report.Count(w) > 0).Select(w => $"{report.Count(w)} {w}")) + $"  [{string.Join(", ", report.Needs.Select(n => $"{n.Name} {n.OnDrive}/{n.Objects}{(n.Installed ? "" : "!")}"))}]");
            if (pictures is null && save is null) continue;
            var prefab = report.ToPrefab(CenterOf, f.WorkshopId);
            if (prefab.Items.Count == 0) continue;
            var file = string.Concat(prefab.Name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            if (save is not null) PrefabFile.Write(Path.Combine(save, file + PrefabFile.Extension), prefab);
            if (drawer is null) continue;
            Directory.CreateDirectory(pictures!);
            var flat = prefab.PlaceFlat(prefab.Items.Select(i => CenterOf(i.Model)!.Value).ToList());
            if (drawer.Render(prefab.Items.Select((i, k) => (i.Model, flat[k])).ToList()) is { } px)
                PngWriter.WriteBgra(Path.Combine(pictures!, file + ".png"), px, drawer.Size, drawer.Size, keepAlpha: true);
        }
        return 0;
    }
    case "used":
    {
        // Which mods and DLCs a terrain takes something from, and what its config.cpp has to require for them.
        if (args.Length < 2) { Console.WriteLine("dts used <file.wrp|.dtsproj|.tv4p> [--unpack folder] [--whole]"); return 1; }
        var root = Option("--pdrive");
        var opened = args[1].EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) ? TerrainLoader.OpenProject(args[1])
            : args[1].EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase) ? TerrainLoader.ImportTerrainBuilder(args[1], root)
            : TerrainLoader.OpenWrp(args[1], root);
        var world = opened.World;
        var drive = opened.Drive ?? pdrive;
        var libraries = ArmaFolders.SteamLibraries();
        var classes = GameClasses.Load(ArmaFolders.Game(libraries), ArmaFolders.WorkshopItems(libraries), Path.Combine(TerrainLoader.CacheFolder, "game-classes.bin"));
        var used = new UsedContent(world, classes, drive);
        foreach (var s in used.Sources)
        {
            Console.WriteLine($"{s.Name,-32} {s.Models,5:N0} models {s.Objects,9:N0} objects {s.Files.Count(f => f.Kind == UseKind.Ground),4} ground {s.Files.Count(f => f.Kind == UseKind.Road),4} roads"
                + (s.NotOnDrive > 0 ? $"  {s.NotOnDrive} not on the project drive" : "") + (s.IsCreatorDlc ? "  creator DLC" : s.Mod is { WorkshopId: > 0 } m ? "  " + ArmaFolders.WorkshopPage(m.WorkshopId) : ""));
            if (!s.IsGame) Console.WriteLine("    " + (s.Addons.Count == 0 ? "addon unknown" : string.Join(", ", s.Addons)) + (s.Guessed ? "  (names of the files; it is encrypted)" : ""));
        }
        Console.WriteLine(used.ConfigFile is null ? "No config.cpp found." : $"{used.ConfigFile} requires {string.Join(", ", used.Required)}; missing: {(used.NotRequired.Count == 0 ? "nothing" : string.Join(", ", used.NotRequired))}");
        if (Option("--unpack") is { } to)
        {
            var target = new ProjectDrive(to);
            Directory.CreateDirectory(target.Root);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var plan = ModUnpacker.Plan(classes, used.Mods.SelectMany(s => s.Files).Select(f => f.Path), target, world.AddonPath);
            Console.WriteLine($"planned in {watch.ElapsedMilliseconds} ms");
            foreach (var m in plan) Console.WriteLine($"{m.Mod.Name,-32} {m.Needed.Count} addons, {m.NeededBytes / 1e6:N0} MB of {m.All.Count} addons, {m.AllBytes / 1e6:N0} MB");
            var result = ModUnpacker.Unpack(plan.SelectMany(m => args.Contains("--whole") ? m.All : m.Needed).ToList(), target);
            Console.WriteLine($"{result.Files:N0} files, {result.Bytes / 1e6:N0} MB in {watch.ElapsedMilliseconds} ms; {result.Kept} were there");
            foreach (var p in result.Problems) Console.WriteLine("  problem: " + p);
        }
        return 0;
    }
    case "thumbs":
    {
        // Thumbnails of models, as the asset browser shows them, and one sheet with all of them.
        if (args.Length < 3) { Console.WriteLine("dts thumbs <file.wrp|.dtsproj|.tv4p|.tml|model.p3d> <out folder>"); return 1; }
        var src = args[1];
        List<string> paths;
        if (src.EndsWith(".p3d", StringComparison.OrdinalIgnoreCase)) paths = [src];
        else if (src.EndsWith(".tml", StringComparison.OrdinalIgnoreCase)) paths = TmlFile.Load(src).Templates.Select(t => t.File).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        else
        {
            var w = src.EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) ? ProjectFile.Load(src).World
                : src.EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase) ? TbProjectImporter.Import(src, pdrive.IsAvailable ? pdrive : null).World
                : WrpImporter.Load(src);
            paths = w.Models.Models.Select(m => m.Path).ToList();
        }
        if (Option("--filter") is { } filter) paths = paths.Where(p => p.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
        if (Option("--max") is { } maxText) paths = paths.Take(int.Parse(maxText)).ToList();
        int size = int.Parse(Option("--size") ?? "128");
        Directory.CreateDirectory(args[2]);
        using var gpu = GpuDevice.Create();
        using var thumbs = new ThumbnailRenderer(gpu, new ModelAssetReader(pdrive), size);
        var sw = Stopwatch.StartNew();
        var done = new List<(string Name, byte[] Pixels)>();
        int empty = 0, failedThumbs = 0;
        foreach (var path in paths)
        {
            try
            {
                var px = thumbs.Render(path);
                if (px is null) { empty++; continue; }
                var name = Path.GetFileNameWithoutExtension(path);
                PngWriter.WriteBgra(Path.Combine(args[2], name + ".png"), px, size, size, keepAlpha: true);
                done.Add((name, px));
            }
            catch (Exception e) { failedThumbs++; Console.WriteLine($"  {path}: {e.Message}"); }
        }
        Console.WriteLine($"Thumbnails  {done.Count} of {paths.Count} in {sw.ElapsedMilliseconds} ms ({(done.Count > 0 ? sw.ElapsedMilliseconds / done.Count : 0)} ms each), {empty} with nothing visible, {failedThumbs} failed");
        if (done.Count > 0)
        {
            // A sheet on the asset panel's grey, to judge them as the browser shows them.
            int cols = Math.Min(done.Count, 10), rows = (done.Count + cols - 1) / cols;
            int sheetW = cols * size, sheetH = rows * size;
            var sheet = new byte[sheetW * sheetH * 4];
            for (int i = 0; i < sheet.Length; i += 4) { sheet[i] = 0x2c; sheet[i + 1] = 0x28; sheet[i + 2] = 0x26; sheet[i + 3] = 255; }
            for (int k = 0; k < done.Count; k++)
            {
                int ox = k % cols * size, oy = k / cols * size;
                var px = done[k].Pixels;
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        int si = (y * size + x) * 4, di = ((oy + y) * sheetW + ox + x) * 4;
                        int a = px[si + 3];
                        for (int c = 0; c < 3; c++) sheet[di + c] = (byte)((px[si + c] * a + sheet[di + c] * (255 - a)) / 255);
                    }
            }
            var sheetPath = Path.Combine(args[2], "_sheet.png");
            PngWriter.WriteBgra(sheetPath, sheet, sheetW, sheetH);
            Console.WriteLine($"Sheet       {sheetPath} ({cols} x {rows})");
        }
        return 0;
    }
    case "model":
    {
        // One model: its visual LODs and what each section is drawn with.
        var mesh = new ModelAssetReader(pdrive).LoadMesh(args[1]);
        Console.WriteLine($"{mesh.Path}: {mesh.Lods.Count} visual LODs, box {mesh.BoundsMin} .. {mesh.BoundsMax}");
        foreach (var p in mesh.MissingParts) Console.WriteLine($"  part not on the drive: {p}");
        foreach (var lod in mesh.Lods)
        {
            Console.WriteLine($"  LOD {lod.Resolution,-6} {lod.Vertices.Length,7:N0} vertices {lod.Triangles,7:N0} triangles {lod.Sections.Length,3} sections");
            if (lod != mesh.Lods[0] && !HasFlag("--all")) continue;
            foreach (var sec in lod.Sections)
            {
                Console.WriteLine($"      {sec.IndexCount / 3,7:N0} tris  {(sec.Layers is not null ? "multi material" : sec.Texture ?? "(colour " + sec.Color + ")")}  {sec.Material}");
                foreach (var st in sec.Layers ?? Array.Empty<MaterialStage>())
                    Console.WriteLine($"                  uv{st.UvSet} x{st.Uv.X:0.##} {st.Texture ?? "(colour " + st.Color + ")"}");
            }
        }
        return 0;
    }
    case "paa":
    {
        var sw = Stopwatch.StartNew();
        var img = DiGii.TerrainStudio.Formats.Textures.PaaImage.Load(args[1]);
        Console.WriteLine($"{img.Format} {img.Width} x {img.Height}, {img.Mips.Count} mips, first {img.Mips.FirstOrDefault()?.Length} bytes ({sw.ElapsedMilliseconds} ms)");
        if (Option("--out") is { } to)
        {
            int level = int.Parse(Option("--mip") ?? "0"), across = Math.Max(1, img.Width >> level), down = Math.Max(1, img.Height >> level);
            var rgba = BlockColours.Decode(img.Mips[level], across, down, img.Format == DiGii.TerrainStudio.Formats.Textures.PaaFormat.Dxt1 ? BlockFormat.Bc1 : BlockFormat.Bc3);
            for (int i = 0; i < rgba.Length; i += 4) (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
            PngWriter.WriteBgra(to, rgba, across, down);
        }
        return 0;
    }
    case "heights":
    {
        var sw = Stopwatch.StartNew();
        var r = HeightmapReader.Read(args[1]);
        Console.WriteLine($"{r.Describe()}   (read in {sw.ElapsedMilliseconds} ms)");
        if (r.SuggestMapframe() is { } m)
            Console.WriteLine($"Mapframe     {m.GridSize} x {m.CellSize:0.###} m = {m.SizeMeters:0} m, texture layer {m.TextureLayerSize:0.##} m, {m.Tiles.Count} x {m.Tiles.Count} tiles, origin {m.Easting:0.##} / {m.Northing:0.##}");
        return 0;
    }

    case "new":
    {
        if (args.Length < 3) { Console.WriteLine("dts new <Name> <out.dtsproj> [--heights file] [--size m]"); return 1; }
        string name = args[1];
        HeightRaster? raster = Option("--heights") is { } hf ? HeightmapReader.Read(hf) : null;
        var frame = raster?.SuggestMapframe() ?? Mapframe.Suggest(double.Parse(Option("--size") ?? "10240"));
        foreach (var p in frame.Check()) Console.WriteLine((p.IsError ? "error: " : "warning: ") + p.Message);
        if (frame.Check().Any(p => p.IsError)) return 1;
        var options = new HeightFitOptions { Lowest = float.Parse(Option("--low") ?? "0"), Highest = float.Parse(Option("--high") ?? "500") };
        var (heights, notes) = raster is null ? (HeightmapFitter.Flat(frame, 10), (IReadOnlyList<string>)["Flat at 10 m."]) : HeightmapFitter.Fit(raster, frame, options);
        foreach (var n in notes) Console.WriteLine(n);
        var addon = Option("--addon") ?? $@"z\yourtag\addons\{name.ToLowerInvariant()}";
        var t = TerrainLoader.CreateNew(name, addon, frame, heights, Option("--pdrive"));
        ProjectFile.Save(args[2], t.World, t.Drive?.Root);
        Console.WriteLine($"Written      {args[2]}: {frame.SizeMeters:0} m, heights {heights.MinHeight:0.##} .. {heights.MaxHeight:0.##} m, {frame.Tiles.Count} x {frame.Tiles.Count} tiles");
        return 0;
    }

    case "render":
    {
        if (args.Length < 3) { Console.WriteLine("dts render <file.wrp|.dtsproj|.tv4p> <out.png>"); return 1; }
        var sw = Stopwatch.StartNew();
        var progress = new Progress<string>(m => Console.WriteLine("  " + m));
        var loaded = args[1].EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase)
            ? TerrainLoader.OpenProject(args[1], progress)
            : args[1].EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase)
                ? TerrainLoader.ImportTerrainBuilder(args[1], Option("--pdrive"), progress)
                : TerrainLoader.OpenWrp(args[1], Option("--pdrive"), progress);
        foreach (var line in loaded.Log) Console.WriteLine(line);

        var size = (Option("--size") ?? "1600x900").Split('x');
        int w = int.Parse(size[0]), hgt = int.Parse(size[1]);
        float s = loaded.World.SizeMeters;
        var at = Option("--at")?.Split(',').Select(float.Parse).ToArray() ?? new[] { s / 2, s / 2 };
        float heading = float.Parse(Option("--heading") ?? "20") * MathF.PI / 180;
        float pitch = -float.Parse(Option("--pitch") ?? "45") * MathF.PI / 180;
        float distance = float.Parse(Option("--distance") ?? (s * 0.95f).ToString());
        var target = new System.Numerics.Vector3(at[0], loaded.World.Heights.Sample(at[0], at[1]), at[1]);

        if (Option("--sculpt") is { } strokes) Sculpt(loaded.World, strokes);
        if (Option("--lines") is { } lineFile) foreach (var l in File.ReadAllLines(lineFile).Where(l => l.Contains('|'))) Line(loaded.World, loaded.Drive!, l);

        using var gpu = GpuDevice.Create();
        Console.WriteLine($"GPU          {gpu.AdapterName} ({gpu.FeatureLevel})");
        var upload = Stopwatch.StartNew();
        var assets = loaded.Drive is { } drive && !HasFlag("--boxes") ? new ModelAssetReader(drive) : null;
        using var scene = new TerrainScene(gpu, loaded.World, loaded.Satellite, assets);
        if (Option("--find") is { } sought) // lit as when they are selected
        {
            var lit = Query(sought).Find(loaded.World);
            if (Option("--within") is { } within) lit = [.. lit.Where(k => new System.Numerics.Vector2(loaded.World.Objects[k].Position.X - at[0], loaded.World.Objects[k].Position.Z - at[1]).Length() < float.Parse(within))];
            scene.Objects.SetHighlights([], lit);
            Console.WriteLine($"Found        {lit.Count:N0} objects");
        }
        if (Option("--paint") is not null || (Option("--ground") ?? "") is "surfaces" or "textures" || Option("--more") is { } jobs && File.ReadAllText(jobs) is var text && (text.Contains("textures") || text.Contains("game") || text.Contains("picture") || text.Contains("surfaces") || text.Contains("|paint")))
        {
            var took = Stopwatch.StartNew();
            var notes = new List<string>();
            loaded.World.Mask = SurfaceMaskReader.Read(loaded.World, loaded.Drive!, notes);
            Console.WriteLine($"Mask         {loaded.World.Mask?.Size} px in {took.ElapsedMilliseconds} ms");
            took.Restart();
            var pictures = loaded.World.Mask is { } mask ? SurfaceMaskReader.ReadTextures(mask, loaded.Drive!) : null;
            foreach (var n in notes.Concat(pictures?.Problems ?? [])) Console.WriteLine(n);
            if (Option("--paint") is { } paint) Paint(loaded.World, paint);
            if (loaded.Drive!.Exists(@"a3\map_data\middle_mco.paa"))
            {
                var grain = DiGii.TerrainStudio.Formats.Textures.PaaImage.Load(loaded.Drive.Resolve(@"a3\map_data\middle_mco.paa"));
                scene.SetMiddle(grain.Width, [.. grain.Mips]);
            }
            scene.SetSurfaces(loaded.World.Mask, pictures, loaded is { World.Mask: { } m0, Satellite: { } sat0 } ? BlockColours.InSatellite(m0, sat0, loaded.World.Heights) : null);
            Console.WriteLine($"Surfaces     {pictures?.Size} px pictures, on the graphics card after {took.ElapsedMilliseconds} ms");
        }
        using var renderer = new SceneRenderer(gpu);
        using var target2 = RenderTarget.Create(gpu, w, hgt);
        var camera = new Camera();
        if (HasFlag("--start") && StartView.Apply(camera, loaded.World) is { } place) // the editor's first view
            Console.WriteLine($"Start view   looks at X {place.X:0} Z {place.Z:0}");
        else camera.LookAt(target, heading, pitch, distance);
        var view = new ViewSettings { GroundRelief = HasFlag("--relief"), ShowGrid = HasFlag("--grid"), ShowTiles = HasFlag("--tiles") };
        if (Option("--contours") is { } contours) view.ContourStep = float.Parse(contours);
        if (Option("--ground") is { } groundBy)
        {
            view.Ground = Enum.Parse<GroundColour>(groundBy, ignoreCase: true);
            view.GroundStops = view.Ground == GroundColour.Slope ? GroundStop.Slopes : GroundStop.Heights(loaded.World.Heights.MinHeight, loaded.World.Heights.MaxHeight);
        }
        if (Option("--detail") is { } detail) view.ModelDetail = float.Parse(detail);
        if (Option("--gizmo") is { } gizmoMode)
        {
            // Handles on the ground in the middle of the picture, as the editor shows them on a selection.
            var centreRay = camera.RayDirection(w / 2f, hgt / 2f, w, hgt);
            var gizmoAt = loaded.World.Heights.Raycast(camera.Position, centreRay, 100_000f) ?? camera.Position + centreRay * 100;
            view.Gizmo = new GizmoState
            {
                Mode = Enum.Parse<GizmoMode>(gizmoMode, ignoreCase: true),
                Origin = gizmoAt,
                Hot = Option("--hot") is { } hot ? Enum.Parse<GizmoHandle>(hot, ignoreCase: true) : GizmoHandle.None,
            };
        }
        renderer.Render(target2, camera, scene, view);
        Console.WriteLine($"Upload       terrain and first frame {upload.ElapsedMilliseconds} ms");
        if (assets is not null)
        {
            // The first frame asked for the models it needs; load them all before the picture.
            var models = Stopwatch.StartNew();
            var cache = scene.Objects.Models;
            cache.LoadWanted();
            renderer.Render(target2, camera, scene, view);
            cache.LoadWanted(); // LOD choice can ask for a few more once real sizes are known
            Console.WriteLine($"Models       {cache.Loaded} loaded, {cache.FailedCount} failed in {models.ElapsedMilliseconds} ms, {cache.GpuBytes / 1048576.0:0} MB on the graphics card");
            foreach (var p in cache.Problems.Take(10)) Console.WriteLine("  problem: " + p);
        }
        renderer.Render(target2, camera, scene, view);
        var pixels = target2.ReadPixels(gpu);
        Console.WriteLine($"Rendered     {w} x {hgt}, {renderer.LastTerrainChunks} terrain chunks, {scene.Objects.LastDrawn:N0} objects ({scene.Objects.LastBoxes:N0} as boxes), {renderer.LastModelTriangles:N0} model triangles, {scene.Objects.DrawCount} model draws");
        var frames = Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) renderer.Render(target2, camera, scene, view);
        target2.ReadPixels(gpu);
        Console.WriteLine($"Frame time   {frames.ElapsedMilliseconds / 20.0:0.0} ms (average of 20, includes a read-back)");
        if (Option("--more") is { } moreFile)
        {
            // More pictures of the same terrain without loading it again: name | x,z heading pitch distance | none, height or slope | contours | strokes
            foreach (var job in File.ReadAllLines(moreFile).Where(l => l.Contains('|')).Select(l => l.Split('|', StringSplitOptions.TrimEntries)))
            {
                var c = job[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).SelectMany(v => v.Split(',')).Select(float.Parse).ToArray();
                camera.LookAt(new(c[0], loaded.World.Heights.Sample(c[0], c[1]), c[1]), c[2] * MathF.PI / 180, -c[3] * MathF.PI / 180, c[4]);
                view.AsInGame = job[2] == "game";
                view.Ground = job[2] is "none" or "game" ? default : Enum.Parse<GroundColour>(job[2], ignoreCase: true);
                view.GroundStops = view.Ground == GroundColour.Slope ? GroundStop.Slopes : GroundStop.Heights(loaded.World.Heights.MinHeight, loaded.World.Heights.MaxHeight);
                view.ShowTiles = job[3].EndsWith('t');
                view.ContourStep = float.Parse(job[3].TrimEnd('t'));
                var moved = Enumerable.Empty<int>();
                RoadTry? road = null;
                float[] natural = [];
                Action? back = null;
                if (job[4].StartsWith("road "))
                {
                    var before = loaded.World.Heights.Heights.ToArray();
                    var made = road = Road(loaded.World, job[4][5..]);
                    var was = new HeightField(loaded.World.Heights.SamplesX, loaded.World.Heights.SamplesZ, loaded.World.Heights.CellSize, before);
                    natural = DiGii.TerrainStudio.Roads.RoadCurve.Every(loaded.World.Roads!.Roads[^1].Points, 6).Points.Select(p => was.Sample(p.X, p.Y)).ToArray();
                    moved = made.SelectMany(e => e.Change.Objects).ToHashSet();
                    var roadsBefore = made.Roads;
                    back = () => { for (int k = made.Count - 1; k >= 0; k--) made[k].Edit.Revert(loaded.World); loaded.World.HeightLayers.Clear(); loaded.World.Roads = roadsBefore; };
                }
                else
                if (job[4].StartsWith("paint "))
                {
                    var made = Paint(loaded.World, job[4][6..]);
                    back = () => { for (int k = made.Count - 1; k >= 0; k--) scene.UpdateMask(made[k].Revert(loaded.World).Surface!.Value); };
                    scene.UpdateMask(new(0, 0, loaded.World.Mask!.Size - 1, loaded.World.Mask.Size - 1));
                }
                else if (job[4].StartsWith("picture "))
                {
                    scene.SetSatellite(Picture(loaded.World, loaded.Drive!, loaded.Satellite!, job[4][8..]));
                    back = () => scene.SetSatellite(loaded.Satellite);
                }
                else if (job[4].Length > 0)
                {
                    var edits = Sculpt(loaded.World, job[4]);
                    moved = edits.SelectMany(e => e.Change.Objects).ToHashSet();
                    back = () => { for (int k = edits.Count - 1; k >= 0; k--) edits[k].Revert(loaded.World); loaded.World.HeightLayers.Clear(); };
                }
                Draw();
                PngWriter.WriteBgra(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[2]))!, job[0] + ".png"), target2.ReadPixels(gpu), w, hgt);
                Console.WriteLine($"Written      {job[0]}.png");
                if (Option("--shadows") is { } shadowDistance)
                {
                    // The same with shadows, and what they cost.
                    double without = Time();
                    view.ShadowDistance = float.Parse(shadowDistance);
                    Draw();
                    PngWriter.WriteBgra(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[2]))!, job[0] + "-shadows.png"), target2.ReadPixels(gpu), w, hgt);
                    double with = Time();
                    Console.WriteLine($"Shadows      {without:0.0} ms a frame without, {with:0.0} ms with; {renderer.LastModelTriangles / 1e6:0.0} M triangles in view, {renderer.LastShadowTriangles / 1e6:0.0} M for the shadows");
                    view.ShadowDistance = 0;

                    double Time()
                    {
                        target2.ReadPixels(gpu);
                        var clock = Stopwatch.StartNew();
                        double asking = 0; // the processor's share
                        for (int i = 0; i < 40; i++)
                        {
                            double from = clock.Elapsed.TotalMilliseconds;
                            renderer.Render(target2, camera, scene, view);
                            asking += clock.Elapsed.TotalMilliseconds - from;
                            if (i % 4 == 3) target2.ReadPixels(gpu);
                        }
                        Console.WriteLine($"             {asking / 40:0.0} ms of it on the processor");
                        return clock.Elapsed.TotalMilliseconds / 40;
                    }
                }
                foreach (var hour in (Option("--times") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    DayLight.At(double.Parse(hour, System.Globalization.CultureInfo.InvariantCulture), double.Parse(Option("--latitude") ?? "39"), int.Parse(Option("--day") ?? "172")).Apply(view);
                    view.ShadowDistance = 800;
                    Draw();
                    PngWriter.WriteBgra(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[2]))!, job[0] + "-" + hour + ".png"), target2.ReadPixels(gpu), w, hgt);
                    view.ShadowDistance = 0;
                    DayLight.Usual.Apply(view);
                }
                if (road is not null)
                {
                    // Where the road's points and its middle line lie in the picture, and its heights before and now.
                    var m = camera.ViewProjection(w / (float)hgt);
                    var (line, _) = DiGii.TerrainStudio.Roads.RoadCurve.Every(loaded.World.Roads!.Roads[^1].Points, 6);
                    string At(Vector2 p)
                    {
                        var q = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(p.X, loaded.World.Heights.SurfaceHeight(p.X, p.Y), p.Y, 1), m);
                        return $"{(q.X / q.W + 1) / 2 * w:0.0} {(1 - q.Y / q.W) / 2 * hgt:0.0}";
                    }
                    Console.WriteLine($"Handles      {string.Join(",", road.Points.Select(At))}");
                    Console.WriteLine($"Middle       {string.Join(",", line.Select(At))}");
                    Console.WriteLine($"Natural      {string.Join(",", natural.Select(v => v.ToString("0.0")))}");
                    Console.WriteLine($"Now          {string.Join(",", line.Select(p => loaded.World.Heights.Sample(p.X, p.Y).ToString("0.0")))}");
                }
                foreach (var ring in job.Skip(5).Where(r => r.Length > 0)) Ring(ring);
                if (back is not null) { back(); Draw(); }

                void Draw()
                {
                    scene.UpdateHeights();
                    scene.Objects.Update(moved);
                    renderer.Render(target2, camera, scene, view);
                    scene.Objects.Models.LoadWanted();
                    renderer.Render(target2, camera, scene, view);
                    scene.Objects.Models.LoadWanted();
                    renderer.Render(target2, camera, scene, view);
                }
            }
        }
        foreach (var ring in (Option("--ring") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)) Ring(ring);

        void Ring(string ring)
        {
            if (ring.StartsWith("pts "))
            {
                // Where places on the ground lie in the picture.
                var vp = camera.ViewProjection(w / (float)hgt);
                Console.WriteLine($"Places       {string.Join(",", ring[4..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(',').Select(float.Parse).ToArray()).Select(p => System.Numerics.Vector4.Transform(new System.Numerics.Vector4(p[0], loaded.World.Heights.SurfaceHeight(p[0], p[1]), p[1], 1), vp)).Select(q => $"{(q.X / q.W + 1) / 2 * w:0.0} {(1 - q.Y / q.W) / 2 * hgt:0.0}"))}");
                return;
            }
            // Where a circle on the ground (x,z,radius) lies in the picture, as an SVG path.
            var c = ring.Split(',').Select(float.Parse).ToArray();
            var m = camera.ViewProjection(w / (float)hgt);
            var path = Enumerable.Range(0, 96).Select(k =>
            {
                float turn = k * MathF.Tau / 96, x = c[0] + MathF.Cos(turn) * c[2], z = c[1] + MathF.Sin(turn) * c[2];
                var p = System.Numerics.Vector4.Transform(new System.Numerics.Vector4(x, loaded.World.Heights.SurfaceHeight(x, z), z, 1), m);
                return $"{(p.X / p.W + 1) / 2 * w:0} {(1 - p.Y / p.W) / 2 * hgt:0}";
            });
            var hf = loaded.World.Heights;
            float now = hf.SurfaceHeight(c[0], c[1]), slope = MathF.Acos(hf.Normal(c[0], c[1]).Y) * 180 / MathF.PI;
            Console.WriteLine($"Ring {ring} {now:0.0} m, slope {slope:0.0} M{string.Join("L", path)}Z");
        }
        foreach (var px in (Option("--pick") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            // What lies under a pixel of the picture: for checking what is drawn where.
            var xy = px.Split(',').Select(float.Parse).ToArray();
            var hit = ObjectPicker.Pick(loaded.World, camera.Position, camera.RayDirection(xy[0], xy[1], w, hgt), 5000);
            Console.WriteLine(hit is { } hh
                ? $"Pixel {px,-10} {loaded.World.Models[loaded.World.Objects[hh.Index].ModelIndex].Path} at {hh.Distance:0} m (object {hh.Index}, X {loaded.World.Objects[hh.Index].Position.X:0} Z {loaded.World.Objects[hh.Index].Position.Z:0})"
                : $"Pixel {px,-10} no object");
        }
        PngWriter.WriteBgra(args[2], pixels, w, hgt, keepAlpha: true);
        Console.WriteLine($"Written      {args[2]} (total {sw.ElapsedMilliseconds} ms)");
        return 0;
    }
    case "layers":
    {
        if (args.Length < 3) { Console.WriteLine("dts layers <file.wrp|.dtsproj|.tv4p> <out folder> [--dry]"); return 1; }
        var loaded = args[1].EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) ? TerrainLoader.OpenProject(args[1])
            : args[1].EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase) ? TerrainLoader.ImportTerrainBuilder(args[1], Option("--pdrive"))
            : TerrainLoader.OpenWrp(args[1], Option("--pdrive"));
        if (loaded.Drive is not { } drive) { Console.WriteLine("The project drive was not found."); return 1; }
        var notes = new List<string>();
        var clock = Stopwatch.StartNew();
        if (SurfaceMaskFiles.Open(loaded.World, loaded.Satellite, drive, notes) is not { } opened) { foreach (var n in notes) Console.WriteLine(n); return 1; }
        Console.WriteLine($"mask read in {clock.Elapsed.TotalSeconds:0.0} s");
        clock.Restart();
        var plan = LayerWriter.Plan(loaded.World, opened.Mask, drive, args[2], new LayerOptions { Colours = opened.Colours });
        Console.WriteLine($"compared in {clock.Elapsed.TotalSeconds:0.0} s: {plan.MaskTiles} mask tiles, {plan.SatelliteTiles} satellite tiles and {plan.MaterialFiles} materials to write; the ground's materials {(plan.Grid == loaded.World.Surfaces ? "stay as they are" : "change")}");
        foreach (var n in plan.Notes) Console.WriteLine("  " + n);
        if (args.Contains("--dry")) return 0;
        if (plan.Own) { Console.WriteLine("That is the terrain's own folder. This tool writes into another one only; the editor makes a copy of the old tiles first."); return 1; }
        var report = LayerWriter.Write(plan);
        Console.WriteLine($"written in {report.Time.TotalSeconds:0.0} s");
        foreach (var n in report.Notes.Skip(plan.Notes.Count)) Console.WriteLine("  " + n);
        return 0;
    }

    case "quality":
    {
        var loaded = args[1].EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) ? TerrainLoader.OpenProject(args[1])
            : args[1].EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase) ? TerrainLoader.ImportTerrainBuilder(args[1], Option("--pdrive"))
            : TerrainLoader.OpenWrp(args[1], Option("--pdrive"));
        var (world, drive) = (loaded.World, loaded.Drive!);
        var size = (Option("--size") ?? "1600x900").Split('x').Select(int.Parse).ToArray();
        Directory.CreateDirectory(args[2]);
        world.Mask = SurfaceMaskReader.Read(world, drive, []);
        var pictures = world.Mask is { } mask ? SurfaceMaskReader.ReadTextures(mask, drive) : null;
        var colours = world.Mask is { } m && loaded.Satellite is { } sat ? BlockColours.InSatellite(m, sat, world.Heights) : null;
        using var gpu = GpuDevice.Create();
        Console.WriteLine(gpu.AdapterName);
        foreach (var (name, quality) in new[] { ("low", GraphicsQuality.Low), ("medium", GraphicsQuality.Medium), ("high", GraphicsQuality.High), ("highest", GraphicsQuality.Highest) })
        {
            using var scene = new TerrainScene(gpu, world, loaded.Satellite, new ModelAssetReader(drive), quality);
            if (drive.Exists(@"a3\map_data\middle_mco.paa"))
            {
                var grain = DiGii.TerrainStudio.Formats.Textures.PaaImage.Load(drive.Resolve(@"a3\map_data\middle_mco.paa"));
                scene.SetMiddle(grain.Width, [.. grain.Mips]);
            }
            scene.SetSurfaces(world.Mask, pictures, colours);
            using var renderer = new SceneRenderer(gpu);
            using var target = RenderTarget.Create(gpu, size[0], size[1], samples: (uint)quality.Antialiasing);
            var view = new ViewSettings();
            quality.Apply(view);
            foreach (var part in Option("--views")!.Split(';'))
            {
                var c = part.Split('|')[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).SelectMany(v => v.Split(',')).Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                var camera = new Camera();
                camera.LookAt(new(c[0], world.Heights.Sample(c[0], c[1]), c[1]), c[2] * MathF.PI / 180, -c[3] * MathF.PI / 180, c[4]);
                var clock = Stopwatch.StartNew();
                for (int i = 0; i < 3; i++) { renderer.Render(target, camera, scene, view); scene.Objects.Models.LoadWanted(); }
                double load = clock.Elapsed.TotalSeconds;
                renderer.Render(target, camera, scene, view);
                PngWriter.WriteBgra(Path.Combine(args[2], $"{part.Split('|')[0]}-{name}.png"), target.ReadPixels(gpu), size[0], size[1]);
                clock.Restart();
                for (int i = 0; i < 60; i++) { renderer.Render(target, camera, scene, view); if (i % 10 == 9) target.ReadPixels(gpu); }
                Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{part.Split('|')[0],-8} {name,-8} {clock.Elapsed.TotalMilliseconds / 60,5:0.0} ms  {scene.Objects.LastDrawn,7:N0} objects  {renderer.LastModelTriangles / 1e6,6:0.0} M triangles  models {scene.Objects.Models.GpuBytes / 1e6,6:0} MB  satellite {scene.SatelliteBytes / 1e6,5:0} MB  loaded in {load:0.0} s"));
            }
        }
        return 0;
    }

    case "crop":
    {
        if (args.Length < 3) { Console.WriteLine("dts crop <file.wrp|.dtsproj|.tv4p> <out.dtsproj> --west m --south m --size m [--finer -1|1] [--edge]"); return 1; }
        var opened = args[1].EndsWith(ProjectFile.Extension, StringComparison.OrdinalIgnoreCase) ? TerrainLoader.OpenProject(args[1])
            : args[1].EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase) ? TerrainLoader.ImportTerrainBuilder(args[1], Option("--pdrive"))
            : TerrainLoader.OpenWrp(args[1], Option("--pdrive"));
        double Metres(string name, double otherwise) => Option(name) is { } v ? double.Parse(v, System.Globalization.CultureInfo.InvariantCulture) : otherwise;
        var world = opened.World;
        double size = Metres("--size", world.SizeMeters / 2), west = TerrainCrop.Snap(world, Metres("--west", 0)), south = TerrainCrop.Snap(world, Metres("--south", 0));
        var notes = new List<string>();
        var ground = opened.Drive is { } cropDrive ? SurfaceMaskFiles.Open(world, opened.Satellite, cropDrive, notes) : null;
        var clock = Stopwatch.StartNew();
        var frame = TerrainCrop.FrameFor(world, size, (int)Metres("--finer", 0));
        var chosen = clock.Elapsed;
        var counts = TerrainCrop.Count(world, west, south, frame.SizeMeters);
        Console.WriteLine($"frame {frame.SizeMeters} m, {frame.GridSize} x {frame.CellSize} m, texture layer {frame.TextureLayerSize} m, picture {frame.SatelliteResolution} m ({chosen.TotalMilliseconds:0.0} ms), counted in {(clock.Elapsed - chosen).TotalMilliseconds:0.0} ms");
        Console.WriteLine($"{counts.Objects:N0} objects, {counts.RoadMetres:N0} m of roads ({counts.CutRoads} cut), {counts.Places} places, {counts.Land / 1e6:0.0} km2 up to {counts.Highest:0} m; near the edge: {string.Join(", ", counts.NearEdge)}");
        clock.Restart();
        var settings = new CropSettings(Path.GetFileNameWithoutExtension(args[2]), null, frame, west, south) { Ground = HasFlag("--edge") ? NewGround.LikeEdge : NewGround.Sea };
        var made = TerrainCropper.Make(world.Snapshot(), ground?.Mask, opened.Satellite is not null, opened.Drive, ground?.Colours ?? [], false, settings, notes);
        Console.WriteLine($"made in {clock.Elapsed.TotalSeconds:0.0} s: {made.Objects.Count:N0} objects, {made.RoadList.Count} roads, {made.Zones.Count} zones, {made.Lines.Count} lines, {made.Layers.Count} layers");
        foreach (var n in notes) Console.WriteLine("  " + n);
        clock.Restart();
        ProjectFile.Save(args[2], made, opened.Drive?.Root);
        Console.WriteLine($"saved in {clock.Elapsed.TotalSeconds:0.0} s, {new FileInfo(args[2]).Length / 1e6:0.0} MB");
        clock.Restart();
        var again = TerrainLoader.OpenProject(args[2]);
        Console.WriteLine($"opened in {clock.Elapsed.TotalSeconds:0.0} s");
        foreach (var n in again.Log) Console.WriteLine("  " + n);
        return 0;
    }

    case "surfaces":
    {
        // The surface mask of a terrain: what lies where, and how full the tiles are.
        var loaded = args[1].EndsWith(".tv4p", StringComparison.OrdinalIgnoreCase) ? TerrainLoader.ImportTerrainBuilder(args[1], Option("--pdrive")) : TerrainLoader.OpenWrp(args[1], Option("--pdrive"));
        var took = Stopwatch.StartNew();
        var notes = new List<string>();
        var mask = loaded.Drive is { } d ? SurfaceMaskReader.Read(loaded.World, d, notes) : null;
        foreach (var n in notes) Console.WriteLine(n);
        if (mask is null) { Console.WriteLine("No surface mask found."); return 1; }
        Console.WriteLine($"Mask         {mask.Size} x {mask.Size} px at {mask.Resolution} m, {mask.Tiles.Count} x {mask.Tiles.Count} tiles ({took.ElapsedMilliseconds} ms)");
        var totals = mask.Totals();
        for (int k = 0; k < mask.Surfaces.Count; k++) Console.WriteLine($"  {100.0 * totals[k] / mask.Pixels.Length,6:0.00} %  {mask.Surfaces[k].Name,-24} {mask.Surfaces[k].Texture}");
        var full = Enumerable.Range(0, mask.Tiles.Count * mask.Tiles.Count).GroupBy(t => mask.SurfacesIn(t % mask.Tiles.Count, t / mask.Tiles.Count)).OrderBy(g => g.Key);
        Console.WriteLine("Tiles by surfaces: " + string.Join(", ", full.Select(g => $"{g.Key}: {g.Count()}")));
        for (int t = 0; HasFlag("--over") && t < mask.Tiles.Count * mask.Tiles.Count; t++)
        {
            int c = t % mask.Tiles.Count, r = t / mask.Tiles.Count;
            if (mask.SurfacesIn(c, r) <= SurfaceMask.MostPerTile) continue;
            var a = mask.AreaOf(c, r);
            var (x, z) = mask.WorldAt((a.X0 + a.X1) / 2, (a.Y0 + a.Y1) / 2);
            var has = mask.CountsOf(c, r).ToArray();
            Console.WriteLine($"Tile {c},{r} at {x:0},{z:0}: {string.Join(", ", Enumerable.Range(0, mask.Surfaces.Count).Where(s => has[s] > 0).OrderBy(s => has[s]).Select(s => $"{mask.Surfaces[s].Name} {has[s]}"))}");
        }
        if (Option("--out") is { } to) { File.WriteAllBytes(to, mask.Pixels); Console.WriteLine($"Written      {to}"); }
        return 0;
    }
    case "tb":
    {
        var sw = Stopwatch.StartNew();
        var drive = Option("--pdrive") is { } root ? new ProjectDrive(root) : TerrainLoader.FindDrive(args[1]);
        var (world, report) = TbProjectImporter.Import(args[1], drive);
        foreach (var line in report.Log) Console.WriteLine(line);
        var counts = world.CountByLayer();
        Console.WriteLine("Layers:");
        for (int i = 0; i < world.Layers.Count; i++)
        {
            var l = world.Layers[i];
            Console.WriteLine($"  {counts[i],8:N0}  {l.Name}{(l.Visible ? "" : "  (hidden)")}{(l.Locked ? "  (locked)" : "")}");
        }
        Console.WriteLine($"Libraries:   {string.Join(", ", world.Libraries.Select(l => $"{l.Name} ({l.Templates.Count})"))}");
        Console.WriteLine($"Models:      {world.Models.Count}");
        if (HasFlag("--check") && report.ExportedWrp is not null)
        {
            // Same project without the WRP: every object by the formula, in the same order.
            var (formula, _) = TbProjectImporter.Import(args[1], drive, useExportedWrp: false);
            if (formula.Objects.Count != world.Objects.Count)
            {
                Console.WriteLine("Check skipped: the two imports differ in object count.");
            }
            else
            {
                var d = new double[world.Objects.Count];
                bool upright(int i) => world.Objects[i].Transform.M22 / ObjectPicker.Scale(world.Objects[i].Transform) > 0.99999f;
                for (int i = 0; i < d.Length; i++)
                    d[i] = System.Numerics.Vector3.Distance(world.Objects[i].Position, formula.Objects[i].Position);
                void Stats(string name, IEnumerable<int> which)
                {
                    var a = which.Select(i => d[i]).OrderBy(v => v).ToArray();
                    if (a.Length == 0) return;
                    Console.WriteLine($"  {name,-8} {a.Length,8:N0}: within 1 cm {a.Count(v => v <= 0.01) * 100.0 / a.Length:0.0} %, median {a[a.Length / 2] * 1000:0.0} mm, 99 % {a[(int)(a.Length * 0.99)] * 1000:0} mm, worst {a[^1]:0.00} m");
                }
                Console.WriteLine($"Formula against the exported WRP ({report.FromWrp:N0} objects paired):");
                Stats("all", Enumerable.Range(0, d.Length));
                Stats("upright", Enumerable.Range(0, d.Length).Where(upright));
                Stats("tilted", Enumerable.Range(0, d.Length).Where(i => !upright(i)));
            }
        }
        if (Option("--save") is { } save)
        {
            ProjectFile.Save(save, world, drive?.Root);
            Console.WriteLine($"Saved {save} ({new FileInfo(save).Length / 1e6:0.0} MB)");
        }
        Console.WriteLine($"Total {sw.ElapsedMilliseconds} ms");
        return 0;
    }
    default:
        Console.WriteLine("Unknown command " + args[0]);
        return 1;
}

// "Model=pinus; Kind=Tree; SlopeMin=20": the properties of ObjectQuery by name.
static DiGii.TerrainStudio.Objects.ObjectQuery Query(string text)
{
    var query = new DiGii.TerrainStudio.Objects.ObjectQuery();
    foreach (var part in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var (name, value) = (part[..part.IndexOf('=')].Trim(), part[(part.IndexOf('=') + 1)..].Trim());
        var property = typeof(DiGii.TerrainStudio.Objects.ObjectQuery).GetProperty(name) ?? throw new ArgumentException($"There is nothing called {name} to look for");
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        property.SetValue(query, type.IsEnum ? Enum.Parse(type, value, true) : Convert.ChangeType(value, type, CultureInfo.InvariantCulture));
    }
    return query;
}

string? Option(string name)
{
    int i = Array.IndexOf(args, name);
    return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
}

bool HasFlag(string name) => args.Contains(name);

// "flatten 4200,6100 r=60 soft=0.4 h=50 t=3; ramp 4200,6100 4400,6150 r=8": strokes of the height brushes, for pictures and tries.
List<DiGii.TerrainStudio.Editing.ChangeHeights> Sculpt(DiGii.TerrainStudio.World.TerrainWorld world, string strokes)
{
    var edits = new List<DiGii.TerrainStudio.Editing.ChangeHeights>();
    world.HeightLayers.Add(new HeightLayer { Id = 1, Name = "By hand" });
    var index = new ObjectIndex(world);
    var protection = new DiGii.TerrainStudio.Editing.HeightProtection { Buildings = !HasFlag("--unprotected"), Roads = !HasFlag("--unprotected") };
    foreach (var line in strokes.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        float Get(string key, float otherwise) => parts.FirstOrDefault(p => p.StartsWith(key + "=")) is { } p ? float.Parse(p[(key.Length + 1)..]) : otherwise;
        var path = parts.Skip(1).Where(p => p.Contains(',')).Select(p => p.Split(',')).Select(p => new Vector2(float.Parse(p[0]), float.Parse(p[1]))).ToArray();
        var brush = new DiGii.TerrainStudio.Editing.HeightBrush
        {
            Tool = Enum.Parse<DiGii.TerrainStudio.Editing.HeightTool>(parts[0], ignoreCase: true), Radius = Get("r", 40), SoftEdge = Get("soft", 0.7f), Strength = Get("s", 0.5f),
            Speed = Get("speed", 5), Lower = parts.Contains("lower"), Limit = Get("limit", 0), Step = Get("step", 3), BumpSize = Get("bump", 40), Height = parts.Any(p => p.StartsWith("h=")) ? Get("h", 0) : null,
        };
        var took = Stopwatch.StartNew();
        var stroke = new DiGii.TerrainStudio.Editing.HeightStroke(world, index, brush, 0, protection);
        stroke.Begin(path[0]);
        int frames = Math.Max(1, (int)(Get("t", 2) * 60));
        for (int f = 1; f <= frames; f++)
        {
            float at = (path.Length - 1) * f / (float)frames;
            int k = Math.Clamp((int)at, 0, Math.Max(0, path.Length - 2));
            stroke.Move(path.Length > 1 ? Vector2.Lerp(path[k], path[k + 1], at - k) : path[0], 1 / 60.0);
        }
        var edit = stroke.Finish();
        Console.WriteLine($"Sculpted     {edit?.Name ?? "nothing"}, {edit?.Change.Objects.Count ?? 0} objects went along ({took.ElapsedMilliseconds} ms for {frames} steps)");
        if (edit is not null) edits.Add(edit);
    }
    return edits;
}

// Lays a road: "type=3 x,z x,z ... [bed] steep=12 [clear]"; a first or last point near another road goes onto its middle line.
RoadTry Road(DiGii.TerrainStudio.World.TerrainWorld world, string text)
{
    var made = new RoadTry(world.Roads!);
    var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    float Get(string key, float otherwise) => parts.FirstOrDefault(p => p.StartsWith(key + "=")) is { } p ? float.Parse(p[(key.Length + 1)..]) : otherwise;
    var points = parts.Where(p => p.Contains(',')).Select(p => p.Split(',')).Select(p => new Vector2(float.Parse(p[0]), float.Parse(p[1]))).ToArray();
    foreach (int e in new[] { 0, points.Length - 1 })
        if (made.Roads.Near(points[e].X, points[e].Y, 25) is { Count: > 0 } near)
            points[e] = near.Select(n => { var ab = n.B - n.A; return n.A + ab * Math.Clamp(Vector2.Dot(points[e] - n.A, ab) / ab.LengthSquared(), 0, 1); }).MinBy(q => Vector2.Distance(q, points[e]));
    int type = (int)Get("type", 3);
    if (parts.Contains("route"))
    {
        var search = Stopwatch.StartNew();
        var things = new ObjectIndex(world);
        bool Blocked(Vector2 p)
        {
            bool found = false;
            things.Near(p.X, p.Y, 12, k => !(found |= !world.Objects[k].Deleted && DiGii.TerrainStudio.Editing.HeightGuard.Holds(world.Models[world.Objects[k].ModelIndex], DiGii.TerrainStudio.Objects.Footprint.Of(world.Models[world.Objects[k].ModelIndex], world.Objects[k].Transform).Radius)));
            return found;
        }
        points = DiGii.TerrainStudio.Roads.RoadRoute.Find(world.Heights, points[0], points[^1], Get("steep", 12), Blocked) ?? points;
        Console.WriteLine($"Way found    {points.Length} points in {search.ElapsedMilliseconds} ms");
    }
    float width = made.Roads.Library[type].Width;
    var line = DiGii.TerrainStudio.Roads.RoadCurve.Through(points);
    var took = Stopwatch.StartNew();
    var index = new ObjectIndex(world);
    if (parts.Contains("clear"))
    {
        var gone = DiGii.TerrainStudio.Roads.RoadClearing.InTheWay(world, index, line, width, Get("beside", 2.5f)).ToArray();
        var edit = new DiGii.TerrainStudio.Editing.DeleteObjects(gone);
        made.Add((edit, edit.Apply(world)));
        Console.WriteLine($"Cleared      {gone.Length} plants and rocks");
    }
    var settings = new DiGii.TerrainStudio.Roads.BedSettings { Steepest = Get("steep", 12), Smooth = Get("smooth", 40) };
    var guard = new DiGii.TerrainStudio.Editing.HeightGuard(world, index, new());
    var bed = DiGii.TerrainStudio.Roads.RoadBed.Make(world.Heights, [(line, width, settings)], p => made.Roads.IsNear(p.X, p.Y, 0) ? world.Heights.Sample(p.X, p.Y) : null, (i, j) => guard[i, j]);
    var natural = DiGii.TerrainStudio.Roads.RoadBed.Make(world.Heights, [(line, width, settings with { Steepest = 1000, Smooth = 1 })]);
    if (parts.Contains("bed"))
    {
        var edit = DiGii.TerrainStudio.Editing.ChangeHeights.To(world, "Road", [.. world.HeightLayers, new HeightLayer { Id = 9, Name = "Roads", Tiles = bed.Tiles }], bed.Area);
        made.Add((edit, edit.Apply(world)));
    }
    made.Points = points;
    world.Roads = new RoadNetwork([.. made.Roads.Roads, new RoadLine(line, width, type)], made.Roads.SourcePath) { Library = made.Roads.Library, Textures = made.Roads.Textures };
    float length = line.Zip(line.Skip(1), Vector2.Distance).Sum();
    Console.WriteLine($"Road         {length:0} m, {line.Length} points from {points.Length}, sharpest curve {DiGii.TerrainStudio.Roads.RoadCurve.Tightest(line):0} m, steepest {natural.Steepest[0]:0.0} % -> {bed.Steepest[0]:0.0} %, cut {bed.Cut:0.0} m / {bed.CutVolume:0} m3, fill {bed.Fill:0.0} m / {bed.FillVolume:0} m3, {took.ElapsedMilliseconds} ms");
    Console.WriteLine("Points       " + string.Join(" ", points.Select(p => $"{p.X:0.0},{p.Y:0.0}")));
    return made;
}

// Sets a line of objects: "Stone wall|x,z x,z ...|gap=12,4 smooth beside=1.5 side=1 from=0 to=300 spacing=40 scatter=1"; beside puts it along the road nearest to the first place.
void Line(DiGii.TerrainStudio.World.TerrainWorld world, ProjectDrive drive, string text)
{
    var parts = text.Split('|');
    var options = parts[2].Split(' ', StringSplitOptions.RemoveEmptyEntries);
    string? Get(string key) => options.FirstOrDefault(o => o.StartsWith(key + "="))?[(key.Length + 1)..];
    var recipe = LineRecipe.Ready.First(r => r.Name == parts[0]);
    if (Get("spacing") is { } spacing) recipe = recipe with { Spacing = float.Parse(spacing) };
    if (options.Contains("flip")) recipe = recipe with { Flip = true };
    var points = parts[1].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split(',')).Select(p => new Vector2(float.Parse(p[0]), float.Parse(p[1]))).ToArray();
    var way = options.Contains("smooth") ? DiGii.TerrainStudio.Roads.RoadCurve.Through(points) : points;
    if (Get("beside") is { } beside)
    {
        var road = world.Roads!.Roads.MinBy(r => DiGii.TerrainStudio.Roads.RoadLines.Nearest(r.Points, points[0]).Distance)!;
        var every = DiGii.TerrainStudio.Roads.RoadCurve.Every(road.Points, 2).Points;
        float here = DiGii.TerrainStudio.Roads.RoadLines.Along(every, points[0]);
        int from = Math.Clamp((int)((here + float.Parse(Get("from") ?? "0")) / 2), 0, every.Length - 2), to = Math.Clamp((int)((here + float.Parse(Get("to") ?? "100000")) / 2), from + 2, every.Length);
        way = LinePlacer.Beside(every[from..to], road.Width, float.Parse(beside), int.Parse(Get("side") ?? "1"));
    }
    var gaps = options.Where(o => o.StartsWith("gap=")).Select(o => o[4..].Split(',')).Select(g => new LineGap(float.Parse(g[0]), float.Parse(g[1]))).ToArray();
    var known = new Dictionary<string, (ModelInfo? Model, PieceEnds.Ends? Ends)>();
    (ModelInfo? Model, PieceEnds.Ends? Ends) Of(string path)
    {
        if (known.TryGetValue(path, out var k)) return k;
        var m = new ModelInfo(path);
        ModelBoundsReader.Read(m, drive);
        if (!m.HasBounds) { Console.WriteLine($"No model     {path}: {m.Problem}"); return known[path] = (null, null); }
        return known[path] = (m, PieceEnds.IsPiece(m) ? PieceEnds.Of(m, new ModelSurface(new ModelAssetReader(drive).LoadMesh(path))) : null);
    }
    var took = Stopwatch.StartNew();
    var made = new LinePlacer(world.Heights, p => Of(p).Model, m => Of(m.Path).Ends, world.Roads).Place(recipe, way, gaps, 7);
    Console.WriteLine($"Line         {recipe.Name}: {made.Length:0} m, {made.Objects.Count} objects ({string.Join(", ", made.Objects.GroupBy(o => Path.GetFileNameWithoutExtension(o.Path)).Select(g => $"{g.Count()} {g.Key}"))}), {made.Openings.Count} openings, {took.ElapsedMilliseconds} ms{string.Concat(made.Notes.Select(n => "; " + n))}");
    if (options.Contains("clear"))
    {
        var gone = DiGii.TerrainStudio.Roads.RoadClearing.InTheWay(world, new ObjectIndex(world), way, 1, 0.5f).ToArray();
        new DeleteObjects(gone).Apply(world);
        Console.WriteLine($"Cleared      {gone.Length}");
    }
    Console.WriteLine($"Way          {string.Join(" ", way.Select(p => $"{p.X:0.0},{p.Y:0.0}"))}");
    foreach (var o in made.Objects) world.Objects.Add(new WorldObject(world.NewObjectId(), world.Models.Adopt(Of(o.Path).Model!), o.Transform));
}

// Strokes on the surface mask: "surface x,z x,z r=12 soft=0.4 cover=1 grain=6; blend ...; roads surface ..."
List<DiGii.TerrainStudio.Editing.ChangeSurfaces> Paint(DiGii.TerrainStudio.World.TerrainWorld world, string strokes)
{
    var made = new List<DiGii.TerrainStudio.Editing.ChangeSurfaces>();
    var mask = world.Mask!;
    foreach (var line in strokes.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        float Get(string key, float otherwise) => parts.FirstOrDefault(p => p.StartsWith(key + "=")) is { } p ? float.Parse(p[(key.Length + 1)..]) : otherwise;
        var tool = parts[0] switch { "blend" => DiGii.TerrainStudio.Editing.SurfaceTool.Blend, "roads" => DiGii.TerrainStudio.Editing.SurfaceTool.Roads, "fill" => DiGii.TerrainStudio.Editing.SurfaceTool.Fill, "all" => DiGii.TerrainStudio.Editing.SurfaceTool.Everywhere, "restore" => DiGii.TerrainStudio.Editing.SurfaceTool.Restore, "fit" => DiGii.TerrainStudio.Editing.SurfaceTool.Fit, _ => DiGii.TerrainStudio.Editing.SurfaceTool.Paint };
        int surface = Math.Max(0, mask.Surfaces.FindIndex(s => s.Name.EndsWith(parts[0] is "roads" or "fill" or "all" ? parts[1] : parts[0], StringComparison.OrdinalIgnoreCase)));
        var path = parts.Skip(1).Where(p => p.Contains(',') && !p.Contains('=')).Select(p => p.Split(',')).Select(p => new Vector2(float.Parse(p[0]), float.Parse(p[1]))).ToArray();
        var brush = new DiGii.TerrainStudio.Editing.SurfaceBrush
        {
            Tool = tool, Surface = (byte)surface, Radius = Get("r", 12), SoftEdge = Get("soft", 0.4f), Cover = Get("cover", 1), Grain = Get("grain", 6),
            Slope = (Get("from", 0), Get("to", 90)), Beside = Get("beside", 1.5f), GiveWay = Get("room", 250),
            Height = (Get("low", -10_000), Get("high", 10_000)),
            Over = parts.FirstOrDefault(p => p.StartsWith("over=")) is { } over ? over[5..].Split('+').Select(n => (byte)mask.Surfaces.FindIndex(s => s.Name.EndsWith(n, StringComparison.OrdinalIgnoreCase))).ToHashSet() : null,
        };
        var took = Stopwatch.StartNew();
        var stroke = new DiGii.TerrainStudio.Editing.SurfaceStroke(world, mask, brush);
        stroke.Begin(path.FirstOrDefault());
        foreach (var p in path.Skip(1)) stroke.Move(p);
        var edit = stroke.Finish();
        Console.WriteLine($"Painted      {edit?.Name ?? "nothing"}, {edit?.Pixels ?? 0:N0} px ({took.ElapsedMilliseconds} ms); no room in {stroke.Full.Count} tiles; gave way: {string.Join(", ", stroke.Gone.Select(g => $"{g.Pixels} px {mask.Surfaces[g.Surface].Name} in {g.Column},{g.Row}"))}");
        if (edit is not null) made.Add(edit);
    }
    return made;
}

// Strokes on the satellite picture: tool x,z x,z key=value; colours are three numbers with a slash.
SatelliteTextures Picture(DiGii.TerrainStudio.World.TerrainWorld world, ProjectDrive drive, SatelliteTextures known, string strokes)
{
    var mask = world.Mask!;
    var colours = BlockColours.InSatellite(mask, known, world.Heights);
    var ground = new DiGii.TerrainStudio.Formats.Satellite.GroundSource([.. colours.Select(c => (c ?? new(0.4f)) * 255)], 0.5f, 0.5f, true, new(58, 92, 94), new(16, 34, 48), 18);
    var sheet = new PixelSheet(mask.Size, mask.Size);
    var under = new PixelSheet(mask.Size, mask.Size);
    var picture = world.Snapshot();
    foreach (var line in strokes.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        float Get(string key, float otherwise) => parts.FirstOrDefault(p => p.StartsWith(key + "=")) is { } p ? float.Parse(p[(key.Length + 1)..]) : otherwise;
        float[] Many(string key) => parts.FirstOrDefault(p => p.StartsWith(key + "=")) is { } p ? [.. p[(key.Length + 1)..].Split('/').Select(float.Parse)] : [0, 0, 0];
        var path = parts.Skip(1).Where(p => p.Contains(',') && !p.Contains('=')).Select(p => p.Split(',')).Select(p => new Vector2(float.Parse(p[0]), float.Parse(p[1]))).ToArray();
        var brush = new DiGii.TerrainStudio.Editing.PictureBrush
        {
            Tool = Enum.Parse<DiGii.TerrainStudio.Editing.PictureTool>(parts[0], ignoreCase: true),
            Radius = Get("r", 12), SoftEdge = Get("soft", 0.5f), Strength = Get("s", 1), Colour = new(Many("rgb")), Detail = Get("detail", 0.6f), Variation = Get("vary", 0.15f), Grain = Get("grain", 6),
            Offset = new(Many("off")[0], Many("off")[1]), Match = Get("match", 1) > 0, Brightness = Get("bright", 0), Contrast = Get("contrast", 0), Saturation = Get("colour", 0), Warmth = Get("warm", 0), Softness = Get("size", 4),
        };
        var took = Stopwatch.StartNew();
        picture.NewSatellite = new(sheet.Blocks.Count > 0 ? sheet : null, mask.Tiles, mask.Resolution, known) { Under = under };
        var stroke = new DiGii.TerrainStudio.Editing.PictureStroke(world, SatelliteMaker.Sources(picture, mask, drive, colours, ground), brush);
        stroke.Begin(path[0]);
        foreach (var p in path.Skip(1)) stroke.Move(p);
        var made = stroke.Finish();
        foreach (var (block, was, now) in made)
        {
            if (under.Get(block) is null) under.Put(block, was);
            sheet.Put(block, now);
        }
        Console.WriteLine($"Picture      {brush.Tool}, {made.Count} blocks ({took.ElapsedMilliseconds} ms)");
    }
    var encode = Stopwatch.StartNew();
    var shown = SatelliteMaker.Textures(world, new NewSatellite(sheet, mask.Tiles, mask.Resolution, known), mask, drive, known, colours);
    Console.WriteLine($"Picture      ready for the graphics card after {encode.ElapsedMilliseconds} ms");
    return shown;
}

sealed class RoadTry(RoadNetwork roads) : List<(DiGii.TerrainStudio.Editing.IEdit Edit, DiGii.TerrainStudio.Editing.ObjectChange Change)>
{
    public RoadNetwork Roads => roads;
    public Vector2[] Points { get; set; } = [];
}
