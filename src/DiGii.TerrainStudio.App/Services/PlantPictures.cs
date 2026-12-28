using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>
/// Pictures of ground plants for small tiles. They are made from those of the models, in which grass is dark and
/// takes up little room: cut to what is in them, and lightened.
/// </summary>
public static class PlantPictures
{
    private static readonly byte[] Lighter = [.. Enumerable.Range(0, 256).Select(v => (byte)Math.Round(255 * Math.Pow(v / 255.0, 0.55)))];
    private static readonly ConditionalWeakTable<Bitmap, Bitmap> Made = [];

    public static Bitmap? Of(Bitmap? model) => model is null ? null : Made.GetValue(model, Make);

    private static Bitmap Make(Bitmap model)
    {
        int w = model.PixelSize.Width, h = model.PixelSize.Height;
        var from = new byte[w * h * 4];
        var hold = GCHandle.Alloc(from, GCHandleType.Pinned);
        try
        {
            using var copy = new WriteableBitmap(model.PixelSize, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            using (var buffer = copy.Lock()) model.CopyPixels(buffer);
            copy.CopyPixels(new PixelRect(0, 0, w, h), hold.AddrOfPinnedObject(), from.Length, w * 4);
        }
        finally { hold.Free(); }
        int left = w, top = h, right = -1, bottom = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (from[(x + y * w) * 4 + 3] > 40) (left, right, top, bottom) = (Math.Min(left, x), Math.Max(right, x), Math.Min(top, y), Math.Max(bottom, y));
        if (right < 0) return model;

        // A square around it with a little room; never closer than a third, or a pebble would fill the tile.
        int size = Math.Clamp((int)(Math.Max(right - left, bottom - top) * 1.12f) + 1, Math.Max(1, w / 3), Math.Max(w, h));
        int x0 = (left + right - size) / 2, y0 = (top + bottom - size) / 2;
        var to = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                int sx = x0 + x, sy = y0 + y;
                if ((uint)sx >= (uint)w || (uint)sy >= (uint)h) continue;
                int s = (sx + sy * w) * 4, d = (x + y * size) * 4, a = from[s + 3];
                if (a == 0) continue;
                for (int c = 0; c < 3; c++) to[d + c] = (byte)(Lighter[Math.Min(255, from[s + c] * 255 / a)] * a / 255);
                to[d + 3] = (byte)a;
            }
        var made = new WriteableBitmap(new PixelSize(size, size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var b = made.Lock())
            for (int y = 0; y < size; y++) Marshal.Copy(to, y * size * 4, b.Address + y * b.RowBytes, size * 4);
        return made;
    }
}
