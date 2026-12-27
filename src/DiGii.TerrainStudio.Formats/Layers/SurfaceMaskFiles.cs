using System.Globalization;
using System.Numerics;
using System.Text;
using BitMiracle.LibTiff.Classic;
using DiGii.TerrainStudio.Formats.Images;
using DiGii.TerrainStudio.Terrain;
using DiGii.TerrainStudio.World;

namespace DiGii.TerrainStudio.Formats.Layers;

/// <summary>The mask of a terrain with what the views need to draw it.</summary>
/// <param name="Colours">The colour of each surface in the satellite picture; null for one that is not known.</param>
public sealed record OpenedMask(SurfaceMask Mask, SurfaceTextures? Textures, IReadOnlyList<Vector3?> Colours);

/// <summary>A mask picture read for a terrain: one surface per pixel of its mask.</summary>
public sealed record MaskPicture(byte[] Pixels, IReadOnlyList<string> Notes);

/// <summary>Puts the mask of a terrain together from its tiles and its project, and reads and writes masks as pictures.</summary>
public static class SurfaceMaskFiles
{
    /// <summary>
    /// The mask from the project, from the terrain's tiles, or a new one all of one surface; with what was painted by hand
    /// laid over it. Null when the tiles the painting belongs to cannot be read: the project keeps the painting then.
    /// </summary>
    public static OpenedMask? Open(TerrainWorld world, SatelliteTextures? satellite, ProjectDrive? drive, List<string> log)
    {
        var saved = world.SavedMask;
        SurfaceMask? mask = null;
        if (saved?.Pixels is { } pixels) mask = new SurfaceMask(saved.Size, saved.Resolution, saved.Tiles, saved.Surfaces, (byte[])pixels.Clone()) { Source = saved.Source };
        else if (drive is not null) mask = SurfaceMaskReader.Read(world, drive, log);
        if (mask is null && saved is not null)
        {
            log.Add(Tr("The painted surfaces need the terrain's own tiles, which were not found. Nothing is lost: the project keeps them."));
            return null;
        }
        mask ??= New(world, drive, log);
        if (saved is not null) mask.Take(saved);
        if (world.LayersFolder is { } folder && Directory.Exists(folder))
            foreach (var (file, print) in mask.ShownFiles.ToList())
            {
                // Tiles another program wrote since then show the imported ground again.
                if (LayerWriter.Print(Path.Combine(folder, file)) == print) continue;
                mask.ShownFiles.Remove(file);
                if (file.Split('_') is [_, var c, var r, ..] && int.TryParse(c, out int column) && int.TryParse(r, out int row)) mask.ForgetShown(column, row);
            }
        var measured = satellite is null ? [] : BlockColours.InSatellite(mask, satellite, world.Heights);
        var textures = drive is null ? null : SurfaceMaskReader.ReadTextures(mask, drive);
        return new(mask, textures, Colours(measured, mask, textures));
    }

    /// <summary>Colours for all surfaces: as measured, else that of the picture of the surface.</summary>
    public static IReadOnlyList<Vector3?> Colours(IReadOnlyList<Vector3?> measured, SurfaceMask mask, SurfaceTextures? textures) =>
        [.. mask.Surfaces.Select((s, i) => measured.ElementAtOrDefault(i) ?? textures?.Mean.ElementAtOrDefault(i) ?? new Vector3(s.Red, s.Green, s.Blue) / 255)];

    /// <summary>A mask for a terrain that has none: all of the first surface.</summary>
    private static SurfaceMask New(TerrainWorld world, ProjectDrive? drive, List<string> log)
    {
        var frame = world.Mapframe;
        var folder = world.AddonPath is { } addon && drive is not null ? drive.Resolve(addon) : null;
        var cfg = folder is null ? null : SurfaceMaskReader.FindLayersCfg(Path.Combine(folder, "data", "layers"));
        var surfaces = cfg is null ? [] : SurfaceMaskReader.ReadLayersCfg(cfg).Select(s => WithTexture(s, drive!)).ToList();
        if (surfaces.Count == 0) surfaces.Add(new GroundSurface("grass_green", null, @"a3\map_data\gdt_grass_green_co.paa", 0, 255, 0, Own: true));
        log.Add(Tr($"No surface mask yet: the ground starts as {surfaces[0].Name}."));
        return new SurfaceMask(frame.ImageSizePx, (float)(frame.SizeMeters / frame.ImageSizePx), frame.Tiles, surfaces);
    }

    /// <summary>The picture of a surface from its material (stage 2, as Arma's ground materials have it).</summary>
    public static GroundSurface WithTexture(GroundSurface surface, ProjectDrive drive)
    {
        if (surface.Texture is not null || surface.Material is not { } material || !drive.Exists(material)) return surface;
        try { return surface with { Texture = Config.ConfigParser.Parse(File.ReadAllText(drive.Resolve(material))).Class("Stage2")?.GetString("texture")?.TrimStart('\\') }; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or FormatException) { return surface; }
    }

