using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Formats.Satellite;

namespace DiGii.TerrainStudio.Formats.Textures;

/// <summary>
/// Makes ground pictures of a terrain's own out of ordinary ones. The game knows a surface by the file name of its picture on
/// every map alike, so a surface with plants or sounds of its own needs one with a name nobody else has.
/// </summary>
public static class GroundPictures
{
    private const int Most = 2048, Least = 256;

    /// <summary>Writes a picture into data\gdt of the terrain and returns its game path. One that is there is never replaced.</summary>
    /// <param name="name">What the surface is called; the terrain's name comes before it.</param>
    public static string Add(ProjectDrive drive, string addon, string terrain, string name, PictureFile picture)
    {
        var (rgba, size) = Make(picture.Small, picture.SmallWidth, picture.SmallHeight);
        var paa = PaaWriter.Encode(rgba, size, alpha: false);
        // A surface is found by the start of a name: with dry_* there could be no dry_grass_*. So each has only one _, after the terrain's.
        var (tag, own) = (Plain(terrain), Plain(Regex.Replace(name, "^gdt_", "", RegexOptions.IgnoreCase)));
        if (own.Length > tag.Length && own.StartsWith(tag)) own = own[tag.Length..];
        var stem = $"{(tag.Length == 0 ? "own" : tag)}_{(own.Length == 0 ? "ground" : own)}";
        var folder = addon.Trim('\\') + @"\data\gdt";
        Directory.CreateDirectory(drive.Resolve(folder));
        for (int n = 1; ; n++)
        {
            var path = $@"{folder}\{stem}{(n == 1 ? "" : n)}_co.paa";
            if (File.Exists(drive.Resolve(path))) continue;
            File.WriteAllBytes(drive.Resolve(path), paa);
            return path;
        }
    }

    private static string Plain(string name) => Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "");

    /// <summary>The middle of a picture as a square with a side the game takes, whose edges run into each other.</summary>
    public static (byte[] Rgba, int Size) Make(byte[] rgb, int width, int height)
    {
        int side = Math.Min(width, height), left = (width - side) / 2, top = (height - side) / 2;
        var part = new float[side * side * 3];
        for (int y = 0; y < side; y++)
            for (int i = 0; i < side * 3; i++) part[y * side * 3 + i] = rgb[((top + y) * width + left) * 3 + i];
        int w = Close(ref part, side, side, across: true), h = Close(ref part, w, side, across: false);

        int size = Least;
        while (size < Most && size * 2 <= side) size *= 2;
        var made = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                // The mean of what lies below a pixel; a small picture made larger runs from pixel to pixel.
                double x0 = (double)x * w / size, x1 = (double)(x + 1) * w / size, y0 = (double)y * h / size, y1 = (double)(y + 1) * h / size;
                if (x1 - x0 < 1) (x0, x1) = ((x0 + x1 - 1) / 2, (x0 + x1 + 1) / 2);
                if (y1 - y0 < 1) (y0, y1) = ((y0 + y1 - 1) / 2, (y0 + y1 + 1) / 2);
                double r = 0, g = 0, b = 0, all = 0;
                for (int j = (int)Math.Floor(y0); j < y1; j++)
                    for (int i = (int)Math.Floor(x0); i < x1; i++)
                    {
                        double share = (Math.Min(x1, i + 1) - Math.Max(x0, i)) * (Math.Min(y1, j + 1) - Math.Max(y0, j));
                        if (share <= 0) continue;
                        int from = ((i + w) % w + (j + h) % h * w) * 3;
                        r += part[from] * share; g += part[from + 1] * share; b += part[from + 2] * share; all += share;
                    }
                int to = (x + y * size) * 4;
                (made[to], made[to + 1], made[to + 2], made[to + 3]) = ((byte)Math.Round(r / all), (byte)Math.Round(g / all), (byte)Math.Round(b / all), 255);
            }
        return (made, size);
    }

    /// <summary>
    /// Makes the last pixels run into the first where they do not yet: an eighth of the picture is laid over its other end.
    /// Returns the pixels that are left that way.
    /// </summary>
    private static int Close(ref float[] rgb, int width, int height, bool across)
    {
        var from = rgb;
        int length = across ? width : height, lines = across ? height : width;
        int At(int along, int line) => (across ? along + line * width : line + along * width) * 3;
        double Step(int a, int b)
        {
            double sum = 0;
            for (int l = 0; l < lines; l++) for (int k = 0; k < 3; k++) sum += Math.Abs(from[At(a, l) + k] - from[At(b, l) + k]);
            return sum / lines / 3;
        }
        double inside = 0;
        for (int n = 1; n <= 16; n++) inside += Step(length * n / 17 - 1, length * n / 17) / 16;
        if (Step(length - 1, 0) <= inside * 1.6 + 1) return length;

        int lap = length / 8, left = length - lap;
        var made = new float[left * lines * 3];
        for (int l = 0; l < lines; l++)
            for (int a = 0; a < left; a++)
                for (int k = 0; k < 3; k++)
                {
                    float v = from[At(a, l) + k];
                    if (a < lap) v = float.Lerp(from[At(a + left, l) + k], v, (float)a / lap);
                    made[(across ? a + l * left : l + a * width) * 3 + k] = v;
                }
        rgb = made;
        return left;
    }
}
