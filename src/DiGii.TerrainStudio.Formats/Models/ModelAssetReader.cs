using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using BIS.Core.Streams;
using BIS.P3D;
using BIS.PAA;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Formats.Models;

/// <summary>
/// Reads the visual LODs of P3D models and their PAA textures from the project drive, for the
/// renderer. Binarized (ODOL) models, as the game ships them, are read with all their visual LODs;
/// editable (MLOD) models are read too, in their own axes.
/// </summary>
public sealed partial class ModelAssetReader : IModelAssets
{
    /// <summary>LOD resolutions from this value up are special LODs (views, geometry, shadows), not drawn.</summary>
    public const float FirstSpecialLod = 1000f;

    /// <summary>Pixel shader id of Arma's multi material in binarized models.</summary>
    private const uint MultiShader = 103;

    /// <summary>Pixel shader id of still water (CalmWater): its textures are bumps and noise, none of them is a picture of it.</summary>
    private const uint WaterShader = 111;

    /// <summary>The game's two still waters, as colour and metres one sees into them: CalmWater_dirt (ponds, swamps) and CalmWater_blue.</summary>
    private static readonly Vector4 MuddyWater = new(0.27f, 0.35f, 0.31f, 2.5f), BlueWater = new(0.14f, 0.38f, 0.44f, 7f);

    /// <summary>Section flag of the faces that only mark where parts go: set on all of them and on nothing else in 582 models of the game and CUP Terrains.</summary>
    private const uint MarkSection = 0x10000000;

    /// <summary>Stages of a multi material the view uses: layers 0 to 3, mask, macro map, ambient shadow map.</summary>
    private static readonly int[] MultiStages = { 0, 1, 2, 3, 4, 9, 10 };

    private static readonly Vector4 Untextured = new(0.75f, 0.75f, 0.75f, 1f);

    private readonly ProjectDrive drive;

    public ModelAssetReader(ProjectDrive drive) => this.drive = drive;

    public ModelMesh LoadMesh(string modelPath)
    {
        var missing = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var raw = ReadModel(modelPath);
        var lods = WithParts(raw, new Dictionary<string, WholePart?>(StringComparer.OrdinalIgnoreCase), missing, 0);
        return new ModelMesh(modelPath, lods) { MissingParts = [.. missing], Center = raw.Center };
    }

    /// <summary>A model as its file has it: its own faces, and where which parts go.</summary>
    private RawModel ReadModel(string modelPath)
    {
        var file = drive.Resolve(modelPath);
        if (!File.Exists(file)) throw new FileNotFoundException(Tr("not found on ") + drive.Root, file);
        // One sequential read: kind to hard disks, and the parser seeks a lot.
        using var stream = new MemoryStream(File.ReadAllBytes(file), writable: false);
        var p3d = new P3D();
        try
        {
            p3d.Read(new BinaryReaderEx(stream));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            throw new InvalidDataException(Tr("unreadable P3D: ") + e.Message, e);
        }
        if (p3d.ODOL is { } odol) return FromOdol(odol);
        if (p3d.MLOD is { } mlod) return FromMlod(mlod);
        throw new InvalidDataException(Tr("neither a binarized nor an editable P3D"));
    }

    public TextureImage LoadTexture(string texturePath, int maxSize) => ReadTexture(drive.Resolve(texturePath), maxSize);

