using System.Globalization;
using System.Numerics;
using BIS.Core.Streams;
using BIS.P3D;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Formats.Models;

/// <summary>
/// Reads the bounding box of each model from its P3D on the project drive. Sizes already read are
/// kept in a cache file (keyed by path, file size and date), because on a hard disk the first read of
/// a few hundred models scattered over the drive takes seconds.
/// </summary>
public static class ModelBoundsReader
{
    public static void ReadAll(ModelLibrary models, ProjectDrive drive, string? cacheFile = null, IProgress<(int done, int total)>? progress = null)
    {
        var cache = LoadCache(cacheFile);
        var toRead = new List<(ModelInfo Model, string File, FileInfo Info)>();
        int done = 0;
        foreach (var model in models.Models)
        {
            var file = drive.Resolve(model.Path);
            var info = new FileInfo(file);
            if (!info.Exists)
            {
                model.Problem = Tr("not found on ") + drive.Root;
                continue;
            }
            if (cache.TryGetValue(Key(file), out var e) && e.Length == info.Length && e.Ticks == info.LastWriteTimeUtc.Ticks)
            {
                model.BoundsMin = e.Min;
                model.BoundsMax = e.Max;
                model.Center = e.Center;
                progress?.Report((++done, models.Count));
                continue;
            }
            toRead.Add((model, file, info));
        }

        // In path order and only two at a time: kind to hard disks, still quick on SSDs.
        toRead.Sort((a, b) => string.Compare(a.File, b.File, StringComparison.OrdinalIgnoreCase));
        Parallel.ForEach(toRead, new ParallelOptions { MaxDegreeOfParallelism = 2 }, item =>
        {
            Read(item.Model, drive);
            progress?.Report((Interlocked.Increment(ref done), models.Count));
        });

        if (cacheFile is not null && toRead.Count > 0)
        {
            foreach (var (model, file, info) in toRead)
                if (model.HasBounds)
                    cache[Key(file)] = new Entry(info.Length, info.LastWriteTimeUtc.Ticks, model.BoundsMin!.Value, model.BoundsMax!.Value, model.Center ?? Vector3.Zero);
            SaveCache(cacheFile, cache);
        }
    }

    public static void Read(ModelInfo model, ProjectDrive drive)
    {
        var file = drive.Resolve(model.Path);
        if (!File.Exists(file))
        {
            model.Problem = Tr("not found on ") + drive.Root;
            return;
        }
        try
        {
            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            var info = new P3DInfosOnly();
            info.Read(new BinaryReaderEx(fs));
            var mi = info.ModelInfo;
            model.BoundsMin = mi.BboxMin.Vector3;
            model.BoundsMax = mi.BboxMax.Vector3;
            // Binarizing moves the origin to the box centre and keeps where it was; MLOD keeps its own zero.
            model.Center = mi is BIS.P3D.ODOL.ModelInfo odol ? odol.BoundingCenter.Vector3 : Vector3.Zero;
        }
        catch (Exception ex)
        {
            model.Problem = Tr("unreadable: ") + ex.Message;
        }
    }

    private sealed record Entry(long Length, long Ticks, Vector3 Min, Vector3 Max, Vector3 Center);

    private static string Key(string file) => Path.GetFullPath(file).ToLowerInvariant();

    private static Dictionary<string, Entry> LoadCache(string? cacheFile)
    {
        var cache = new Dictionary<string, Entry>();
        if (cacheFile is null || !File.Exists(cacheFile)) return cache;
        try
        {
            foreach (var line in File.ReadLines(cacheFile))
            {
                var f = line.Split('\t');
                if (f.Length != 12) continue; // older lines lack the centre: read those models again
                var n = f.Skip(1).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
                cache[f[0]] = new Entry((long)n[0], (long)n[1],
                    new Vector3((float)n[2], (float)n[3], (float)n[4]), new Vector3((float)n[5], (float)n[6], (float)n[7]),
                    new Vector3((float)n[8], (float)n[9], (float)n[10]));
            }
        }
        catch (Exception e) when (e is IOException or FormatException or UnauthorizedAccessException)
        {
            cache.Clear(); // a damaged cache is only slower, never wrong
        }
        return cache;
    }

    private static void SaveCache(string cacheFile, Dictionary<string, Entry> cache)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
            var temp = cacheFile + ".tmp";
            using (var w = new StreamWriter(temp))
            {
                foreach (var (key, e) in cache)
                    w.WriteLine(string.Join('\t', key, e.Length.ToString(CultureInfo.InvariantCulture), e.Ticks.ToString(CultureInfo.InvariantCulture),
                        F(e.Min.X), F(e.Min.Y), F(e.Min.Z), F(e.Max.X), F(e.Max.Y), F(e.Max.Z), F(e.Center.X), F(e.Center.Y), F(e.Center.Z)));
            }
            File.Move(temp, cacheFile, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Another instance writing at the same time: the next start reads the models again.
        }

        static string F(float v) => v.ToString("R", CultureInfo.InvariantCulture);
    }
}
