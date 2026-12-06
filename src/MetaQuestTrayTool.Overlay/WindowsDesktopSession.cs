#nullable enable
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Bridge.Security;
using SharpGen.Runtime;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace MetaQuestTrayTool.Overlay;

internal static class DesktopCaptureQueue
{
    public const int Capacity = 2;

    // The queue belongs to WGC. Keep at most one frame after the bounded drain.
    public static T? Latest<T>(Func<T?> take) where T : class, IDisposable
    {
        T? latest = null;
        try
        {
            for (var i = 0; i < Capacity && take() is { } frame; i++)
            {
                latest?.Dispose();
                latest = frame;
            }
            var result = latest;
            latest = null;
            return result;
        }
        finally { latest?.Dispose(); }
    }
}

[SupportedOSPlatform("windows10.0.18362")]
internal sealed class WindowsDesktopSession : IDesktopWindowSession
{
    private readonly DesktopWindowKey _window;
    private DesktopPreset _preset;
    private readonly nint _monitor;
    private readonly bool _ownsGraphics;
    private DesktopGraphicsDevice? _graphics;
    private DesktopTextureBudget.Lease? _memory;
    private GraphicsCaptureItem? _item;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private DesktopGpuCanvas? _canvas;
    private ID3D11Texture2D? _image;
    private ID3D11ShaderResourceView? _imageView;
    private Func<Direct3D11CaptureFrame?>? _take;
    private SizeInt32 _size;
    private int _closed;

    private WindowsDesktopSession(DesktopWindowKey window, DesktopPreset preset, bool ownsGraphics)
    {
        _window = window;
        _preset = preset;
        _ownsGraphics = ownsGraphics;
        _monitor = DesktopWindowCatalog.Monitor(window);
    }

    public nint ImageTexture => _image?.NativePointer ?? 0;
    public nint CanvasTexture => _canvas?.Texture ?? 0;
    public int FramesPerSecond => _preset.FramesPerSecond;
    internal ID3D11Device Device => _graphics!.Device;
    internal ID3D11DeviceContext Context => _graphics!.Context;

    public static WindowsDesktopSession Open(DesktopWindowKey window, DesktopPreset preset, int? adapterIndex) =>
        OpenCore(window, preset, () => DesktopGraphicsDevice.Create(adapterIndex), null, true);

    public static WindowsDesktopSession OpenShared(DesktopWindowKey window, DesktopPreset preset,
        Func<DesktopGraphicsDevice> getDevice, DesktopTextureBudget budget) =>
        OpenCore(window, preset, getDevice, budget, false);

    private static WindowsDesktopSession OpenCore(DesktopWindowKey window, DesktopPreset preset,
        Func<DesktopGraphicsDevice> getDevice, DesktopTextureBudget? budget, bool ownsGraphics)
    {
        var capture = new WindowsDesktopSession(window, preset, ownsGraphics);
        try
        {
            var identity = BridgeTokenInspector.CurrentProcess();
            if (identity.Elevated || identity.IntegrityRid >= IntegrityLevels.High)
                throw new DesktopCaptureException(DesktopCaptureState.Restricted);
            EnsureEligible(window);
            if (!GraphicsCaptureSession.IsSupported())
                throw new DesktopCaptureException(DesktopCaptureState.Unsupported);
            capture.Initialize(getDevice, budget);
            return capture;
        }
        catch (DesktopCaptureException)
        {
            capture.Dispose();
            throw;
        }
        catch (Exception ex) when (DesktopGraphicsError.Classify(ex) is { } state)
        {
            capture.Dispose();
            throw new DesktopCaptureException(state);
        }
        catch
        {
            capture.Dispose();
            throw;
        }
    }

