using System.Text;

namespace DiGii.TerrainStudio.Formats.TerrainBuilder;

/// <summary>Value types of Terrain Builder's ALB1 files (.tv4p, .tv4l, .tv4s).</summary>
public enum AlbType : byte
{
    Char = 1,
    Int = 5,
    Int2 = 6,
    Int3 = 7,
    Int4 = 8,
    Bool = 9,
    Float = 10,
    String = 11,
    List = 12,
    Object = 13,
    Pair = 15,
    Raw21 = 19,
    Double = 20,
    DoubleArray = 21,
}

/// <summary>
/// One entry of an ALB1 file: a tag with a value (number, string, ...) or with child entries
/// (list, object, pair). Lookups by tag ignore case, as Terrain Builder's own tags vary in case.
/// </summary>
public sealed class AlbNode
{
    private static readonly IReadOnlyList<AlbNode> None = [];

    internal AlbNode(string tag, AlbType type, object? value, string? className = null, IReadOnlyList<AlbNode>? children = null)
    {
        Tag = tag;
        Type = type;
        Value = value;
        Class = className;
        Children = children ?? None;
    }

    public string Tag { get; }

    public AlbType Type { get; }

    /// <summary>The value of a number, string or array entry; null for lists, objects and pairs.</summary>
    public object? Value { get; }

    /// <summary>The class name of an object entry, e.g. <c>SMapFrame</c>.</summary>
    public string? Class { get; }

    public IReadOnlyList<AlbNode> Children { get; }

    /// <summary>The first child with this tag, or null.</summary>
    public AlbNode? this[string tag]
    {
        get
        {
            foreach (var c in Children)
                if (string.Equals(c.Tag, tag, StringComparison.OrdinalIgnoreCase))
                    return c;
            return null;
        }
    }

    public IEnumerable<AlbNode> All(string tag)
        => Children.Where(c => string.Equals(c.Tag, tag, StringComparison.OrdinalIgnoreCase));

    public string? String(string tag) => this[tag]?.Value as string;

    public int? Int(string tag) => this[tag]?.Value switch
    {
        int i => i,
        _ => null,
    };

    public double? Double(string tag) => this[tag]?.Value switch
    {
        double d => d,
        float f => f,
        int i => i,
        _ => null,
    };

    public bool? Bool(string tag) => this[tag]?.Value as bool?;

    public double[]? Doubles(string tag) => this[tag]?.Value as double[];

    public override string ToString() => Class is null ? $"{Tag}={Value}" : $"{Tag}({Class})";
}

/// <summary>One object of a Terrain Builder layer (.tv4l), as the layer stores it.</summary>
/// <param name="TemplateHash">The template's <c>Hash</c> in its library (.tml).</param>
/// <param name="X">Easting with Terrain Builder's offset (normally 200000) added.</param>
/// <param name="Y">Northing.</param>
/// <param name="RelativeElevation">Height over the ground, as in Terrain Builder's object text files.</param>
/// <param name="Id">Number of the object within its layer.</param>
public readonly record struct TbLayerObject(int TemplateHash, double X, double Y, float Yaw, float Pitch, float Roll, float Scale, float RelativeElevation, int Id);

/// <summary>
/// Reader for Terrain Builder's binary ALB1 files: a table of tag names, a table of class names,
/// then tagged entries to the end of the file. A layer (.tv4l) holds its objects in a quadtree under
/// the tag <c>tree</c>; they are collected into <see cref="Objects"/>. Layout after the MIT-licensed
/// reader of bis-file-formats (BIS.ALB), checked on the files of a real project.
/// </summary>
public sealed class AlbFile
{
    private readonly Dictionary<int, string> tags = new();
    private readonly Dictionary<int, string> classes = new();
    private int? layerVersion;

    private AlbFile() { }

    /// <summary>The file's top-level entries.</summary>
    public AlbNode Root { get; private set; } = null!;

    /// <summary>The objects of a layer file, in file order; empty for other files.</summary>
    public List<TbLayerObject> Objects { get; } = new();

    public static AlbFile Read(string path)
    {
        // Terrain Builder may hold the project open while the editor reads it.
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[fs.Length];
        fs.ReadExactly(bytes);
        return Parse(bytes);
    }

    public static AlbFile Parse(byte[] bytes)
    {
        var file = new AlbFile();
        using var r = new BinaryReader(new MemoryStream(bytes, writable: false), Encoding.Latin1);
        try
        {
            file.ReadAll(r);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException(Tr("The Terrain Builder file ends in the middle of an entry."));
        }
        return file;
    }

