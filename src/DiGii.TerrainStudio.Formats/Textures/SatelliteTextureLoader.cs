using System.Collections.Concurrent;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Formats.Textures;

/// <summary>Reads the satellite (_lco) PAA tiles of a terrain in parallel, keeping them block-compressed.</summary>
public static class SatelliteTextureLoader
{
    /// <summary>The same tiles with some read anew, after they were written; everything is read when they no longer go together.</summary>
    public static SatelliteTextures? Refresh(SatelliteTextures known, IEnumerable<(int Column, int Row)> tiles, ProjectDrive drive)
    {
        var data = (byte[][]?[,])known.Data.Clone();
        foreach (var (c, r) in tiles)
        {
            if (known.Tiles.SatellitePaths[c, r] is not { } path) continue;
            var img = PaaImage.Load(drive.Resolve(Path.ChangeExtension(path, ".paa")));
            if ((img.Format == PaaFormat.Dxt1 ? BlockFormat.Bc1 : BlockFormat.Bc3) != known.Format || (img.Width, img.Height) != (known.Width, known.Height) || img.Mips.Count < known.MipLevels)
                return Load(known.Tiles, drive).Textures;
            data[c, r] = img.Mips.ToArray();
        }
        return new SatelliteTextures(known.Tiles, known.Format, known.Width, known.Height, known.MipLevels, data);
    }

    /// <summary>
    /// Reads every tile. Tile materials name the source images (<c>.png</c>); the game and this
    /// loader use the converted <c>.paa</c> beside them. Problems are listed even when no tile loads.
    /// </summary>
    public static (SatelliteTextures? Textures, IReadOnlyList<string> Problems) Load(SatelliteTileSet tiles, ProjectDrive drive, IProgress<string>? progress = null)
    {
        var loaded = new PaaImage?[tiles.Columns, tiles.Rows];
        var problems = new ConcurrentBag<string>();
        int done = 0, total = tiles.Columns * tiles.Rows;

        // One thread reads the files one after another, in name order (on a hard disk that is close
        // to the order they lie in); the others decode. Reading many files at once makes a hard disk
        // seek back and forth: 22 s instead of about 1 s for Meravos' 44 MB of tiles.
        var files = new List<(int C, int R, string GamePath, string File)>();
        for (int c = 0; c < tiles.Columns; c++)
            for (int r = 0; r < tiles.Rows; r++)
                if (tiles.SatellitePaths[c, r] is { } path)
                    files.Add((c, r, path, drive.Resolve(Path.ChangeExtension(path, ".paa"))));
        files.Sort((a, b) => string.Compare(a.File, b.File, StringComparison.OrdinalIgnoreCase));

        using var queue = new BlockingCollection<(int C, int R, string GamePath, byte[] Data)>(boundedCapacity: 64);
        var reader = Task.Run(() =>
        {
            try
            {
                foreach (var f in files)
                {
                    if (!File.Exists(f.File))
                    {
                        problems.Add(Tr($"{Path.ChangeExtension(f.GamePath, ".paa")}: missing (only the source image exists until the terrain is packed once)"));
                        continue;
                    }
                    try { queue.Add((f.C, f.R, f.GamePath, File.ReadAllBytes(f.File))); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { problems.Add($"{f.GamePath}: {e.Message}"); }
                }
            }
            finally { queue.CompleteAdding(); }
        });

        var decoders = Enumerable.Range(0, Math.Max(2, Environment.ProcessorCount - 2)).Select(_ => Task.Run(() =>
        {
            foreach (var (c, r, gamePath, data) in queue.GetConsumingEnumerable())
            {
                try
                {
                    var img = PaaImage.Read(new MemoryStream(data, writable: false));
                    if (img.Format == PaaFormat.Unsupported || img.Mips.Count == 0)
                        problems.Add(Tr($"{gamePath}: not DXT1 or DXT5"));
                    else
                        loaded[c, r] = img;
                }
                catch (Exception e) when (e is IOException or InvalidDataException or EndOfStreamException or IndexOutOfRangeException or ArgumentException)
                {
                    problems.Add(Tr($"{gamePath}: unreadable ({e.Message})"));
                }
                int n = Interlocked.Increment(ref done);
                if (n % 50 == 0) progress?.Report(Tr($"Satellite tiles {n} / {total}"));
            }
        })).ToArray();
        Task.WaitAll(decoders.Append(reader).ToArray());

        // Every tile goes into one texture array, so they must agree on size and format.
        PaaImage? first = null;
        foreach (var img in loaded)
            if (img is not null) { first = img; break; }
        if (first is null)
            return (null, problems.OrderBy(p => p).ToList());

        int mipLevels = int.MaxValue;
        var data = new byte[][]?[tiles.Columns, tiles.Rows];
        for (int c = 0; c < tiles.Columns; c++)
        {
            for (int r = 0; r < tiles.Rows; r++)
            {
                var img = loaded[c, r];
                if (img is null) continue;
                if (img.Format != first.Format || img.Width != first.Width || img.Height != first.Height)
                {
                    problems.Add(Tr($"{tiles.SatellitePaths[c, r]}: {img.Width} x {img.Height} {img.Format}, the others are {first.Width} x {first.Height} {first.Format}"));
                    continue;
                }
                mipLevels = Math.Min(mipLevels, img.Mips.Count);
                data[c, r] = img.Mips.ToArray();
            }
        }

        var format = first.Format == PaaFormat.Dxt1 ? BlockFormat.Bc1 : BlockFormat.Bc3;
        var result = new SatelliteTextures(tiles, format, first.Width, first.Height, mipLevels, data);
        result.Problems.AddRange(problems.OrderBy(p => p));
        return (result, result.Problems);
    }
}
