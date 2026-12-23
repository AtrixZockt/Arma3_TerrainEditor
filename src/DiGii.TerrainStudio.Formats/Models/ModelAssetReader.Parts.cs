using System.Numerics;
using BIS.P3D.MLOD;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Formats.Models;

// Many models are put together from others: the wings and columns of a villa, the chairs in it, the wire of a fence. The model
// has only a small triangle where a part goes (a "proxy"), with the part's path. The view draws a model with its parts as one.
public sealed partial class ModelAssetReader
{
    /// <summary>A part has parts of its own (a shelf with books); deeper than this nobody sees them.</summary>
    private const int DeepestPart = 3;

    /// <param name="Place">From the part's own axes, counted from its zero point, to those of the model's vertices.</param>
    private sealed record Part(string Model, Matrix4x4 Place);

    /// <param name="Center">Where the model's vertices count from: its zero point is at minus this.</param>
    private sealed record RawModel(IReadOnlyList<(MeshLod Lod, IReadOnlyList<Part> Parts)> Lods, Vector3 Center);

    private sealed record WholePart(IReadOnlyList<MeshLod> Lods, Vector3 Center);

    /// <summary>The LODs of a model with its parts in them.</summary>
    /// <param name="known">Parts read before for this model; null for one that is not there, or is being read (a part of itself).</param>
    private List<MeshLod> WithParts(RawModel model, Dictionary<string, WholePart?> known, ISet<string> missing, int depth)
    {
        var whole = new List<MeshLod>(model.Lods.Count);
        foreach (var (lod, parts) in model.Lods)
        {
            var add = new List<(MeshLod Lod, Matrix4x4 Place)>();
            foreach (var part in depth < DeepestPart ? parts : [])
            {
                if (!known.TryGetValue(part.Model, out var p))
                {
                    known[part.Model] = null;
                    known[part.Model] = p = ReadPart(part.Model, known, missing, depth);
                }
                if (p is null || p.Lods.Count == 0) continue;
                // The part as detailed as the model is here.
                add.Add((p.Lods.LastOrDefault(l => l.Resolution <= lod.Resolution) ?? p.Lods[0], Matrix4x4.CreateTranslation(p.Center) * part.Place));
            }
            if (add.Count > 0) whole.Add(Join(lod, add));
            else if (lod.Indices.Length > 0) whole.Add(lod);
        }
        return whole;
    }

    private WholePart? ReadPart(string path, Dictionary<string, WholePart?> known, ISet<string> missing, int depth)
    {
        try
        {
            var raw = ReadModel(path);
            return new WholePart(WithParts(raw, known, missing, depth + 1), raw.Center);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            missing.Add(path);
            return null;
        }
    }

    /// <summary>One LOD of a model and its parts; what looks the same is drawn in one go, however many parts it is in.</summary>
    private static MeshLod Join(MeshLod own, IReadOnlyList<(MeshLod Lod, Matrix4x4 Place)> parts)
    {
        var vertices = new List<MeshVertex>(own.Vertices.Length + parts.Sum(p => p.Lod.Vertices.Length));
        var looks = new List<(MeshSection Look, List<uint> Indices)>();
        var byLook = new Dictionary<(string?, Vector4, string?, MaterialStage[]?), List<uint>>();
        Add(own, Matrix4x4.Identity);
        foreach (var (lod, place) in parts) Add(lod, place);

        var indices = new List<uint>(looks.Sum(l => l.Indices.Count));
        var sections = new MeshSection[looks.Count];
        for (int i = 0; i < sections.Length; i++)
        {
            sections[i] = looks[i].Look with { FirstIndex = indices.Count, IndexCount = looks[i].Indices.Count };
            indices.AddRange(looks[i].Indices);
        }
        return new MeshLod(own.Resolution, vertices.ToArray(), indices.ToArray(), sections);

        void Add(MeshLod lod, Matrix4x4 place)
        {
            uint first = (uint)vertices.Count;
            if (place.IsIdentity) vertices.AddRange(lod.Vertices);
            else
                foreach (var v in lod.Vertices)
                {
                    var n = Vector3.TransformNormal(v.Normal, place);
                    vertices.Add(v with { Position = Vector3.Transform(v.Position, place), Normal = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : v.Normal });
                }
            foreach (var s in lod.Sections)
            {
                var key = (s.Texture?.ToLowerInvariant(), s.Color, s.Material?.ToLowerInvariant(), s.Layers);
                if (!byLook.TryGetValue(key, out var to))
                {
                    byLook[key] = to = [];
                    looks.Add((s, to));
                }
                for (int i = s.FirstIndex; i < s.FirstIndex + s.IndexCount; i++) to.Add(first + lod.Indices[i]);
            }
        }
    }

    // ---- What the files say about parts ----

    private static List<Part> PartsOf(BIS.P3D.ODOL.ODOL odol, int lod)
    {
        var parts = new List<Part>();
        foreach (var p in odol.Lods[lod].Proxies)
            if (PartPath(p.ProxyModel) is { } path && !IsHidden(odol, lod, p.BoneIndex)) parts.Add(new Part(path, p.Transformation.Matrix));
        return parts;
    }

