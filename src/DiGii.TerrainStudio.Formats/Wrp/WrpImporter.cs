using System.Text;
using BIS.Core.Streams;
using BIS.WRP;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Wrp;

/// <summary>
/// Loads a WRP: the editable 8WVR that Terrain Builder exports, or a binarized OPRW from a
/// packed terrain (read-only reference, e.g. Altis from P:\a3).
/// </summary>
public static class WrpImporter
{
    public static TerrainWorld Load(string path, IProgress<string>? progress = null)
    {
        progress?.Report(Tr("Reading ") + Path.GetFileName(path));
        string format = ReadFormat(path);

        AnyWrp any;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
        {
            any = new AnyWrp();
            any.Read(new BinaryReaderEx(fs));
        }

        progress?.Report(Tr("Converting terrain"));
        var wrp = any.GetEditableWrp();

        // TerrainRange = height samples per side; LandRange * CellSize = terrain size in metres.
        float sizeMeters = wrp.LandRangeX * wrp.CellSize;
        float heightCell = sizeMeters / wrp.TerrainRangeX;
        var heights = new HeightField(wrp.TerrainRangeX, wrp.TerrainRangeY, heightCell, wrp.Elevation);

        var world = new TerrainWorld(Path.GetFileNameWithoutExtension(path), heights)
        {
            SourcePath = path,
            SourceFormat = format,
            Surfaces = new SurfaceGrid(wrp.LandRangeX, wrp.LandRangeY, wrp.CellSize, wrp.MaterialIndex, wrp.MatNames),
        };

        progress?.Report(Tr("Reading objects"));
        foreach (var o in wrp.Objects)
        {
            if (string.IsNullOrEmpty(o.Model))
                continue; // the trailing dummy object every WRP ends with
            int model = world.Models.GetOrAdd(o.Model);
            world.Objects.Add(new WorldObject(o.ObjectID, model, o.Transform.Matrix));
        }
        return world;
    }

    /// <summary>"8WVR", or "OPRW v&lt;n&gt;" for binarized worlds.</summary>
    public static string ReadFormat(string path)
    {
        using var fs = File.OpenRead(path);
        Span<byte> head = stackalloc byte[8];
        int n = fs.Read(head);
        if (n < 4) throw new InvalidDataException(Tr("File too short to be a WRP."));
        var sig = Encoding.ASCII.GetString(head[..4]);
        if (sig == "OPRW" && n >= 8)
            return $"OPRW v{BitConverter.ToInt32(head[4..8])}";
        if (sig is not ("8WVR" or "OPRW"))
            throw new InvalidDataException(Tr($"Not a WRP file (signature '{sig}')."));
        return sig;
    }
}
