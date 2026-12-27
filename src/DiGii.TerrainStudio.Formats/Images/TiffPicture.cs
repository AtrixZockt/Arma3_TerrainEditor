using System.Runtime.InteropServices;
using BitMiracle.LibTiff.Classic;
using DiGii.TerrainStudio.Formats.Heightmaps;

namespace DiGii.TerrainStudio.Formats.Images;

/// <summary>Writes pictures as TIF that say where they lie, so a map program puts them in the right place.</summary>
public static class TiffPicture
{
    /// <summary>R, G, B with 8 bits each.</summary>
    /// <param name="west">Easting of the picture's western edge.</param>
    /// <param name="north">Northing of its northern edge.</param>
    public static void WriteRgb(string path, int width, int height, double west, double north, double metresPerPixel, Action<int, byte[]> fillRow) =>
        Write(path, width, height, 3, 8, west, north, metresPerPixel, fillRow);

    /// <summary>Grey with 16 bits.</summary>
    public static void WriteGray16(string path, ushort[] values, int width, int height, double west, double north, double metresPerPixel) =>
        Write(path, width, height, 1, 16, west, north, metresPerPixel, (y, row) => MemoryMarshal.AsBytes(values.AsSpan(y * width, width)).CopyTo(row));

    private static void Write(string path, int width, int height, int channels, int bits, double west, double north, double metres, Action<int, byte[]> fillRow)
    {
        GeoTiffTags.Register();
        using var tif = Tiff.Open(path, "w") ?? throw new IOException(Tr("The file cannot be written."));
        tif.SetField(TiffTag.IMAGEWIDTH, width);
        tif.SetField(TiffTag.IMAGELENGTH, height);
        tif.SetField(TiffTag.BITSPERSAMPLE, bits);
        tif.SetField(TiffTag.SAMPLESPERPIXEL, channels);
        tif.SetField(TiffTag.PHOTOMETRIC, channels == 3 ? Photometric.RGB : Photometric.MINISBLACK);
        tif.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
        tif.SetField(TiffTag.COMPRESSION, Compression.ADOBE_DEFLATE);
        tif.SetField(TiffTag.PREDICTOR, Predictor.HORIZONTAL);
        tif.SetField(TiffTag.ROWSPERSTRIP, 16);
        // The corner of the north-west pixel: a pixel is an area (key 1025 = 1).
        tif.SetField((TiffTag)GeoTiffTags.ModelPixelScale, 3, new[] { metres, metres, 0 });
        tif.SetField((TiffTag)GeoTiffTags.ModelTiepoint, 6, new[] { 0, 0, 0, west, north, 0 });
        tif.SetField((TiffTag)GeoTiffTags.GeoKeyDirectory, 12, new short[] { 1, 1, 0, 2, 1024, 0, 1, 1, 1025, 0, 1, 1 });
        var row = new byte[width * channels * bits / 8];
        for (int y = 0; y < height; y++)
        {
            fillRow(y, row);
            if (!tif.WriteScanline(row, y)) throw new IOException(Tr("The file cannot be written."));
        }
    }
}