    private void Initialize(Func<DesktopGraphicsDevice> getDevice, DesktopTextureBudget? budget)
    {
        _item = DesktopCaptureInterop.ForWindow((nint)_window.Handle);
        _item.Closed += OnClosed;
        EnsureEligible(_window);
        _size = _item.Size;
        CheckSize(_size);

        _memory = budget?.CreateLease();
        if (_memory?.TrySet(EstimateBytes(_size, _preset, false)) == false)
            throw new DesktopCaptureException(DesktopCaptureState.ResourceLimited);
        _graphics = getDevice();
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_graphics.CaptureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized,
            DesktopCaptureQueue.Capacity, _size);
        _take = _pool.TryGetNextFrame;
        _session = _pool.CreateCaptureSession(_item);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            _session.IsCursorCaptureEnabled = false;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100))
        {
            _session.IncludeSecondaryWindows = false;
            _session.MinUpdateInterval = TimeSpan.FromSeconds(1.0 / _preset.FramesPerSecond);
        }
        // Preserve Windows' capture indicator and use only the explicitly validated HWND.
        _session.StartCapture();
    }

    public DesktopCaptureState Validate()
    {
        if (Volatile.Read(ref _closed) != 0)
            return DesktopCaptureState.Closed;
        var state = DesktopWindowCatalog.CheckWindow(_window);
        if (state != DesktopCaptureState.Waiting)
            return state;
        return DesktopWindowCatalog.Monitor(_window) != _monitor || !_graphics!.IsCurrent
            ? DesktopCaptureState.GraphicsChanged : DesktopCaptureState.Waiting;
    }

    public DesktopSample? ReadLatest()
    {
        try
        {
            SizeInt32 nextSize;
            using (var frame = DesktopCaptureQueue.Latest(_take!))
            {
                if (frame is null)
                    return null;

                nextSize = frame.ContentSize;
                CheckSize(nextSize);
                if (nextSize.Width == _size.Width && nextSize.Height == _size.Height)
                {
                    using var surface = frame.Surface;
                    using var texture = DesktopCaptureInterop.UnwrapSurface(surface);
                    if (texture.Description.Width < nextSize.Width || texture.Description.Height < nextSize.Height)
                        return new(DesktopCaptureState.Failed);
                    if (_image is null)
                    {
                        _image = Device.CreateTexture2D(Format.B8G8R8A8_UNorm, (uint)_size.Width, (uint)_size.Height,
                            bindFlags: BindFlags.ShaderResource);
                        _imageView = Device.CreateShaderResourceView(_image);
                    }
                    Context.CopySubresourceRegion(_image, 0, 0, 0, 0, texture, 0,
                        new Box(0, 0, 0, _size.Width, _size.Height, 1));

                    var pixelBytes = _memory?.Bytes ?? EstimateBytes(_size, _preset, true);
                    return new(DesktopCaptureState.Viewing, _size.Width, _size.Height, (int)((pixelBytes + 1048575) / 1048576));
                }
            }

            ReleaseImage();
            var requested = EstimateBytes(nextSize, _preset, false);
            // Reserve both sets of pool buffers while WGC replaces its old allocations.
            var oldPool = DesktopCaptureQueue.Capacity * DesktopTextureBudget.TextureBytes(_size.Width, _size.Height);
            if (_memory?.TrySet(checked(requested + oldPool)) == false)
                return new(DesktopCaptureState.ResourceLimited);
            _pool!.Recreate(_graphics!.CaptureDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, DesktopCaptureQueue.Capacity, nextSize);
            _size = nextSize;
            _memory?.TrySet(requested);
            return new(DesktopCaptureState.Waiting);
        }
        catch (Exception ex) when (DesktopGraphicsError.Classify(ex) is { } state)
        {
            return new(state);
        }
    }

    public void UploadChrome(byte[] pixels)
    {
        _canvas ??= NewCanvas();
        _canvas.UploadChrome(pixels);
    }

    public DesktopPreset Configure(DesktopPreset preset, Action clear)
    {
        if (_preset == preset)
            return _preset;
        if (_preset.CanvasWidth != preset.CanvasWidth || _preset.CanvasHeight != preset.CanvasHeight)
        {
            if (_memory?.TrySet(EstimateBytes(_size, preset, false)) == false)
                preset = _preset with { FramesPerSecond = preset.FramesPerSecond };
            else
            {
                clear();
                _canvas?.Dispose();
                _canvas = null;
            }
        }
        if (preset.FramesPerSecond != _preset.FramesPerSecond && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 26100))
            _session!.MinUpdateInterval = TimeSpan.FromSeconds(1.0 / preset.FramesPerSecond);
        _preset = preset;
        return _preset;
    }

    public nint Compose(DesktopRect image, DesktopPoint? pointer, bool floating = false)
    {
        if (_imageView is null)
            return 0;
        _canvas ??= NewCanvas();
        var texture = _canvas.Render(_imageView, image, pointer, floating);
        Context.Flush(); // Make writes to the shared texture visible before the compositor reads it.
        return texture;
    }

    private DesktopGpuCanvas NewCanvas() => new(Device, Context, _graphics!.Pipeline, _preset);

    private static long EstimateBytes(SizeInt32 source, DesktopPreset preset, bool chrome) =>
        DesktopTextureBudget.TextureBytes(source.Width, source.Height) * (DesktopCaptureQueue.Capacity + 1)
        + DesktopTextureBudget.TextureBytes(preset.CanvasWidth, preset.CanvasHeight)
        + (chrome ? DesktopTextureBudget.TextureBytes(DashboardLayout.Width, DashboardLayout.Height) : 0);

    public void Dispose()
    {
        var item = _item;
        _item = null;
        _take = null;
        try
        {
            if (item is not null)
                item.Closed -= OnClosed;
        }
        catch (Exception ex) when (DesktopGraphicsError.Classify(ex) is not null) { }
        finally
        {
            ReleaseCapture();
        }
    }

    private void ReleaseCapture()
    {
        CloseWinRt(ref _session);
        CloseWinRt(ref _pool);
        _canvas?.Dispose();
        _canvas = null;
        ReleaseImage();
        _memory?.Dispose();
        _memory = null;
        if (_ownsGraphics)
            _graphics?.Dispose();
        _graphics = null;
    }

    private static void CloseWinRt<T>(ref T? value) where T : class, IDisposable
    {
        var resource = value;
        value = null;
        try { resource?.Dispose(); }
        catch (Exception ex) when (DesktopGraphicsError.Classify(ex) is not null) { }
    }

    private void ReleaseImage()
    {
        _imageView?.Dispose();
        _imageView = null;
        _image?.Dispose();
        _image = null;
    }

    private void OnClosed(GraphicsCaptureItem sender, object args) => Interlocked.Exchange(ref _closed, 1);

    private static void CheckSize(SizeInt32 size)
    {
        if (!DesktopReport.FitsSource(size.Width, size.Height))
            throw new DesktopCaptureException(DesktopCaptureState.TooLarge);
    }

    private static void EnsureEligible(DesktopWindowKey window)
    {
        var state = DesktopWindowCatalog.Revalidate(window);
        if (state != DesktopCaptureState.Waiting)
            throw new DesktopCaptureException(state);
    }

}

