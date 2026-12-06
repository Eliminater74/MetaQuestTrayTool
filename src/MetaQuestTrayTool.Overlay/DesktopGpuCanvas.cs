#nullable enable
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace MetaQuestTrayTool.Overlay;

/// <summary>The workspace shares one shader and sampler set across every panel output.</summary>
internal sealed class DesktopGpuPipeline : IDisposable
{
    private const string Shader = """
        struct Vertex { float4 position : SV_POSITION; float2 uv : TEXCOORD0; };
        Vertex Triangle(uint id : SV_VertexID) {
            Vertex v;
            v.uv = float2((id << 1) & 2, id & 2);
            v.position = float4(v.uv * float2(2, -2) + float2(-1, 1), 0, 1);
            return v;
        }
        Texture2D image : register(t0);
        SamplerState linearClamp : register(s0);
        float4 Content(Vertex v) : SV_TARGET { return float4(image.Sample(linearClamp, v.uv).rgb, 1); }
        float4 Pointer(Vertex v) : SV_TARGET { return float4(1, 0.9, 0.3, 1); }
        """;

    private ID3D11VertexShader? _vertex;
    private ID3D11PixelShader? _content;
    private ID3D11PixelShader? _pointer;
    private ID3D11SamplerState? _sampler;

    public DesktopGpuPipeline(ID3D11Device device)
    {
        try
        {
            _vertex = device.CreateVertexShader(Compiler.Compile(Shader, "Triangle", "VrDesktop", "vs_4_0").Span);
            _content = device.CreatePixelShader(Compiler.Compile(Shader, "Content", "VrDesktop", "ps_4_0").Span);
            _pointer = device.CreatePixelShader(Compiler.Compile(Shader, "Pointer", "VrDesktop", "ps_4_0").Span);
            _sampler = device.CreateSamplerState(SamplerDescription.LinearClamp);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Bind(ID3D11DeviceContext context)
    {
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.VSSetShader(_vertex);
        context.PSSetShader(_content);
        context.PSSetSampler(0, _sampler);
    }

    public void BindPointer(ID3D11DeviceContext context) => context.PSSetShader(_pointer);

    public void Downscale(ID3D11DeviceContext context, ID3D11ShaderResourceView source,
        ID3D11RenderTargetView destination, int width, int height)
    {
        context.OMSetRenderTargets(destination);
        Bind(context);
        context.PSSetShaderResource(0, source);
        context.RSSetViewport(0, 0, width, height);
        context.Draw(3, 0);
        context.PSSetShaderResource(0, null!);
        context.UnsetRenderTargets();
    }

    public void Dispose()
    {
        _sampler?.Dispose();
        _pointer?.Dispose();
        _content?.Dispose();
        _vertex?.Dispose();
    }
}

/// <summary>Each panel owns its reusable output and only the docked dashboard allocates chrome.</summary>
internal sealed class DesktopGpuCanvas : IDisposable
{
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly DesktopGpuPipeline _pipeline;
    private readonly DesktopPreset _preset;
    private ID3D11Texture2D? _chrome;
    private ID3D11ShaderResourceView? _chromeView;
    private ID3D11Texture2D? _output;
    private ID3D11RenderTargetView? _outputView;

    public DesktopGpuCanvas(ID3D11Device device, ID3D11DeviceContext context, DesktopGpuPipeline pipeline, DesktopPreset preset)
    {
        _device = device;
        _context = context;
        _pipeline = pipeline;
        _preset = preset;
        try
        {
            _output = device.CreateTexture2D(Format.R8G8B8A8_UNorm, (uint)preset.CanvasWidth, (uint)preset.CanvasHeight,
                bindFlags: BindFlags.RenderTarget | BindFlags.ShaderResource, miscFlags: ResourceOptionFlags.Shared);
            _outputView = device.CreateRenderTargetView(_output);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public nint Texture => _output?.NativePointer ?? 0;

    public unsafe void UploadChrome(byte[] pixels)
    {
        _chrome ??= _device.CreateTexture2D(Format.R8G8B8A8_UNorm, DashboardLayout.Width, DashboardLayout.Height,
            bindFlags: BindFlags.ShaderResource);
        _chromeView ??= _device.CreateShaderResourceView(_chrome);
        fixed (byte* source = pixels)
            _context.UpdateSubresource(_chrome!, 0, null, (nint)source, DashboardLayout.Width * 4, 0);
    }

    public nint Render(ID3D11ShaderResourceView source, DesktopRect image, DesktopPoint? pointer, bool floating)
    {
        _context.OMSetRenderTargets(_outputView!);
        _pipeline.Bind(_context);

        if (floating || _chromeView is null)
            _context.ClearRenderTargetView(_outputView!, new Color4(.04f, .04f, .05f, 1));
        else
        {
            _context.PSSetShaderResource(0, _chromeView!);
            _context.RSSetViewport(0, 0, _preset.CanvasWidth, _preset.CanvasHeight);
            _context.Draw(3, 0);
        }

        _context.PSSetShaderResource(0, source);
        Draw(image);
        _context.PSSetShaderResource(0, null!);

        if (pointer is { } point)
        {
            _pipeline.BindPointer(_context);
            var left = Math.Max(image.X, point.X - 5);
            var top = Math.Max(image.Y, point.Y - 5);
            var width = Math.Min(image.X + image.Width, point.X + 6) - left;
            var height = Math.Min(image.Y + image.Height, point.Y + 6) - top;
            Draw(new(left, point.Y, width, Math.Min(2, image.Y + image.Height - point.Y)));
            Draw(new(point.X, top, Math.Min(2, image.X + image.Width - point.X), height));
        }

        _context.UnsetRenderTargets();
        return _output!.NativePointer;
    }

    private void Draw(DesktopRect bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return;
        var x = _preset.CanvasWidth / (float)DashboardLayout.Width;
        var y = _preset.CanvasHeight / (float)DashboardLayout.Height;
        _context.RSSetViewport((float)bounds.X * x, (float)bounds.Y * y, (float)bounds.Width * x, (float)bounds.Height * y);
        _context.Draw(3, 0);
    }

    public void Dispose()
    {
        _outputView?.Dispose();
        _output?.Dispose();
        _chromeView?.Dispose();
        _chrome?.Dispose();
    }
}
