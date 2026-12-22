using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>A Direct3D 11 device and its immediate context.</summary>
public sealed class GpuDevice : IDisposable
{
    private GpuDevice(ID3D11Device device, ID3D11DeviceContext context, string adapterName, FeatureLevel level)
    {
        Device = device;
        Context = context;
        AdapterName = adapterName;
        FeatureLevel = level;
    }

    public ID3D11Device Device { get; }
    public ID3D11DeviceContext Context { get; }
    public string AdapterName { get; }
    public FeatureLevel FeatureLevel { get; }

    /// <summary>
    /// Creates a device on the adapter with the given LUID (the one the UI composes on, so shared
    /// textures stay on one GPU), or on the first hardware adapter when it is null or not found.
    /// </summary>
    public static GpuDevice Create(long? adapterLuid = null, bool debug = false)
    {
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        IDXGIAdapter1? chosen = null;
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
        {
            var desc = adapter.Description1;
            bool software = (desc.Flags & AdapterFlags.Software) != 0;
            if (chosen is null && !software && adapterLuid is null)
            {
                chosen = adapter;
                continue;
            }
            if (adapterLuid is not null && (long)desc.Luid == adapterLuid.Value)
            {
                chosen?.Dispose();
                chosen = adapter;
                break;
            }
            adapter.Dispose();
        }

        var flags = DeviceCreationFlags.BgraSupport;
        if (debug) flags |= DeviceCreationFlags.Debug;
        var levels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 };

        try
        {
            var result = chosen is not null
                ? D3D11.D3D11CreateDevice(chosen, DriverType.Unknown, flags, levels, out var device, out var level, out var context)
                : D3D11.D3D11CreateDevice(IntPtr.Zero, DriverType.Hardware, flags, levels, out device, out level, out context);
            result.CheckError();
            return new GpuDevice(device!, context!, chosen?.Description1.Description ?? "default adapter", level);
        }
        finally
        {
            chosen?.Dispose();
        }
    }

    public void Dispose()
    {
        Context.ClearState();
        Context.Flush();
        Context.Dispose();
        Device.Dispose();
    }
}