internal static class DesktopGraphicsError
{
    public static DesktopCaptureState? Classify(Exception ex) => ex switch
    {
        DesktopCaptureException capture => capture.State,
        DllNotFoundException or EntryPointNotFoundException or PlatformNotSupportedException => DesktopCaptureState.Unsupported,
        _ when unchecked((uint)ex.HResult) is 0x887a0005 or 0x887a0006 or 0x887a0007 or 0x887a0020 =>
            DesktopCaptureState.GraphicsChanged,
        UnauthorizedAccessException => DesktopCaptureState.Restricted,
        COMException or SharpGenException or InvalidOperationException or ArgumentException => DesktopCaptureState.Failed,
        _ => null
    };
}

[SupportedOSPlatform("windows10.0.18362")]
internal static class DesktopCaptureInterop
{
    private static readonly Guid CaptureItemInterop = new("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
    private static readonly Guid CaptureItem = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");
    private static readonly Guid DxgiInterfaceAccess = new("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");

    public static unsafe GraphicsCaptureItem ForWindow(nint window)
    {
        using var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem", CaptureItemInterop);
        // First IUnknown-derived method in IGraphicsCaptureItemInterop.
        var create = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)(*(nint**)factory.ThisPtr)[3];
        var id = CaptureItem;
        nint item;
        Marshal.ThrowExceptionForHR(create(factory.ThisPtr, window, &id, &item));
        try { return GraphicsCaptureItem.FromAbi(item); }
        finally { Marshal.Release(item); }
    }

    public static IDirect3DDevice WrapDevice(ID3D11Device device)
    {
        using var dxgi = device.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out var inspectable));
        try { return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
        finally { Marshal.Release(inspectable); }
    }

    public static unsafe ID3D11Texture2D UnwrapSurface(IDirect3DSurface surface)
    {
        using var inspectable = MarshalInterface<IDirect3DSurface>.CreateMarshaler(surface);
        using var access = inspectable.As(DxgiInterfaceAccess);
        // First IUnknown-derived method in IDirect3DDxgiInterfaceAccess.
        var get = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)(*(nint**)access.ThisPtr)[3];
        var id = typeof(ID3D11Texture2D).GUID;
        nint texture;
        Marshal.ThrowExceptionForHR(get(access.ThisPtr, &id, &texture));
        return new(texture);
    }

    [DllImport("d3d11.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgiDevice, out nint graphicsDevice);
}
