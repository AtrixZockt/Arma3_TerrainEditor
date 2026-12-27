using System.Globalization;
using BitMiracle.LibTiff.Classic;
using DiGii.TerrainStudio.Formats.Heightmaps;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Terrain;
using SkiaSharp;

namespace DiGii.TerrainStudio.Formats.Satellite;

/// <summary>Where a picture lies by the coordinates of its file, in metres: its south-west corner and its size.</summary>
public readonly record struct PicturePlace(double West, double South, double Width, double Height);

/// <summary>
/// A picture from a file (PNG, TIFF, JPG, BMP) of any size: all its pixels in a <see cref="PixelSheet"/>, and a small copy to
/// look at. Coordinates come from a GeoTIFF or from the world file beside the picture (.tfw, .pgw, .jgw, .bpw, .wld).
/// </summary>
public sealed class PictureFile
{
    /// <summary>Most pixels a side of the small copy.</summary>
    private const int SmallSize = 2048;

    private PictureFile(string path, PixelSheet pixels, byte[] small, int shrunk)
    {
        (Path, Pixels, Small, Shrunk) = (path, pixels, small, shrunk);
        (SmallWidth, SmallHeight) = ((pixels.Width + shrunk - 1) / shrunk, (pixels.Height + shrunk - 1) / shrunk);
    }

    public string Path { get; }
    public string Name => System.IO.Path.GetFileName(Path);
    public PixelSheet Pixels { get; }
    public int Width => Pixels.Width;
    public int Height => Pixels.Height;

    /// <summary>The small copy, R, G, B; one of its pixels stands for <see cref="Shrunk"/> x <see cref="Shrunk"/>.</summary>
    public byte[] Small { get; }
    public int SmallWidth { get; }
    public int SmallHeight { get; }
    public int Shrunk { get; }

    /// <summary>Where the file says the picture lies; null when it does not say.</summary>
    public PicturePlace? Place { get; private init; }

    /// <summary>What to know about it, for example that its coordinates are degrees.</summary>
    public string? Note { get; private init; }

    public static readonly IReadOnlyList<string> Patterns = ["*.png", "*.tif", "*.tiff", "*.jpg", "*.jpeg", "*.bmp"];

    public static PictureFile Read(string path, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var name = System.IO.Path.GetFileName(path);
        var take = new Taker(name, progress, cancel);
        PicturePlace? place = null;
        string? note = null;
        switch (System.IO.Path.GetExtension(path).ToLowerInvariant())
        {
            case ".tif" or ".tiff":
                (place, note) = ReadTiff(path, take);
                break;
            case ".png":
                try
                {
                    using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
                    PngReader.ReadRgbRows(file, name, take.Start, take.Row);
                }
                catch (NotSupportedException) { ReadSkia(path, take); } // interlaced, or fewer than 8 bits
                break;
            case ".jpg" or ".jpeg" or ".bmp":
                ReadSkia(path, take);
                break;
            case var ext:
                throw new NotSupportedException(Tr($"{ext} files cannot be read as a picture. Use PNG, TIFF, JPG or BMP."));
        }
        var (pixels, small, shrunk) = take.Finish();
        if (place is null && note is null) (place, note) = WorldFile(path, pixels.Width, pixels.Height);
        return new PictureFile(path, pixels, small, shrunk) { Place = place, Note = note };
    }

    /// <summary>Takes the rows of a picture as they are decoded, for the sheet and the small copy.</summary>
    private sealed class Taker(string name, IProgress<string>? progress, CancellationToken cancel)
    {
        private PixelSheet? sheet;
        private PixelSheet.Writer? writer;
        private int[] sums = [];
        private int shrunk = 1, across, done;

        public void Start(int width, int height)
        {
            if (width < 16 || height < 16) throw new InvalidDataException(Tr($"it has only {width} x {height} pixels"));
            sheet = new PixelSheet(width, height);
            writer = new PixelSheet.Writer(sheet);
            shrunk = (Math.Max(width, height) + SmallSize - 1) / SmallSize;
            across = (width + shrunk - 1) / shrunk;
            sums = new int[across * ((height + shrunk - 1) / shrunk) * 4];
        }

        public void Row(int y, byte[] rgb)
        {
            cancel.ThrowIfCancellationRequested();
            int width = sheet!.Width, row = y / shrunk * across;
            writer!.Row(y, rgb.AsSpan(0, width * 3));
            for (int x = 0, i = 0; x < width; x++, i += 3)
            {
                int to = (row + x / shrunk) * 4;
                sums[to] += rgb[i]; sums[to + 1] += rgb[i + 1]; sums[to + 2] += rgb[i + 2]; sums[to + 3]++;
            }
            if (++done % 512 == 0) progress?.Report(Tr($"Reading {name}: {100L * done / sheet.Height} %"));
        }

        public (PixelSheet, byte[] Small, int Shrunk) Finish()
        {
            if (sheet is null || done < sheet.Height) throw new InvalidDataException(Tr("the file ends early"));
            writer!.Flush();
            var small = new byte[sums.Length / 4 * 3];
            for (int i = 0; i < sums.Length / 4; i++)
                for (int k = 0; k < 3; k++) small[i * 3 + k] = (byte)(sums[i * 4 + k] / Math.Max(1, sums[i * 4 + 3]));
            return (sheet, small, shrunk);
        }
    }

