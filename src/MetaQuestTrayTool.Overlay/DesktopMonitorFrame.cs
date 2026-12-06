#nullable enable
using MetaQuestTrayTool.Bridge.Dashboard;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace MetaQuestTrayTool.Overlay;

/// <summary>Checks the active desktop and live bounds before using a cached full topology check.</summary>
internal sealed class DesktopMonitorCaptureGuard(
    DesktopMonitorKey target, Func<bool> isDefaultDesktop, Func<DesktopMonitorKey, bool> hasSameBounds,
    Func<DesktopMonitorKey, DesktopCaptureState> validateTopology, Func<long>? clock = null,
    Func<DesktopMonitorKey, DesktopCaptureState>? forceValidateTopology = null, Func<bool>? isLeaseFresh = null)
{
    private const int TopologyCheckMilliseconds = 250;
    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private DesktopCaptureState _state = DesktopCaptureState.Waiting;
    private long _checkAt = long.MinValue;

    internal DesktopCaptureState Check(bool force = false)
    {
        // Once revoked, this capture cannot start delivering frames again.
        if (_state != DesktopCaptureState.Waiting)
            return _state;
        if (isLeaseFresh?.Invoke() == false)
            return _state = DesktopCaptureState.Disconnected;
        if (!isDefaultDesktop())
            return _state = DesktopCaptureState.Restricted;
        if (!hasSameBounds(target))
            return _state = DesktopCaptureState.TopologyChanged;

        var now = _clock();
        if (force || now >= _checkAt)
        {
            _state = (force && forceValidateTopology is not null ? forceValidateTopology : validateTopology)(target);
            _checkAt = now + TopologyCheckMilliseconds;
        }
        if (_state == DesktopCaptureState.Waiting && isLeaseFresh?.Invoke() == false)
            _state = DesktopCaptureState.Disconnected;
        return _state;
    }
}

internal static class DesktopMonitorPresentation
{
    /// <summary>WGC supplies pixels in the display's desktop orientation. Coordinates remain physical pixels.</summary>
    public static (DesktopPoint Physical, DesktopPoint Marker)? Hover(DesktopMonitorKey target, DesktopRect image,
        double x, double y)
    {
        if (!target.IsValid || DesktopGeometry.Map(image, x, y, target.Width, target.Height) is not { } pixel)
            return null;

        var physical = new DesktopPoint(target.X + pixel.X, target.Y + pixel.Y);
        var markerX = MarkerCoordinate(pixel.X, target.Width, image.X, image.Width);
        var markerY = MarkerCoordinate(pixel.Y, target.Height, image.Y, image.Height);
        return (physical, new DesktopPoint(markerX, markerY));
    }

    private static int MarkerCoordinate(int pixel, int pixels, double origin, double length)
    {
        var min = (int)Math.Ceiling(origin);
        var max = Math.Max(min, (int)Math.Ceiling(origin + length) - 1);
        return Math.Clamp((int)Math.Round(origin + (pixel + .5) * length / pixels), min, max);
    }
}

/// <summary>Copies a monitor frame within the GPU. Directly sampleable WGC frames use a smaller reusable image.</summary>
internal sealed class DesktopMonitorFrame : IDisposable
{
    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly DesktopGpuPipeline _pipeline;
    private readonly ID3D11Texture2D _image;
    private ID3D11ShaderResourceView? _view;
    private ID3D11RenderTargetView? _target;
    public int Width { get; }
    public int Height { get; }
    public nint Texture => _image.NativePointer;
    public ID3D11ShaderResourceView View => _view!;

    public DesktopMonitorFrame(ID3D11Device device, ID3D11DeviceContext context, DesktopGpuPipeline pipeline,
        int width, int height, bool shaderSampleable)
    {
        _device = device;
        _context = context;
        _pipeline = pipeline;
        (Width, Height) = ImageSize(width, height, shaderSampleable);
        var scaled = Width != width || Height != height;
        _image = device.CreateTexture2D(Format.B8G8R8A8_UNorm, (uint)Width, (uint)Height,
            bindFlags: BindFlags.ShaderResource | (scaled ? BindFlags.RenderTarget : BindFlags.None));
        try
        {
            _view = device.CreateShaderResourceView(_image);
            if (scaled)
                _target = device.CreateRenderTargetView(_image);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public static (int Width, int Height) ImageSize(int width, int height, bool shaderSampleable)
    {
        if (!shaderSampleable)
            return (width, height);
        var high = DesktopPreset.For(DesktopQuality.High);
        var factor = Math.Min(1, Math.Min((double)high.CanvasWidth / width, (double)high.CanvasHeight / height));
        return (Math.Max(1, (int)Math.Floor(width * factor)), Math.Max(1, (int)Math.Floor(height * factor)));
    }

    public void Store(ID3D11Texture2D source)
    {
        if (_target is null)
        {
            _context.CopyResource(_image, source);
            return;
        }

        using var view = _device.CreateShaderResourceView(source);
        _pipeline.Downscale(_context, view, _target, Width, Height);
    }

    public void Dispose()
    {
        _target?.Dispose();
        _view?.Dispose();
        _image.Dispose();
    }
}
