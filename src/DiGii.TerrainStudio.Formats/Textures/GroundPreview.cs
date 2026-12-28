using System.Numerics;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Textures;

/// <summary>Draws a ground as one sees it standing on it, or from above, lit from the side so its relief shows.</summary>
public sealed class GroundPreview
{
    private const int Side = 1024;

    /// <summary>Metres of ground a ground picture covers in the game: a tenth of a cell of 40 m, as on the game's maps.</summary>
    public const float Metres = 4;
    private readonly List<(Vector3[] Colour, Vector3[] Relief, int Size)> levels = [];

    private GroundPreview(Vector3[] colour, Vector3[] relief, int size)
    {
        levels.Add((colour, relief, size));
        while (size > 8)
        {
            int half = size / 2, wide = size;
            var (c1, r1, c2, r2) = (colour, relief, new Vector3[half * half], new Vector3[half * half]);
            Parallel.For(0, half, y =>
            {
                for (int x = 0; x < half; x++)
                {
                    int i = y * 2 * wide + x * 2;
                    c2[y * half + x] = (c1[i] + c1[i + 1] + c1[i + wide] + c1[i + wide + 1]) / 4;
                    r2[y * half + x] = (r1[i] + r1[i + 1] + r1[i + wide] + r1[i + wide + 1]) / 4;
                }
            });
            (colour, relief, size) = (c2, r2, half);
            levels.Add((colour, relief, size));
        }
    }

    public static GroundPreview Of(GroundMaterialSource source, GroundMaterial how)
    {
        int size = Math.Min(Side, source.Size);
        var (c, r) = source.Layers(how, size);
        return new(c, r, size);
    }

    /// <summary>A ground picture of the game with its relief; null when it cannot be read.</summary>
    public static GroundPreview? Of(ProjectDrive drive, string picture)
    {
        try
        {
            var (c, size) = Read(drive.Resolve(picture));
            var relief = new Vector3[size * size];
            var beside = GroundPictures.ReliefBeside(picture);
            var made = new Vector3[size * size];
            for (int i = 0; i < made.Length; i++) made[i] = new Vector3(c[i * 4], c[i * 4 + 1], c[i * 4 + 2]) / 255;
            if (picture.EndsWith("_co.paa", StringComparison.OrdinalIgnoreCase) && drive.Exists(beside))
            {
                var (r, own) = Read(drive.Resolve(beside));
                // As stored: the alpha is x turned round, the red the height (see PaaWriter.EncodeRelief).
                for (int y = 0; y < size; y++)
                    for (int x = 0; x < size; x++)
                    {
                        int j = (y * own / size * own + x * own / size) * 4;
                        relief[y * size + x] = new(1 - r[j + 3] / 127.5f, r[j + 1] / 127.5f - 1, r[j] / 255f);
                    }
            }
            return new(made, relief, size);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException) { return null; }
    }

    private static (byte[] Rgba, int Size) Read(string file)
    {
        var paa = PaaImage.Load(file);
        if (paa.Format == PaaFormat.Unsupported || paa.Mips.Count == 0 || paa.Width != paa.Height || (paa.Width & paa.Width - 1) != 0) throw new InvalidDataException(Tr("it is not a ground picture"));
        int level = Math.Clamp((int)Math.Log2(Math.Max(1, paa.Width / Side)), 0, paa.Mips.Count - 1), size = paa.Width >> level;
        return (BlockColours.Decode(paa.Mips[level], size, size, paa.Format == PaaFormat.Dxt1 ? BlockFormat.Bc1 : BlockFormat.Bc3), size);
    }

    /// <summary>The mean colour, 0 to 1.</summary>
    public Vector3 Mean => levels[^1].Colour.Aggregate((a, b) => a + b) / levels[^1].Colour.Length;

