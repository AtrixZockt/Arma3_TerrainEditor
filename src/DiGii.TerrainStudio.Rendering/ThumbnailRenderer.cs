using System.Numerics;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>
/// Small pictures of single models for the asset browser: the model's finest LOD seen from the front left
/// and a little above, as Terrain Builder's and the game editor's previews show them, filling the picture.
/// Not thread-safe: use one renderer (and its <see cref="GpuDevice"/>) from one thread.
/// </summary>
public sealed class ThumbnailRenderer : IDisposable
{
    /// <summary>Bump when thumbnails would come out differently, so cached pictures are made again.</summary>
    public const int Version = 3;

    /// <summary>The same for pictures of groups.</summary>
    public const int GroupVersion = 4;

    /// <summary>Textures are dropped after this many models, so a long library does not fill the graphics card.</summary>
    private const int ModelsPerTextureCache = 48;

    // Models face +Z. Heading 145 degrees looks south-east from the north-west: the front and the model's
    // left side, 22 degrees down. The light comes from above the viewer's left, a little from behind.
    private const float Heading = 145f * MathF.PI / 180f;
    private const float Down = 22f * MathF.PI / 180f;

    // A camp is wide and low: from 22 degrees it is a thin strip. The flatter a group is, the steeper it is looked at.
    private const float DownOnFlat = 42f * MathF.PI / 180f;
    private static readonly Vector3 Sun = Vector3.Normalize(new Vector3(0.43f, 1.0f, 0.79f));

    private readonly GpuDevice gpu;
    private readonly bool ownsDevice;
    private readonly SceneRenderer renderer;
    private readonly IModelAssets assets;
    private readonly RenderTarget target;
    private readonly int maxTexture;
    private ModelCache uploader;
    private int sinceReset;

    public ThumbnailRenderer(GpuDevice gpu, IModelAssets assets, int size = 128, int maxTextureSize = 256, bool ownsDevice = false)
    {
        this.gpu = gpu;
        this.ownsDevice = ownsDevice;
        this.assets = assets;
        maxTexture = maxTextureSize;
        Size = size;
        renderer = new SceneRenderer(gpu);
        target = RenderTarget.Create(gpu, size, size, samples: 8);
        uploader = NewUploader();
    }

    /// <summary>Width and height of the pictures, in pixels.</summary>
    public int Size { get; }

    /// <summary>Something was missing in the last picture: a model of the group, or a part of a model.</summary>
    public bool IsPartial { get; private set; }

    /// <summary>
    /// The picture of a model: BGRA, straight (not premultiplied) alpha, rows top to bottom, <see cref="Size"/>
    /// square. Null when the model has nothing visible (helpers, road parts). Throws with a readable message
    /// when the model cannot be read.
    /// </summary>
    public byte[]? Render(string modelPath)
    {
        var mesh = assets.LoadMesh(modelPath);
        IsPartial = mesh.MissingParts.Count > 0;
        return Draw([(mesh, Matrix4x4.Identity)]);
    }

    /// <summary>
    /// The picture of a group of models, each where its transform puts it. Models that cannot be read are left out.
    /// Large groups are drawn with coarser levels of detail; at this size nobody sees it.
    /// </summary>
    public byte[]? Render(IReadOnlyList<(string Model, Matrix4x4 Transform)> group)
    {
        var meshes = new Dictionary<string, ModelMesh?>(StringComparer.OrdinalIgnoreCase);
        var parts = new List<(ModelMesh, Matrix4x4)>();
        foreach (var (path, transform) in group)
        {
            if (!meshes.TryGetValue(path, out var mesh))
            {
                try { mesh = assets.LoadMesh(path); }
                catch (Exception e) when (e is not OutOfMemoryException) { mesh = null; }
                meshes[path] = mesh;
            }
            if (mesh is not null) parts.Add((mesh, transform));
        }
        IsPartial = meshes.Values.Any(m => m is null || m.MissingParts.Count > 0);
        return Draw(parts, group: true);
    }

    private const int MostVertices = 1_500_000;

