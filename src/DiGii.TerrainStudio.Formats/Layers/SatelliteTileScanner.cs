using System.Globalization;
using DiGii.TerrainStudio.Formats.Config;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Formats.Layers;

/// <summary>
/// Finds the satellite and mask tiles of a terrain by reading the tile RVMATs
/// (<c>data\layers\P_xxx-yyy_Lnn.rvmat</c>) that Terrain Builder generates.
/// Each RVMAT says, in its world-position texgen, exactly where its tile lies,
/// so nothing about tile size, overlap or naming has to be assumed.
/// </summary>
public static class SatelliteTileScanner
{
    public sealed record TilePlacement(string SatellitePath, string? MaskPath, double West, double North, double WorldSize);

    public static SatelliteTileSet? Scan(string layersFolder, IProgress<string>? progress = null)
    {
        if (!Directory.Exists(layersFolder))
            return null;

        var placements = new Dictionary<string, TilePlacement>(StringComparer.OrdinalIgnoreCase);
        var files = Directory.GetFiles(layersFolder, "P_*.rvmat");
        progress?.Report(Tr($"Reading {files.Length} tile materials"));
        foreach (var file in files)
        {
            var p = ReadPlacement(File.ReadAllText(file));
            if (p is not null)
                placements.TryAdd(p.SatellitePath, p); // one tile has several RVMATs (L00, L01, ...)
        }
        return Build(placements.Values.ToList());
    }

    /// <summary>Reads where one tile RVMAT puts its satellite texture; null if it has none.</summary>
    public static TilePlacement? ReadPlacement(string rvmatText)
    {
        var root = ConfigParser.Parse(rvmatText);
        string? satellite = null, mask = null;
        ConfigClass? texGen = null;
        foreach (var stage in root.Classes.Where(c => c.Name.StartsWith("Stage", StringComparison.OrdinalIgnoreCase)))
        {
            var tex = stage.GetString("texture");
            if (tex is null) continue;
            if (tex.Contains("_lco", StringComparison.OrdinalIgnoreCase))
            {
                satellite = tex;
                var g = stage.GetNumber("texGen");
                if (g.HasValue) texGen = root.Class("TexGen" + ((int)g.Value).ToString(CultureInfo.InvariantCulture));
            }
            else if (tex.Contains("_lca", StringComparison.OrdinalIgnoreCase))
            {
                mask = tex;
            }
        }
        var uv = texGen?.Class("uvTransform");
        if (satellite is null || uv is null)
            return null;

        var aside = uv.GetNumbers("aside");
        var dir = uv.GetNumbers("dir");
        var pos = uv.GetNumbers("pos");
        if (aside is null || dir is null || pos is null || aside[0] == 0 || dir[1] == 0)
            return null;

        // worldPos is (x east, y up, z north): u = aside.x * x + pos.x, v = dir.y * z + pos.y
        double worldSize = 1.0 / aside[0];
        double west = -pos[0] / aside[0];
        double north = -pos[1] / dir[1];
        return new TilePlacement(satellite.TrimStart('\\'), mask?.TrimStart('\\'), west, north, worldSize);
    }

    public static SatelliteTileSet? Build(IReadOnlyList<TilePlacement> tiles)
    {
        if (tiles.Count == 0)
            return null;

        var wests = Distinct(tiles.Select(t => t.West)).OrderBy(x => x).ToArray();
        var norths = Distinct(tiles.Select(t => t.North)).OrderByDescending(z => z).ToArray();
        double worldSize = tiles[0].WorldSize;
        double step = wests.Length > 1 ? wests[1] - wests[0] : norths.Length > 1 ? norths[0] - norths[1] : worldSize;

        var sat = new string?[wests.Length, norths.Length];
        var mask = new string?[wests.Length, norths.Length];
        foreach (var t in tiles)
        {
            int c = (int)Math.Round((t.West - wests[0]) / step);
            int r = (int)Math.Round((norths[0] - t.North) / step);
            if (c < 0 || r < 0 || c >= wests.Length || r >= norths.Length) continue;
            sat[c, r] = t.SatellitePath;
            mask[c, r] = t.MaskPath;
        }
        return new SatelliteTileSet(wests.Length, norths.Length, (float)worldSize, (float)step,
            (float)wests[0], (float)norths[0], sat, mask);
    }

    private static IEnumerable<double> Distinct(IEnumerable<double> values)
    {
        var result = new List<double>();
        foreach (var v in values.OrderBy(v => v))
            if (result.Count == 0 || Math.Abs(v - result[^1]) > 0.01)
                result.Add(v);
        return result;
    }
}
