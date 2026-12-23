using System.Globalization;
using System.Numerics;
using BIS.Core.Streams;
using BIS.P3D;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Formats.TerrainBuilder;

/// <summary>
/// Makes templates of models the way Terrain Builder does. What it writes was measured on 458 templates: the box
/// counts from the model's own zero point, the radius is half the box's length, the date is that of the model file.
/// </summary>
public static class TemplateMaker
{
    /// <summary>A template of a model, named after its file, in the library's colours. A model that cannot be read gets the values Terrain Builder uses then.</summary>
    /// <param name="modelPath">On the project drive, e.g. <c>a3\structures_f\furniture\cashdesk_f.p3d</c>.</param>
    public static ObjectTemplate Make(string modelPath, TemplateLibrary library, ProjectDrive? drive)
    {
        var name = Path.GetFileNameWithoutExtension(modelPath);
        return Read(new ObjectTemplate
        {
            Name = name, Hash = TemplateHash.Of(name), File = ModelLibrary.Normalize(modelPath),
            Fill = library.DefaultFill, Outline = library.DefaultOutline,
        }, drive);
    }

    /// <summary>The template with another model: its size and date are read anew, everything else stays.</summary>
    public static ObjectTemplate WithModel(ObjectTemplate template, string modelPath, ProjectDrive? drive) =>
        Read(template with { File = ModelLibrary.Normalize(modelPath) }, drive);

    private static ObjectTemplate Read(ObjectTemplate t, ProjectDrive? drive)
    {
        if (drive?.Resolve(t.File) is { } file && File.Exists(file))
        {
            var date = Date(File.GetLastWriteTime(file));
            try
            {
                using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
                var info = new P3DInfosOnly();
                info.Read(new BinaryReaderEx(fs));
                var odol = info.ModelInfo as BIS.P3D.ODOL.ModelInfo;
                var center = odol?.BoundingCenter.Vector3 ?? Vector3.Zero;
                Vector3 min = info.ModelInfo.BboxMin.Vector3 + center, max = info.ModelInfo.BboxMax.Vector3 + center, half = (max - min) / 2;
                return t with
                {
                    Date = date, AutoCenter = odol is { AutoCenter: false } ? 0 : 1,
                    BBRadius = half.Z, BBHScale = half.Z > 0 ? half.X / half.Z : 1,
                    XShift = -0f, YShift = -0f, ZShift = -0f, Height = 0,
                    BoundingMin = min, BoundingMax = max, BoundingCenter = (min + max) / 2,
                };
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                t = t with { Date = date }; // there, but not readable
            }
        }
        return t with
        {
            Date = t.Date.Length > 0 ? t.Date : Date(DateTime.Now), AutoCenter = 0, BBRadius = -1, BBHScale = 1, XShift = 0, YShift = 0, ZShift = 0, Height = 0,
            BoundingMin = new Vector3(999), BoundingMax = new Vector3(-999), BoundingCenter = new Vector3(-999),
        };
    }

    /// <summary>As C's <c>ctime</c> writes it: "Tue Jul 22 17:04:19 2025", with a space before a day below ten.</summary>
    internal static string Date(DateTime t) =>
        string.Create(CultureInfo.InvariantCulture, $"{t:ddd MMM} {t.Day,2} {t:HH:mm:ss yyyy}");

    /// <summary>
    /// The path on the project drive of a file or folder picked in a dialog, or null when it lies elsewhere. The drive is
    /// usually a folder under a letter of its own, so what is picked in that folder counts as well.
    /// </summary>
    public static string? OnDrive(ProjectDrive drive, string picked)
    {
        picked = Path.GetFullPath(picked);
        if (picked.StartsWith(Path.GetFullPath(drive.Root), StringComparison.OrdinalIgnoreCase)) return picked[Path.GetFullPath(drive.Root).Length..].Trim('\\');
        var parts = picked[(Path.GetPathRoot(picked)?.Length ?? 0)..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < parts.Length; i++)
        {
            var rest = string.Join('\\', parts[i..]);
            var there = drive.Resolve(rest);
            if (Same(there, picked)) return rest;
        }
        return null;

        static bool Same(string a, string b)
        {
            if (Directory.Exists(a) && Directory.Exists(b)) return Directory.GetCreationTimeUtc(a) == Directory.GetCreationTimeUtc(b);
            var (x, y) = (new FileInfo(a), new FileInfo(b));
            return x.Exists && y.Exists && x.Length == y.Length && x.LastWriteTimeUtc == y.LastWriteTimeUtc;
        }
    }
}