    /// <summary>Reads a PAA, leaving out mip levels larger than <paramref name="maxSize"/> (they are not even read from disk).</summary>
    public static TextureImage ReadTexture(string file, int maxSize)
    {
        if (!File.Exists(file)) throw new FileNotFoundException(Tr("texture not found"), file);
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        var input = new BinaryReaderEx(fs);
        var paa = new PAA(input, isPac: false);
        var levels = paa.Mipmaps.ToList();
        int first = 0;
        while (first < levels.Count - 1 && Math.Max(levels[first].Width, levels[first].Height) > maxSize) first++;

        var mips = new List<byte[]>();
        TextureFormat format;
        switch (paa.Type)
        {
            case PAAType.DXT1:
            case PAAType.DXT5:
                format = paa.Type == PAAType.DXT1 ? TextureFormat.Bc1 : TextureFormat.Bc3;
                for (int m = first; m < levels.Count; m++)
                {
                    if (levels[m].Width < 4 || levels[m].Height < 4) break; // smallest levels are not whole blocks
                    mips.Add(levels[m].GetRawPixelData(input, paa.Type));
                }
                break;
            default:
                // Rare in models (ARGB4444, AI88, ARGB8888): decoded to plain pixels.
                format = TextureFormat.Bgra8;
                for (int m = first; m < levels.Count; m++)
                    mips.Add(PAA.GetARGB32PixelData(paa, fs, levels[m]));
                break;
        }
        if (mips.Count == 0) throw new InvalidDataException(Tr("texture has no usable mip level"));
        return new TextureImage(format, levels[first].Width, levels[first].Height, mips) { HasHoles = paa.Type == PAAType.DXT1 && paa.Palette.IsTransparent };
    }

    private static RawModel FromOdol(BIS.P3D.ODOL.ODOL odol)
    {
        bool shortFaces = odol.Version < 69;
        var lods = new List<(MeshLod, IReadOnlyList<Part>)>();
        foreach (var (lod, number) in odol.Lods.Select((l, i) => (l, i)).Where(l => l.l.Resolution < FirstSpecialLod).OrderBy(l => l.l.Resolution))
        {
            var parts = PartsOf(odol, number);
            int n = lod.Vertices?.Count ?? 0;
            var faces = lod.Polygons?.Faces;
            if (n == 0 || faces is null || faces.Length == 0)
            {
                if (parts.Count > 0) lods.Add((new MeshLod(lod.Resolution, [], [], []), parts));
                continue;
            }

            var uv = lod.UvSets is { Length: > 0 } sets ? sets[0].GetUV() : Array.Empty<Vector2>();
            var uv1 = lod.UvSets is { Length: > 1 } sets1 ? sets1[1].GetUV() : uv;
            var vertices = new MeshVertex[n];
            for (int i = 0; i < n; i++)
            {
                var p = lod.Vertices![i];
                Vector3 normal = lod.NormalsCompressed is { } nc && i < nc.Count ? new Vector3(nc[i].X, nc[i].Y, nc[i].Z)
                    : lod.Normals is { } nn && i < nn.Count ? new Vector3(nn[i].X, nn[i].Y, nn[i].Z)
                    : Vector3.UnitY;
                var t0 = i < uv.Length ? uv[i] : Vector2.Zero;
                vertices[i] = new MeshVertex(new Vector3(p.X, p.Y, p.Z), normal, t0, i < uv1.Length ? uv1[i] : t0);
            }

            // Byte offset of each face as the section ranges count them (see BIS.P3D Section.GetFaces).
            var offsets = new long[faces.Length + 1];
            for (int f = 0; f < faces.Length; f++)
                offsets[f + 1] = offsets[f] + (shortFaces ? 8 : 16) + (faces[f].VertexIndices.Length == 4 ? (shortFaces ? 2 : 4) : 0);

            var indices = new List<uint>(faces.Length * 4);
            var sections = new List<MeshSection>();
            int face = 0;
            foreach (var s in lod.Sections ?? Array.Empty<BIS.P3D.ODOL.Section>())
            {
                while (face < faces.Length && offsets[face] < s.FaceLowerIndex) face++;
                int start = indices.Count;
                for (int f = face; f < faces.Length && offsets[f] < s.FaceUpperIndex; f++)
                    AddFace(indices, faces[f].VertexIndices, n);
                if (indices.Count == start) continue;
                if ((s.Special & MarkSection) != 0)
                {
                    indices.RemoveRange(start, indices.Count - start);
                    continue;
                }
                string? texture = s.TextureIndex >= 0 && s.TextureIndex < lod.Textures.Length ? lod.Textures[s.TextureIndex] : null;
                var material = s.MaterialIndex >= 0 && s.MaterialIndex < lod.Materials.Length ? lod.Materials[s.MaterialIndex] : null;
                if (material?.PixelShader == WaterShader)
                {
                    bool muddy = material.MaterialName?.Contains("dirt", StringComparison.OrdinalIgnoreCase) == true;
                    sections.Add(new MeshSection(start, indices.Count - start, null, muddy ? MuddyWater : BlueWater, material.MaterialName, Water: true));
                    continue;
                }
                // Super and tree shaders can keep the colour texture in the material's first stage instead of on the faces.
                if (string.IsNullOrWhiteSpace(texture) && material is { } mm && mm.PixelShader != MultiShader
                    && mm.StageTextures.Length > 0 && !string.IsNullOrWhiteSpace(mm.StageTextures[0].Texture))
                    texture = mm.StageTextures[0].Texture;
                AddSection(sections, start, indices.Count - start, texture, material?.MaterialName ?? s.Material, Layers(material));
            }
            if (sections.Count == 0 && lod.Sections is not { Length: > 0 })
            {
                // No sections (very old models): one untextured run.
                foreach (var f in faces) AddFace(indices, f.VertexIndices, n);
                if (indices.Count > 0) sections.Add(new MeshSection(0, indices.Count, null, Untextured));
            }
            if (indices.Count > 0 || parts.Count > 0)
                lods.Add((new MeshLod(lod.Resolution, vertices, indices.ToArray(), sections.ToArray()), parts));
        }
        var c = odol.ModelInfo.BoundingCenter;
        return new RawModel(lods, new Vector3(c.X, c.Y, c.Z));
    }

