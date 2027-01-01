using System.Reflection;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace DiGii.TerrainStudio.Rendering;

/// <summary>
/// A vertex and pixel shader pair with its input layout, compiled at start-up from the HLSL
/// embedded in this assembly. Common.hlsl is put in front of every shader.
/// </summary>
internal sealed class ShaderProgram : IDisposable
{
    private ShaderProgram(ID3D11VertexShader vs, ID3D11PixelShader ps, ID3D11InputLayout layout)
    {
        VertexShader = vs;
        PixelShader = ps;
        Layout = layout;
    }

    public ID3D11VertexShader VertexShader { get; }
    public ID3D11PixelShader PixelShader { get; }
    public ID3D11InputLayout Layout { get; }

    /// <summary>One more pixel shader of a file, drawn with the vertex shader of its program.</summary>
    public static ID3D11PixelShader PixelOnly(ID3D11Device device, string name, string entry)
    {
        using var code = Compile(ReadSource("Common.hlsl") + "\n#line 1 \"" + name + "\"\n" + ReadSource(name), name, entry, "ps_5_0");
        return device.CreatePixelShader(code);
    }

    public static ShaderProgram Create(ID3D11Device device, string name, InputElementDescription[] layout)
    {
        var source = ReadSource("Common.hlsl") + "\n#line 1 \"" + name + "\"\n" + ReadSource(name);
        using var vsCode = Compile(source, name, "VSMain", "vs_5_0");
        using var psCode = Compile(source, name, "PSMain", "ps_5_0");
        var vs = device.CreateVertexShader(vsCode);
        var ps = device.CreatePixelShader(psCode);
        var il = device.CreateInputLayout(layout, vsCode);
        return new ShaderProgram(vs, ps, il);
    }

    public void Bind(ID3D11DeviceContext context)
    {
        context.IASetInputLayout(Layout);
        context.VSSetShader(VertexShader);
        context.PSSetShader(PixelShader);
    }

    private static Blob Compile(string source, string name, string entry, string profile)
    {
        var flags = ShaderFlags.OptimizationLevel3 | ShaderFlags.PackMatrixRowMajor;
        var result = Compiler.Compile(source, Array.Empty<ShaderMacro>(), null!, entry, name, profile, flags, out var blob, out var errors);
        string? message = errors?.AsString();
        errors?.Dispose();
        if (result.Failure || blob is null)
            throw new InvalidOperationException($"Shader {name} ({entry}) does not compile:\n{message}");
        return blob;
    }

    private static string ReadSource(string file)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream("Shaders." + file)
            ?? throw new InvalidOperationException("Shader source not embedded: " + file);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public void Dispose()
    {
        Layout.Dispose();
        PixelShader.Dispose();
        VertexShader.Dispose();
    }
}
