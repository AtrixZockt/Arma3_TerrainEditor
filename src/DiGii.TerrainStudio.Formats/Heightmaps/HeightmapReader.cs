using System.Buffers.Text;
using BitMiracle.LibTiff.Classic;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Formats.Wrp;

namespace DiGii.TerrainStudio.Formats.Heightmaps;

/// <summary>
/// Reads heightmaps in the formats Terrain Builder and terrain generators write: ESRI ASCII grid
/// (.asc), XYZ point lists, GeoTIFF, 8/16-bit PNG, RAW (.r16, .raw, .r32) and the heights of a WRP.
/// </summary>
public static class HeightmapReader
{
    /// <summary>File types for open dialogs.</summary>
    public static readonly string[] Extensions = ["*.asc", "*.xyz", "*.txt", "*.tif", "*.tiff", "*.png", "*.r16", "*.raw", "*.r32", "*.wrp"];

    public static HeightRaster Read(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".asc" => ReadAsc(path),
        ".xyz" or ".txt" => ReadXyz(path),
        ".tif" or ".tiff" => ReadTiff(path),
        ".png" => ReadPng(path),
        ".r16" or ".raw" => ReadRaw16(path),
        ".r32" => ReadRaw32(path),
        ".wrp" => ReadWrp(path),
        var ext => throw new NotSupportedException(Tr($"{ext} files cannot be read as heights. Use ASC, XYZ, GeoTIFF, PNG, RAW or WRP.")),
    };

    /// <summary>
    /// ESRI ASCII grid. The first data row is the northern edge. As Terrain Builder does, the
    /// corner coordinate (xllcorner) is taken as the position of the first sample, so a grid
    /// exported by Terrain Builder comes back exactly where it was.
    /// </summary>
    public static HeightRaster ReadAsc(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var scan = new NumberScanner(bytes);
        int cols = 0, rows = 0;
        double? x0 = null, y0 = null, cell = null;
        bool centre = false;
        double noData = double.NaN;
        while (scan.PeekIsLetter())
        {
            var key = scan.Word().ToLowerInvariant();
            double value = scan.Number() ?? throw new InvalidDataException(Tr($"ASC header '{key}' has no value."));
            switch (key)
            {
                case "ncols": cols = (int)value; break;
                case "nrows": rows = (int)value; break;
                case "xllcorner": x0 = value; break;
                case "yllcorner": y0 = value; break;
                case "xllcenter": x0 = value; centre = true; break;
                case "yllcenter": y0 = value; centre = true; break;
                case "cellsize": cell = value; break;
                case "nodata_value": noData = value; break;
            }
        }
        if (cols < 2 || rows < 2) throw new InvalidDataException(Tr("The ASC header has no ncols / nrows."));
        _ = centre; // corner and centre are treated alike, see above

        var values = new float[(long)cols * rows];
        int missing = 0;
        for (int r = 0; r < rows; r++)
        {
            int row = (rows - 1 - r) * cols;
            for (int c = 0; c < cols; c++)
            {
                double v = scan.Number() ?? throw new InvalidDataException(Tr($"The ASC file ends after {r * cols + c:N0} of {values.Length:N0} heights."));
                if (v == noData) { values[row + c] = float.NaN; missing++; }
                else values[row + c] = (float)v;
            }
        }
        return new HeightRaster(cols, rows, values, "ASC") { CellSize = cell, OriginX = x0, OriginY = y0, MissingSamples = missing };
    }

    /// <summary>"x y z" per line (spaces, tabs, commas or semicolons), on a regular grid in any order.</summary>
    public static HeightRaster ReadXyz(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var scan = new NumberScanner(bytes);
        var xs = new List<double>(1 << 20);
        var ys = new List<double>(1 << 20);
        var zs = new List<float>(1 << 20);
        while (scan.Number() is { } x)
        {
            double y = scan.Number() ?? throw new InvalidDataException(Tr("An XYZ line has no y value."));
            double z = scan.Number() ?? throw new InvalidDataException(Tr("An XYZ line has no height."));
            xs.Add(x); ys.Add(y); zs.Add((float)z);
        }
        if (xs.Count < 4) throw new InvalidDataException(Tr("The XYZ file holds fewer than 4 points."));

        double cell = SmallestStep(xs);
        double cellY = SmallestStep(ys);
        if (cell <= 0 || Math.Abs(cell - cellY) > cell * 1e-3)
            throw new InvalidDataException(Tr("The XYZ points are not on a square grid."));
        double minX = xs.Min(), minY = ys.Min();
        int w = (int)Math.Round((xs.Max() - minX) / cell) + 1;
        int h = (int)Math.Round((ys.Max() - minY) / cell) + 1;
        if ((long)w * h > 400_000_000L) throw new InvalidDataException(Tr("The XYZ grid is too large."));
        var values = new float[(long)w * h];
        Array.Fill(values, float.NaN);
        for (int k = 0; k < xs.Count; k++)
        {
            int i = (int)Math.Round((xs[k] - minX) / cell), j = (int)Math.Round((ys[k] - minY) / cell);
            values[i + (long)j * w] = zs[k];
        }
        int missing = values.Count(float.IsNaN);
        return new HeightRaster(w, h, values, "XYZ") { CellSize = cell, OriginX = minX, OriginY = minY, MissingSamples = missing };
    }

