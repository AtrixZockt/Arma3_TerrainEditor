using System.Text.RegularExpressions;

namespace DiGii.TerrainStudio.Formats.Textures;

/// <summary>What a picture of a texture shows, told from the name of its file.</summary>
public enum MaterialPart { Colour, Relief, Height, Other }

/// <summary>
/// The pictures of one texture, found by their names as texture sites give them: Poly Haven (mud_diff_4k, mud_nor_gl_4k, mud_disp_4k),
/// ambientCG (Ground037_2K-JPG_Color, _NormalGL, _Displacement) and others.
/// </summary>
/// <param name="Others">Pictures of it the ground of the game has no use for: roughness, shadows in cracks and so on.</param>
public sealed partial record MaterialFiles(string? Colour, string? Relief, string? Height, IReadOnlyList<string> Others)
{
    public static readonly IReadOnlyList<string> Patterns = ["*.png", "*.jpg", "*.jpeg", "*.tif", "*.tiff", "*.bmp", "*.exr"];
    private static readonly HashSet<string> Endings = [.. Patterns.Select(p => p[1..])];

    private static readonly (MaterialPart Part, string[] Words)[] Known =
    [
        (MaterialPart.Colour, ["diff", "diffuse", "col", "color", "colour", "albedo", "basecolor", "basecolour"]),
        (MaterialPart.Relief, ["nor", "norm", "normal", "normals", "nrm", "normalgl", "normaldx", "normalmap"]),
        (MaterialPart.Height, ["disp", "displacement", "height", "heightmap", "bump"]),
        (MaterialPart.Other, ["rough", "roughness", "ao", "ambientocclusion", "occlusion", "arm", "orm", "spec", "specular", "gloss", "glossiness", "metal", "metallic", "metalness", "cavity", "opacity", "mask", "translucent"]),
    ];

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex Between();

    /// <summary>What a file shows, and the name of the texture it belongs to; no part when its name does not say.</summary>
    public static (MaterialPart? Part, string Texture) Of(string file)
    {
        var words = Between().Split(Path.GetFileNameWithoutExtension(file).ToLowerInvariant());
        for (int i = words.Length - 1; i > 0; i--)
            foreach (var (part, known) in Known)
                if (known.Contains(words[i])) return (part, string.Join('_', words[..(i > 1 && words[i - 1] == "base" ? i - 1 : i)]));
        return (null, string.Join('_', words));
    }

    /// <summary>Whether the green of a relief means down (DirectX) or up (OpenGL), as far as its name says so.</summary>
    public static bool? PointsDown(string file)
    {
        var words = Between().Split(Path.GetFileNameWithoutExtension(file).ToLowerInvariant());
        return words.Any(w => w is "dx" or "directx" or "normaldx") ? true : words.Any(w => w is "gl" or "opengl" or "normalgl") ? false : null;
    }

    /// <summary>The textures in a folder, or in the folders in it when it has none itself.</summary>
    public static IReadOnlyList<MaterialFiles> In(string folder)
    {
        var here = Sets(folder);
        return here.Count > 0 ? here : [.. Directory.EnumerateDirectories(folder).Order(StringComparer.OrdinalIgnoreCase).Take(200).SelectMany(Sets)];
    }

    /// <summary>The texture a picture belongs to. One whose name says nothing is taken as the colours.</summary>
    public static MaterialFiles Around(string file)
    {
        var (part, texture) = Of(file);
        var set = part is null ? null : Sets(Path.GetDirectoryName(Path.GetFullPath(file))!, texture).FirstOrDefault();
        return part switch
        {
            MaterialPart.Colour => (set ?? new(null, null, null, [])) with { Colour = file },
            MaterialPart.Relief when set?.Colour is not null => set with { Relief = file },
            MaterialPart.Height when set?.Colour is not null => set with { Height = file },
            _ => new(file, null, null, []),
        };
    }

    private static List<MaterialFiles> Sets(string folder) => Sets(folder, null);

    private static List<MaterialFiles> Sets(string folder, string? only)
    {
        var made = new List<MaterialFiles>();
        var all = Directory.EnumerateFiles(folder).Where(f => Endings.Contains(Path.GetExtension(f).ToLowerInvariant())).Take(5000).Select(f => (File: f, Is: Of(f))).ToList();
        foreach (var g in all.Where(f => f.Is.Part is not null && (only is null || f.Is.Texture == only)).GroupBy(f => f.Is.Texture).OrderBy(g => g.Key))
        {
            // Of several sizes the largest; heights and reliefs rather not as JPG, which leaves blocks in them.
            string? Best(MaterialPart part) => g.Where(f => f.Is.Part == part).OrderBy(f => part != MaterialPart.Colour && Path.GetExtension(f.File).ToLowerInvariant() is ".jpg" or ".jpeg")
                .ThenByDescending(f => new FileInfo(f.File).Length).Select(f => f.File).FirstOrDefault();
            if (Best(MaterialPart.Colour) is { } colour) made.Add(new(colour, Best(MaterialPart.Relief), Best(MaterialPart.Height), [.. g.Where(f => f.Is.Part == MaterialPart.Other).Select(f => f.File)]));
        }
        if (made.Count == 0 && only is null && all.Count == 1 && all[0].Is.Part is null) made.Add(new(all[0].File, null, null, []));
        return made;
    }
}
