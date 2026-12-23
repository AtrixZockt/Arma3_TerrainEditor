using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DiGii.TerrainStudio.Formats;
using DiGii.TerrainStudio.Formats.Textures;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.App.Services;

/// <summary>Small pictures of ground surfaces for the panels. The game's are dark, so they are lightened.</summary>
public static class SurfacePictures
{
    private const int Size = 128;
    private static readonly byte[] Lighter = [.. Enumerable.Range(0, 256).Select(v => (byte)Math.Round(255 * Math.Pow(v / 255.0, 0.62)))];

    /// <summary>From the pictures the views draw; null when there is none.</summary>
    public static Bitmap? Of(SurfaceTextures? textures, int surface)
    {
        if (textures?.Data.ElementAtOrDefault(surface) is not { } mips) return null;
        int level = Math.Clamp((int)Math.Log2(Math.Max(1, textures.Size / Size)), 0, mips.Length - 1), size = textures.Size >> level;
        return Make(BlockColours.Decode(mips[level], size, size, BlockFormat.Bc1), size, size, light: true);
    }

    /// <summary>From the file; null when it cannot be read.</summary>
    public static Bitmap? Read(ProjectDrive drive, string texture) => Read(drive.Resolve(texture), Size, light: true);

    /// <summary>A picture of the game as it is, not brightened; null when it cannot be read.</summary>
    public static Bitmap? ReadPlain(string file) => Read(file, 512, light: false);

    private static Bitmap? Read(string file, int size, bool light)
    {
        try
        {
            var paa = PaaImage.Load(file);
            if (paa.Format == PaaFormat.Unsupported || paa.Mips.Count == 0) return null;
            int level = Math.Clamp((int)Math.Log2(Math.Max(1, paa.Width / size)), 0, paa.Mips.Count - 1);
            int width = Math.Max(1, paa.Width >> level), height = Math.Max(1, paa.Height >> level);
            return Make(BlockColours.Decode(paa.Mips[level], width, height, paa.Format == PaaFormat.Dxt1 ? BlockFormat.Bc1 : BlockFormat.Bc3), width, height, light);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or IndexOutOfRangeException) { return null; }
    }

    /// <summary>A bitmap of R, G, B, A pixels.</summary>
    public static Bitmap Plain(byte[] rgba, int width, int height) => Make(rgba, width, height, light: false);

    private static WriteableBitmap Make(byte[] rgba, int width, int height, bool light)
    {
        if (light) for (int i = 0; i < rgba.Length; i += 4) (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (Lighter[rgba[i]], Lighter[rgba[i + 1]], Lighter[rgba[i + 2]], 255);
        var made = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Rgba8888, AlphaFormat.Opaque);
        using var to = made.Lock();
        for (int y = 0; y < height; y++) System.Runtime.InteropServices.Marshal.Copy(rgba, y * width * 4, to.Address + y * to.RowBytes, width * 4);
        return made;
    }
}