    private static double SmallestStep(List<double> values)
    {
        var sorted = values.Distinct().Order().Take(4096).ToArray();
        double best = double.MaxValue;
        for (int i = 1; i < sorted.Length; i++)
        {
            double d = sorted[i] - sorted[i - 1];
            if (d > 1e-9 && d < best) best = d;
        }
        return best == double.MaxValue ? 0 : best;
    }

    /// <summary>Grey (or the red channel of colour) PNG. No units: 0..1 from black to white. Top row is north.</summary>
    public static HeightRaster ReadPng(string path)
    {
        var (w, h, depth, top) = PngReader.ReadFirstChannel(path);
        return new HeightRaster(w, h, FlipRows(top, w, h), $"PNG {depth}-bit") { HasUnits = false };
    }

    /// <summary>16-bit little-endian square RAW (World Machine, Gaea, Unity). No units. Top row is north.</summary>
    public static HeightRaster ReadRaw16(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int side = SquareSide(bytes.Length / 2, path);
        var top = new float[(long)side * side];
        for (int k = 0; k < top.Length; k++)
            top[k] = BitConverter.ToUInt16(bytes, k * 2) / 65535f;
        return new HeightRaster(side, side, FlipRows(top, side, side), "RAW 16-bit") { HasUnits = false };
    }

    /// <summary>32-bit float little-endian square RAW, in metres. Top row is north.</summary>
    public static HeightRaster ReadRaw32(string path)
    {
        var bytes = File.ReadAllBytes(path);
        int side = SquareSide(bytes.Length / 4, path);
        var top = new float[(long)side * side];
        Buffer.BlockCopy(bytes, 0, top, 0, side * side * 4);
        return new HeightRaster(side, side, FlipRows(top, side, side), "RAW float");
    }

    /// <summary>The height grid of an exported or packed WRP, at Terrain Builder's usual origin (easting 200000).</summary>
    public static HeightRaster ReadWrp(string path)
    {
        var world = WrpImporter.Load(path);
        var hf = world.Heights;
        return new HeightRaster(hf.SamplesX, hf.SamplesZ, hf.Heights.ToArray(), "WRP " + world.SourceFormat)
        {
            CellSize = hf.CellSize, OriginX = 200_000, OriginY = 0,
        };
    }

    static HeightmapReader()
    {
        GeoTiffTags.Register();
    }

