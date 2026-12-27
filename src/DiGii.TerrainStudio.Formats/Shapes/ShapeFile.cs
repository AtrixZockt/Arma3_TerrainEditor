using System.Buffers.Binary;
using System.Numerics;

namespace DiGii.TerrainStudio.Formats.Shapes;

/// <summary>One line or ring of a shapefile's record, in the file's own coordinates.</summary>
/// <param name="Record">Which row of the table beside it (.dbf) describes it.</param>
public sealed record ShapePart(int Record, (double X, double Y)[] Points)
{
    /// <summary>Above zero for a ring that runs clockwise: the outside of an area. Holes run the other way.</summary>
    public double Clockwise
    {
        get
        {
            double sum = 0;
            for (int i = 0; i < Points.Length; i++)
            {
                var (a, b) = (Points[i], Points[(i + 1) % Points.Length]);
                sum += (b.X - a.X) * (b.Y + a.Y);
            }
            return sum / 2;
        }
    }

    /// <summary>The points on the map, counted from the terrain's south-west corner.</summary>
    public Vector2[] OnMap(double easting, double northing) => Points.Select(p => new Vector2((float)(p.X - easting), (float)(p.Y - northing))).ToArray();
}

public enum ShapeKind { Other, Points, Lines, Areas }

/// <summary>What a shapefile holds: its shapes and the table with a row for each.</summary>
public sealed record ShapeLayer(string File, ShapeKind Kind, IReadOnlyList<ShapePart> Parts, ShapeTable Table)
{
    public string Name => Path.GetFileName(File);

    /// <summary>What the table says of a shape; nothing when it has no row or no such column.</summary>
    public string Of(ShapePart part, int column) => (uint)column < (uint)Table.Columns.Count && part.Record < Table.Rows.Count ? Table.Rows[part.Record][column] : "";
}

/// <summary>Reads and writes ESRI shapefiles (.shp with .shx and .dbf): points, lines and areas, read also with heights or measures.</summary>
public static class ShapeFile
{
    /// <summary>The lines (roads) of a file.</summary>
    public static List<ShapePart> Lines(string path) => Read(path, ShapeKind.Lines);

    /// <summary>The rings (areas and the holes in them) of a file, without the closing point that repeats the first.</summary>
    public static List<ShapePart> Areas(string path) => Read(path, ShapeKind.Areas);

