using Avalonia;
using Avalonia.Platform;
using Avalonia.Rendering.Composition;
using DiGii.TerrainStudio.Rendering;

namespace DiGii.TerrainStudio.App.Controls;

/// <summary>
/// Hands finished frames to Avalonia's compositor without copying: each frame is drawn into a
/// Direct3D texture shared with the compositor and handed over with a keyed mutex.
/// Follows Avalonia's GpuInterop sample (MIT): a frame is reused only once the compositor is done
/// with it, and at least two frames of a size stay in flight so the UI thread never waits.
/// </summary>
internal sealed class SharedSwapchain : IAsyncDisposable
{
    private readonly GpuDevice gpu;
    private readonly ICompositionGpuInterop interop;
    private readonly CompositionDrawingSurface surface;
    private readonly List<Image> pending = new();

    public SharedSwapchain(GpuDevice gpu, ICompositionGpuInterop interop, CompositionDrawingSurface surface)
    {
        this.gpu = gpu;
        this.interop = interop;
        this.surface = surface;
    }

    /// <summary>Draws one frame of the given size with <paramref name="draw"/> and presents it. So many <paramref name="samples"/> a pixel smooth the edges.</summary>
    public void Present(PixelSize size, int samples, Action<RenderTarget> draw)
    {
        var image = TakeReadyImage(size, samples) ?? new Image(gpu, interop, size, samples);
        image.Target.KeyedMutex!.AcquireSync(0, int.MaxValue);
        try
        {
            draw(image.Target);
            gpu.Context.Flush();
        }
        finally
        {
            image.Target.KeyedMutex.ReleaseSync(1);
        }
        image.Imported ??= interop.ImportImage(
            new PlatformHandle(image.Target.SharedHandle, KnownPlatformGraphicsExternalImageHandleTypes.D3D11TextureGlobalSharedHandle),
            new PlatformGraphicsExternalImageProperties
            {
                Width = size.Width,
                Height = size.Height,
                Format = PlatformGraphicsExternalImageFormat.B8G8R8A8UNorm,
                // Direct3D stores the top row first; without this the compositor's OpenGL path
                // (Skia over ANGLE) takes row 0 as the bottom and shows the view upside down.
                TopLeftOrigin = true,
            });
        image.LastPresent = surface.UpdateWithKeyedMutexAsync(image.Imported, 1, 0);
        pending.Add(image);
    }

    private Image? TakeReadyImage(PixelSize size, int samples)
    {
        Image? found = null;
        bool multiple = false;
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            var img = pending[i];
            bool ready = img.LastPresent is null || img.LastPresent.Status == TaskStatus.RanToCompletion;
            bool broken = img.LastPresent?.IsFaulted == true;
            bool matches = img.Size == size && img.Samples == samples;
            if (broken || (!matches && ready))
            {
                _ = img.DisposeAsync();
                pending.RemoveAt(i);
                continue;
            }
            if (matches && ready)
            {
                if (found is null) found = img;
                else multiple = true;
            }
        }
        if (!multiple || found is null) return null;
        pending.Remove(found);
        return found;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var img in pending)
            await img.DisposeAsync();
        pending.Clear();
    }

    private sealed class Image : IAsyncDisposable
    {
        public Image(GpuDevice gpu, ICompositionGpuInterop interop, PixelSize size, int samples)
        {
            Size = size;
            Samples = samples;
            Target = RenderTarget.Create(gpu, size.Width, size.Height, shared: true, samples: (uint)samples);
        }

        public PixelSize Size { get; }
        /// <summary>As asked for; the card may give fewer.</summary>
        public int Samples { get; }
        public RenderTarget Target { get; }
        public ICompositionImportedGpuImage? Imported { get; set; }
        public Task? LastPresent { get; set; }

        public async ValueTask DisposeAsync()
        {
            if (LastPresent is not null)
            {
                try { await LastPresent; } catch { /* the compositor may already be gone */ }
            }
            if (Imported is not null)
                await Imported.DisposeAsync();
            Target.Dispose();
        }
    }
}
