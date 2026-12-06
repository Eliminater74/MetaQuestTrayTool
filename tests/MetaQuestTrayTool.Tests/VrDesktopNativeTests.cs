using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MetaQuestTrayTool.Bridge.Dashboard;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Overlay;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Box = Vortice.Mathematics.Box;
using Xunit.Abstractions;
using WindowCatalog = MetaQuestTrayTool.Services.VrDesktop.DesktopWindowCatalog;

namespace MetaQuestTrayTool.Tests;

public sealed class NativeDesktopFactAttribute : FactAttribute
{
    public NativeDesktopFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("PUREFUSION_TEST_NATIVE_DESKTOP") != "1")
            Skip = "Opt-in native Windows capture fixture. Set PUREFUSION_TEST_NATIVE_DESKTOP=1 on an interactive desktop.";
    }
}

[Collection("Native VR Desktop")]
public sealed class VrDesktopNativeTests(ITestOutputHelper output)
{
    [NativeDesktopFact]
    public void NativeWindowCaptureCompositesPixelsReusesTexturesAndReleasesOnMinimize()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            throw new PlatformNotSupportedException("Windows Graphics Capture requires Windows 10 version 1903.");
        RunNative();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0.18362")]
    private void RunNative()
    {
        Assert.False(BridgeTokenInspector.CurrentProcess().Elevated);
        using var fixture = new TestWindow();
        var selected = Assert.Single(WindowCatalog.Enumerate(), target => target.Title == fixture.Title);
        Assert.True(selected.Eligible);

        fixture.Protect(true);
        Assert.Equal(DesktopCaptureState.Restricted, WindowCatalog.Revalidate(selected.Key));
        Assert.Equal(DesktopCaptureState.Restricted, Assert.Throws<DesktopCaptureException>(
            () => WindowsDesktopSession.Open(selected.Key, DesktopPreset.For(DesktopQuality.Low), null)).State);
        fixture.Protect(false);

        using var session = WindowsDesktopSession.Open(selected.Key, DesktopPreset.For(DesktopQuality.Low), null);
        var first = WaitForFrame(session);
        Assert.InRange(first.Width, 240, 1000);
        Assert.InRange(first.Height, 150, 700);

        var imageTexture = session.ImageTexture;
        var chrome = new byte[DashboardLayout.Width * DashboardLayout.Height * 4];
        session.UploadChrome(chrome);
        var fitted = DesktopGeometry.Fit(DashboardLayout.DesktopPanel, first.Width, first.Height, 1);
        Assert.NotEqual(0, session.Compose(fitted, null));
        var canvas = session.CanvasTexture;
        AssertFixturePixel(session, 480, 270);

        fixture.StartAnimation();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var cpu = process.TotalProcessorTime;
        var privateBytes = process.PrivateMemorySize64;
        var clock = Stopwatch.StartNew();
        var frames = 0;
        while (clock.Elapsed < TimeSpan.FromSeconds(2.5))
        {
            if (session.ReadLatest() is { State: DesktopCaptureState.Viewing })
            {
                Assert.Equal(imageTexture, session.ImageTexture);
                Assert.Equal(canvas, session.Compose(fitted, null));
                frames++;
            }
            Thread.Sleep(20);
        }
        process.Refresh();
        Assert.InRange(frames, 5, 50);
        output.WriteLine($"Active native Low fixture: {frames / clock.Elapsed.TotalSeconds:0.0} FPS; "
            + $"{(process.TotalProcessorTime - cpu).TotalMilliseconds / clock.Elapsed.TotalMilliseconds * 100:0.0}% of one logical CPU; "
            + $"{(process.PrivateMemorySize64 - privateBytes) / 1048576.0:+0.00;-0.00;0.00} MiB test-process private bytes delta; "
            + $"~{first.TextureMiB} MiB nominal capture and display texture data.");

        fixture.Resize();
        var resized = WaitForFrame(session, sample => sample.Width > first.Width && sample.Height > first.Height);
        Assert.True(resized.Width > first.Width && resized.Height > first.Height);
        Assert.Equal(canvas, session.Compose(DesktopGeometry.Fit(DashboardLayout.DesktopPanel, resized.Width, resized.Height, 1), null));

        fixture.Minimize();
        Assert.Equal(DesktopCaptureState.Minimized, session.Validate());
        session.Dispose();
        Assert.Equal(0, session.ImageTexture);
        Assert.Equal(0, session.CanvasTexture);

        fixture.Restore();
        using var closes = WindowsDesktopSession.Open(selected.Key, DesktopPreset.For(DesktopQuality.Low), null);
        WaitForFrame(closes);
        fixture.Close();
        Assert.True(SpinWait.SpinUntil(() => closes.Validate() == DesktopCaptureState.Closed, TimeSpan.FromSeconds(2)));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0.18362")]
    private static DesktopSample WaitForFrame(WindowsDesktopSession session, Func<DesktopSample, bool>? condition = null)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(5))
        {
            Assert.Equal(DesktopCaptureState.Waiting, session.Validate());
            if (session.ReadLatest() is { } sample)
            {
                Assert.Contains(sample.State, new[] { DesktopCaptureState.Waiting, DesktopCaptureState.Viewing });
                if (sample.State == DesktopCaptureState.Viewing && (condition?.Invoke(sample) ?? true))
                    return sample;
            }
            Thread.Sleep(20);
        }
        throw new TimeoutException("The generated WGC fixture did not deliver a usable frame.");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0.18362")]
    private static void AssertFixturePixel(WindowsDesktopSession session, int x, int y)
    {
        Marshal.AddRef(session.CanvasTexture);
        using var composed = new ID3D11Texture2D(session.CanvasTexture);
        using var staging = session.Device.CreateTexture2D(Format.R8G8B8A8_UNorm, 1, 1,
            bindFlags: BindFlags.None, usage: ResourceUsage.Staging, cpuAccessFlags: CpuAccessFlags.Read);
        session.Context.CopySubresourceRegion(staging, 0, 0, 0, 0, composed, 0, new Box(x, y, 0, x + 1, y + 1, 1));
        var pixel = session.Context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            Assert.InRange((int)Marshal.ReadByte(pixel.DataPointer, 0), 155, 190);
            Assert.InRange((int)Marshal.ReadByte(pixel.DataPointer, 1), 48, 80);
            Assert.InRange((int)Marshal.ReadByte(pixel.DataPointer, 2), 24, 57);
            Assert.Equal(255, Marshal.ReadByte(pixel.DataPointer, 3));
        }
        finally { session.Context.Unmap(staging, 0); }
    }

    private sealed class TestWindow : IDisposable
    {
        private readonly Thread _thread;
        private readonly Dispatcher _dispatcher;
        private readonly Window _window;
        private DispatcherTimer? _timer;
        private bool _closed;
        public string Title { get; } = $"PureFusion VR generated color fixture {Guid.NewGuid():N}";

        public TestWindow()
        {
            var ready = new TaskCompletionSource<Window>();
            _thread = new Thread(() =>
            {
                try
                {
                    var window = new Window
                    {
                        Title = Title, ShowActivated = false, Width = 320, Height = 220,
                        WindowStartupLocation = WindowStartupLocation.CenterScreen,
                        Background = new SolidColorBrush(Color.FromRgb(173, 64, 41))
                    };
                    window.Show();
                    ready.SetResult(window);
                    Dispatcher.Run();
                }
                catch (Exception ex) { ready.TrySetException(ex); }
            }) { IsBackground = true };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            _window = ready.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            _dispatcher = _window.Dispatcher;
        }

        public void Protect(bool enabled) => _dispatcher.Invoke(() =>
            Assert.True(SetWindowDisplayAffinity(new WindowInteropHelper(_window).Handle, enabled ? 0x11u : 0)));

        public void StartAnimation() => _dispatcher.Invoke(() =>
        {
            var index = 0;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            _timer.Tick += (_, _) => _window.Background = new SolidColorBrush(Color.FromRgb((byte)(160 + index++ % 30), 64, 41));
            _timer.Start();
        });

        public void Resize() => _dispatcher.Invoke(() => { _window.Width += 80; _window.Height += 60; });
        public void Minimize() => _dispatcher.Invoke(() => _window.WindowState = WindowState.Minimized);
        public void Restore() => _dispatcher.Invoke(() => _window.WindowState = WindowState.Normal);

        public void Close() => _dispatcher.Invoke(() =>
        {
            if (_closed)
                return;
            _closed = true;
            _timer?.Stop();
            _window.Close();
        });

        public void Dispose()
        {
            Close();
            _dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
            _thread.Join(TimeSpan.FromSeconds(5));
        }

        [DllImport("user32.dll")]
        private static extern bool SetWindowDisplayAffinity(nint window, uint affinity);
    }
}

[CollectionDefinition("Native VR Desktop", DisableParallelization = true)]
public sealed class NativeVrDesktopCollection;
