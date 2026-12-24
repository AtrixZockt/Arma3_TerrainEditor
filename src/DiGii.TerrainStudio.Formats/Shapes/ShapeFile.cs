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

/// <summary>Reads the shapes of an ESRI shapefile (.shp): lines and areas, also those with heights or measures. Writes lines.</summary>
public static class ShapeFile
{
    /// <summary>The lines (roads) of a file.</summary>
    public static List<ShapePart> Lines(string path) => Read(path, 3, 2);

    /// <summary>The rings (areas and the holes in them) of a file, without the closing point that repeats the first.</summary>
    public static List<ShapePart> Areas(string path) => Read(path, 5, 4)
        .Select(p => p.Points[0] == p.Points[^1] ? p with { Points = p.Points[..^1] } : p).ToList();

    /// <summary>A shapefile with one line a record, and its index (.shx).</summary>
    public static (byte[] Shapes, byte[] Index) WriteLines(IReadOnlyList<(double X, double Y)[]> lines)
    {
        int Size(int points) => 48 + points * 16; // of a record's contents
        var shp = new byte[100 + lines.Sum(l => 8 + Size(l.Length))];
        var shx = new byte[100 + lines.Count * 8];
        var all = lines.SelectMany(l => l).ToList();
        (double, double, double, double) Box(IReadOnlyCollection<(double X, double Y)> p) => p.Count == 0 ? default : (p.Min(q => q.X), p.Min(q => q.Y), p.Max(q => q.X), p.Max(q => q.Y));
        foreach (var file in (byte[][])[shp, shx])
        {
            BinaryPrimitives.WriteInt32BigEndian(file, 9994);
            BinaryPrimitives.WriteInt32BigEndian(file.AsSpan(24), file.Length / 2);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(28), 1000);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(32), 3);
            Put(file.AsSpan(36), Box(all));
        }
        int at = 100;
        for (int i = 0; i < lines.Count; i++)
        {
            var (line, size) = (lines[i], Size(lines[i].Length));
            BinaryPrimitives.WriteInt32BigEndian(shx.AsSpan(100 + i * 8), at / 2);
            BinaryPrimitives.WriteInt32BigEndian(shx.AsSpan(104 + i * 8), size / 2);
            BinaryPrimitives.WriteInt32BigEndian(shp.AsSpan(at), i + 1);
            BinaryPrimitives.WriteInt32BigEndian(shp.AsSpan(at + 4), size / 2);
            var body = shp.AsSpan(at + 8);
            BinaryPrimitives.WriteInt32LittleEndian(body, 3);
            Put(body[4..], Box(line));
            BinaryPrimitives.WriteInt32LittleEndian(body[36..], 1);
            BinaryPrimitives.WriteInt32LittleEndian(body[40..], line.Length);
            for (int k = 0; k < line.Length; k++)
            {
                BinaryPrimitives.WriteDoubleLittleEndian(body[(48 + k * 16)..], line[k].X);
                BinaryPrimitives.WriteDoubleLittleEndian(body[(56 + k * 16)..], line[k].Y);
            }
            at += 8 + size;
        }
        return (shp, shx);

        static void Put(Span<byte> to, (double A, double B, double C, double D) box)
        {
            BinaryPrimitives.WriteDoubleLittleEndian(to, box.A);
            BinaryPrimitives.WriteDoubleLittleEndian(to[8..], box.B);
            BinaryPrimitives.WriteDoubleLittleEndian(to[16..], box.C);
            BinaryPrimitives.WriteDoubleLittleEndian(to[24..], box.D);
        }
    }

    private static List<ShapePart> Read(string path, int wanted, int fewest)
    {
        var parts = new List<ShapePart>();
        var d = File.ReadAllBytes(path);
        if (d.Length < 100 || BinaryPrimitives.ReadInt32BigEndian(d) != 9994) throw new FormatException($"{Path.GetFileName(path)} is not a shapefile.");
        int record = 0;
        for (int at = 100; at + 12 <= d.Length; record++)
        {
            long length = BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(at + 4)) * 2L;
            if (length < 4) break; // damaged: a record of no length would go on for ever
            var body = d.AsSpan(at + 8, (int)Math.Min(length, d.Length - at - 8));
            if (length > d.Length) length = d.Length;
            at += 8 + (int)length;
            int kind = BinaryPrimitives.ReadInt32LittleEndian(body);
            if (kind != wanted && kind != wanted + 10 && kind != wanted + 20 || body.Length < 44) continue; // the same with heights, with measures
            int count = BinaryPrimitives.ReadInt32LittleEndian(body[36..]), points = BinaryPrimitives.ReadInt32LittleEndian(body[40..]);
            long first = 44 + count * 4L;
            if (count < 1 || points < fewest || first + points * 16L > body.Length) continue;
            for (int p = 0; p < count; p++)
            {
                int from = BinaryPrimitives.ReadInt32LittleEndian(body[(44 + p * 4)..]);
                int to = p + 1 < count ? BinaryPrimitives.ReadInt32LittleEndian(body[(48 + p * 4)..]) : points;
                if (from < 0 || to > points || to - from < fewest) continue;
                var line = new (double, double)[to - from];
                for (int i = 0; i < line.Length; i++)
                {
                    int q = (int)first + (from + i) * 16;
                    line[i] = (BinaryPrimitives.ReadDoubleLittleEndian(body[q..]), BinaryPrimitives.ReadDoubleLittleEndian(body[(q + 8)..]));
                }
                parts.Add(new ShapePart(record, line));
            }
        }
        return parts;
    }
}
