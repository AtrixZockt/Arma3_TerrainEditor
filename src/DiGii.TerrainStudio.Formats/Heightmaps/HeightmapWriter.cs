using System.Buffers;
using System.Globalization;
using System.Text;
using BitMiracle.LibTiff.Classic;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Formats.Heightmaps;

/// <summary>
/// Writes a terrain's heights for Terrain Builder and other programs: ESRI ASCII grid (.asc), XYZ point list, 16-bit PNG
/// or GeoTIFF. All but the PNG come back exactly as they were; a PNG has 65,536 steps between its lowest and highest height.
/// </summary>
public static class HeightmapWriter
{
    /// <returns>What to know about the file, for the console.</returns>
    public static string Write(string path, HeightField heights, Mapframe frame) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".asc" => WriteAsc(path, heights, frame),
        ".xyz" or ".txt" => WriteXyz(path, heights, frame),
        ".png" => WritePng(path, heights),
        ".tif" or ".tiff" => WriteTiff(path, heights, frame),
        var ext => throw new NotSupportedException($"Heights cannot be written as {ext}. Use ASC, XYZ, PNG or GeoTIFF."),
    };

    private static string Size(HeightField h) => $"{h.SamplesX:N0} × {h.SamplesZ:N0}, {h.CellSize.ToString("0.###", CultureInfo.InvariantCulture)} m cells";

    /// <summary>The first row is the northern edge; xllcorner is where the first sample lies, as Terrain Builder has it.</summary>
    private static string WriteAsc(string path, HeightField h, Mapframe frame)
    {
        using var to = new Lines(path);
        to.Text($"ncols         {h.SamplesX}\r\nnrows         {h.SamplesZ}\r\n");
        to.Text(string.Create(CultureInfo.InvariantCulture, $"xllcorner     {frame.Easting}\r\nyllcorner     {frame.Northing}\r\ncellsize      {h.CellSize}\r\nNODATA_value  -9999\r\n"));
        for (int j = h.SamplesZ - 1; j >= 0; j--)
        {
            foreach (float v in h.Heights.Slice(j * h.SamplesX, h.SamplesX)) { to.Number(v); to.Text(" "); }
            to.Text("\r\n");
        }
        return Size(h);
    }

    private static string WriteXyz(string path, HeightField h, Mapframe frame)
    {
        using var to = new Lines(path);
        double cell = (double)(decimal)h.CellSize; // 6.25, not what the float makes of it
        for (int j = h.SamplesZ - 1; j >= 0; j--)
            for (int i = 0; i < h.SamplesX; i++)
            {
                to.Number(frame.Easting + i * cell); to.Text(" ");
                to.Number(frame.Northing + j * cell); to.Text(" ");
                to.Number(h[i, j]); to.Text("\r\n");
            }
        return Size(h);
    }

    private static string WritePng(string path, HeightField h)
    {
        float low = h.Heights[0], high = low;
        foreach (float v in h.Heights) (low, high) = (Math.Min(low, v), Math.Max(high, v));
        float span = Math.Max(1e-6f, high - low);
        var grey = new ushort[h.SamplesX * h.SamplesZ];
        for (int j = 0; j < h.SamplesZ; j++)
            for (int i = 0; i < h.SamplesX; i++)
                grey[i + (h.SamplesZ - 1 - j) * h.SamplesX] = (ushort)MathF.Round((h[i, j] - low) / span * ushort.MaxValue);
        PngWriter.WriteGray16(path, grey, h.SamplesX, h.SamplesZ);
        return string.Create(CultureInfo.InvariantCulture, $"{Size(h)}. Black is {low:0.###} m, white {high:0.###} m: whoever reads the picture has to be told");
    }

    private static string WriteTiff(string path, HeightField h, Mapframe frame)
    {
        GeoTiffTags.Register();
        using var tif = Tiff.Open(path, "w") ?? throw new IOException("The file cannot be written.");
        tif.SetField(TiffTag.IMAGEWIDTH, h.SamplesX);
        tif.SetField(TiffTag.IMAGELENGTH, h.SamplesZ);
        tif.SetField(TiffTag.BITSPERSAMPLE, 32);
        tif.SetField(TiffTag.SAMPLESPERPIXEL, 1);
        tif.SetField(TiffTag.SAMPLEFORMAT, SampleFormat.IEEEFP);
        tif.SetField(TiffTag.PHOTOMETRIC, Photometric.MINISBLACK);
        tif.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
        tif.SetField(TiffTag.COMPRESSION, Compression.ADOBE_DEFLATE);
        tif.SetField(TiffTag.ROWSPERSTRIP, 16);
        // Where the middle of the north-west pixel lies: a pixel stands for its middle (key 1025 = 2).
        tif.SetField((TiffTag)GeoTiffTags.ModelPixelScale, 3, new double[] { h.CellSize, h.CellSize, 0 });
        tif.SetField((TiffTag)GeoTiffTags.ModelTiepoint, 6, new double[] { 0, 0, 0, frame.Easting, frame.Northing + (h.SamplesZ - 1) * (double)h.CellSize, 0 });
        tif.SetField((TiffTag)GeoTiffTags.GeoKeyDirectory, 12, new short[] { 1, 1, 0, 2, 1024, 0, 1, 1, 1025, 0, 1, 2 });
        var row = new byte[h.SamplesX * sizeof(float)];
        for (int j = h.SamplesZ - 1, y = 0; j >= 0; j--, y++)
        {
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(h.Heights.Slice(j * h.SamplesX, h.SamplesX)).CopyTo(row);
            if (!tif.WriteScanline(row, y)) throw new IOException("The file cannot be written.");
        }
        return Size(h);
    }

    /// <summary>Text with many numbers, the shortest that reads back as the same value.</summary>
    private sealed class Lines(string path) : IDisposable
    {
        private readonly FileStream file = File.Create(path);
        private readonly byte[] buffer = ArrayPool<byte>.Shared.Rent(1 << 16);
        private int used;

        public void Number(float v) { Room(); v.TryFormat(buffer.AsSpan(used), out int n, default, CultureInfo.InvariantCulture); used += n; }
        public void Number(double v) { Room(); v.TryFormat(buffer.AsSpan(used), out int n, default, CultureInfo.InvariantCulture); used += n; }
        public void Text(string s) { Room(s.Length); used += Encoding.ASCII.GetBytes(s, buffer.AsSpan(used)); }

        private void Room(int n = 32)
        {
            if (used + n <= buffer.Length) return;
            file.Write(buffer, 0, used);
            used = 0;
        }

        public void Dispose()
        {
            file.Write(buffer, 0, used);
            file.Dispose();
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
