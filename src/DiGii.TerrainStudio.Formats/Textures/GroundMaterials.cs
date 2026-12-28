using System.Numerics;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Satellite;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Textures;

/// <summary>Where a layer of a ground material comes from.</summary>
public enum MaterialOrigin { File, Relief, Height, Colour }

/// <summary>
/// The pictures of a ground material, read and brought to the size the game takes, with what was missing made from the others.
/// Reliefs are kept as the game has them: x to the right, y down, both 0 on level ground.
/// </summary>
public sealed class GroundMaterialSource
{
    internal const int Most = 2048;

    /// <summary>How steep and how high the grounds of the game are (gdt_*_nopx.paa of Altis), for what is made here.</summary>
    private const float Slope = 0.3f, GuessedSlope = 0.2f, MeanHeight = 0.35f, HeightSpread = 0.08f;

    private readonly float[][] colour;
    private readonly float[] x, y, height; // y as the file has it
    private float[]? turnedHeight;
    private float[][]? even;

    private GroundMaterialSource(float[][] colour, float[] x, float[] y, float[] height, int size) => (this.colour, this.x, this.y, this.height, Size) = (colour, x, y, height, size);

    public int Size { get; }
    public MaterialOrigin ReliefFrom { get; private init; }
    public MaterialOrigin HeightFrom { get; private init; }

    /// <summary>The green of the relief means down, going by its name or by how its two directions fit each other.</summary>
    public bool PointsDown { get; private init; }

    /// <summary>The mean colour, 0 to 1.</summary>
    public Vector3 Mean { get; private init; }

    /// <summary>Reads the pictures. Says which one is wrong when one cannot be read.</summary>
    public static GroundMaterialSource Read(string colourFile, string? reliefFile = null, string? heightFile = null)
    {
        Picture? c = null, r = null, h = null;
        try
        {
            Parallel.Invoke(
                () => c = Open(colourFile, 3),
                () => r = reliefFile is null ? null : Open(reliefFile, 3),
                () => h = heightFile is null ? null : Open(heightFile, 1));
        }
        catch (AggregateException e) when (e.InnerExceptions[0] is InvalidDataException first) { throw first; }

        int side = Math.Min(c!.Width, c.Height);
        var planes = new List<float[]>(c.Square(side).Select(p => { for (int i = 0; i < p.Length; i++) p[i] = Math.Clamp(p[i], 0, 1) * 255; return p; }));
        if (r is not null) planes.AddRange(r.Square(side).Take(2).Select(p => { for (int i = 0; i < p.Length; i++) p[i] = Math.Clamp(p[i] * 2 - 1, -1, 1); return p; }));
        if (h is not null) planes.Add(h.Square(side)[0]);
        var (done, size) = GroundPictures.Repeating([.. planes], side);
        float[][] colour = done[..3];
        float[]? own = h is null ? null : done[^1];

        float[] x, y;
        bool down = true;
        MaterialOrigin reliefFrom = MaterialOrigin.File, heightFrom = own is null ? r is null ? MaterialOrigin.Colour : MaterialOrigin.Relief : MaterialOrigin.File;
        float[] ground;
        if (r is not null)
        {
            (x, y) = (done[3], done[4]);
            Level(x); Level(y);
            down = MaterialFiles.PointsDown(reliefFile!) ?? FitsDown(x, y, size);
            ground = Spread(own ?? HeightOf(x, y, size, down));
        }
        else
        {
            reliefFrom = own is null ? MaterialOrigin.Colour : MaterialOrigin.Height;
            ground = Spread(own ?? HeightOf(colour, size));
            (x, y) = ReliefOf(ground, size, own is null ? GuessedSlope : Slope);
        }
        var mean = new Vector3(colour[0].Average(), colour[1].Average(), colour[2].Average()) / 255;
        return new(colour, x, y, ground, size) { ReliefFrom = reliefFrom, HeightFrom = heightFrom, PointsDown = down, Mean = mean };
    }

    // ---- Reading ----