    /// <summary>
    /// GeoTIFF or plain TIFF: 8/16/32-bit integers or 32/64-bit floats, strips or tiles, any
    /// compression LibTiff knows. Floats and signed integers are metres; unsigned images without
    /// a projected georeference are taken as 0..1.
    /// </summary>
    public static HeightRaster ReadTiff(string path)
    {
        using var tif = Tiff.Open(path, "r") ?? throw new InvalidDataException(Tr($"{Path.GetFileName(path)} is not a TIFF file."));
        int w = tif.GetField(TiffTag.IMAGEWIDTH)[0].ToInt();
        int h = tif.GetField(TiffTag.IMAGELENGTH)[0].ToInt();
        int bits = tif.GetField(TiffTag.BITSPERSAMPLE)?[0].ToInt() ?? 1;
        int spp = tif.GetField(TiffTag.SAMPLESPERPIXEL)?[0].ToInt() ?? 1;
        var format = (SampleFormat)(tif.GetField(TiffTag.SAMPLEFORMAT)?[0].ToInt() ?? 1);
        var planar = (PlanarConfig)(tif.GetField(TiffTag.PLANARCONFIG)?[0].ToInt() ?? 1);
        if (bits is not (8 or 16 or 32 or 64))
            throw new NotSupportedException(Tr($"{Path.GetFileName(path)} has {bits} bits per sample."));
        int bytesPer = bits / 8;
        int pixelStride = planar == PlanarConfig.SEPARATE ? bytesPer : bytesPer * spp;

        var top = new float[(long)w * h];
        float Convert(byte[] buf, int offset) => (format, bits) switch
        {
            (SampleFormat.IEEEFP, 32) => BitConverter.ToSingle(buf, offset),
            (SampleFormat.IEEEFP, 64) => (float)BitConverter.ToDouble(buf, offset),
            (SampleFormat.INT, 8) => (sbyte)buf[offset],
            (SampleFormat.INT, 16) => BitConverter.ToInt16(buf, offset),
            (SampleFormat.INT, 32) => BitConverter.ToInt32(buf, offset),
            (_, 8) => buf[offset],
            (_, 16) => BitConverter.ToUInt16(buf, offset),
            (_, 32) => BitConverter.ToUInt32(buf, offset),
            _ => throw new NotSupportedException(Tr($"Sample format {format} with {bits} bits is not supported.")),
        };

        if (tif.IsTiled())
        {
            int tw = tif.GetField(TiffTag.TILEWIDTH)[0].ToInt(), th = tif.GetField(TiffTag.TILELENGTH)[0].ToInt();
            var buf = new byte[tif.TileSize()];
            for (int ty = 0; ty < h; ty += th)
                for (int tx = 0; tx < w; tx += tw)
                {
                    if (tif.ReadTile(buf, 0, tx, ty, 0, 0) < 0) throw new InvalidDataException(Tr("A TIFF tile could not be read."));
                    for (int y = 0; y < th && ty + y < h; y++)
                        for (int x = 0; x < tw && tx + x < w; x++)
                            top[(ty + y) * (long)w + tx + x] = Convert(buf, (y * tw + x) * pixelStride);
                }
        }
        else
        {
            var buf = new byte[tif.ScanlineSize()];
            for (int y = 0; y < h; y++)
            {
                if (!tif.ReadScanline(buf, y, 0)) throw new InvalidDataException(Tr($"TIFF row {y} could not be read."));
                for (int x = 0; x < w; x++)
                    top[y * (long)w + x] = Convert(buf, x * pixelStride);
            }
        }

        // No-data value as GDAL writes it.
        int missing = 0;
        if (tif.GetField((TiffTag)GeoTiffTags.GdalNoData) is { } nd && float.TryParse(nd[^1].ToString()?.Trim('\0', ' '), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var noData))
            for (int k = 0; k < top.Length; k++)
                if (top[k] == noData) { top[k] = float.NaN; missing++; }

        // Georeference: pixel scale + tie point; skip degrees (geographic systems).
        double? cell = null, ox = null, oy = null;
        var scale = GeoTiffTags.Doubles(tif, GeoTiffTags.ModelPixelScale);
        var tie = GeoTiffTags.Doubles(tif, GeoTiffTags.ModelTiepoint);
        var keys = GeoTiffTags.Keys(tif);
        bool geographic = keys.TryGetValue(1024, out var model) && model == 2;
        bool pixelIsPoint = keys.TryGetValue(1025, out var raster) && raster == 2;
        if (scale is { Length: >= 2 } && tie is { Length: >= 6 } && !geographic)
        {
            double half = pixelIsPoint ? 0 : 0.5;
            cell = scale[0];
            ox = tie[3] + (0 - tie[0] + half) * scale[0];
            oy = tie[4] - (h - 1 - tie[1] + half) * scale[1];
        }
        bool metres = format is SampleFormat.IEEEFP or SampleFormat.INT || cell.HasValue;
        if (!metres)
        {
            float max = bits == 8 ? 255f : bits == 16 ? 65535f : uint.MaxValue;
            for (int k = 0; k < top.Length; k++) top[k] /= max;
        }
        string name = (cell.HasValue ? "GeoTIFF " : "TIFF ") + (format == SampleFormat.IEEEFP ? $"float{bits}" : $"{bits}-bit");
        if (geographic) name += Tr(" (degrees, not placed)");
        return new HeightRaster(w, h, FlipRows(top, w, h), name)
        {
            HasUnits = metres, CellSize = cell, OriginX = ox, OriginY = oy, MissingSamples = missing,
        };
    }

    private static int SquareSide(long samples, string path)
    {
        int side = (int)Math.Round(Math.Sqrt(samples));
        if ((long)side * side != samples || side < 2)
            throw new InvalidDataException(Tr($"{Path.GetFileName(path)} is not a square RAW heightmap ({samples:N0} samples)."));
        return side;
    }

    private static float[] FlipRows(float[] top, int w, int h)
    {
        var flipped = new float[top.Length];
        for (int y = 0; y < h; y++)
            Array.Copy(top, (long)y * w, flipped, (long)(h - 1 - y) * w, w);
        return flipped;
    }

    /// <summary>Walks numbers and words in a text file without making strings for every value.</summary>
    private ref struct NumberScanner(byte[] bytes)
    {
        private readonly ReadOnlySpan<byte> data = bytes;
        private int pos;

        private void SkipSeparators()
        {
            while (pos < data.Length && data[pos] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or (byte)',' or (byte)';')
                pos++;
        }

        public bool PeekIsLetter()
        {
            SkipSeparators();
            return pos < data.Length && char.IsAsciiLetter((char)data[pos]);
        }

        public string Word()
        {
            SkipSeparators();
            int start = pos;
            while (pos < data.Length && (char.IsAsciiLetterOrDigit((char)data[pos]) || data[pos] == '_')) pos++;
            return System.Text.Encoding.ASCII.GetString(data[start..pos]);
        }

        public double? Number()
        {
            SkipSeparators();
            if (pos >= data.Length) return null;
            if (!Utf8Parser.TryParse(data[pos..], out double v, out int used) || used == 0)
                throw new InvalidDataException(Tr($"Not a number at byte {pos:N0}."));
            pos += used;
            return v;
        }
    }
}
