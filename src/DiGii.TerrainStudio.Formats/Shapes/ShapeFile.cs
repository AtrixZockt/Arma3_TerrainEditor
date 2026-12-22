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

/// <summary>Reads the shapes of an ESRI shapefile (.shp): lines and areas, also those with heights or measures.</summary>
public static class ShapeFile
{
    /// <summary>The lines (roads) of a file.</summary>
    public static List<ShapePart> Lines(string path) => Read(path, 3, 2);

    /// <summary>The rings (areas and the holes in them) of a file, without the closing point that repeats the first.</summary>
    public static List<ShapePart> Areas(string path) => Read(path, 5, 4)
        .Select(p => p.Points[0] == p.Points[^1] ? p with { Points = p.Points[..^1] } : p).ToList();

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