    private void ReadAll(BinaryReader r)
    {
        if (Encoding.ASCII.GetString(r.ReadBytes(4)) != "ALB1")
            throw new InvalidDataException(Tr("Not a Terrain Builder file (ALB1 signature missing)."));
        r.ReadBytes(15);
        int nTags = r.ReadInt32();
        for (int i = 0; i < nTags; i++)
        {
            int id = r.ReadUInt16();
            tags[id] = ReadString(r);
        }
        r.ReadBytes(3);
        int nClasses = r.ReadInt32();
        for (int i = 0; i < nClasses; i++)
        {
            int id = r.ReadUInt16();
            classes[id] = ReadString(r);
        }
        r.ReadBytes(6);

        var top = new List<AlbNode>();
        while (r.BaseStream.Position < r.BaseStream.Length)
        {
            var node = ReadEntry(r);
            if (node.Tag.Equals("mlayerVersion", StringComparison.OrdinalIgnoreCase) && node.Value is int v)
                layerVersion = v;
            top.Add(node);
        }
        Root = new AlbNode("", AlbType.Object, null, "root", top);
    }

    private AlbNode ReadEntry(BinaryReader r)
    {
        int tagId = r.ReadInt16();
        var type = (AlbType)r.ReadByte();
        string tag = tags.TryGetValue(tagId, out var t) ? t : "#" + tagId;
        return ReadValue(r, tag, type);
    }

    private AlbNode ReadValue(BinaryReader r, string tag, AlbType type)
    {
        switch (type)
        {
            case AlbType.Bool: return new AlbNode(tag, type, r.ReadBoolean());
            case AlbType.Char: return new AlbNode(tag, type, (char)r.ReadByte());
            case AlbType.Float: return new AlbNode(tag, type, r.ReadSingle());
            case AlbType.Double: return new AlbNode(tag, type, r.ReadDouble());
            case AlbType.Int or AlbType.Int2 or AlbType.Int3 or AlbType.Int4: return new AlbNode(tag, type, r.ReadInt32());
            case AlbType.String: return new AlbNode(tag, type, ReadString(r));
            case AlbType.Raw21: return new AlbNode(tag, type, r.ReadBytes(21));
            case AlbType.DoubleArray:
            {
                int n = r.ReadByte();
                var values = new double[n];
                for (int i = 0; i < n; i++) values[i] = r.ReadDouble();
                return new AlbNode(tag, type, values);
            }
            case AlbType.Pair:
                return new AlbNode(tag, type, null, null, [ReadEntry(r), ReadEntry(r)]);
            case AlbType.Object:
            {
                int size = r.ReadInt32();
                long end = r.BaseStream.Position + size;
                int classId = r.ReadInt16();
                r.ReadInt32(); // object id
                var children = new List<AlbNode>();
                while (r.BaseStream.Position < end)
                    children.Add(ReadEntry(r));
                if (r.BaseStream.Position != end)
                    throw new InvalidDataException($"Entry '{tag}' is longer than its stated size.");
                return new AlbNode(tag, type, null, classes.TryGetValue(classId, out var c) ? c : "#" + classId, children);
            }
            case AlbType.List:
            {
                int size = r.ReadInt32();
                int count = r.ReadInt32();
                // A layer's object quadtree is stored as a list whose size is its count plus four.
                if (count > 0 && size - 4 == count && layerVersion is int version)
                {
                    ReadTreeNode(r, version);
                    return new AlbNode(tag, type, Objects.Count);
                }
                var children = new List<AlbNode>(count);
                for (int i = 0; i < count; i++)
                    children.Add(ReadEntry(r));
                return new AlbNode(tag, type, null, null, children);
            }
            default:
                throw new InvalidDataException($"Unknown value type {(int)type} at entry '{tag}'.");
        }
    }

    private void ReadTreeNode(BinaryReader r, int version)
    {
        int nodeType = r.ReadSByte();
        SkipArea(r, version);
        r.ReadInt32(); // level
        r.ReadBytes(4); // colour
        int flags = r.ReadByte();
        for (int i = 0; i < 4; i++, flags >>= 1)
        {
            if ((flags & 1) == 0) continue;
            if (nodeType == 16) ReadLeaf(r, version);
            else ReadTreeNode(r, version);
        }
    }

    private void ReadLeaf(BinaryReader r, int version)
    {
        SkipArea(r, version);
        r.ReadBytes(4); // colour
        r.ReadInt32(); // hash of the leaf's main type
        int types = r.ReadInt32();
        for (int t = 0; t < types; t++)
        {
            int n = r.ReadInt32();
            int hash = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                double x = r.ReadDouble(), y = r.ReadDouble();
                float yaw = r.ReadSingle(), pitch = r.ReadSingle(), roll = r.ReadSingle(), scale = r.ReadSingle(), rel = r.ReadSingle();
                int id = r.ReadInt32();
                Objects.Add(new TbLayerObject(hash, x, y, yaw, pitch, roll, scale, rel, id));
            }
        }
    }

    private static void SkipArea(BinaryReader r, int version) => r.ReadBytes(version >= 4 ? 32 : 16);

    private static string ReadString(BinaryReader r)
    {
        int n = r.ReadUInt16();
        return Encoding.Latin1.GetString(r.ReadBytes(n));
    }
}
