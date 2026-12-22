using System.Numerics;

namespace DiGii.TerrainStudio.Formats.TerrainBuilder;

/// <summary>A raster the project knows (heights, satellite, mask), by Terrain Builder's content id.</summary>
/// <param name="Type">0 = heights, 1 = satellite image, 2 = surface mask.</param>
/// <param name="FileName">The file it was imported from; empty for the project's own heightfield.</param>
public sealed record TbContent(int Id, string Name, string FileName, int Type, bool Locked);

/// <summary>The mapframe of a Terrain Builder project, as its dialog shows it.</summary>
public sealed record TbMapframe
{
    public string Name { get; init; } = "";

    /// <summary>Height samples per side.</summary>
    public int GridSize { get; init; }

    /// <summary>Name of the content that holds the mapframe's heights (its own heightfield).</summary>
    public string? HeightfieldContent { get; init; }

    /// <summary>West, south, east, north edge in Terrain Builder coordinates (easting with its offset).</summary>
    public double X0 { get; init; }
    public double Z0 { get; init; }
    public double X1 { get; init; }
    public double Z1 { get; init; }

    /// <summary>Where "Export WRP" writes, as typed in Terrain Builder (usually on P:).</summary>
    public string? WrpExportFolder { get; init; }

    /// <summary>The layers.cfg the surfaces come from, relative to the project drive.</summary>
    public string? LayersCfg { get; init; }

    /// <summary>Texture layer cell size in metres.</summary>
    public double TextureLayerSize { get; init; }

    /// <summary>Tile size of the satellite and mask tiles, in pixels.</summary>
    public int TileSize { get; init; }
    public int DesiredOverlap { get; init; }

    /// <summary>Satellite metres per pixel.</summary>
    public double SatelliteResolution { get; init; }

    public double SizeMeters => X1 - X0;
}

/// <summary>
/// A Terrain Builder project (.tv4p) as far as the editor needs it: the mapframe, the template
/// libraries in look-up order, the raster contents and the layer files beside it. Read only:
/// nothing here writes to a Terrain Builder project.
/// </summary>
public sealed class TbProject
{
    private TbProject(string path) => Path = System.IO.Path.GetFullPath(path);

    public string Path { get; }

    public string Folder => System.IO.Path.GetDirectoryName(Path)!;

    /// <summary>The project's name (its file name without extension, as Terrain Builder names its folders).</summary>
    public string Name { get; private set; } = "";

    public int Version { get; private set; }

    public TbMapframe Mapframe { get; private set; } = new();

    /// <summary>Template libraries, absolute paths, in the order Terrain Builder looks up a template hash.</summary>
    public List<string> Libraries { get; } = new();

    public List<TbContent> Contents { get; } = new();

    /// <summary>Terrain Builder's own table of model centres (x, z), by model path.</summary>
    public Dictionary<string, Vector2> CenterDeltas { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Objects the project says it holds, for a check after reading the layers.</summary>
    public int TotalObjectCount { get; private set; }

    /// <summary>The folder with the object layers (&lt;project&gt;.Layers), or null if missing.</summary>
    public string? LayersFolder { get; private set; }

    /// <summary>The layer files, sorted by name.</summary>
    public IReadOnlyList<string> LayerFiles => LayersFolder is null ? []
        : Directory.GetFiles(LayersFolder, "*.tv4l").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();

    public static TbProject Read(string path)
    {
        var alb = AlbFile.Read(path);
        var root = alb.Root;
        var p = new TbProject(path)
        {
            Name = System.IO.Path.GetFileNameWithoutExtension(path),
            Version = root.Int("Version") ?? 0,
        };
        if (root.String("mname") is { Length: > 0 } name)
            p.Name = name;

        if (root["libs"] is { } libs)
            foreach (var item in libs.Children)
                if (item.Value is string lib && lib.Length > 0)
                    p.Libraries.Add(System.IO.Path.GetFullPath(System.IO.Path.Combine(p.Folder, lib)));

        var manager = root["objManager"];
        p.TotalObjectCount = manager?.Int("mlTotalObjectCount") ?? 0;
        if (manager?["mobjectsDelta"] is { } deltas)
            foreach (var pair in deltas.All("pair"))
                if (pair.String("key") is { } key && pair["data"] is { } d)
                    p.CenterDeltas[key] = new Vector2((float)(d.Double("x") ?? 0), (float)(d.Double("z") ?? 0));

        if (manager?["mapFrame"] is { } frames && frames["mframe"] is { } list)
        {
            var items = list.All("item").ToList();
            int selected = Math.Clamp(frames.Int("mselected") ?? 0, 0, Math.Max(0, items.Count - 1));
            if (items.Count > 0)
                p.Mapframe = ReadMapframe(items[selected]);
        }

        if (root["world"]?["mcontents"]?["mcontents"] is { } contents)
            foreach (var pair in contents.All("pair"))
                if (pair["data"] is { } c)
                    p.Contents.Add(new TbContent(c.Int("mid") ?? pair.Int("key") ?? -1, c.String("name") ?? "", c.String("filename") ?? "", c.Int("type") ?? -1, c.Bool("locked") ?? false));

        p.LayersFolder = FindFolder(p.Folder, System.IO.Path.GetFileNameWithoutExtension(path) + ".Layers")
                         ?? FindFolder(p.Folder, p.Name + ".Layers");
        return p;
    }

    private static TbMapframe ReadMapframe(AlbNode item)
    {
        var cfg = item["config"];
        var pos = item.Doubles("mpos") ?? cfg?.Doubles("mpos");
        int grid = item.Int("size") ?? 0;
        return new TbMapframe
        {
            Name = item.String("name") ?? "",
            GridSize = grid,
            HeightfieldContent = item.String("cacheterrain"),
            X0 = pos is { Length: >= 4 } ? pos[0] : 200000,
            Z0 = pos is { Length: >= 4 } ? pos[1] : 0,
            X1 = pos is { Length: >= 4 } ? pos[2] : 200000 + grid,
            Z1 = pos is { Length: >= 4 } ? pos[3] : grid,
            WrpExportFolder = cfg?.String("wrpdirexport"),
            LayersCfg = cfg?.String("wrpfilecfg"),
            TextureLayerSize = cfg?.Double("gridX") ?? 0,
            TileSize = cfg?.Int("texcell") ?? 512,
            DesiredOverlap = cfg?.Int("texoverlap") ?? 16,
            SatelliteResolution = cfg?.Double("imageryResolution") ?? 1,
        };
    }

    /// <summary>The raster file of a content, e.g. meravos_015.v4d for content 15, or null.</summary>
    public string? ContentFile(TbContent content)
    {
        var suffix = $"_{content.Id:D3}.v4d";
        return Directory.GetFiles(Folder, "*" + suffix)
            .Where(f => f.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
    }

    /// <summary>The content with the mapframe's own heights, if the project names one.</summary>
    public TbContent? HeightfieldContent => Mapframe.HeightfieldContent is { Length: > 0 } name
        ? Contents.FirstOrDefault(c => c.Type == 0 && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
        : null;

    private static string? FindFolder(string parent, string name)
    {
        if (!Directory.Exists(parent)) return null;
        return Directory.GetDirectories(parent).FirstOrDefault(d => string.Equals(System.IO.Path.GetFileName(d), name, StringComparison.OrdinalIgnoreCase));
    }
}