    private static void ReadSkia(string path, Taker take)
    {
        using var codec = SKCodec.Create(path) ?? throw new InvalidDataException(Tr("it is damaged or not a picture"));
        int width = codec.Info.Width, height = codec.Info.Height;
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        take.Start(width, height);
        var rgb = new byte[width * 3];
        if (codec.StartScanlineDecode(info) == SKCodecResult.Success)
        {
            var line = new byte[info.RowBytes];
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(line, System.Runtime.InteropServices.GCHandleType.Pinned);
            try
            {
                for (int n = 0; n < height; n++)
                {
                    int y = codec.GetOutputScanline(n);
                    if (codec.GetScanlines(pin.AddrOfPinnedObject(), 1, info.RowBytes) != 1) throw new InvalidDataException(Tr("the file ends early"));
                    Give(y, line);
                }
            }
            finally { pin.Free(); }
            return;
        }
        using var all = new SKBitmap(info);
        if (codec.GetPixels(info, all.GetPixels()) != SKCodecResult.Success) throw new InvalidDataException(Tr("it is damaged"));
        for (int y = 0; y < height; y++) Give(y, all.GetPixelSpan().Slice(y * info.RowBytes, info.RowBytes));

        void Give(int y, ReadOnlySpan<byte> rgba)
        {
            for (int x = 0; x < width; x++) (rgb[x * 3], rgb[x * 3 + 1], rgb[x * 3 + 2]) = (rgba[x * 4], rgba[x * 4 + 1], rgba[x * 4 + 2]);
            take.Row(y, rgb);
        }
    }

    private static (PicturePlace?, string?) ReadTiff(string path, Taker take)
    {
        GeoTiffTags.Register();
        using var tif = Tiff.Open(path, "r") ?? throw new InvalidDataException(Tr("it is not a TIFF file"));
        int w = tif.GetField(TiffTag.IMAGEWIDTH)[0].ToInt(), h = tif.GetField(TiffTag.IMAGELENGTH)[0].ToInt();
        if (!tif.RGBAImageOK(out var why)) throw new InvalidDataException(Tr("its colours cannot be read") + (string.IsNullOrWhiteSpace(why) ? "" : $" ({why})"));
        take.Start(w, h);
        bool tiled = tif.IsTiled();
        int pw = tiled ? tif.GetField(TiffTag.TILEWIDTH)[0].ToInt() : w;
        int ph = tiled ? tif.GetField(TiffTag.TILELENGTH)[0].ToInt() : (int)Math.Min(h, tif.GetField(TiffTag.ROWSPERSTRIP)?[0].ToUInt() ?? (uint)h);
        var part = new int[(long)pw * ph];
        var band = new byte[ph][];
        for (int j = 0; j < ph; j++) band[j] = new byte[w * 3];
        for (int y = 0; y < h; y += ph)
        {
            int rows = Math.Min(ph, h - y);
            for (int x = 0; x < w; x += pw)
            {
                if (!(tiled ? tif.ReadRGBATile(x, y, part) : tif.ReadRGBAStrip(y, part))) throw new InvalidDataException(Tr("its pixels cannot be read"));
                // Both hand the rows out from the bottom up; a tile is always full height, a strip as high as it is.
                int bottom = tiled ? ph : rows;
                for (int j = 0; j < rows; j++)
                    for (int i = 0; i < Math.Min(pw, w - x); i++)
                    {
                        int v = part[(bottom - 1 - j) * pw + i], to = (x + i) * 3;
                        (band[j][to], band[j][to + 1], band[j][to + 2]) = ((byte)Tiff.GetR(v), (byte)Tiff.GetG(v), (byte)Tiff.GetB(v));
                    }
            }
            for (int j = 0; j < rows; j++) take.Row(y + j, band[j]);
        }

        var keys = GeoTiffTags.Keys(tif);
        if (keys.TryGetValue(1024, out int model) && model == 2) return (null, Tr("Its coordinates are in degrees, not in metres"));
        if (GeoTiffTags.Doubles(tif, GeoTiffTags.ModelPixelScale) is not { Length: >= 2 } scale || GeoTiffTags.Doubles(tif, GeoTiffTags.ModelTiepoint) is not { Length: >= 6 } tie || scale[0] <= 0 || scale[1] <= 0) return (null, null);
        double half = keys.TryGetValue(1025, out int raster) && raster == 2 ? 0.5 : 0; // the point is the middle of its pixel, or the corner
        double west = tie[3] - (tie[0] + half) * scale[0], north = tie[4] + (tie[1] + half) * scale[1];
        return (new(west, north - h * scale[1], w * scale[0], h * scale[1]), null);
    }

    /// <summary>Six numbers: metres per pixel across, two for a turn, metres down (below 0), and the middle of the first pixel.</summary>
    private static (PicturePlace?, string?) WorldFile(string path, int width, int height)
    {
        var ext = System.IO.Path.GetExtension(path);
        var file = new[] { $"{ext[..2]}{ext[^1]}w", ext + "w", ".wld" }.Select(e => System.IO.Path.ChangeExtension(path, e)).FirstOrDefault(File.Exists);
        if (file is null) return (null, null);
        var v = new List<double>();
        foreach (var line in File.ReadLines(file).Take(12))
            if (double.TryParse(line.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) v.Add(n);
        var name = System.IO.Path.GetFileName(file);
        if (v.Count < 6 || v[0] <= 0 || v[3] >= 0) return (null, Tr($"{name} beside it could not be read"));
        if (Math.Abs(v[1]) + Math.Abs(v[2]) > 1e-6 * v[0]) return (null, Tr($"{name} turns the picture, which is not supported"));
        if (v[0] < 0.005) return (null, Tr($"The coordinates in {name} are degrees, not metres"));
        return (new(v[4] - v[0] / 2, v[5] - v[3] / 2 + height * v[3], width * v[0], -height * v[3]), null);
    }
}