    /// <summary>The surfaces of the game to choose from: their pictures on the project drive.</summary>
    public static IReadOnlyList<GroundSurface> OfTheGame(ProjectDrive drive)
    {
        var made = new List<GroundSurface>();
        foreach (var folder in new[] { @"a3\map_data", @"a3\map_data_exp" })
        {
            var place = drive.Resolve(folder);
            if (!Directory.Exists(place)) continue;
            foreach (var file in Directory.EnumerateFiles(place, "gdt_*_co.paa").Order(StringComparer.OrdinalIgnoreCase))
            {
                var name = Path.GetFileName(file)[4..^7].ToLowerInvariant();
                var material = $@"{folder}\gdt_{name}.rvmat";
                made.Add(new GroundSurface(made.Any(s => s.Name == name) ? name + "_2" : name, drive.Exists(material) ? material : null, $@"{folder}\{Path.GetFileName(file).ToLowerInvariant()}", Own: true));
            }
        }
        return made;
    }

    // ---- A mask as a picture ----

    /// <summary>
    /// Reads a mask in the colours of the terrain's surfaces (PNG or TIFF). Colours no surface has become the nearest one that
    /// has; when that is most of the picture it is not a mask of this terrain.
    /// </summary>
    public static MaskPicture ReadPicture(string path, SurfaceMask mask)
    {
        var known = new Dictionary<int, byte>();
        for (int s = 0; s < mask.Surfaces.Count; s++) known.TryAdd(Rgb(mask.Surfaces[s].Red, mask.Surfaces[s].Green, mask.Surfaces[s].Blue), (byte)s);
        int own = known.Count, width = 0, height = 0;
        byte[] read = [];
        var strange = new Dictionary<int, long>();
        void Start(int w, int h)
        {
            if (w != h) throw new InvalidDataException(Tr($"a mask is square, this picture is {w} x {h}"));
            (width, height, read) = (w, h, new byte[(long)w * h]);
        }
        void Row(int y, byte[] rgb)
        {
            int last = -1;
            byte lastSurface = 0;
            for (int x = 0; x < width; x++)
            {
                int c = Rgb(rgb[x * 3], rgb[x * 3 + 1], rgb[x * 3 + 2]);
                if (c != last)
                {
                    if (!known.TryGetValue(c, out lastSurface))
                    {
                        lastSurface = Nearest(mask.Surfaces, c);
                        known[c] = lastSurface;
                        strange[c] = 0;
                    }
                    last = c;
                }
                if (strange.Count > 0 && strange.TryGetValue(c, out long n)) strange[c] = n + 1;
                read[(long)y * width + x] = lastSurface;
            }
        }
        if (Path.GetExtension(path).ToLowerInvariant() is ".tif" or ".tiff") ReadTiff(path, Start, Row);
        else
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
            PngReader.ReadRgbRows(file, Path.GetFileName(path), Start, Row);
        }