    private static RawModel FromMlod(BIS.P3D.MLOD.MLOD mlod)
    {
        var lods = new List<(MeshLod, IReadOnlyList<Part>)>();
        foreach (var lod in mlod.Lods.Where(l => l.Resolution < FirstSpecialLod).OrderBy(l => l.Resolution))
        {
            if (lod.Faces is null || lod.Faces.Length == 0) continue;
            var (parts, marks) = PartsOf(lod);
            var vertices = new List<MeshVertex>();
            var lookup = new Dictionary<(int, int, float, float), uint>();
            var indices = new List<uint>();
            var sections = new List<MeshSection>();
            var corner = new int[4];
            foreach (var group in lod.Faces.Where((_, i) => !marks.Contains(i)).GroupBy(f => f.Texture ?? "", StringComparer.OrdinalIgnoreCase))
            {
                int start = indices.Count;
                foreach (var f in group)
                {
                    int count = Math.Min(f.VertexCount, 4);
                    for (int k = 0; k < count; k++)
                    {
                        var v = f.Vertices[k];
                        var key = (v.PointIndex, v.NormalIndex, v.U, v.V);
                        if (!lookup.TryGetValue(key, out var index))
                        {
                            var p = lod.Points[v.PointIndex];
                            var nrm = v.NormalIndex >= 0 && v.NormalIndex < lod.Normals.Length
                                ? new Vector3(lod.Normals[v.NormalIndex].X, lod.Normals[v.NormalIndex].Y, lod.Normals[v.NormalIndex].Z) : Vector3.UnitY;
                            index = (uint)vertices.Count;
                            vertices.Add(new MeshVertex(new Vector3(p.X, p.Y, p.Z), nrm, new Vector2(v.U, v.V), new Vector2(v.U, v.V)));
                            lookup.Add(key, index);
                        }
                        corner[k] = (int)index;
                    }
                    AddFace(indices, count == 4 ? corner : corner[..3], vertices.Count);
                }
                if (indices.Count > start)
                    AddSection(sections, start, indices.Count - start, group.Key.Length == 0 ? null : group.Key, group.First().Material);
            }
            if (indices.Count > 0 || parts.Count > 0)
                lods.Add((new MeshLod(lod.Resolution, vertices.ToArray(), indices.ToArray(), sections.ToArray()), parts));
        }
        return new RawModel(lods, Vector3.Zero);
    }

