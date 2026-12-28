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
        return Write(drive, addon, terrain, name, PaaWriter.Encode(rgba, size, alpha: false));
    }

    /// <summary>Writes the finished ground picture, and its relief beside it, under a name that is free.</summary>
    public static string Write(ProjectDrive drive, string addon, string terrain, string name, byte[] colour, byte[]? relief = null)
    {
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
            File.WriteAllBytes(drive.Resolve(path), colour);
            if (relief is not null) File.WriteAllBytes(drive.Resolve(ReliefBeside(path)), relief);
            return path;
        }
    }

    /// <summary>The game path of the relief that belongs to a ground picture (_co.paa).</summary>
    public static string ReliefBeside(string picture) => picture[..^7] + "_nopx.paa";

    private static string Plain(string name) => Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9]+", "");

    /// <summary>The middle of a picture as a square with a side the game takes, whose edges run into each other.</summary>
    public static (byte[] Rgba, int Size) Make(byte[] rgb, int width, int height)
    {
        int side = Math.Min(width, height), left = (width - side) / 2, top = (height - side) / 2;
        var planes = new float[3][];
        for (int k = 0; k < 3; k++)
        {
            var plane = planes[k] = new float[side * side];
            for (int y = 0; y < side; y++)
                for (int x = 0; x < side; x++) plane[y * side + x] = rgb[((top + y) * width + left + x) * 3 + k];
        }
        var (done, size) = Repeating(planes, side);
        var made = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
            (made[i * 4], made[i * 4 + 1], made[i * 4 + 2], made[i * 4 + 3]) = ((byte)Math.Round(done[0][i]), (byte)Math.Round(done[1][i]), (byte)Math.Round(done[2][i]), 255);
        return (made, size);
    }

    /// <summary>
    /// Brings the layers of a square picture to a side the game takes, and makes their edges run into each other. The first three
    /// are its colours, 0 to 255, by which it is told whether the edges do so already; the others go the same way.
    /// </summary>
    internal static (float[][] Planes, int Size) Repeating(float[][] planes, int side)
    {
        planes = [.. planes];
        int w = Close(planes, side, side, across: true), h = Close(planes, w, side, across: false);
        int size = Least;
        while (size < Most && size * 2 <= side) size *= 2;
        return ([.. planes.Select(p => w == size && h == size ? p : Resized(p, w, h, size))], size);
    }

    /// <summary>A layer in another size: the mean of what lies below a pixel; a small picture made larger runs from pixel to pixel.</summary>
    internal static float[] Resized(float[] plane, int w, int h, int size)
    {
        var made = new float[size * size];
        Parallel.For(0, size, y =>
        {
            for (int x = 0; x < size; x++)
            {
                double x0 = (double)x * w / size, x1 = (double)(x + 1) * w / size, y0 = (double)y * h / size, y1 = (double)(y + 1) * h / size;
                if (x1 - x0 < 1) (x0, x1) = ((x0 + x1 - 1) / 2, (x0 + x1 + 1) / 2);
                if (y1 - y0 < 1) (y0, y1) = ((y0 + y1 - 1) / 2, (y0 + y1 + 1) / 2);
                double sum = 0, all = 0;
                for (int j = (int)Math.Floor(y0); j < y1; j++)
                    for (int i = (int)Math.Floor(x0); i < x1; i++)
                    {
                        double share = (Math.Min(x1, i + 1) - Math.Max(x0, i)) * (Math.Min(y1, j + 1) - Math.Max(y0, j));
                        if (share <= 0) continue;
                        sum += plane[(i + w) % w + (j + h) % h * w] * share; all += share;
                    }
                made[x + y * size] = (float)(sum / all);
            }
        });
        return made;
    }

    /// <summary>
    /// Makes the last pixels run into the first where they do not yet: an eighth of the picture is laid over its other end.
    /// Returns the pixels that are left that way.
    /// </summary>
    private static int Close(float[][] planes, int width, int height, bool across)
    {
        int length = across ? width : height, lines = across ? height : width;
        int At(int along, int line) => across ? along + line * width : line + along * width;
        double Step(int a, int b)
        {
            double sum = 0;
            for (int l = 0; l < lines; l++) for (int k = 0; k < 3; k++) sum += Math.Abs(planes[k][At(a, l)] - planes[k][At(b, l)]);
            return sum / lines / 3;
        }
        double inside = 0;
        for (int n = 1; n <= 16; n++) inside += Step(length * n / 17 - 1, length * n / 17) / 16;
        if (Step(length - 1, 0) <= inside * 1.6 + 1) return length;

        int lap = length / 8, left = length - lap;
        for (int k = 0; k < planes.Length; k++)
        {
            var (from, made) = (planes[k], new float[left * lines]);
            Parallel.For(0, lines, l =>
            {
                for (int a = 0; a < left; a++)
                {
                    float v = from[At(a, l)];
                    if (a < lap) v = float.Lerp(from[At(a + left, l)], v, (float)a / lap);
                    made[across ? a + l * left : l + a * width] = v;
                }
            });
            planes[k] = made;
        }
        return left;
    }
}
