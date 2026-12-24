using System.Numerics;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>A terrain seen from the side, drawn without the graphics card: quick enough to turn while a form is open.</summary>
public static class ReliefPicture
{
    /// <summary>Hills are drawn higher than they are, or a whole terrain would look like a sheet of paper.</summary>
    private const float Raised = 1.7f;

    /// <param name="ground">The terrain from above as BGRA, <paramref name="n"/> pixels per side, north on top.</param>
    /// <param name="turn">From where one looks, in degrees: 0 from the south, 90 from the west.</param>
    /// <param name="tilt">How far one looks down, in degrees.</param>
    public static byte[] Render(HeightField h, byte[] ground, int n, int width, int height, float turn, float tilt = 34, float near = 1)
    {
        float size = h.SizeX, top = MathF.Max(1, h.MaxHeight) * Raised;
        var (sin, cos) = MathF.SinCos(turn * MathF.PI / 180);
        var (down, flat) = MathF.SinCos(Math.Clamp(tilt, 8, 88) * MathF.PI / 180);
        var ahead = new Vector3(sin * flat, -down, cos * flat);
        var right = new Vector3(cos, 0, -sin);
        var up = Vector3.Cross(ahead, right);
        var middle = new Vector3(size / 2, 0, size / 2);
        float far = size * 2.1f / near, open = 0.36f; // half the width of the view one unit ahead
        var eye = middle - ahead * far;
        var px = new byte[width * height * 4];
        Parallel.For(0, height, y =>
        {
            for (int x = 0; x < width; x++)
            {
                int o = (x + y * width) * 4;
                (px[o], px[o + 1], px[o + 2], px[o + 3]) = (0x26, 0x26, 0x26, 255);
                var ray = Vector3.Normalize(ahead + right * ((x + 0.5f) / width * 2 - 1) * open + up * (1 - (y + 0.5f) / height * 2) * open * height / width);
                // Only the part of the ray inside the block of air over the terrain.
                float a = (top - eye.Y) / ray.Y, b = -eye.Y / ray.Y;
                Clip(eye.X, ray.X, ref a, ref b);
                Clip(eye.Z, ray.Z, ref a, ref b);
                if (ray.Y >= 0 || a > b) continue;
                float step = MathF.Max(size / 700, (b - a) / 400), t = a, before = a;
                bool hit = false;
                for (; t < b; before = t, t += step)
                    if (Over(t) <= 0) { hit = true; break; }
                if (!hit && (eye + ray * b).Y > size * 1e-4f) continue; // over the far edge and away
                if (!hit) t = b;
                else
                    for (int k = 0; k < 6; k++) { float mid = (before + t) / 2; if (Over(mid) <= 0) t = mid; else before = mid; }
                var at = eye + ray * t;
                float gx = Math.Clamp(at.X / size * n - 0.5f, 0, n - 1.001f), gy = Math.Clamp((1 - at.Z / size) * n - 0.5f, 0, n - 1.001f);
                int i = (int)gx, j = (int)gy, q = (i + j * n) * 4;
                float fx = gx - i, fy = gy - j;
                float dark = hit && t <= a + step * 0.01f ? 0.55f : 1; // the cut through the edge of the terrain
                for (int c = 0; c < 3; c++)
                {
                    float v = (ground[q + c] * (1 - fx) + ground[q + 4 + c] * fx) * (1 - fy) + (ground[q + n * 4 + c] * (1 - fx) + ground[q + n * 4 + 4 + c] * fx) * fy;
                    px[o + c] = (byte)(v * dark);
                }

                float Over(float d) { var p = eye + ray * d; return p.Y - MathF.Max(0, h.Sample(p.X, p.Z)) * Raised; }
            }
        });
        return px;

        void Clip(float from, float along, ref float a, ref float b)
        {
            if (MathF.Abs(along) < 1e-6f) { if (from < 0 || from > size) b = float.NegativeInfinity; return; }
            float s = -from / along, e = (size - from) / along;
            a = MathF.Max(a, MathF.Min(s, e));
            b = MathF.Min(b, MathF.Max(s, e));
        }
    }
}
