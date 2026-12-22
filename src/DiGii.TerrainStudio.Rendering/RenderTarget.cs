using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>
/// What a frame is drawn into: a multisampled colour and depth buffer, resolved into a plain
/// BGRA texture. That texture can be shared with the UI compositor (keyed mutex) or read back.
/// </summary>
public sealed class RenderTarget : IDisposable
{
    public const Format ColorFormat = Format.B8G8R8A8_UNorm;
    public const Format DepthFormat = Format.D32_Float;

    private RenderTarget(GpuDevice gpu, int width, int height, uint samples, bool shared)
    {
        Width = width;
        Height = height;
        Samples = samples;
        var device = gpu.Device;

        Output = device.CreateTexture2D(new Texture2DDescription(ColorFormat, (uint)width, (uint)height, 1, 1,
            BindFlags.RenderTarget | BindFlags.ShaderResource, ResourceUsage.Default, CpuAccessFlags.None, 1, 0,
            shared ? ResourceOptionFlags.SharedKeyedMutex : ResourceOptionFlags.None));

        if (samples > 1)
        {
            Multisampled = device.CreateTexture2D(new Texture2DDescription(ColorFormat, (uint)width, (uint)height, 1, 1,
                BindFlags.RenderTarget, ResourceUsage.Default, CpuAccessFlags.None, samples, 0, ResourceOptionFlags.None));
            ColorView = device.CreateRenderTargetView(Multisampled);
        }
        else
        {
            ColorView = device.CreateRenderTargetView(Output);
        }

        Depth = device.CreateTexture2D(new Texture2DDescription(DepthFormat, (uint)width, (uint)height, 1, 1,
            BindFlags.DepthStencil, ResourceUsage.Default, CpuAccessFlags.None, samples, 0, ResourceOptionFlags.None));
        DepthView = device.CreateDepthStencilView(Depth);

        if (shared)
        {
            KeyedMutex = Output.QueryInterface<IDXGIKeyedMutex>();
            using var resource = Output.QueryInterface<IDXGIResource>();
            SharedHandle = resource.SharedHandle;
        }
    }

    public int Width { get; }
    public int Height { get; }
    public uint Samples { get; }

    /// <summary>The finished, single-sampled image.</summary>
    public ID3D11Texture2D Output { get; }

    internal ID3D11Texture2D? Multisampled { get; }
    internal ID3D11RenderTargetView ColorView { get; }
    internal ID3D11Texture2D Depth { get; }
    internal ID3D11DepthStencilView DepthView { get; }

    /// <summary>For a shared target: the lock both devices take turns on.</summary>
    public IDXGIKeyedMutex? KeyedMutex { get; }

    /// <summary>For a shared target: the handle another device opens <see cref="Output"/> with.</summary>
    public IntPtr SharedHandle { get; }

    public static RenderTarget Create(GpuDevice gpu, int width, int height, bool shared = false, uint samples = 4)
    {
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        while (samples > 1 && gpu.Device.CheckMultisampleQualityLevels(ColorFormat, samples) == 0)
            samples /= 2;
        return new RenderTarget(gpu, width, height, samples, shared);
    }

    /// <summary>Resolves the multisampled image into <see cref="Output"/>.</summary>
    internal void Resolve(ID3D11DeviceContext context)
    {
        if (Multisampled is not null)
            context.ResolveSubresource(Output, 0, Multisampled, 0, ColorFormat);
    }

    /// <summary>Copies the finished image to memory: BGRA, 4 bytes per pixel, rows top to bottom.</summary>
    public byte[] ReadPixels(GpuDevice gpu)
    {
        using var staging = gpu.Device.CreateTexture2D(new Texture2DDescription(ColorFormat, (uint)Width, (uint)Height, 1, 1,
            BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read, 1, 0, ResourceOptionFlags.None));
        gpu.Context.CopyResource(staging, Output);
        var map = gpu.Context.Map(staging, 0, MapMode.Read);
        try
        {
            var pixels = new byte[Width * Height * 4];
            unsafe
            {
                for (int y = 0; y < Height; y++)
                {
                    var src = new ReadOnlySpan<byte>((byte*)map.DataPointer + (long)y * map.RowPitch, Width * 4);
                    src.CopyTo(pixels.AsSpan(y * Width * 4));
                }
            }
            return pixels;
        }
        finally
        {
            gpu.Context.Unmap(staging, 0);
        }
    }

    public void Dispose()
    {
        KeyedMutex?.Dispose();
        DepthView.Dispose();
        Depth.Dispose();
        ColorView.Dispose();
        Multisampled?.Dispose();
        Output.Dispose();
    }
}
