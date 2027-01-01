using System.Numerics;
using System.Runtime.InteropServices;

namespace DiGii.TerrainStudio.Objects;

/// <summary>One vertex of a model mesh, laid out as the model shader reads it (40 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct MeshVertex
{
    public Vector3 Position;
    public Vector3 Normal;
    public Vector2 Uv;

    /// <summary>The second UV set (masks, macro and ambient shadow maps of multi materials); the first where there is none.</summary>
    public Vector2 Uv1;

    public const int Size = 40;

    public MeshVertex(Vector3 position, Vector3 normal, Vector2 uv, Vector2 uv1)
    {
        Position = position;
        Normal = normal;
        Uv = uv;
        Uv1 = uv1;
    }
}

/// <summary>
/// One texture stage of a material: a texture (or a plain colour where the material gives a procedural
/// one), which UV set it reads, and how the UVs are scaled and moved: (u, v) becomes
/// (u * Uv.X + v * Uv.Y + Offset.X, u * Uv.Z + v * Uv.W + Offset.Y).
/// </summary>
public sealed record MaterialStage(string? Texture, Vector4 Color, int UvSet, Vector4 Uv, Vector2 Offset)
{
    public static readonly Vector4 Identity = new(1, 0, 0, 1);
}

/// <summary>
/// A run of triangles of one LOD drawn with one texture. <see cref="Texture"/> is the game path of
/// the colour texture (<c>..._co.paa</c>, <c>..._ca.paa</c>), or null where the model gives a plain
/// colour (a procedural <c>#(argb,...)color(...)</c> texture or none), which is in <see cref="Color"/>.
/// <see cref="Material"/> is the section's .rvmat, for display.
/// <para>
/// Sections with an Arma multi material (houses, rocks) have <see cref="Layers"/> instead: seven stages,
/// the four layer textures (black, red, green, blue of the mask), the mask, the macro map and the
/// ambient shadow map.
/// </para>
/// <para>
/// Sections with the game's water material (ponds) have <see cref="Water"/> set: <see cref="Color"/> is then the
/// colour of the water, and its W how many metres deep one sees into it.
/// </para>
/// </summary>
public sealed record MeshSection(int FirstIndex, int IndexCount, string? Texture, Vector4 Color, string? Material = null, MaterialStage[]? Layers = null, bool Water = false)
{
    public const int LayerStages = 7;

    /// <summary>
    /// The texture carries transparency (Arma's <c>_ca</c> suffix, <c>_can</c> on the far LODs of trees): leaves,
    /// glass, wire fences. Opaque textures (<c>_co</c>) may hold other data in alpha, so only these are drawn see-through.
    /// </summary>
    public bool HasAlpha => Texture is not null && IsAlphaTexture(Texture);

    public static bool IsAlphaTexture(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name.EndsWith("_ca", StringComparison.OrdinalIgnoreCase) || name.EndsWith("_can", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Every texture file the section reads.</summary>
    public IEnumerable<string> Textures => (Layers?.Select(l => l.Texture) ?? Enumerable.Empty<string?>()).Append(Texture).OfType<string>();
}

/// <summary>One level of detail: triangles indexed into its own vertices.</summary>
public sealed class MeshLod
{
    public MeshLod(float resolution, MeshVertex[] vertices, uint[] indices, MeshSection[] sections)
    {
        Resolution = resolution;
        Vertices = vertices;
        Indices = indices;
        Sections = sections;
    }

    /// <summary>The LOD's resolution value from the P3D (1, 2, 4 ...); smaller is finer.</summary>
    public float Resolution { get; }

    public MeshVertex[] Vertices { get; }
    public uint[] Indices { get; }
    public MeshSection[] Sections { get; }

    public int Triangles => Indices.Length / 3;
}

/// <summary>
/// The drawable part of a model: its visual LODs, finest first, in the model's own axes
/// (X right, Y up, Z forward), which are the axes a WRP transform places.
/// </summary>
public sealed class ModelMesh
{
    public ModelMesh(string path, IReadOnlyList<MeshLod> lods)
    {
        Path = path;
        Lods = lods;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var lod in lods)
        {
            foreach (var v in lod.Vertices)
            {
                min = Vector3.Min(min, v.Position);
                max = Vector3.Max(max, v.Position);
            }
        }
        BoundsMin = lods.Count > 0 ? min : Vector3.Zero;
        BoundsMax = lods.Count > 0 ? max : Vector3.Zero;
    }

    public string Path { get; }

    public IReadOnlyList<MeshLod> Lods { get; }

    /// <summary>Models that are parts of this one and could not be read: their files are not on the project drive.</summary>
    public IReadOnlyList<string> MissingParts { get; init; } = [];

    public Vector3 BoundsMin { get; }
    public Vector3 BoundsMax { get; }

    /// <summary>See <see cref="ModelInfo.Center"/>.</summary>
    public Vector3 Center { get; init; }

    /// <summary>Every texture the LODs use, once each.</summary>
    public IEnumerable<string> Textures => Lods.SelectMany(l => l.Sections).SelectMany(s => s.Textures)
        .Distinct(StringComparer.OrdinalIgnoreCase);

    public long VertexBytes => Lods.Sum(l => (long)l.Vertices.Length * MeshVertex.Size + l.Indices.Length * 4L);
}

public enum TextureFormat
{
    /// <summary>DXT1, 8 bytes per 4 x 4 block.</summary>
    Bc1,

    /// <summary>DXT5, 16 bytes per 4 x 4 block.</summary>
    Bc3,

    /// <summary>Uncompressed, 4 bytes per pixel in the order blue, green, red, alpha.</summary>
    Bgra8,
}

/// <summary>A model texture ready for the graphics card: its mip levels, largest first.</summary>
public sealed class TextureImage
{
    public TextureImage(TextureFormat format, int width, int height, IReadOnlyList<byte[]> mips)
    {
        Format = format;
        Width = width;
        Height = height;
        Mips = mips;
    }

    public TextureFormat Format { get; }

    /// <summary>Size of the first mip level kept (larger levels may have been left out).</summary>
    public int Width { get; }
    public int Height { get; }

    public IReadOnlyList<byte[]> Mips { get; }

    /// <summary>The file says that some of its pixels are not there (one bit of see-through, which the name does not tell).</summary>
    public bool HasHoles { get; init; }

    public long Bytes => Mips.Sum(m => (long)m.Length);

    /// <summary>Bytes per row (of 4 x 4 blocks for BC formats) of the given mip level.</summary>
    public int RowPitch(int mip)
    {
        int w = Math.Max(1, Width >> mip);
        return Format switch
        {
            TextureFormat.Bc1 => Math.Max(1, (w + 3) / 4) * 8,
            TextureFormat.Bc3 => Math.Max(1, (w + 3) / 4) * 16,
            _ => w * 4,
        };
    }
}

/// <summary>Reads model meshes and their textures, for the renderer. Implemented over the project drive.</summary>
public interface IModelAssets
{
    /// <summary>The model's visual LODs; throws with a readable message when the model cannot be read.</summary>
    ModelMesh LoadMesh(string modelPath);

    /// <summary>A texture with mip levels no larger than <paramref name="maxSize"/>; throws when it cannot be read.</summary>
    TextureImage LoadTexture(string texturePath, int maxSize);
}
