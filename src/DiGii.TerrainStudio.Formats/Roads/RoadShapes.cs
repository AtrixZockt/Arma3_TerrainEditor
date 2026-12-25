using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Formats.Shapes;
using DiGii.TerrainStudio.Roads;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Roads;

/// <summary>
/// The roads Arma 3 takes from a shapefile: roads.shp (lines, in map coordinates with the easting added), roads.dbf
/// (fields ID: the road's type, ORDER and NAME) and RoadsLib.cfg beside them (class Road0003: type 3, its width).
/// </summary>
public static partial class RoadShapes
{
    /// <summary>Width of a road whose type RoadsLib.cfg does not name.</summary>
    public const float DefaultWidth = RoadType.UnknownWidth;

    /// <summary>The shapefile of the terrain's roads: the one its config.cpp names, else data\roads\roads.shp, there or not. Null without an addon path.</summary>
    public static string? FileOf(TerrainWorld world, ProjectDrive drive)
    {
        if (world.AddonPath is not { Length: > 0 } addon) return null;
        var folder = drive.Resolve(addon);
        var usual = Path.Combine(folder, "data", "roads", "roads.shp");
        return NamedIn(Path.Combine(folder, "config.cpp")) is { Length: > 0 } named && drive.Resolve(named) is var shape && (File.Exists(shape) || !File.Exists(usual)) ? shape : usual;
    }

    /// <summary>What a config.cpp gives as the terrain's roads: a path, empty for none, null when it says nothing.</summary>
    public static string? NamedIn(string config) => File.Exists(config) && ShapeSetting().Matches(File.ReadAllText(config)) is { Count: > 0 } m ? m[^1].Groups[1].Value : null;

    /// <summary>The terrain's roads as its files have them. Null when there are none.</summary>
    public static RoadNetwork? Find(TerrainWorld world, ProjectDrive drive) =>
        FileOf(world, drive) is { } shape && File.Exists(shape) ? Read(shape, world.Mapframe.Easting, world.Mapframe.Northing) : null;

    /// <summary>The kinds of road in the RoadsLib.cfg beside a shapefile; null when there is none.</summary>
    public static IReadOnlyDictionary<int, RoadType>? FindLibrary(string shape) =>
        ReadLibrary(Path.Combine(Path.GetDirectoryName(shape)!, "RoadsLib.cfg")) is { Count: > 0 } found ? found : null;