    /// <summary>A triangle or quad as triangles; faces pointing at missing vertices are left out.</summary>
    private static void AddFace(List<uint> indices, int[] v, int vertexCount)
    {
        if (v.Length < 3) return;
        foreach (int i in v)
            if ((uint)i >= (uint)vertexCount) return;
        indices.Add((uint)v[0]); indices.Add((uint)v[1]); indices.Add((uint)v[2]);
        if (v.Length == 4)
        {
            indices.Add((uint)v[0]); indices.Add((uint)v[2]); indices.Add((uint)v[3]);
        }
    }

    /// <summary>Adds a run of triangles, joined with the previous run when it looks the same.</summary>
    private static void AddSection(List<MeshSection> sections, int start, int count, string? texture, string? material, MaterialStage[]? layers = null)
    {
        var (file, color) = Texture(texture);
        if (layers is not null)
        {
            sections.Add(new MeshSection(start, count, null, Vector4.One, material, layers));
            return;
        }
        if (sections.Count > 0)
        {
            var last = sections[^1];
            if (last.Layers is null && !last.Water && last.FirstIndex + last.IndexCount == start && string.Equals(last.Texture, file, StringComparison.OrdinalIgnoreCase) && last.Color == color)
            {
                sections[^1] = last with { IndexCount = last.IndexCount + count };
                return;
            }
        }
        sections.Add(new MeshSection(start, count, file, color, string.IsNullOrWhiteSpace(material) ? null : material));
    }

    /// <summary>The seven stages the view draws of a multi material, or null for any other material.</summary>
    private static MaterialStage[]? Layers(BIS.P3D.ODOL.EmbeddedMaterial? m)
    {
        if (m is null || m.PixelShader != MultiShader || m.StageTextures.Length <= MultiStages[^1]) return null;
        var stages = new MaterialStage[MultiStages.Length];
        for (int i = 0; i < stages.Length; i++)
        {
            var stage = m.StageTextures[MultiStages[i]];
            var (file, color) = Texture(stage.Texture);
            int uvSet = 0;
            var uv = MaterialStage.Identity;
            var offset = Vector2.Zero;
            if (stage.StageID < m.StageTransforms.Length && m.StageTransforms[stage.StageID] is { } tg)
            {
                var t = tg.Transformation.Matrix;
                uvSet = tg.UvSource == 5 ? 1 : 0; // 1 = "tex", 5 = "tex1"
                uv = new Vector4(t.M11, t.M21, t.M12, t.M22);
                offset = new Vector2(t.M41, t.M42);
            }
            stages[i] = new MaterialStage(file, color, uvSet, uv, offset);
        }
        return stages;
    }

    /// <summary>A texture path as a file to load, or a plain colour for procedural and missing textures.</summary>
    internal static (string? File, Vector4 Color) Texture(string? texture)
    {
        if (string.IsNullOrWhiteSpace(texture)) return (null, Untextured);
        texture = texture.Trim();
        if (texture.StartsWith('#'))
        {
            var m = ProceduralColor().Match(texture);
            if (!m.Success) return (null, Untextured);
            float F(int g, float fallback) => m.Groups[g].Success ? float.Parse(m.Groups[g].Value, CultureInfo.InvariantCulture) : fallback;
            return (null, new Vector4(F(1, 0.75f), F(2, 0.75f), F(3, 0.75f), F(4, 1f)));
        }
        return (ModelLibrary.Normalize(texture), Vector4.One);
    }

    [GeneratedRegex(@"color\(\s*([0-9.eE+-]+)\s*,\s*([0-9.eE+-]+)\s*,\s*([0-9.eE+-]+)\s*(?:,\s*([0-9.eE+-]+))?", RegexOptions.IgnoreCase)]
    private static partial Regex ProceduralColor();
}
