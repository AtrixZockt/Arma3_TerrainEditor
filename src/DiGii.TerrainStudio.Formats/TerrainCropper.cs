using System.Numerics;
using System.Text.RegularExpressions;
using DiGii.TerrainStudio.Formats.Satellite;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats;

/// <summary>Makes the terrain of <see cref="TerrainCrop"/> whole: with its satellite picture, and with the files its ground and roads need.</summary>
public static partial class TerrainCropper
{
    /// <param name="world">A snapshot of the old terrain; it is only read, and so are its files.</param>
    /// <param name="mask">A copy of its mask, or null when it has none.</param>
    /// <param name="hasPicture">It has a satellite picture.</param>
    /// <param name="colours">The colours of the surfaces in it.</param>
    /// <param name="colour">Painted surfaces are to be seen in it, see <see cref="SatelliteMaker.Crop"/>.</param>
    public static TerrainWorld Make(TerrainWorld world, SurfaceMask? mask, bool hasPicture, ProjectDrive? drive, IReadOnlyList<Vector3?> colours, bool colour, CropSettings s,
        List<string> notes, IProgress<string>? progress = null, CancellationToken cancel = default)
    {
        var made = TerrainCrop.Make(world, mask, s, notes, progress);
        cancel.ThrowIfCancellationRequested();
        if (mask is not null && made.Mask is { } m)
        {
            if (hasPicture) made.NewSatellite = new NewSatellite(SatelliteMaker.Crop(world, mask, drive, colours, colour, made, s, progress, cancel), m.Tiles, m.Resolution, null);
            if (TerrainCrop.Overfull(m) is > 0 and var full)
                notes.Add(Tr($"{full} tile{(full == 1 ? " has" : "s have")} more than {SurfaceMask.MostPerTile} surfaces, for the tiles lie elsewhere now. Ground › Surfaces › Fix all takes the rarest out."));
        }
        cancel.ThrowIfCancellationRequested();
        if (drive is not null && world.AddonPath is { Length: > 0 } old && s.AddonPath is { Length: > 0 } fresh) TakeFiles(made, drive, old.Trim('\\') + "\\", fresh.Trim('\\') + "\\", notes);
        return made;
    }

    /// <summary>
    /// Materials and pictures of the ground and the roads that lie in the old terrain's folder are copied into the new one's, or
    /// it would need the old terrain's mod in the game. A file that is there already stays as it is.
    /// </summary>
    private static void TakeFiles(TerrainWorld made, ProjectDrive drive, string old, string fresh, List<string> notes)
    {
        var (taken, missing) = (new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase), new List<string>());
        string? Take(string? path)
        {
            if (path is null || path.TrimStart('\\') is var p && !p.StartsWith(old, StringComparison.OrdinalIgnoreCase)) return path;
            p = path.TrimStart('\\');
            if (taken.TryGetValue(p, out var known)) return known;
            if (!drive.Exists(p)) { missing.Add(p); return taken[p] = p; }
            var to = taken[p] = fresh + p[old.Length..];
            var file = drive.Resolve(to);
            // A material names pictures, and these may lie there too.
            string? text = Path.GetExtension(p).Equals(".rvmat", StringComparison.OrdinalIgnoreCase) ? File.ReadAllText(drive.Resolve(p)) : null;
            if (text is not null && !text.StartsWith('\0')) text = Texture().Replace(text, m => m.Groups[1].Value + Take(m.Groups[2].Value) + "\"");
            else text = null;
            if (File.Exists(file)) return to;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (text is not null) File.WriteAllText(file, text);
            else File.Copy(drive.Resolve(p), file);
            // The relief of a ground picture is found by its name.
            if (p.EndsWith("_co.paa", StringComparison.OrdinalIgnoreCase))
                foreach (var relief in new[] { "_nopx.paa", "_nohq.paa" }) if (drive.Exists(p[..^7] + relief)) Take(p[..^7] + relief);
            return to;
        }

        if (made.Mask is { } mask)
            for (int i = 0; i < mask.Surfaces.Count; i++)
                mask.Surfaces[i] = mask.Surfaces[i] with { Material = Take(mask.Surfaces[i].Material), Texture = Take(mask.Surfaces[i].Texture) };
        // What grows on a ground picture, and what it was made from, is kept by its path.
        string Now(string key) => taken.TryGetValue(key, out var to) ? PlantSettings.Key(to) : key;
        if (made.Plants is { } plants) made.Plants = plants with { Surfaces = plants.Surfaces.ToDictionary(p => Now(p.Key), p => p.Value) };
        made.Materials = [.. made.Materials.Select(m => m with { Picture = Now(m.Picture) })];
        if (made.HasOwnRoadTypes)
            made.SetRoads(made.RoadList, made.RoadTypes.ToDictionary(t => t.Key, t => t.Value with { Texture = Take(t.Value.Texture), EndTexture = Take(t.Value.EndTexture), Material = Take(t.Value.Material) }));
        int copied = taken.Count - missing.Count;
        if (copied > 0) notes.Add(Tr($"Copied {copied} file{(copied == 1 ? "" : "s")} of the ground and the roads to {fresh.TrimEnd('\\')}."));
        if (missing.Count > 0) notes.Add(Tr($"Not found, so the ground or the roads may lack them: {string.Join(", ", missing.Take(5))}{(missing.Count > 5 ? ", …" : "")}"));
        int models = made.Models.Models.Count(m => m.Path.StartsWith(old, StringComparison.OrdinalIgnoreCase));
        if (models > 0) notes.Add(Tr($"{models} model{(models == 1 ? " lies" : "s lie")} in the folder of the old terrain: the new one needs its mod for them."));
    }

    [GeneratedRegex("(texture\\s*=\\s*\")([^\"#]+)\"", RegexOptions.IgnoreCase)]
    private static partial Regex Texture();
}
