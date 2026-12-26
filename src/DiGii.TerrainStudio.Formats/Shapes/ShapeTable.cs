using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace DiGii.TerrainStudio.Formats.Shapes;

/// <summary>A column of the table beside a shapefile.</summary>
/// <param name="Kind">N or F a number, C text, D a date, L yes or no.</param>
/// <param name="Size">Characters a value has; 0 when written = as many as the longest needs.</param>
public sealed record ShapeColumn(string Name, char Kind, int Size = 0)
{
    public bool IsNumber => Kind is 'N' or 'F';
}

/// <summary>The table beside a shapefile (.dbf): a row for each of its records, all values as text.</summary>
public sealed record ShapeTable(IReadOnlyList<ShapeColumn> Columns, IReadOnlyList<string[]> Rows)
{
    public static ShapeTable None { get; } = new([], []);

    /// <summary>The first column with one of these names, in the order they are given; -1 for none.</summary>
    public int Find(params ReadOnlySpan<string> names)
    {
        foreach (var name in names)
            for (int i = 0; i < Columns.Count; i++) if (string.Equals(Columns[i].Name, name, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    /// <summary>A value as a number, or null when it is none.</summary>
    public static double? Number(string value) => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && double.IsFinite(v) ? v : null;

    /// <summary>Reads a table; one that is missing or damaged has no columns.</summary>
    public static ShapeTable Read(string path)
    {
        if (!File.Exists(path)) return None;
        var d = File.ReadAllBytes(path);
        if (d.Length < 33) return None;
        int count = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(4));
        int header = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(8)), size = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(10));
        if (header > d.Length || size < 1) return None;
        var columns = new List<ShapeColumn>();
        for (int p = 32; p + 32 <= header && d[p] != 13; p += 32) columns.Add(new(Encoding.ASCII.GetString(d, p, 11).Split('\0')[0].Trim(), char.ToUpperInvariant((char)d[p + 11]), d[p + 16]));
        if (1 + columns.Sum(c => c.Size) > size) return None;
        var text = Letters(path, d.AsSpan(header));
        var rows = new List<string[]>();
        for (int r = 0; r < count && header + (r + 1L) * size <= d.Length; r++)
        {
            var row = new string[columns.Count];
            int at = header + r * size + 1;
            for (int c = 0; c < row.Length; at += columns[c++].Size)
            {
                row[c] = text.GetString(d, at, columns[c].Size).Trim(' ', '\0');
                if (columns[c].IsNumber && row[c].StartsWith('*')) row[c] = ""; // had no room
            }
            rows.Add(row);
        }
        return new(columns, rows);
    }

    /// <summary>The .cpg beside the table names its letters. Without one they are UTF-8 if they can be, else those of Windows.</summary>
    private static Encoding Letters(string path, ReadOnlySpan<byte> values)
    {
        if (Path.ChangeExtension(path, ".cpg") is var said && File.Exists(said) && File.ReadAllText(said).Trim() is { Length: > 0 } name)
            return name.Contains("UTF", StringComparison.OrdinalIgnoreCase) || name == "65001" ? Encoding.UTF8 : Encoding.Latin1;
        return System.Text.Unicode.Utf8.IsValid(values) ? Encoding.UTF8 : Encoding.Latin1;
    }

    /// <summary>The table as a .dbf, and what its .cpg says. Letters are those of Windows as long as they do, which every program reads.</summary>
    public (byte[] Table, string CodePage) Write()
    {
        bool plain = Rows.All(r => r.All(v => v.All(c => c < 256)));
        var letters = plain ? Encoding.Latin1 : Encoding.UTF8;
        byte[] Bytes(string v, int most)
        {
            while (letters.GetByteCount(v) > most) v = v[..^(char.IsLowSurrogate(v[^1]) && v.Length > 1 ? 2 : 1)];
            return letters.GetBytes(v);
        }
        var sizes = Columns.Select((c, i) => c.Size > 0 ? c.Size : Math.Clamp(Rows.Select(r => letters.GetByteCount(r[i])).DefaultIfEmpty(1).Max(), 1, 254)).ToArray();
        int header = 32 + Columns.Count * 32 + 1, row = 1 + sizes.Sum();
        var d = new byte[header + row * Rows.Count + 1];
        var today = DateTime.Today;
        (d[0], d[1], d[2], d[3]) = (3, (byte)(today.Year - 1900), (byte)today.Month, (byte)today.Day);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(4), Rows.Count);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(8), (ushort)header);
        BinaryPrimitives.WriteUInt16LittleEndian(d.AsSpan(10), (ushort)row);
        if (plain) d[29] = 0x57; // the language: Windows ANSI
        for (int i = 0; i < Columns.Count; i++)
        {
            int at = 32 + i * 32;
            Encoding.ASCII.GetBytes(Columns[i].Name.Length > 10 ? Columns[i].Name[..10] : Columns[i].Name, d.AsSpan(at));
            (d[at + 11], d[at + 16]) = ((byte)Columns[i].Kind, (byte)sizes[i]);
            // How many digits follow the point, for programs that go by it.
            if (Columns[i].IsNumber) d[at + 17] = (byte)Rows.Select(r => r[i].IndexOf('.') is >= 0 and var dot ? r[i].Length - dot - 1 : 0).DefaultIfEmpty(0).Max();
        }
        d[header - 1] = 13;
        d.AsSpan(header).Fill((byte)' ');
        for (int r = 0; r < Rows.Count; r++)
            for (int i = 0, at = header + r * row + 1; i < Columns.Count; at += sizes[i++])
            {
                var v = Bytes(Rows[r][i], sizes[i]);
                v.CopyTo(d, Columns[i].IsNumber ? at + sizes[i] - v.Length : at);
            }
        d[^1] = 26;
        return (d, plain ? "1252" : "UTF-8");
    }
}