    /// <summary>A fingerprint of a road shapefile and its table; null when it is not there.</summary>
    public static string? Print(string shape)
    {
        if (!File.Exists(shape)) return null;
        using var hash = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        hash.AppendData(File.ReadAllBytes(shape));
        if (Path.ChangeExtension(shape, ".dbf") is var table && File.Exists(table)) hash.AppendData(File.ReadAllBytes(table));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    // The path is not commented out, and the terrain's own entry comes last in the file.
    [GeneratedRegex("""^[^/\r\n]*\bnewRoadsShape\s*=\s*"([^"]*)"\s*;""", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex ShapeSetting();

    /// <summary>Reads a road shapefile with the tables beside it. Eastings and northings are taken off, so points count from the terrain's corner.</summary>
    public static RoadNetwork Read(string shapePath, double easting, double northing)
    {
        var rows = ReadTable(Path.ChangeExtension(shapePath, ".dbf"));
        var library = ReadLibrary(Path.Combine(Path.GetDirectoryName(shapePath)!, "RoadsLib.cfg"));
        var roads = new List<RoadLine>();
        foreach (var part in ShapeFile.Lines(shapePath))
        {
            var (type, order, name) = part.Record < rows.Count ? rows[part.Record] : (0, 0, "");
            roads.Add(new RoadLine(part.OnMap(easting, northing), library.GetValueOrDefault(type)?.Width ?? DefaultWidth, type) { Name = name, Order = order });
        }
        return new RoadNetwork(roads, shapePath) { Library = library, Textures = library.Values.Where(t => t.Texture is not null).ToDictionary(t => t.Id, t => t.Texture!) };
    }

    /// <summary>ID, ORDER and NAME, row by row (0 or nothing where they are empty or missing).</summary>
    private static List<(int Type, int Order, string Name)> ReadTable(string path)
    {
        var table = new List<(int, int, string)>();
        if (!File.Exists(path)) return table;
        var d = File.ReadAllBytes(path);
        if (d.Length < 33) return table;
        int rows = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(4));
        int header = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(8)), row = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(10));
        int offset = 1;
        var fields = new Dictionary<string, (int Start, int Size)>(StringComparer.OrdinalIgnoreCase);
        for (int p = 32; p + 32 <= header && d[p] != 13; p += 32)
        {
            fields.TryAdd(Encoding.ASCII.GetString(d, p, 11).Split('\0')[0], (offset, d[p + 16]));
            offset += d[p + 16];
        }
        for (int r = 0; r < rows && header + (r + 1) * row <= d.Length; r++)
        {
            string Of(string name) => fields.TryGetValue(name, out var f) ? Encoding.Latin1.GetString(d, header + r * row + f.Start, f.Size).Trim(' ', '\0') : "";
            int Number(string name) => double.TryParse(Of(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (int)v : 0;
            table.Add((Number("ID"), Number("ORDER"), Of("NAME")));
        }
        return table;
    }

    private static Dictionary<int, RoadType> ReadLibrary(string path)
    {
        var types = new Dictionary<int, RoadType>();
        if (!File.Exists(path)) return types;
        // What is written over a class is what people call it: "// Main road (12.5 m)".
        var said = About().Matches(File.ReadAllText(path)).ToDictionary(m => m.Index, m => (Id: m.Groups[2].Value, Text: m.Groups[1].Value)).Values
            .GroupBy(m => int.Parse(m.Id, CultureInfo.InvariantCulture)).ToDictionary(g => g.Key, g => Short(g.Last().Text));
        foreach (var top in ConfigParser.ParseFile(path).Classes)
            foreach (var road in top.Classes)
            {
                if (!road.Name.StartsWith("Road", StringComparison.OrdinalIgnoreCase) || !int.TryParse(road.Name.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out int type)) continue;
                string? Of(string name) => road.GetString(name) is { Length: > 0 } t ? t.TrimStart('\\') : null;
                types[type] = new(type, road.GetNumber("width") is > 0 and var width ? (float)width : DefaultWidth)
                {
                    Texture = Of("mainStrTex"), EndTexture = Of("mainTerTex"), Material = Of("mainMat"), Map = road.GetString("map") ?? "",
                    Name = said.GetValueOrDefault(type) is { Length: > 0 } about ? about : $"Type {type}", PathOffset = (float)(road.GetNumber("AIpathOffset") ?? 1.5),
                };
            }
        return types;
    }

    [GeneratedRegex(@"^[ \t]*//[ \t]*(\S[^\r\n]*?)[ \t]*\r?\n[ \t]*class[ \t]+Road(\d{1,9})\b", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex About();

    /// <summary>The name in a remark: up to a bracket, a comma or a dash, without rulers.</summary>
    private static string Short(string remark)
    {
        var name = Regex.Split(remark.Trim('-', '=', '/', '*', ' '), @"[(,;:]| - ")[0].Trim();
        return name.Length == 0 ? "" : char.ToUpperInvariant(name[0]) + (name.Length > 40 ? name[1..40].TrimEnd() + "…" : name[1..]);
    }

    // ---- Writing ----

    /// <summary>Whether a shapefile holds these roads already: the same lines (to a centimetre), kinds, order and names.</summary>
    public static bool IsSame(string shape, IReadOnlyList<Road> roads, double easting, double northing)
    {
        if (!File.Exists(shape)) return roads.Count == 0;
        IReadOnlyList<RoadLine> there;
        try { there = Read(shape, easting, northing).Roads; }
        catch (Exception e) when (e is FormatException or EndOfStreamException or ArgumentException or IndexOutOfRangeException) { return false; } // damaged: it is written anew, once that is wanted
        if (there.Count != roads.Count) return false;
        for (int i = 0; i < there.Count; i++)
        {
            var (a, b) = (there[i], roads[i]);
            if (a.Type != b.Type || a.Order != b.Order || a.Name != Fitting(b.Name) || a.Points.Length != b.Line.Length) return false;
            for (int k = 0; k < a.Points.Length; k++) if (Vector2.DistanceSquared(a.Points[k], b.Line[k]) > 1e-4f) return false;
        }
        return true;
    }

    private const int NameWidth = 60;
    private static string Fitting(string name) => Encoding.Latin1.GetString(Encoding.Latin1.GetBytes(name.Length > NameWidth ? name[..NameWidth] : name)).Trim();

    /// <summary>
    /// Writes roads.shp with its index and table. What was there is copied first, when a folder for that is given; the newest
    /// <paramref name="keep"/> copies stay.
    /// </summary>
    /// <returns>The folder with the copies, or null.</returns>
    public static string? Write(string shape, IReadOnlyList<Road> roads, double easting, double northing, string? backupFolder = null, int keep = 5)
    {
        shape = Path.GetFullPath(shape);
        Directory.CreateDirectory(Path.GetDirectoryName(shape)!);
        string? kept = null;
        if (backupFolder is not null && File.Exists(shape))
        {
            var start = "roads_" + Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(shape)!)!) ?? "terrain") + "_";
            kept = Path.Combine(backupFolder, start + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(kept);
            foreach (var end in (string[])[".shp", ".shx", ".dbf", ".prj"])
                if (Path.ChangeExtension(shape, end) is var file && File.Exists(file)) File.Copy(file, Path.Combine(kept, Path.GetFileName(file)));
            foreach (var old in Directory.GetDirectories(backupFolder, start + "????????_??????_???").Order(StringComparer.OrdinalIgnoreCase).SkipLast(Math.Max(1, keep))) Directory.Delete(old, recursive: true);
        }
        var (shp, shx) = ShapeFile.WriteLines(roads.Select(r => r.Line.Select(p => (p.X + easting, p.Y + northing)).ToArray()).ToList());
        var made = new List<(string File, byte[] Data)> { (Path.ChangeExtension(shape, ".dbf"), Table(roads)), (Path.ChangeExtension(shape, ".shx"), shx), (shape, shp) };
        if (Path.ChangeExtension(shape, ".prj") is var prj && !File.Exists(prj)) made.Add((prj, Encoding.ASCII.GetBytes(Projection)));
        foreach (var (file, data) in made) File.WriteAllBytes(file + ".saving", data);
        foreach (var (file, _) in made) File.Move(file + ".saving", file, overwrite: true);
        return kept;
    }

    private static byte[] Table(IReadOnlyList<Road> roads)
    {
        (string Name, char Kind, int Size)[] fields = [("ID", 'N', 30), ("ORDER", 'N', 30), ("NAME", 'C', NameWidth)];
        int header = 32 + fields.Length * 32 + 1, row = 1 + fields.Sum(f => f.Size);
        var d = new byte[header + row * roads.Count + 1];
        var today = DateTime.Today;
        (d[0], d[1], d[2], d[3]) = (3, (byte)(today.Year - 1900), (byte)today.Month, (byte)today.Day);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(4), roads.Count);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(8), (ushort)header);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(10), (ushort)row);
        d[29] = 0x57; // the language: Windows ANSI
        for (int i = 0; i < fields.Length; i++)
        {
            int at = 32 + i * 32;
            Encoding.ASCII.GetBytes(fields[i].Name, d.AsSpan(at));
            (d[at + 11], d[at + 16]) = ((byte)fields[i].Kind, (byte)fields[i].Size);
        }
        d[header - 1] = 13;
        for (int r = 0; r < roads.Count; r++)
        {
            var text = " " + roads[r].Type.ToString(CultureInfo.InvariantCulture).PadLeft(30) + roads[r].Order.ToString(CultureInfo.InvariantCulture).PadLeft(30) + Fitting(roads[r].Name).PadRight(NameWidth);
            Encoding.Latin1.GetBytes(text, d.AsSpan(header + r * row));
        }
        d[^1] = 26;
        return d;
    }

    // As Terrain Builder writes it. The game does not read it, other programs ask for it.
    private const string Projection = """PROJCS["UTM destination coordinate system.",GEOGCS["WGS 84",DATUM["WGS_1984",SPHEROID["WGS 84",6378137,298.257223563]],PRIMEM["Greenwich",0],UNIT["degree",0.0174532925199433]],PROJECTION["Transverse_Mercator"],PARAMETER["latitude_of_origin",0],PARAMETER["central_meridian",3],PARAMETER["scale_factor",0.9996],PARAMETER["false_easting",500000],PARAMETER["false_northing",0],UNIT["Meter",1]]""";

    /// <summary>RoadsLib.cfg with these kinds of road.</summary>
    public static string LibraryText(IEnumerable<RoadType> types)
    {
        static string F(float v) => ((decimal)v).ToString(CultureInfo.InvariantCulture);
        var text = new StringBuilder("// Road types. The number of a class is the ID a road has in roads.shp: Road0003 = ID 3.\nclass RoadTypesLibrary\n{\n");
        foreach (var t in types.OrderBy(t => t.Id))
            text.Append($$"""
                    // {{t.Name}}
                    class Road{{t.Id.ToString("0000", CultureInfo.InvariantCulture)}}
                    {
                        width = {{F(t.Width)}};
                        mainStrTex = "{{t.Texture}}";
                        mainTerTex = "{{t.EndTexture}}";
                        mainMat = "{{t.Material}}";
                        map = "{{t.Map}}";
                        AIpathOffset = {{F(t.PathOffset)}};
                    };

                """);
        return text.Append("};\n").ToString();
    }
}
