using System.Buffers.Binary;
using System.Text;

namespace DiGii.TerrainStudio.Formats.Arma;

/// <summary>A file inside a PBO.</summary>
public readonly record struct PboEntry(string Name, bool Packed, int Size, int Stored, long Offset);

/// <summary>The table of an addon file (.pbo), to read single files out of it.</summary>
public sealed class PboFile
{
    private const uint Version = 0x56657273, Compressed = 0x43707273;

    public string Path { get; }
    public IReadOnlyList<PboEntry> Entries { get; }

    /// <summary>The folder of the game its files appear in, a3\structures_f for example; without one the game takes the name of the file.</summary>
    public string Prefix { get; }

    /// <summary>Reads the table only. Throws <see cref="InvalidDataException"/> when the file is no PBO.</summary>
    public PboFile(string path)
    {
        Path = path;
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 14);
        using var r = new BinaryReader(f, Encoding.UTF8);
        var entries = new List<PboEntry>();
        string? prefix = null;
        string Text() => PboFile.Text(r);
        try
        {
            while (true)
            {
                var n = Text();
                uint kind = r.ReadUInt32();
                int original = r.ReadInt32();
                r.ReadInt64(); // unused, and the time
                int size = r.ReadInt32();
                if (kind == Version && n.Length == 0)
                {
                    prefix = Properties(r) ?? prefix;
                    continue;
                }
                if (n.Length == 0) break;
                if (size < 0 || entries.Count > 500_000) throw new InvalidDataException(Tr("not a PBO"));
                entries.Add(new PboEntry(n, kind == Compressed && original > 0, kind == Compressed && original > 0 ? original : size, size, 0));
            }
        }
        catch (EndOfStreamException) { throw new InvalidDataException(Tr("not a PBO")); }
        long at = f.Position;
        for (int i = 0; i < entries.Count; i++)
        {
            entries[i] = entries[i] with { Offset = at };
            at += entries[i].Stored;
        }
        if (at > f.Length) throw new InvalidDataException(Tr("the PBO is cut off"));
        Entries = entries;
        Prefix = Folder(prefix, path);
    }

    /// <summary>The prefix of an encrypted addon (.ebo): that and the version stand before what is encrypted. Null when there is none.</summary>
    public static string? PrefixOfEncrypted(string path)
    {
        using var r = new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 12), Encoding.UTF8);
        try
        {
            if (Text(r).Length > 0 || r.ReadUInt32() != Version) return null;
            r.ReadBytes(16);
            return Properties(r) is { } prefix ? Folder(prefix, path) : null;
        }
        catch (EndOfStreamException) { return null; }
    }

    private static string Folder(string? prefix, string path) =>
        string.IsNullOrWhiteSpace(prefix) ? System.IO.Path.GetFileNameWithoutExtension(path) : prefix.Trim().Replace('/', '\\').Trim('\\');

    private static string Text(BinaryReader r)
    {
        var name = new List<byte>();
        for (byte b; (b = r.ReadByte()) != 0;)
        {
            if (name.Count > 1000) throw new InvalidDataException(Tr("not a PBO"));
            name.Add(b);
        }
        return Encoding.UTF8.GetString(name.ToArray());
    }

    private static string? Properties(BinaryReader r)
    {
        string? prefix = null;
        for (string key; (key = Text(r)).Length > 0;)
        {
            var value = Text(r);
            if (key.Equals("prefix", StringComparison.OrdinalIgnoreCase)) prefix = value;
        }
        return prefix;
    }

    /// <summary>The file itself, for reading many entries one after another.</summary>
    public FileStream Open() => new(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);

    public byte[] Read(in PboEntry e)
    {
        using var f = Open();
        return Read(f, e);
    }

    public static byte[] Read(FileStream f, in PboEntry e)
    {
        f.Position = e.Offset;
        var data = new byte[e.Stored];
        f.ReadExactly(data);
        return e.Packed ? Unpack(data, e.Size) : data;
    }

    /// <summary>LZSS as the game packs files: flag bits from the lowest, 1 for a byte as it is, 0 for an offset of 12 bits back and a length of 3 to 18.</summary>
    internal static byte[] Unpack(ReadOnlySpan<byte> packed, int size)
    {
        if (size > 1 << 29) throw new InvalidDataException(Tr("a packed file of impossible size"));
        var to = new byte[size];
        int p = 0, n = 0;
        while (n < size)
        {
            if (p >= packed.Length) throw new InvalidDataException(Tr("a packed file ends early"));
            int flags = packed[p++];
            for (int bit = 0; bit < 8 && n < size; bit++, flags >>= 1)
            {
                if ((flags & 1) != 0)
                {
                    if (p >= packed.Length) throw new InvalidDataException(Tr("a packed file ends early"));
                    to[n++] = packed[p++];
                    continue;
                }
                if (p + 2 > packed.Length) throw new InvalidDataException(Tr("a packed file ends early"));
                int pair = BinaryPrimitives.ReadUInt16LittleEndian(packed[p..]);
                p += 2;
                int back = (pair & 0xff) + ((pair & 0xf000) >> 4), length = ((pair & 0x0f00) >> 8) + 3;
                for (int from = n - back; length > 0 && n < size; length--, from++) to[n++] = from < 0 ? (byte)' ' : to[from];
            }
        }
        return to;
    }
}
