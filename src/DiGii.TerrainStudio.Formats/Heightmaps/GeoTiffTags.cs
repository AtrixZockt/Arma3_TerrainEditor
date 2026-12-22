using BitMiracle.LibTiff.Classic;

namespace DiGii.TerrainStudio.Formats.Heightmaps;

/// <summary>The GeoTIFF and GDAL tags LibTiff does not know by itself.</summary>
public static class GeoTiffTags
{
    public const int ModelPixelScale = 33550;
    public const int ModelTiepoint = 33922;
    public const int GeoKeyDirectory = 34735;
    public const int GdalNoData = 42113;

    private static readonly object Gate = new();
    private static bool registered;
    private static Tiff.TiffExtendProc? parent;

    /// <summary>Teaches LibTiff the tags, once per process, for reading and writing.</summary>
    public static void Register()
    {
        lock (Gate)
        {
            if (registered) return;
            registered = true;
            parent = Tiff.SetTagExtender(Extend);
            Tiff.SetErrorHandler(new Quiet()); // LibTiff otherwise writes warnings to the console
        }
    }

    /// <summary>Errors still make LibTiff calls fail; warnings about odd tags are dropped.</summary>
    private sealed class Quiet : TiffErrorHandler
    {
        public override void WarningHandler(Tiff tif, string method, string format, params object[] args) { }
        public override void WarningHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args) { }
        public override void ErrorHandler(Tiff tif, string method, string format, params object[] args) { }
        public override void ErrorHandlerExt(Tiff tif, object clientData, string method, string format, params object[] args) { }
    }

    private static void Extend(Tiff tif)
    {
        tif.MergeFieldInfo(
        [
            new TiffFieldInfo((TiffTag)ModelPixelScale, -1, -1, TiffType.DOUBLE, FieldBit.Custom, true, true, "ModelPixelScale"),
            new TiffFieldInfo((TiffTag)ModelTiepoint, -1, -1, TiffType.DOUBLE, FieldBit.Custom, true, true, "ModelTiepoint"),
            new TiffFieldInfo((TiffTag)GeoKeyDirectory, -1, -1, TiffType.SHORT, FieldBit.Custom, true, true, "GeoKeyDirectory"),
            new TiffFieldInfo((TiffTag)GdalNoData, -1, -1, TiffType.ASCII, FieldBit.Custom, true, false, "GDALNoData"),
        ], 4);
        parent?.Invoke(tif);
    }

    public static double[]? Doubles(Tiff tif, int tag)
    {
        var v = tif.GetField((TiffTag)tag);
        return v is { Length: >= 2 } ? v[1].ToDoubleArray() : null;
    }

    /// <summary>GeoKey id to its short value (only keys stored directly in the directory).</summary>
    public static Dictionary<int, int> Keys(Tiff tif)
    {
        var result = new Dictionary<int, int>();
        var v = tif.GetField((TiffTag)GeoKeyDirectory);
        if (v is not { Length: >= 2 }) return result;
        var s = v[1].ToShortArray();
        if (s is null || s.Length < 4) return result;
        int count = s[3];
        for (int k = 0; k < count && 4 + k * 4 + 3 < s.Length; k++)
        {
            int id = (ushort)s[4 + k * 4], location = s[4 + k * 4 + 1], value = (ushort)s[4 + k * 4 + 3];
            if (location == 0) result[id] = value;
        }
        return result;
    }
}