        var notes = new List<string>();
        long unknown = strange.Values.Sum();
        if (unknown * 2 > read.LongLength)
            throw new InvalidDataException(Tr($"{Percent(unknown, read.LongLength)} of it has colours none of the {mask.Surfaces.Count} surfaces has, so it is not a mask of this terrain. Most of it is {Text(strange.MaxBy(p => p.Value).Key)}."));
        if (unknown > 0)
            notes.Add(Tr($"{Percent(unknown, read.LongLength)} of the picture has colours no surface has, for example {string.Join("; ", strange.OrderByDescending(p => p.Value).Take(3).Select(p => Text(p.Key)))}. The surface with the nearest colour was taken."));
        if (own < mask.Surfaces.Count) notes.Add(Tr("Some surfaces have the same colour in the mask; the first of them was taken."));
        if (width == mask.Size) return new(read, notes);
        notes.Add(Tr($"The picture has {width} x {width} pixels, the terrain's mask {mask.Size} x {mask.Size}: it was fitted."));
        var fitted = new byte[mask.Size * mask.Size];
        Parallel.For(0, mask.Size, y =>
        {
            long from = (long)((y + 0.5) * height / mask.Size) * width;
            for (int x = 0; x < mask.Size; x++) fitted[x + y * mask.Size] = read[from + (int)((x + 0.5) * width / mask.Size)];
        });
        return new(fitted, notes);
    }

    private static int Rgb(int r, int g, int b) => r << 16 | g << 8 | b;
    private static string Text(int c) => $"{c >> 16}, {c >> 8 & 255}, {c & 255}";
    private static string Percent(long n, long of) => (100.0 * n / of) is var p && p < 0.01 ? Tr("Less than 0.01 %") : p.ToString(p < 1 ? "0.00" : "0.#", CultureInfo.InvariantCulture) + " %";

    private static byte Nearest(IReadOnlyList<GroundSurface> surfaces, int c)
    {
        int best = 0, least = int.MaxValue;
        for (int s = 0; s < surfaces.Count; s++)
        {
            int r = surfaces[s].Red - (c >> 16), g = surfaces[s].Green - (c >> 8 & 255), b = surfaces[s].Blue - (c & 255), d = r * r + g * g + b * b;
            if (d < least) (best, least) = (s, d);
        }
        return (byte)best;
    }

    private static void ReadTiff(string path, Action<int, int> start, Action<int, byte[]> row)
    {
        using var tif = Tiff.Open(path, "r") ?? throw new InvalidDataException(Tr("it is not a TIFF file"));
        int w = tif.GetField(TiffTag.IMAGEWIDTH)[0].ToInt(), h = tif.GetField(TiffTag.IMAGELENGTH)[0].ToInt();
        start(w, h);
        var all = new int[(long)w * h];
        if (!tif.ReadRGBAImageOriented(w, h, all, Orientation.TOPLEFT)) throw new InvalidDataException(Tr("its pixels cannot be read"));
        var rgb = new byte[w * 3];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int v = all[(long)y * w + x];
                (rgb[x * 3], rgb[x * 3 + 1], rgb[x * 3 + 2]) = ((byte)Tiff.GetR(v), (byte)Tiff.GetG(v), (byte)Tiff.GetB(v));
            }
            row(y, rgb);
        }
    }

    /// <summary>
    /// Writes the mask as a picture in the colours of its surfaces, as Terrain Builder imports it. When surfaces were added or
    /// changed here, a layers.cfg for them comes beside it, with the materials that do not exist yet; the terrain's own files
    /// are not touched. Returns the names of the other files written.
    /// </summary>
    public static IReadOnlyList<string> Export(string path, SurfaceMask mask, string? addonPath, ProjectDrive? drive)
    {
        PngWriter.WriteRgb(path, mask.Size, mask.Size, (y, rgb) =>
        {
            for (int x = 0; x < mask.Size; x++)
            {
                var s = mask.Surfaces[mask[x, y]];
                (rgb[x * 3], rgb[x * 3 + 1], rgb[x * 3 + 2]) = (s.Red, s.Green, s.Blue);
            }
        });
        if (!mask.Surfaces.Any(s => s.Own)) return [];

        var written = new List<string>();
        var (folder, name) = (Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFileNameWithoutExtension(path));
        var layers = new StringBuilder("class Layers\r\n{\r\n");
        var colours = new StringBuilder("class Legend\r\n{\r\n\tpicture = \"\";\r\n\tclass Colors\r\n\t{\r\n");
        foreach (var s in mask.Surfaces)
        {
            var material = s.Material;
            if (material is null)
            {
                material = $@"{addonPath ?? "."}\data\gdt\{s.Name}.rvmat";
                var file = Path.Combine(folder, s.Name + ".rvmat");
                if (!File.Exists(file)) // one that is there may have been worked on
                {
                    File.WriteAllText(file, Material(s, drive));
                    written.Add(s.Name + ".rvmat");
                }
            }
            layers.Append($"\tclass {s.Name}\r\n\t{{\r\n\t\ttexture = \"\";\r\n\t\tmaterial = \"{material}\";\r\n\t}};\r\n");
            colours.Append($"\t\t{s.Name}[] = {{{{{s.Red}, {s.Green}, {s.Blue}}}}};\r\n");
        }
        File.WriteAllText(Path.Combine(folder, name + "_layers.cfg"), layers + "};\r\n" + colours + "\t};\r\n};\r\n");
        written.Insert(0, name + "_layers.cfg");
        return written;
    }

    /// <summary>The relief that lies beside the picture of a surface, or a flat one.</summary>
    internal static string ReliefOf(string picture, ProjectDrive? drive) =>
        new[] { "_nopx.paa", "_nohq.paa" }.Select(e => picture.Replace("_co.paa", e, StringComparison.OrdinalIgnoreCase)).FirstOrDefault(f => f != picture && drive?.Exists(f) == true) ?? "#(argb,8,8,3)color(0.5,0.5,1,1,NOHQ)";

    /// <summary>A ground material as the game's own are: a relief and a picture, repeated ten times in a texture cell.</summary>
    private static string Material(GroundSurface s, ProjectDrive? drive)
    {
        var picture = s.Texture ?? "#(argb,8,8,3)color(0.5,0.5,0.5,1,CO)";
        var relief = ReliefOf(picture, drive);
        static string Stage(int n, string texture) => $"class Stage{n}\r\n{{\r\n\ttexture=\"{texture}\";\r\n\tuvSource=\"tex\";\r\n\tclass uvTransform\r\n\t{{\r\n\t\taside[]={{10,0,0}};\r\n\t\tup[]={{0,10,0}};\r\n\t\tdir[]={{0,0,10}};\r\n\t\tpos[]={{0,0,0}};\r\n\t}};\r\n}};\r\n";
        return "ambient[]={0.9,0.9,0.9,1};\r\ndiffuse[]={0.9,0.9,0.9,1};\r\nforcedDiffuse[]={0.02,0.02,0.02,1};\r\nemmisive[]={0,0,0,0};\r\nspecular[]={0,0,0,0};\r\nspecularPower=1;\r\nPixelShaderID=\"NormalMapDiffuse\";\r\nVertexShaderID=\"NormalMapDiffuseAlpha\";\r\n"
            + Stage(1, relief) + Stage(2, picture);
    }
}