    private byte[]? Draw(IReadOnlyList<(ModelMesh Mesh, Matrix4x4 Transform)> parts, bool group = false)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var models = new List<GpuModel>();
        try
        {
            foreach (var (mesh, transform) in parts)
            {
                var lod = mesh.Lods.FirstOrDefault(l => l.Vertices.Length <= MostVertices / parts.Count) ?? mesh.Lods.LastOrDefault();
                if (lod is null || lod.Vertices.Length == 0 || lod.Indices.Length == 0) continue;
                if (!transform.IsIdentity) lod = Moved(lod, transform);
                foreach (var v in lod.Vertices)
                {
                    min = Vector3.Min(min, v.Position);
                    max = Vector3.Max(max, v.Position);
                }
                if (uploader.UploadMesh(new ModelMesh(mesh.Path, new[] { lod }), ModelLibrary.Classify(mesh.Path)) is { } model) models.Add(model);
            }
            if (models.Count == 0) return null;

            var size = max - min;
            float flat = 1 - Math.Clamp(size.Y / MathF.Max(MathF.Max(size.X, size.Z), 0.01f) / 0.5f, 0, 1);
            renderer.RenderModels(target, Frame(min, max, group ? Down + (DownOnFlat - Down) * flat : Down), models, Sun);
            var pixels = target.ReadPixels(gpu);
            Unpremultiply(pixels);
            return pixels;
        }
        finally
        {
            foreach (var m in models) m.Dispose();
            sinceReset += models.Count;
            if (sinceReset >= ModelsPerTextureCache)
            {
                uploader.Dispose();
                uploader = NewUploader();
                sinceReset = 0;
            }
        }
    }

    private static MeshLod Moved(MeshLod lod, Matrix4x4 transform)
    {
        var moved = new MeshVertex[lod.Vertices.Length];
        for (int i = 0; i < moved.Length; i++)
        {
            var v = lod.Vertices[i];
            moved[i] = new MeshVertex(Vector3.Transform(v.Position, transform), Vector3.Normalize(Vector3.TransformNormal(v.Normal, transform)), v.Uv, v.Uv1);
        }
        return new MeshLod(lod.Resolution, moved, lod.Indices, lod.Sections);
    }

    /// <summary>
    /// A camera that sees the whole box from the fixed angle, as close as it can: each corner must lie inside
    /// the field of view, with a small margin. Seen in perspective, the near end of a long box looks larger
    /// than the far end, so the box is then moved to the middle of the picture and the distance found again.
    /// </summary>
    public static Camera Frame(Vector3 min, Vector3 max, float down = Down)
    {
        var camera = new Camera { FieldOfView = 30f * MathF.PI / 180f, Yaw = Heading, Pitch = -down };
        var f = camera.Forward;
        var r = camera.Right;
        var u = camera.Up;
        float tan = MathF.Tan(camera.FieldOfView / 2);
        var corners = new Vector3[8];
        for (int i = 0; i < 8; i++)
            corners[i] = new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z);

        var target = (min + max) * 0.5f;
        float distance = 0.5f;
        for (int pass = 0; pass < 4; pass++)
        {
            distance = 0;
            foreach (var c in corners)
            {
                var d = c - target;
                float side = MathF.Max(MathF.Abs(Vector3.Dot(d, r)), MathF.Abs(Vector3.Dot(d, u)));
                distance = MathF.Max(distance, side / (tan * 0.92f) - Vector3.Dot(d, f)); // 8 % margin
            }
            distance = MathF.Max(distance, 0.5f);

            // Where the corners land, as fractions of the half picture; shift the target to centre them.
            var eye = target - f * distance;
            float lo = float.MaxValue, hi = float.MinValue, bottom = float.MaxValue, top = float.MinValue;
            foreach (var c in corners)
            {
                var d = c - eye;
                float depth = Vector3.Dot(d, f) * tan;
                float x = Vector3.Dot(d, r) / depth, y = Vector3.Dot(d, u) / depth;
                lo = MathF.Min(lo, x); hi = MathF.Max(hi, x);
                bottom = MathF.Min(bottom, y); top = MathF.Max(top, y);
            }
            float shift = distance * tan;
            target += r * ((lo + hi) * 0.5f * shift) + u * ((bottom + top) * 0.5f * shift);
        }
        camera.Near = MathF.Max(0.01f, distance * 0.02f);
        camera.LookAt(target, Heading, -down, distance);
        return camera;
    }

    /// <summary>The resolved picture is premultiplied (edges were averaged with transparent black); PNG wants straight alpha.</summary>
    private static void Unpremultiply(byte[] bgra)
    {
        for (int i = 0; i < bgra.Length; i += 4)
        {
            int a = bgra[i + 3];
            if (a is 0 or 255) continue;
            bgra[i] = (byte)Math.Min(255, bgra[i] * 255 / a);
            bgra[i + 1] = (byte)Math.Min(255, bgra[i + 1] * 255 / a);
            bgra[i + 2] = (byte)Math.Min(255, bgra[i + 2] * 255 / a);
        }
    }

    private ModelCache NewUploader() => new(gpu, new ModelLibrary(), assets, maxTexture, threads: 0);

    public void Dispose()
    {
        uploader.Dispose();
        target.Dispose();
        renderer.Dispose();
        if (ownsDevice) gpu.Dispose();
    }
}
