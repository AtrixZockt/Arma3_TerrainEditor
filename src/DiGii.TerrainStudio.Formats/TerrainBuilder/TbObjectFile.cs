using System.Globalization;
using System.Text;

namespace DiGii.TerrainStudio.Formats.TerrainBuilder;

/// <summary>
/// One line of a Terrain Builder object text file:
/// <c>"model";X;Y;yaw;pitch;roll;scale;height;</c>
/// X and Y are the centre of the model's box, with Terrain Builder's easting offset
/// (normally 200000) added to X. Height is relative to the ground.
/// </summary>
public readonly record struct TbObjectLine(string Model, double X, double Y, double Yaw, double Pitch, double Roll, double Scale, double Height);

/// <summary>Reads and writes Terrain Builder object text files (Import/Export Objects).</summary>
public static class TbObjectFile
{
    public const double DefaultEasting = 200000;

    public static List<TbObjectLine> Read(string path) => Parse(File.ReadAllLines(path));

    public static List<TbObjectLine> Parse(IEnumerable<string> lines)
    {
        var result = new List<TbObjectLine>();
        int n = 0;
        foreach (var raw in lines)
        {
            n++;
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(';');
            if (parts.Length < 8)
                throw new FormatException(Tr($"Line {n}: expected 8 fields separated by ';', found {parts.Length}."));
            result.Add(new TbObjectLine(
                parts[0].Trim().Trim('"'),
                D(parts[1], n), D(parts[2], n), D(parts[3], n), D(parts[4], n), D(parts[5], n), D(parts[6], n), D(parts[7], n)));
        }
        return result;
    }

    /// <summary>Writes the file the way Terrain Builder does: CRLF, six decimals, trailing ';'.</summary>
    public static void Write(string path, IEnumerable<TbObjectLine> lines)
    {
        var sb = new StringBuilder();
        foreach (var l in lines)
        {
            sb.Append('"').Append(l.Model).Append('"');
            foreach (var v in new[] { l.X, l.Y, l.Yaw, l.Pitch, l.Roll, l.Scale, l.Height })
                sb.Append(';').Append(v.ToString("F6", CultureInfo.InvariantCulture));
            sb.Append(";\r\n");
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }

    private static double D(string s, int line)
    {
        if (double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
        throw new FormatException(Tr($"Line {line}: '{s}' is not a number."));
    }
}
