using System.Diagnostics;
using BIS.Core.Math;
using BIS.Core.Streams;
using BIS.WRP;
using DiGii.TerrainStudio.Objects;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Wrp;

/// <summary>What an export wrote, and what in it the game or the packer may stumble over.</summary>
public sealed record WrpExportReport(int Objects, long Bytes, TimeSpan Time, IReadOnlyList<string> Warnings, string? Backup);

/// <summary>Writes the editable WRP (8WVR) that Terrain Builder exports and pboProject packs.</summary>
public static class WrpExporter
{
    /// <summary>
    /// Writes the terrain. The file appears complete or not at all. A file already there is first copied into
    /// <paramref name="backupFolder"/>, when given (never beside the WRP, where the packer would take it).
    /// </summary>
    /// <param name="objects">The objects to write (a copy taken by the caller, so editing can go on); deleted ones are left out.</param>
    public static WrpExportReport Write(string path, TerrainWorld world, IReadOnlyList<WorldObject> objects, string? backupFolder = null, int keep = 5)
    {
        var sw = Stopwatch.StartNew();
        var warnings = new List<string>();
        var wrp = Build(world, objects, warnings);

        path = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".saving";
        try
        {
            using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
            using (var w = new BinaryWriterEx(fs))
                wrp.Write(w);
            string? backup = File.Exists(path) && backupFolder is not null ? Backup(path, backupFolder, keep) : null;
            File.Move(temp, path, overwrite: true);
            return new WrpExportReport(wrp.Objects.Count - 1, new FileInfo(path).Length, sw.Elapsed, warnings, backup);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    private static EditableWrp Build(TerrainWorld world, IReadOnlyList<WorldObject> objects, List<string> warnings)
    {
        var h = world.Heights;
        var wrp = new EditableWrp
        {
            TerrainRangeX = h.SamplesX,
            TerrainRangeY = h.SamplesZ,
            Elevation = h.Heights.ToArray(),
        };
        if (world.Surfaces is { } s)
        {
            wrp.LandRangeX = s.CellsX;
            wrp.LandRangeY = s.CellsZ;
            wrp.CellSize = s.CellSize;
            wrp.MaterialIndex = s.MaterialIndex;
            wrp.MatNames = s.MaterialNames;
            int bare = s.CellsWithoutMaterial();
            if (bare > 0) warnings.Add(Tr($"{bare:N0} of {s.MaterialIndex.Length:N0} ground cells have no surface material."));
        }
        else
        {
            int n = world.Mapframe.LandRange;
            wrp.LandRangeX = wrp.LandRangeY = n;
            wrp.CellSize = h.SizeX / n;
            wrp.MaterialIndex = new ushort[n * n];
            wrp.MatNames = [""];
            warnings.Add(Tr("The terrain has no satellite and surface tiles yet: the ground will have no texture in the game."));
        }

        int outside = 0, broken = 0;
        var missing = new Dictionary<int, int>();
        foreach (var o in objects)
        {
            if (o.Deleted) continue;
            var p = o.Position;
            if (!float.IsFinite(p.X + p.Y + p.Z)) { broken++; continue; }
            if (p.X < 0 || p.Z < 0 || p.X > h.SizeX || p.Z > h.SizeX) outside++;
            var model = world.Models[o.ModelIndex];
            if (model.Problem is not null) missing[o.ModelIndex] = missing.GetValueOrDefault(o.ModelIndex) + 1;
            wrp.Objects.Add(new EditableWrpObject { Model = model.Path, ObjectID = o.Id, Transform = new Matrix4P(o.Transform) });
        }
        wrp.Objects.Add(EditableWrpObject.Dummy); // every WRP ends with it
        if (broken > 0) warnings.Add(Tr($"{broken:N0} objects have no valid position and were left out."));
        if (outside > 0) warnings.Add(Tr($"{outside:N0} objects stand outside the terrain."));
        foreach (var (m, count) in missing.OrderByDescending(p => p.Value).Take(10))
            warnings.Add(Tr($"Model {world.Models[m].Problem}: {world.Models[m].Path} ({count:N0} objects)"));
        if (missing.Count > 10) warnings.Add(Tr($"... and {missing.Count - 10} more models with problems."));
        return wrp;
    }

    /// <summary>Copies the file about to be replaced; the newest copies of each name are kept.</summary>
    private static string Backup(string path, string folder, int keep)
    {
        Directory.CreateDirectory(folder);
        string name = Path.GetFileNameWithoutExtension(path);
        var copy = Path.Combine(folder, $"{name}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.wrp");
        File.Copy(path, copy);
        foreach (var old in Directory.GetFiles(folder, name + "_????????_??????_???.wrp").OrderByDescending(f => f, StringComparer.Ordinal).Skip(Math.Max(1, keep)))
            File.Delete(old);
        return copy;
    }
}
