using System.Numerics;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>What throws a shadow into one of the maps: models grouped as they are drawn.</summary>
internal sealed class ShadowCasters : IDisposable
{
    public List<ModelDraw> Draws { get; } = [];
    public ID3D11Buffer? IdBuffer;
    public int Capacity;

    public void Dispose() => IdBuffer?.Dispose();
}

/// <summary>One picture of the depth as the sun sees it, square around a part of the view.</summary>
/// <param name="FromSun">The map to the picture: x and y from -1 to 1, z from 0 near the sun to 1.</param>
/// <param name="Texel">Metres one of its pixels covers.</param>
/// <param name="Depth">Metres from z = 0 to 1.</param>
internal readonly record struct ShadowSlice(Matrix4x4 FromSun, float Texel, float Depth);

/// <summary>
/// The shadows of the sun near the camera: four pictures, each covering a longer piece of the view more coarsely.
/// </summary>
internal sealed class ShadowMaps : IDisposable
{
    public const int Count = 4, Size = 2048;

    /// <summary>Metres the finest picture reaches at least.</summary>
    private const float First = 20;

    private readonly ID3D11Texture2D texture;

    public ShadowMaps(ID3D11Device device)
    {
        texture = device.CreateTexture2D(new Texture2DDescription(Format.R32_Typeless, Size, Size, Count, 1, BindFlags.DepthStencil | BindFlags.ShaderResource));
        View = device.CreateShaderResourceView(texture, new ShaderResourceViewDescription(texture, ShaderResourceViewDimension.Texture2DArray, Format.R32_Float, 0, 1, 0, Count));
        for (int i = 0; i < Count; i++)
            Targets[i] = device.CreateDepthStencilView(texture, new DepthStencilViewDescription(texture, DepthStencilViewDimension.Texture2DArray, Format.D32_Float, 0, (uint)i, 1));
    }

    public ID3D11ShaderResourceView View { get; }
    public ID3D11DepthStencilView[] Targets { get; } = new ID3D11DepthStencilView[Count];
    public ShadowCasters[] Casters { get; } = [new(), new(), new(), new()];

    /// <summary>How far shadows show from a camera so high above the ground: from up there further, or there would be none in view.</summary>
    public static float Reach(float distance, float height) => distance + Steps(height);

    // In steps, so the pictures keep their scale while the camera rises: otherwise the edges of all shadows would crawl.
    private static float Steps(float height) => height < 5 ? 0 : MathF.Pow(2, MathF.Ceiling(MathF.Log2(height) * 2) / 2);

    /// <summary>The pieces of the view and what each picture covers.</summary>
    public static ShadowSlice[] Slices(Camera camera, float aspect, Vector3 sun, float distance, float height)
    {
        float reach = Reach(distance, height), first = Math.Clamp(Steps(height) * 0.7f, MathF.Min(First, reach / 8), reach / 4);
        float ratio = MathF.Pow(reach / first, 1f / (Count - 1));
        float tan = MathF.Tan(camera.FieldOfView / 2), wide = tan * tan * (1 + aspect * aspect);

        var x = Vector3.Normalize(Vector3.Cross(MathF.Abs(sun.Y) > 0.99f ? Vector3.UnitZ : Vector3.UnitY, sun));
        var y = Vector3.Cross(sun, x);
        var made = new ShadowSlice[Count];
        float near = 0, far = first;
        for (int i = 0; i < Count; i++, near = far, far *= ratio)
        {
            // The smallest ball around this piece of the view: it has the same size wherever the camera looks.
            float middle = MathF.Min(far, (near + far) / 2 * (1 + wide));
            float radius = MathF.Max(MathF.Sqrt((far - middle) * (far - middle) + far * far * wide), MathF.Sqrt((middle - near) * (middle - near) + near * near * wide));
            float texel = 2 * radius / (Size - 8);
            radius = texel * Size / 2;
            var centre = camera.Position + camera.Forward * middle;
            // Moved by whole pixels only, so standing shadows do not flicker while the camera flies.
            float cx = MathF.Round(Vector3.Dot(centre, x) / texel) * texel, cy = MathF.Round(Vector3.Dot(centre, y) / texel) * texel;
            // What is nearer to the sun than the picture begins counts as standing at its beginning.
            float depth = 2 * radius + 50, from = Vector3.Dot(centre, sun) + radius + 50;
            made[i] = new(new Matrix4x4(
                x.X / radius, y.X / radius, -sun.X / depth, 0,
                x.Y / radius, y.Y / radius, -sun.Y / depth, 0,
                x.Z / radius, y.Z / radius, -sun.Z / depth, 0,
                -cx / radius, -cy / radius, from / depth, 1), texel, depth);
        }
        return made;
    }

    public void Dispose()
    {
        foreach (var c in Casters) c.Dispose();
        foreach (var t in Targets) t.Dispose();
        View.Dispose();
        texture.Dispose();
    }
}
