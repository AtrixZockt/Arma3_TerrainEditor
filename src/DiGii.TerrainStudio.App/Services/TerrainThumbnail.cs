using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>A shaded map of a terrain's heights: sea by depth, beach, land by height, lit from the north-west.</summary>
public static class TerrainThumbnail
{
    /// <summary>Pixels per side; the start screen shows it at 420.</summary>
    public const int Size = 512;

    /// <summary>Writes the picture to the cache and returns its path, or null when that fails.</summary>
    public static string? Write(TerrainWorld world, string key, string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var name = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(key.ToLowerInvariant())))[..16] + ".png";
            var path = Path.Combine(folder, name);
            PngWriter.WriteBgra(path, Render(world.Heights, Size), Size, Size);
            return path;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static readonly (float Height, Vector3 Colour)[] Scale =
    [
        (-80, new(0.13f, 0.26f, 0.36f)), (-25, new(0.15f, 0.32f, 0.43f)), (-8, new(0.20f, 0.42f, 0.52f)), (-0.01f, new(0.40f, 0.62f, 0.66f)),
        (0, new(0.80f, 0.75f, 0.58f)), (2.5f, new(0.74f, 0.71f, 0.53f)), (6, new(0.50f, 0.59f, 0.37f)), (120, new(0.55f, 0.60f, 0.40f)),
        (260, new(0.63f, 0.60f, 0.46f)), (450, new(0.68f, 0.65f, 0.58f)), (900, new(0.80f, 0.79f, 0.77f)),
    ];

    private static Vector3 Colour(float h)
    {
        if (h <= Scale[0].Height) return Scale[0].Colour;
        for (int i = 1; i < Scale.Length; i++)
            if (h < Scale[i].Height)
                return Vector3.Lerp(Scale[i - 1].Colour, Scale[i].Colour, (h - Scale[i - 1].Height) / (Scale[i].Height - Scale[i - 1].Height));
        return Scale[^1].Colour;
    }

    /// <summary>The picture as BGRA rows, north on top.</summary>
    public static byte[] Render(HeightField hf, int pixels)
    {
        float size = hf.SizeX, step = size / pixels;
        var light = Vector3.Normalize(new Vector3(-1, 1.4f, 1)); // from the north-west, as maps are lit
        var px = new byte[pixels * pixels * 4];
        Parallel.For(0, pixels, y =>
        {
            for (int x = 0; x < pixels; x++)
            {
                float wx = (x + 0.5f) * step, wz = size - (y + 0.5f) * step;
                float h = hf.Sample(wx, wz);
                var c = Colour(h);
                if (h >= 0)
                {
                    // Relief steeper than it is, so hills still read from this far up; flat ground keeps its colour.
                    var n = hf.Normal(wx, wz);
                    n = Vector3.Normalize(new Vector3(n.X * 3, n.Y, n.Z * 3));
                    c *= 0.45f + 0.55f * Math.Max(0, Vector3.Dot(n, light)) / light.Y;
                }
                int i = (y * pixels + x) * 4;
                px[i] = (byte)Math.Clamp(c.Z * 255, 0, 255);
                px[i + 1] = (byte)Math.Clamp(c.Y * 255, 0, 255);
                px[i + 2] = (byte)Math.Clamp(c.X * 255, 0, 255);
                px[i + 3] = 255;
            }
        });
        return px;
    }
}