    private sealed record Picture(int Width, int Height, float[][] Planes)
    {
        /// <summary>The middle as a square of this side.</summary>
        public float[][] Square(int side)
        {
            int own = Math.Min(Width, Height), left = (Width - own) / 2, top = (Height - own) / 2;
            return [.. Planes.Select(p =>
            {
                var cut = p;
                if (own != Width || own != Height)
                {
                    cut = new float[own * own];
                    for (int j = 0; j < own; j++) Array.Copy(p, (top + j) * Width + left, cut, j * own, own);
                }
                return own == side ? cut : GroundPictures.Resized(cut, own, own, side);
            })];
        }
    }

    private static Picture Open(string file, int channels)
    {
        try
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".exr")
            {
                var (w, h, n, v) = ExrReader.Read(file, Most);
                return new(w, h, [.. Enumerable.Range(0, channels).Select(k => Plane(v, w * h, n, Math.Min(k, n - 1)))]);
            }
            if (ext == ".png" && channels == 1)
                try
                {
                    var (w, h, _, v) = PngReader.ReadFirstChannel(file); // with all its 16 bits
                    int shrink = (Math.Max(w, h) + Most - 1) / Most;
                    return shrink == 1 ? new(w, h, [v]) : new(w / shrink, h / shrink, [Smaller(v, w, w / shrink, h / shrink, shrink)]);
                }
                catch (NotSupportedException) { } // interlaced, or fewer than 8 bits: read below
            var p = PictureFile.Read(file);
            return new(p.SmallWidth, p.SmallHeight, [.. Enumerable.Range(0, channels).Select(k =>
            {
                var plane = new float[p.SmallWidth * p.SmallHeight];
                for (int i = 0; i < plane.Length; i++) plane[i] = p.Small[i * 3 + k] / 255f;
                return plane;
            })]);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new InvalidDataException(Path.GetFileName(file) + ": " + e.Message, e);
        }
    }

    private static float[] Plane(float[] all, int pixels, int step, int k)
    {
        var made = new float[pixels];
        for (int i = 0; i < pixels; i++) made[i] = all[i * step + k];
        return made;
    }

    private static float[] Smaller(float[] v, int w, int across, int down, int n)
    {
        var made = new float[across * down];
        Parallel.For(0, down, y =>
        {
            for (int x = 0; x < across; x++)
            {
                float sum = 0;
                for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) sum += v[(y * n + j) * w + x * n + i];
                made[y * across + x] = sum / (n * n);
            }
        });
        return made;
    }

    // ---- Making what is missing ----

    /// <summary>A relief that leans as a whole would make level ground darker or lighter.</summary>
    private static void Level(float[] v)
    {
        float mean = v.Average();
        for (int i = 0; i < v.Length; i++) v[i] -= mean;
    }

    /// <summary>Brings heights to where those of the game's grounds are.</summary>
    private static float[] Spread(float[] h)
    {
        double mean = 0, square = 0;
        foreach (var v in h) { mean += v; square += (double)v * v; }
        mean /= h.Length;
        double spread = Math.Sqrt(Math.Max(0, square / h.Length - mean * mean));
        var made = new float[h.Length];
        for (int i = 0; i < h.Length; i++) made[i] = Math.Clamp(MeanHeight + (float)(spread < 1e-6 ? 0 : (h[i] - mean) / spread * HeightSpread), 0, 1);
        return made;
    }

    /// <summary>
    /// Both directions of a relief come from the same heights, so how x changes downwards and how y changes to the right are alike.
    /// They are opposite when y means up.
    /// </summary>
    private static bool FitsDown(float[] x, float[] y, int n)
    {
        double sum = 0;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++) sum += (double)(x[(j + 1) % n * n + i] - x[(j + n - 1) % n * n + i]) * (y[j * n + (i + 1) % n] - y[j * n + (i + n - 1) % n]);
        return sum >= 0;
    }

    /// <summary>The slopes of the heights, on average as steep as asked.</summary>
    private static (float[] X, float[] Y) ReliefOf(float[] h, int n, float slope)
    {
        var (x, y) = (new float[n * n], new float[n * n]);
        double square = 0;
        for (int j = 0; j < n; j++)
        {
            int up = (j + n - 1) % n * n, down = (j + 1) % n * n, row = j * n;
            for (int i = 0; i < n; i++)
            {
                int left = (i + n - 1) % n, right = (i + 1) % n;
                float a = (h[up + left] + 2 * h[row + left] + h[down + left] - h[up + right] - 2 * h[row + right] - h[down + right]) / 8;
                float b = (h[up + left] + 2 * h[up + i] + h[up + right] - h[down + left] - 2 * h[down + i] - h[down + right]) / 8;
                (x[row + i], y[row + i]) = (a, b);
                square += a * a + b * b;
            }
        }
        float times = square == 0 ? 0 : (float)(slope / Math.Sqrt(square / (2.0 * n * n)));
        for (int i = 0; i < x.Length; i++)
        {
            float a = x[i] * times, b = y[i] * times, l = MathF.Sqrt(1 + a * a + b * b);
            (x[i], y[i]) = (a / l, b / l);
        }
        return (x, y);
    }

    /// <summary>A guess at the heights from the colours: dark spots are cracks, light ones stand out. Large patches say nothing.</summary>
    private static float[] HeightOf(float[][] colour, int n)
    {
        var light = new float[n * n];
        for (int i = 0; i < light.Length; i++) light[i] = 0.3f * colour[0][i] + 0.59f * colour[1][i] + 0.11f * colour[2][i];
        var (fine, broad) = (Blurred(light, n, 1), Blurred(light, n, n / 32));
        for (int i = 0; i < fine.Length; i++) fine[i] -= broad[i];
        return fine;
    }

    /// <summary>The heights whose slopes come closest to a relief, found in waves (Frankot and Chellappa).</summary>
    private static float[] HeightOf(float[] x, float[] y, int size, bool down)
    {
        int n = Math.Min(size, 1024);
        var (a, b) = (size == n ? x : GroundPictures.Resized(x, size, size, n), size == n ? y : GroundPictures.Resized(y, size, size, n));
        var both = new Complex[n * n]; // the two directions as one, taken apart by their symmetry
        for (int i = 0; i < both.Length; i++)
        {
            float z = MathF.Sqrt(MathF.Max(0.05f, 1 - a[i] * a[i] - b[i] * b[i]));
            both[i] = new(-a[i] / z, (down ? -b[i] : b[i]) / z);
        }
        Waves(both, n, back: false);
        var made = new Complex[n * n];
        for (int v = 0; v < n; v++)
            for (int u = 0; u < n; u++)
            {
                double fu = u < n / 2 ? u : u - n, fv = v < n / 2 ? v : v - n, all = fu * fu + fv * fv;
                if (all == 0) continue;
                var here = both[v * n + u];
                var there = Complex.Conjugate(both[(n - v) % n * n + (n - u) % n]);
                var p = (here + there) / 2;
                var q = (here - there) / new Complex(0, 2);
                made[v * n + u] = new Complex(0, -1) * (fu * p + fv * q) / all;
            }
        Waves(made, n, back: true);
        var h = new float[n * n];
        for (int i = 0; i < h.Length; i++) h[i] = (float)made[i].Real;
        return size == n ? h : GroundPictures.Resized(h, n, n, size);
    }

    private static void Waves(Complex[] d, int n, bool back)
    {
        var turns = new Complex[n / 2];
        for (int i = 0; i < turns.Length; i++) turns[i] = Complex.FromPolarCoordinates(1, (back ? 2 : -2) * Math.PI * i / n);
        Parallel.For(0, n, r => Line(d.AsSpan(r * n, n)));
        Parallel.For(0, n, c =>
        {
            var line = new Complex[n];
            for (int i = 0; i < n; i++) line[i] = d[i * n + c];
            Line(line);
            for (int i = 0; i < n; i++) d[i * n + c] = line[i];
        });

        void Line(Span<Complex> l)
        {
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) (l[i], l[j]) = (l[j], l[i]);
            }
            for (int len = 2; len <= n; len <<= 1)
                for (int i = 0; i < n; i += len)
                    for (int k = 0; k < len / 2; k++)
                    {
                        var (a, b) = (l[i + k], l[i + k + len / 2] * turns[k * (n / len)]);
                        (l[i + k], l[i + k + len / 2]) = (a + b, a - b);
                    }
        }
    }

    /// <summary>The mean of the pixels around each, three times over, across the edges.</summary>
    private static float[] Blurred(float[] v, int n, int reach)
    {
        var (from, to) = ((float[])v.Clone(), new float[v.Length]);
        for (int pass = 0; pass < 6; pass++)
        {
            bool across = pass % 2 == 0;
            Parallel.For(0, n, l =>
            {
                int At(int i) => across ? l * n + (i + n) % n : (i + n) % n * n + l;
                double sum = 0;
                for (int i = -reach; i <= reach; i++) sum += from[At(i)];
                for (int i = 0; i < n; i++)
                {
                    to[At(i)] = (float)(sum / (2 * reach + 1));
                    sum += from[At(i + reach + 1)] - from[At(i - reach)];
                }
            });
            (from, to) = (to, from);
        }
        return from;
    }

    // ---- To look at ----

    /// <summary>One of the layers as a small square picture, R, G, B, A.</summary>
    public byte[] Small(MaterialPart part, int size)
    {
        var made = new byte[size * size * 4];
        float[] Sized(float[] p) => GroundPictures.Resized(p, Size, Size, size);
        var planes = part switch { MaterialPart.Colour => colour.Select(Sized).ToArray(), MaterialPart.Relief => [Sized(x), Sized(y)], _ => [Sized(height)] };
        for (int i = 0; i < size * size; i++)
        {
            var c = part switch
            {
                MaterialPart.Colour => new Vector3(planes[0][i], planes[1][i], planes[2][i]),
                MaterialPart.Relief => new Vector3(planes[0][i] * 2 + 0.5f, planes[1][i] * 2 + 0.5f, 1) * 255, // small ones are nearly level: stronger
                _ => new Vector3((planes[0][i] - MeanHeight) * 2.5f + 0.5f) * 255,
            };
            c = Vector3.Clamp(c, Vector3.Zero, new(255));
            (made[i * 4], made[i * 4 + 1], made[i * 4 + 2], made[i * 4 + 3]) = ((byte)c.X, (byte)c.Y, (byte)c.Z, 255);
        }
        return made;
    }

    // ---- The finished ground ----

    /// <summary>The colours with large patches evened out.</summary>
    private float[][] Even
    {
        get
        {
            if (even is not null) return even;
            var made = new float[3][];
            for (int k = 0; k < 3; k++)
            {
                var (from, broad, mean) = (colour[k], Blurred(colour[k], Size, Size / 24), colour[k].Average());
                var to = made[k] = new float[from.Length];
                for (int i = 0; i < to.Length; i++) to[i] = Math.Min(255, from[i] * mean / Math.Max(1, 0.8f * broad[i] + 0.2f * mean));
            }
            return even = made;
        }
    }

    /// <summary>The layers with everything asked for but <see cref="GroundMaterial.Copies"/>: colours 0 to 1, slopes and height.</summary>
    internal (Vector3[] Colour, Vector3[] Relief) Layers(GroundMaterial how, int size)
    {
        var from = how.Even ? Even : colour;
        bool down = ReliefFrom != MaterialOrigin.File || (how.Down ?? PointsDown);
        float turn = down ? 1 : -1;
        // Heights worked out from the relief change with the way it is read.
        var high = HeightFrom != MaterialOrigin.Relief || down == PointsDown ? height : turnedHeight ??= Spread(HeightOf(x, y, Size, down));
        float[] Sized(float[] p) => size == Size ? p : GroundPictures.Resized(p, Size, Size, size);
        var (r, g, b) = (Sized(from[0]), Sized(from[1]), Sized(from[2]));
        var (a, c, h) = (Sized(x), Sized(y), Sized(high));
        var (colours, relief) = (new Vector3[size * size], new Vector3[size * size]);
        Parallel.For(0, size, row =>
        {
            for (int i = row * size; i < (row + 1) * size; i++)
            {
                colours[i] = Toned(new Vector3(r[i], g[i], b[i]) / 255, how);
                var n = Vector3.Normalize(new(a[i] * how.Strength, c[i] * how.Strength * turn, MathF.Sqrt(MathF.Max(0.02f, 1 - a[i] * a[i] - c[i] * c[i]))));
                relief[i] = new(n.X, n.Y, Math.Clamp(MeanHeight + (h[i] - MeanHeight) * how.Strength, 0, 1));
            }
        });
        return (colours, relief);
    }

    private static Vector3 Toned(Vector3 c, GroundMaterial how)
    {
        float light = Vector3.Dot(c, Light);
        return Vector3.Clamp((new Vector3(light) + (c - new Vector3(light)) * how.Colourfulness) * how.Brightness, Vector3.Zero, Vector3.One);
    }

    private static readonly Vector3 Light = new(0.213f, 0.715f, 0.072f);

    /// <summary>The brightness and colourfulness with which the ground is, on the whole, like another one.</summary>
    public (float Brightness, float Colourfulness) Matching(Vector3 other)
    {
        static float Colourful(Vector3 c) => (Math.Max(c.X, Math.Max(c.Y, c.Z)) - Math.Min(c.X, Math.Min(c.Y, c.Z))) / Math.Max(0.01f, Vector3.Dot(c, Light));
        float own = Vector3.Dot(Mean, Light), grey = Colourful(Mean);
        return (Math.Clamp(Vector3.Dot(other, Light) / Math.Max(0.01f, own), GroundMaterials.LeastBrightness, GroundMaterials.MostBrightness),
            grey < 0.02f ? 1 : Math.Clamp(Colourful(other) / grey, 0, GroundMaterials.MostColourfulness));
    }

    /// <summary>The two files the game needs.</summary>
    public (byte[] Colour, byte[] Relief) Finish(GroundMaterial how)
    {
        int copies = Math.Max(1, how.Copies), one = Size / copies;
        var (c, r) = Layers(how, one);
        var (colours, relief) = (new byte[Size * Size * 4], new byte[Size * Size * 4]);
        static byte Byte(float v) => (byte)Math.Clamp(MathF.Round(v * 255), 0, 255);
        Parallel.For(0, Size, j =>
        {
            for (int i = 0; i < Size; i++)
            {
                int from = j % one * one + i % one, to = (j * Size + i) * 4;
                (colours[to], colours[to + 1], colours[to + 2], colours[to + 3]) = (Byte(c[from].X), Byte(c[from].Y), Byte(c[from].Z), 255);
                var n = r[from];
                (relief[to], relief[to + 1], relief[to + 2], relief[to + 3]) = (Byte(n.X / 2 + 0.5f), Byte(n.Y / 2 + 0.5f), Byte(MathF.Sqrt(MathF.Max(0, 1 - n.X * n.X - n.Y * n.Y)) / 2 + 0.5f), Byte(n.Z));
            }
        });
        return (PaaWriter.Encode(colours, Size, alpha: false), PaaWriter.EncodeRelief(relief, Size));
    }
}

/// <summary>Makes ground materials of the terrain's own out of the pictures of a texture.</summary>
public static class GroundMaterials
{
    public const float LeastBrightness = 0.2f, MostBrightness = 2, MostColourfulness = 2, MostStrength = 2;

    /// <summary>
    /// Copies the pictures a material was made from into a folder of its own, so it can still be changed when they are gone where they
    /// were. Pictures that lie there already stay.
    /// </summary>
    public static GroundMaterial Keep(GroundMaterial made, string folder)
    {
        Directory.CreateDirectory(folder);
        string? Copy(string? file)
        {
            if (file is null) return null;
            var from = new FileInfo(Path.Combine(made.Folder, file));
            // Another picture of the same name may be from before, and undoing goes back to it.
            for (int n = 1; ; n++)
            {
                var to = new FileInfo(Path.Combine(folder, (n == 1 ? "" : n + "_") + from.Name));
                if (!to.Exists) File.Copy(from.FullName, to.FullName);
                else if (to.Length != from.Length || to.LastWriteTimeUtc != from.LastWriteTimeUtc) continue;
                return to.Name;
            }
        }
        return made with { Folder = folder, Colour = Copy(made.Colour)!, Relief = Copy(made.Relief), Height = Copy(made.Height) };
    }
}
