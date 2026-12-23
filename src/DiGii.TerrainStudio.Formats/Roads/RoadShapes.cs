using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Formats.Shapes;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Roads;

/// <summary>
/// Reads the roads Arma 3 takes from a shapefile: roads.shp (lines, in map coordinates with the easting added),
/// roads.dbf (field ID: the road's type) and RoadsLib.cfg beside them (class Road0003: type 3, its width).
/// Nothing here writes them.
/// </summary>
public static partial class RoadShapes
{
    /// <summary>Width of a road whose type RoadsLib.cfg does not name.</summary>
    public const float DefaultWidth = 7;

    /// <summary>The terrain's roads: from the shapefile its config.cpp names, else data\roads\roads.shp. Null when there is none.</summary>
    public static RoadNetwork? Find(TerrainWorld world, ProjectDrive drive)
    {
        if (world.AddonPath is not { Length: > 0 } addon) return null;
        var folder = drive.Resolve(addon);
        string? shape = null;
        var config = Path.Combine(folder, "config.cpp");
        if (File.Exists(config) && ShapeSetting().Matches(File.ReadAllText(config)) is { Count: > 0 } m && m[^1].Groups[1].Value is { Length: > 0 } named)
            shape = drive.Resolve(named);
        if (shape is null || !File.Exists(shape)) shape = Path.Combine(folder, "data", "roads", "roads.shp");
        return File.Exists(shape) ? Read(shape, world.Mapframe.Easting, world.Mapframe.Northing) : null;
    }

    // The path is not commented out, and the terrain's own entry comes last in the file.
    [GeneratedRegex("""^[^/\r\n]*\bnewRoadsShape\s*=\s*"([^"]*)"\s*;""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex ShapeSetting();

    /// <summary>Reads a road shapefile with the tables beside it. Eastings and northings are taken off, so points count from the terrain's corner.</summary>
    public static RoadNetwork Read(string shapePath, double easting, double northing)
    {
        var types = ReadTypes(Path.ChangeExtension(shapePath, ".dbf"));
        var (widths, textures) = ReadLibrary(Path.Combine(Path.GetDirectoryName(shapePath)!, "RoadsLib.cfg"));
        var roads = new List<RoadLine>();
        foreach (var part in ShapeFile.Lines(shapePath))
        {
            int type = part.Record < types.Count ? types[part.Record] : 0;
            roads.Add(new RoadLine(part.OnMap(easting, northing), widths.GetValueOrDefault(type, DefaultWidth), type));
        }
        return new RoadNetwork(roads, shapePath) { Textures = textures };
    }

    /// <summary>The ID column, row by row (0 where it is empty or missing).</summary>
    private static List<int> ReadTypes(string path)
    {
        var ids = new List<int>();
        if (!File.Exists(path)) return ids;
        var d = File.ReadAllBytes(path);
        if (d.Length < 33) return ids;
        int rows = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(4));
        int header = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(8)), row = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(10));
        int offset = 1, start = -1, size = 0;
        for (int p = 32; p + 32 <= header && d[p] != 13; p += 32)
        {
            var name = Encoding.ASCII.GetString(d, p, 11).Split('\0')[0];
            if (name.Equals("ID", StringComparison.OrdinalIgnoreCase)) (start, size) = (offset, d[p + 16]);
            offset += d[p + 16];
        }
        for (int r = 0; r < rows && header + (r + 1) * row <= d.Length; r++)
            ids.Add(start >= 0 && double.TryParse(Encoding.ASCII.GetString(d, header + r * row + start, size), NumberStyles.Float, CultureInfo.InvariantCulture, out var id) ? (int)id : 0);
        return ids;
    }

    private static (Dictionary<int, float> Widths, Dictionary<int, string> Textures) ReadLibrary(string path)
    {
        var widths = new Dictionary<int, float>();
        var textures = new Dictionary<int, string>();
        if (!File.Exists(path)) return (widths, textures);
        foreach (var top in ConfigParser.ParseFile(path).Classes)
            foreach (var road in top.Classes)
            {
                if (!road.Name.StartsWith("Road", StringComparison.OrdinalIgnoreCase) || !int.TryParse(road.Name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int type)) continue;
                if (road.GetNumber("width") is > 0 and var width) widths[type] = (float)width;
                if (road.GetString("mainStrTex") is { Length: > 0 } texture) textures[type] = texture.TrimStart('\\');
            }
        return (widths, textures);
    }
}