    /// <summary>Whether an animation hides a bone while nothing has happened yet: what is shown only when damaged or switched on.</summary>
    private static bool IsHidden(BIS.P3D.ODOL.ODOL odol, int lod, int bone)
    {
        const uint hide = 9;
        if (bone < 0 || odol.Animations is not { } a || lod >= a.Anims2Bones.Length) return false;
        for (int i = 0; i < a.AnimationClasses.Length; i++)
        {
            var c = a.AnimationClasses[i];
            if (c.AnimType != hide || a.Anims2Bones[lod][i] != bone) continue;
            float range = c.MaxValue - c.MinValue;
            float at = c.MinPhase + (range == 0 ? 0 : Math.Clamp((c.InitPhase - c.MinValue) / range, 0, 1)) * (c.MaxPhase - c.MinPhase);
            bool shownAgain = c.Unused55 >= 0 && c.Unused55 > c.HideValue && at >= c.Unused55; // unHideValue
            if (at >= c.HideValue && !shownAgain) return true;
        }
        return false;
    }

    /// <summary>
    /// The parts of an editable model, and which of its faces only mark them: selections named "proxy:path.number" with one
    /// triangle. Its right angle is where the part goes, the long side beside it points up, the short one forward.
    /// </summary>
    private static (List<Part> Parts, HashSet<int> Marks) PartsOf(P3DM_LOD lod)
    {
        const string mark = "proxy:";
        var parts = new List<Part>();
        var marks = new HashSet<int>();
        foreach (var s in lod.Taggs.OfType<NamedSelectionTagg>().Where(s => s.Name.StartsWith(mark, StringComparison.OrdinalIgnoreCase)))
        {
            var faces = Enumerable.Range(0, Math.Min(s.Faces.Length, lod.Faces.Length)).Where(f => s.Faces[f] != 0).ToList();
            marks.UnionWith(faces);
            if (faces.Count != 1 || lod.Faces[faces[0]].VertexCount != 3 || PartPath(s.Name[mark.Length..]) is not { } path) continue;
            var p = lod.Faces[faces[0]].Vertices.Take(3).Select(v => lod.Points[v.PointIndex]).Select(q => new Vector3(q.X, q.Y, q.Z)).ToArray();
            if (Place(p[0], p[1], p[2]) is { } place) parts.Add(new Part(path, place));
        }
        return (parts, marks);
    }

    /// <summary>The place a marking triangle stands for; null for one without an area. Its size does not scale the part.</summary>
    internal static Matrix4x4? Place(Vector3 a, Vector3 b, Vector3 c)
    {
        // The right angle lies opposite the longest side.
        float ab = Vector3.DistanceSquared(a, b), bc = Vector3.DistanceSquared(b, c), ca = Vector3.DistanceSquared(c, a);
        var (corner, one, two) = bc >= ab && bc >= ca ? (a, b, c) : ca >= ab ? (b, c, a) : (c, a, b);
        var (longer, shorter) = Vector3.DistanceSquared(corner, one) >= Vector3.DistanceSquared(corner, two) ? (one - corner, two - corner) : (two - corner, one - corner);
        if (Vector3.Cross(longer, shorter).LengthSquared() < 1e-12f) return null;
        var up = Vector3.Normalize(longer);
        var forward = Vector3.Normalize(shorter - up * Vector3.Dot(shorter, up));
        var right = Vector3.Cross(up, forward);
        return new Matrix4x4(right.X, right.Y, right.Z, 0, up.X, up.Y, up.Z, 0, forward.X, forward.Y, forward.Z, 0, corner.X, corner.Y, corner.Z, 1);
    }

    /// <summary>The file of a part: named without ending, in editable models with a number (\folder\chair.001). Null for one a terrain does not show.</summary>
    internal static string? PartPath(string name)
    {
        name = name.Trim();
        int dot = name.LastIndexOf('.');
        if (dot > name.LastIndexOf('\\') && dot < name.Length - 1 && name[(dot + 1)..].All(char.IsAsciiDigit)) name = name[..dot];
        if (name.Trim('\\').Length == 0) return null;
        var path = ModelLibrary.Normalize(name.EndsWith(".p3d", StringComparison.OrdinalIgnoreCase) ? name : name + ".p3d");
        return IsForUse(path) ? null : path;
    }

    /// <summary>Stand-ins the game fills or shows only when something is going on: crew, weapons, flags, muzzle flashes, cones of light.</summary>
    private static bool IsForUse(string path) =>
        !path.Contains('\\') || InUse.Any(s => path.Contains(s, StringComparison.OrdinalIgnoreCase)) // "weapon" and "helmet" have no folder
        || path.Contains(@"\proxies\", StringComparison.OrdinalIgnoreCase) && Stands.Any(s => path.StartsWith(s, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] InUse = [@"\volumelight", @"\muzzle_flash", @"\flags\flag_"], Stands = [@"a3\data_f", @"a3\characters_f", @"a3\weapons_f"];
}
