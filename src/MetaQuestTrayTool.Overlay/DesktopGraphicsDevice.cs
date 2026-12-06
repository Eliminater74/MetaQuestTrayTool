#nullable enable
using System.Runtime.Versioning;
using MetaQuestTrayTool.Bridge.Dashboard;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.DirectX.Direct3D11;

namespace MetaQuestTrayTool.Overlay;

/// <summary>Device, immediate context and reusable shaders belong to the workspace, not its capture panels.</summary>
[SupportedOSPlatform("windows10.0.18362")]
internal sealed class DesktopGraphicsDevice : IDisposable
{
    private IDXGIFactory1? _factory;
    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private IDirect3DDevice? _captureDevice;
    private IDXGIAdapter3? _memoryAdapter;
    private DesktopGpuPipeline? _pipeline;

    public ID3D11Device Device => _device!;
    public ID3D11DeviceContext Context => _context!;
    public IDirect3DDevice CaptureDevice => _captureDevice!;
    public bool IsCurrent => _factory?.IsCurrent == true && _device?.DeviceRemovedReason.Success == true;
    public DesktopGpuPipeline Pipeline => _pipeline ??= new(Device);

    public static DesktopGraphicsDevice Create(int? adapterIndex)
    {
        var graphics = new DesktopGraphicsDevice();
        try
        {
            graphics.Initialize(adapterIndex);
            return graphics;
        }
        catch
        {
            graphics.Dispose();
            throw;
        }
    }

    private void Initialize(int? adapterIndex)
    {
        _factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        IDXGIAdapter1? adapter = null;
        if (adapterIndex is { } index && (index < 0 || _factory.EnumAdapters1((uint)index, out adapter).Failure))
            throw new DesktopCaptureException(DesktopCaptureState.GraphicsChanged);

        using (adapter)
        {
            D3D11.D3D11CreateDevice(adapter, adapter is null ? DriverType.Hardware : DriverType.Unknown,
                DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0],
                out _device, out _context).CheckError();
        }
        using (var threading = _context!.QueryInterface<ID3D11Multithread>())
            threading.SetMultithreadProtected(true);
        _captureDevice = DesktopCaptureInterop.WrapDevice(Device);
        using var dxgi = Device.QueryInterface<IDXGIDevice>();
        using var hardware = dxgi.GetAdapter();
        _memoryAdapter = hardware.QueryInterfaceOrNull<IDXGIAdapter3>();
    }

    public QueryVideoMemoryInfo? LocalMemory()
    {
        try { return _memoryAdapter?.QueryVideoMemoryInfo(0, MemorySegmentGroup.Local); }
        catch (Exception ex) when (DesktopGraphicsError.Classify(ex) is not null) { return null; }
    }

    public void Dispose()
    {
        _context?.ClearState();
        _pipeline?.Dispose();
        _pipeline = null;
        try { _captureDevice?.Dispose(); }
        catch (Exception ex) when (DesktopGraphicsError.Classify(ex) is not null) { }
        finally
        {
            _captureDevice = null;
            _memoryAdapter?.Dispose();
            _memoryAdapter = null;
            _context?.Dispose();
            _context = null;
            _device?.Dispose();
            _device = null;
            _factory?.Dispose();
            _factory = null;
        }
    }
}