    /// <summary>A file with its table, whatever kind of shapes it holds.</summary>
    public static ShapeLayer Open(string path)
    {
        var d = Load(path);
        var kind = KindOf(BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(32)));
        return new ShapeLayer(path, kind, Read(d, kind), ShapeTable.Read(Path.ChangeExtension(path, ".dbf")));
    }

    // 1 point, 3 lines, 5 areas, 8 several points; 10 more with heights, 20 more with measures.
    private static ShapeKind KindOf(int type) => type is < 0 or > 28 ? ShapeKind.Other : (type % 10) switch { 1 or 8 => ShapeKind.Points, 3 => ShapeKind.Lines, 5 => ShapeKind.Areas, _ => ShapeKind.Other };

    // ---- Writing ----

    /// <summary>A shapefile with one line a record, and its index (.shx).</summary>
    public static (byte[] Shapes, byte[] Index) WriteLines(IReadOnlyList<(double X, double Y)[]> lines) => Write(ShapeKind.Lines, lines.Select(l => new[] { l }).ToList());

    /// <summary>
    /// A shapefile and its index (.shx). A record is a point, or the parts of a line, or the rings of an area: its outside first, then
    /// the holes. Rings are closed and turned here as the format wants them.
    /// </summary>
    public static (byte[] Shapes, byte[] Index) Write(ShapeKind kind, IReadOnlyList<(double X, double Y)[][]> records)
    {
        if (kind == ShapeKind.Areas) records = [.. records.Select(r => r.Select((ring, i) => Ring(ring, i == 0)).ToArray())];
        int type = kind switch { ShapeKind.Points => 1, ShapeKind.Lines => 3, ShapeKind.Areas => 5, _ => throw new ArgumentOutOfRangeException(nameof(kind)) };
        int Size((double, double)[][] r) => type == 1 ? 20 : 44 + r.Length * 4 + r.Sum(p => p.Length) * 16; // of a record's contents
        var shp = new byte[100 + records.Sum(r => 8 + Size(r))];
        var shx = new byte[100 + records.Count * 8];
        foreach (var file in (byte[][])[shp, shx])
        {
            BinaryPrimitives.WriteInt32BigEndian(file, 9994);
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(24), file.Length / 2);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(28), 1000);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(32), type);
            Box(file.AsSpan(36), records.SelectMany(r => r).SelectMany(p => p));
        }
        int at = 100;
        for (int i = 0; i < records.Count; i++)
        {
            var (parts, size) = (records[i], Size(records[i]));
            BinaryPrimitives.WriteInt32BigEndian(shx.AsSpan(100 + i * 8), at / 2);
            BinaryPrimitives.WriteInt32BigEndian(shx.AsSpan(104 + i * 8), size / 2);
            BinaryPrimitives.WriteInt32BigEndian(shp.AsSpan(at), i + 1);
            BinaryPrimitives.WriteInt32BigEndian(shp.AsSpan(at + 4), size / 2);
            var body = shp.AsSpan(at + 8);
            BinaryPrimitives.WriteInt32LittleEndian(body, type);
            if (type == 1) Point(body[4..], parts[0][0]);
            else
            {
                Box(body[4..], parts.SelectMany(p => p));
                BinaryPrimitives.WriteInt32LittleEndian(body[36..], parts.Length);
                BinaryPrimitives.WriteInt32LittleEndian(body[40..], parts.Sum(p => p.Length));
                int first = 0, to = 44 + parts.Length * 4;
                for (int k = 0; k < parts.Length; k++)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(body[(44 + k * 4)..], first);
                    first += parts[k].Length;
                    foreach (var p in parts[k]) { Point(body[to..], p); to += 16; }
                }
            }
            at += 8 + size;
        }
        return (shp, shx);

        static void Point(Span<byte> to, (double X, double Y) p)
        {
            BinaryPrimitives.WriteDoubleLittleEndian(to, p.X);
            BinaryPrimitives.WriteDoubleLittleEndian(to[8..], p.Y);
        }

        static void Box(Span<byte> to, IEnumerable<(double X, double Y)> points)
        {
            var (lo, hi) = ((X: double.MaxValue, Y: double.MaxValue), (X: double.MinValue, Y: double.MinValue));
            foreach (var p in points) (lo, hi) = ((Math.Min(lo.X, p.X), Math.Min(lo.Y, p.Y)), (Math.Max(hi.X, p.X), Math.Max(hi.Y, p.Y)));
            if (lo.X > hi.X) return; // nothing in it
            Point(to, lo);
            Point(to[16..], hi);
        }
    }

    private static (double X, double Y)[] Ring((double X, double Y)[] ring, bool outside)
    {
        if (new ShapePart(0, ring).Clockwise > 0 != outside) ring = [.. ring.Reverse()];
        return ring[0] == ring[^1] ? ring : [.. ring, ring[0]];
    }

    /// <summary>Writes a shapefile with all that belongs to it. Files that are there are replaced once the new ones are complete.</summary>
    /// <param name="projection">The .prj; null for none.</param>
    public static void Save(string path, ShapeKind kind, IReadOnlyList<(double X, double Y)[][]> records, ShapeTable table, string? projection)
    {
        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var (shp, shx) = Write(kind, records);
        var (dbf, codePage) = table.Write();
        var made = new List<(string File, byte[] Data)>
        {
            (Path.ChangeExtension(path, ".dbf"), dbf), (Path.ChangeExtension(path, ".cpg"), System.Text.Encoding.ASCII.GetBytes(codePage)), (Path.ChangeExtension(path, ".shx"), shx), (path, shp),
        };
        var prj = Path.ChangeExtension(path, ".prj");
        if (projection is not null) made.Insert(0, (prj, System.Text.Encoding.ASCII.GetBytes(projection)));
        foreach (var (file, data) in made) File.WriteAllBytes(file + ".saving", data);
        if (projection is null) File.Delete(prj); // it would speak of the file that was there before
        foreach (var (file, _) in made) File.Move(file + ".saving", file, overwrite: true);
    }

    // ---- Reading ----

    private static byte[] Load(string path)
    {
        var d = File.ReadAllBytes(path);
        return d.Length >= 100 && BinaryPrimitives.ReadInt32BigEndian(d) == 9994 ? d : throw new FormatException(Tr($"{Path.GetFileName(path)} is not a shapefile."));
    }

    private static List<ShapePart> Read(string path, ShapeKind wanted) => Read(Load(path), wanted);

    private static List<ShapePart> Read(byte[] d, ShapeKind wanted)
    {
        var parts = new List<ShapePart>();
        int fewest = wanted switch { ShapeKind.Areas => 4, ShapeKind.Lines => 2, _ => 1 }, record = 0;
        for (int at = 100; at + 12 <= d.Length; record++)
        {
            long length = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(at + 4)) * 2L;
            if (length < 4) break; // damaged: a record of no length would go on for ever
            var body = d.AsSpan(at + 8, (int)Math.Min(length, d.Length - at - 8));
            if (length > d.Length) length = d.Length;
            at += 8 + (int)length;
            int type = BinaryPrimitives.ReadInt32LittleEndian(body);
            if (KindOf(type) is var kind && (kind != wanted || kind == ShapeKind.Other)) continue;
            if (type % 10 == 1) { if (body.Length >= 20) Add(Points(body[4..], 1)); continue; }
            if (type % 10 == 8)
            {
                int many = body.Length >= 40 ? BinaryPrimitives.ReadInt32LittleEndian(body[36..]) : 0;
                if (many > 0 && 40 + many * 16L <= body.Length) foreach (var p in Points(body[40..], many)) Add([p]);
                continue;
            }
            if (body.Length < 44) continue;
            int count = BinaryPrimitives.ReadInt32LittleEndian(body[36..]), points = BinaryPrimitives.ReadInt32LittleEndian(body[40..]);
            long first = 44 + count * 4L;
            if (count < 1 || points < fewest || first + points * 16L > body.Length) continue;
            for (int p = 0; p < count; p++)
            {
                int from = BinaryPrimitives.ReadInt32LittleEndian(body[(44 + p * 4)..]);
                int to = p + 1 < count ? BinaryPrimitives.ReadInt32LittleEndian(body[(48 + p * 4)..]) : points;
                if (from < 0 || to > points || to - from < fewest) continue;
                var line = Points(body[((int)first + from * 16)..], to - from);
                Add(wanted == ShapeKind.Areas && line[0] == line[^1] ? line[..^1] : line);
            }
        }
        return parts;

        void Add((double X, double Y)[] points)
        {
            if (points.All(p => double.IsFinite(p.X) && double.IsFinite(p.Y))) parts.Add(new ShapePart(record, points));
        }

        static (double X, double Y)[] Points(ReadOnlySpan<byte> from, int count)
        {
            var made = new (double, double)[count];
            for (int i = 0; i < count; i++) made[i] = (BinaryPrimitives.ReadDoubleLittleEndian(from[(i * 16)..]), BinaryPrimitives.ReadDoubleLittleEndian(from[(i * 16 + 8)..]));
            return made;
        }
    }
}