    /// <summary>The view as R, G, B, A.</summary>
    /// <param name="copies">How often the picture lies side by side on its metres of ground.</param>
    public byte[] Draw(int width, int height, bool above, int copies = 1, CancellationToken cancel = default)
    {
        var made = new byte[width * height * 4];
        float metres = Metres / copies, half = width / 2f, scale = width / 12f, zoom = 1.25f, deep = 0.05f / copies;
        var light = Vector3.Normalize(new(-0.75f, 0.62f, 0.5f)); // low, from the left and ahead
        // The higher the picture, the further the view goes down: the horizon stays just above it.
        float down = MathF.Max(MathF.Atan(0.62f), MathF.Atan(height / 2f / half / zoom) + 0.1f);
        Vector3 ahead = new(0, -MathF.Sin(down), MathF.Cos(down)), right = Vector3.UnitX, up = Vector3.Cross(ahead, right);
        const float Eye = 1.55f;
        const int Fine = 2;
        Parallel.For(0, height, y =>
        {
            if (cancel.IsCancellationRequested) return;
            for (int x = 0; x < width; x++)
            {
                var sum = Vector3.Zero;
                for (int a = 0; a < Fine * Fine; a++)
                {
                    float px = x + (a % Fine + 0.5f) / Fine, py = y + (a / Fine + 0.5f) / Fine;
                    Vector2 at;
                    float level;
                    if (above)
                    {
                        at = new Vector2(px - half, height / 2f - py) / scale;
                        level = Level(1 / scale / Fine);
                    }
                    else
                    {
                        var view = Vector3.Normalize(ahead * zoom + right * ((px - half) / half) + up * ((height / 2f - py) / half));
                        float far = Eye / Math.Max(0.02f, -view.Y);
                        at = new Vector2(view.X, view.Z) * far;
                        level = Level(far / half / zoom / Fine * 1.3f);
                        // The height moves the picture a little, as it does in the game.
                        var go = new Vector2(view.X, view.Z) / Math.Max(0.02f, -view.Y) * deep;
                        var start = at;
                        for (int k = 0; k < 12; k++)
                        {
                            at = start + go * (k / 12f - 0.65f);
                            if (Look(levels[(int)level].Relief, levels[(int)level].Size, at / metres).Z >= 1 - k / 12f) break;
                        }
                    }
                    var l = levels[(int)level];
                    var c = Look(l.Colour, l.Size, at / metres);
                    var n = Look(l.Relief, l.Size, at / metres);
                    var normal = new Vector3(n.X, MathF.Sqrt(MathF.Max(0.02f, 1 - n.X * n.X - n.Y * n.Y)), -n.Y);
                    sum += c * c * (0.44f + 1.05f * MathF.Max(0, Vector3.Dot(normal, light)));
                }
                sum = Vector3.SquareRoot(sum / (Fine * Fine)) * 255;
                int o = (y * width + x) * 4;
                (made[o], made[o + 1], made[o + 2], made[o + 3]) = ((byte)Math.Min(255, sum.X), (byte)Math.Min(255, sum.Y), (byte)Math.Min(255, sum.Z), 255);
            }
        });
        return made;

        float Level(float pixel) => Math.Clamp(MathF.Round(MathF.Log2(MathF.Max(1, pixel / metres * levels[0].Size))), 0, levels.Count - 1);
    }

    /// <summary>A layer at a place, in pictures; the top of a picture lies ahead.</summary>
    private static Vector3 Look(Vector3[] layer, int size, Vector2 at)
    {
        float x = at.X * size - 0.5f, y = -at.Y * size - 0.5f;
        int i = (int)MathF.Floor(x), j = (int)MathF.Floor(y), m = size - 1;
        float a = x - i, b = y - j;
        return Vector3.Lerp(Vector3.Lerp(layer[(j & m) * size + (i & m)], layer[(j & m) * size + (i + 1 & m)], a), Vector3.Lerp(layer[(j + 1 & m) * size + (i & m)], layer[(j + 1 & m) * size + (i + 1 & m)], a), b);
    }
}
