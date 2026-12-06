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

    [NativeDesktopFact]
    public void GeneratedWorkspaceMeasuresOneThroughFourWindowsOnOneDevice()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            throw new PlatformNotSupportedException("Windows Graphics Capture requires Windows 10 version 1903.");
        MeasureWorkspace();
    }

    [NativeDesktopFact]
    public void Generated4KAndWindowSizedTexturesComposeOnOneDevice()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            throw new PlatformNotSupportedException("The shared graphics fixture requires Windows 10 version 1903.");
        MeasureGeneratedMonitorPath();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0.18362")]
    private void MeasureGeneratedMonitorPath()
    {
        // Only render generated GPU textures. Never open native monitor capture on the test desktop.
        const int width = 3840;
        const int height = 2160;
        var preset = DesktopPreset.For(DesktopQuality.Balanced);
        var profile = DesktopWorkspacePerformance.For(DesktopWorkspacePreset.Balanced);
        var budget = new DesktopTextureBudget(profile.MemoryMiB * 1048576L);
        using var device = DesktopGraphicsDevice.Create(null);
        const int windowWidth = 1280;
        const int windowHeight = 720;
        using var windowReservation = budget.CreateLease();
        Assert.True(windowReservation.TrySet(DesktopTextureBudget.EstimateCapture(windowWidth, windowHeight,
            windowWidth, windowHeight, preset)));
        using var generatedWindow = device.Device.CreateTexture2D(Format.B8G8R8A8_UNorm, windowWidth, windowHeight,
            bindFlags: BindFlags.RenderTarget);
        using var generatedWindowView = device.Device.CreateRenderTargetView(generatedWindow);
        using var windowFrame = new DesktopMonitorFrame(device.Device, device.Context, device.Pipeline, windowWidth, windowHeight,
            shaderSampleable: false);
        using var windowCanvas = new DesktopGpuCanvas(device.Device, device.Context, device.Pipeline, preset);
        var windowFit = OpenVrFloatingDesktop.Fit(windowWidth, windowHeight, new());
        device.Context.ClearRenderTargetView(generatedWindowView, new Vortice.Mathematics.Color4(.25f, .5f, .125f, 1));
        using var monitorReservation = budget.CreateLease();
        var size = DesktopMonitorFrame.ImageSize(width, height, shaderSampleable: true);
        var worstCase = DesktopTextureBudget.EstimateCapture(width, height, width, height, preset);
        var scaledReservation = DesktopTextureBudget.EstimateCapture(width, height, size.Width, size.Height, preset);
        Assert.True(monitorReservation.TrySet(worstCase));
        Assert.True(monitorReservation.TrySet(scaledReservation));
        Assert.True(scaledReservation < worstCase);
        using var sourceA = device.Device.CreateTexture2D(Format.B8G8R8A8_UNorm, width, height,
            bindFlags: BindFlags.RenderTarget | BindFlags.ShaderResource);
        using var sourceB = device.Device.CreateTexture2D(Format.B8G8R8A8_UNorm, width, height,
            bindFlags: BindFlags.RenderTarget | BindFlags.ShaderResource);
        using var sourceAView = device.Device.CreateRenderTargetView(sourceA);
        using var sourceBView = device.Device.CreateRenderTargetView(sourceB);
        using var frame = new DesktopMonitorFrame(device.Device, device.Context, device.Pipeline, width, height, shaderSampleable: true);
        using var canvas = new DesktopGpuCanvas(device.Device, device.Context, device.Pipeline, preset);
        device.Context.ClearRenderTargetView(sourceAView, new Vortice.Mathematics.Color4(.75f, .25f, .125f, 1));
        device.Context.ClearRenderTargetView(sourceBView, new Vortice.Mathematics.Color4(.125f, .25f, .75f, 1));
        var fit = OpenVrFloatingDesktop.Fit(width, height, new());
        frame.Store(sourceA);
        Assert.Equal(canvas.Texture, canvas.Render(frame.View, fit, null, true));
        Assert.Equal((1536, 864), (frame.Width, frame.Height));
        var outputTexture = canvas.Texture;
        var intermediate = frame.Texture;
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var cpu = process.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        var frames = 0;
        while (clock.ElapsedMilliseconds < 1500)
        {
            frame.Store(frames % 2 == 0 ? sourceA : sourceB);
            Assert.Equal(outputTexture, canvas.Render(frame.View, fit, null, true));
            windowFrame.Store(generatedWindow);
            Assert.Equal(windowCanvas.Texture, windowCanvas.Render(windowFrame.View, windowFit, null, true));
            frames++;
            device.Context.Flush();
            Thread.Sleep(50);
        }
        clock.Stop();
        process.Refresh();
        Assert.InRange(frames, 8, 31);
        Assert.Equal(intermediate, frame.Texture);
        var dxgi = device.LocalMemory();
        output.WriteLine($"Generated 3840x2160 textures downscaled to {frame.Width}x{frame.Height} and composed at "
            + $"{frames / clock.Elapsed.TotalSeconds:0.0} FPS alongside a generated {windowWidth}x{windowHeight} source using GPU copy. "
            + $"Mixed reservations {budget.UsedBytes / 1048576d:0.0} MiB; "
            + $"conservative versus sampleable monitor path {worstCase / 1048576d:0.0}/{scaledReservation / 1048576d:0.0} MiB. "
            + $"{(process.TotalProcessorTime - cpu).TotalMilliseconds / clock.Elapsed.TotalMilliseconds * 100:0.0}% of one logical CPU; "
            + (dxgi is { } memory ? $"DXGI local process usage {memory.CurrentUsage / 1048576d:0.0} MiB." : "DXGI local usage unavailable."));

        // Read back only one pixel from the generated texture to verify the GPU output, outside the timing loop.
        frame.Store(sourceA);
        Assert.Equal(outputTexture, canvas.Render(frame.View, fit, null, true));
        var color = ReadCanvasPixel(device.Device, device.Context, outputTexture, preset.CanvasWidth / 2, preset.CanvasHeight / 2);
        Assert.InRange(color.Red, 189, 193);
        Assert.InRange(color.Green, 62, 66);
        Assert.InRange(color.Blue, 30, 34);
        var windowColor = ReadCanvasPixel(device.Device, device.Context, windowCanvas.Texture,
            preset.CanvasWidth / 2, preset.CanvasHeight / 2);
        Assert.InRange(windowColor.Red, 62, 66);
        Assert.InRange(windowColor.Green, 126, 130);
        Assert.InRange(windowColor.Blue, 30, 34);
        windowReservation.Dispose();
        monitorReservation.Dispose();
        Assert.Equal(0, budget.UsedBytes);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows10.0.18362")]
    private void MeasureWorkspace()
    {
        Assert.False(BridgeTokenInspector.CurrentProcess().Elevated);
        var windows = new List<TestWindow>();
        var targets = new List<DesktopWindowKey>();
        var captures = new List<WindowsDesktopSession>();
        var options = new DesktopWorkspaceOptions(Preset: DesktopWorkspacePreset.Balanced);
        var profile = DesktopWorkspacePerformance.For(options.Preset);
        var budget = new DesktopTextureBudget(profile.MemoryMiB * 1048576L);
        using var device = DesktopGraphicsDevice.Create(null);
        using var process = Process.GetCurrentProcess();
        try
        {
            for (var count = 1; count <= 4; count++)
            {
                var fixture = new TestWindow(count - 1);
                windows.Add(fixture);
                fixture.StartAnimation();
                var target = Assert.Single(WindowCatalog.Enumerate(), candidate => candidate.Title == fixture.Title);
                Assert.True(target.Eligible);
                targets.Add(target.Key);

                var schedule = DesktopWorkspacePerformance.Plan(options, Enumerable.Repeat(DesktopQuality.Balanced, count).ToArray(), false);
                captures.Add(WindowsDesktopSession.OpenShared(target.Key, schedule[^1], () => device, budget));
                for (var i = 0; i < count; i++)
                {
                    captures[i].Configure(schedule[i], () => { });
                    _ = WaitForFrame(captures[i]);
                    Assert.Same(device.Device, captures[i].Device);
                    Assert.Same(device.Context, captures[i].Context);
                }

                process.Refresh();
                var cpu = process.TotalProcessorTime;
                var clock = Stopwatch.StartNew();
                var frames = new int[count];
                var pacing = new DesktopFramePacer[count];
                var limiter = new WorkspaceFrameLimiter();
                while (clock.ElapsedMilliseconds < 1500)
                {
                    var now = clock.ElapsedMilliseconds;
                    limiter.Update(now, profile.AggregateFps);
                    for (var i = 0; i < count; i++)
                    {
                        if (now < pacing[i].Due || !limiter.Take())
                            continue;
                        pacing[i].Advance(now, schedule[i].FramesPerSecond);
                        var capture = captures[i];
                        if (capture.ReadLatest() is not { State: DesktopCaptureState.Viewing } sample)
                            continue;
                        var rect = OpenVrFloatingDesktop.Fit(sample.Width, sample.Height, new());
                        Assert.NotEqual(0, capture.Compose(rect, null, true));
                        frames[i]++;
                    }
                    Thread.Sleep(10);
                }
                process.Refresh();
                Assert.All(frames, value => Assert.InRange(value, 3, 50));
                Assert.Equal(count, captures.Select(c => c.CanvasTexture).Distinct().Count());
                Assert.InRange(budget.UsedBytes, count * 1048576L, budget.CapacityBytes);
                var dxgi = device.LocalMemory();
                output.WriteLine($"Native {count} panel(s): per-panel capture/composition FPS "
                    + $"{string.Join(", ", frames.Select(f => (f / clock.Elapsed.TotalSeconds).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)))}; "
                    + $"{budget.UsedBytes / 1048576d:0.0} MiB estimated textures; "
                    + $"{(process.TotalProcessorTime - cpu).TotalMilliseconds / clock.Elapsed.TotalMilliseconds * 100:0.0}% of one logical CPU; "
                    + (dxgi is { } memory ? $"DXGI local process usage {memory.CurrentUsage / 1048576d:0.0} MiB." : "DXGI local usage unavailable."));
            }

            var original = WaitForFrame(captures[0]);
            windows[0].Resize();
            var resized = WaitForFrame(captures[0], sample => sample.Width > original.Width && sample.Height > original.Height);
            Assert.NotEqual(0, captures[0].Compose(OpenVrFloatingDesktop.Fit(resized.Width, resized.Height, new()), null, true));
            windows[0].Minimize();
            Assert.Equal(DesktopCaptureState.Minimized, captures[0].Validate());
            var total = budget.UsedBytes;
            captures[0].Dispose();
            Assert.True(budget.UsedBytes < total);
            Assert.Equal(0, captures[0].CanvasTexture);
            for (var i = 1; i < captures.Count; i++)
                Assert.NotEqual(0, WaitForFrame(captures[i]).Width);
            foreach (var capture in captures)
                capture.Dispose();
            Assert.Equal(0, budget.UsedBytes);
            Assert.True(device.IsCurrent);

            for (var cycle = 0; cycle < 3; cycle++)
            {
                var capture = WindowsDesktopSession.OpenShared(targets[1], DesktopPreset.For(DesktopQuality.Low), () => device, budget);
                try { _ = WaitForFrame(capture); }
                finally { capture.Dispose(); }
                Assert.Equal(0, budget.UsedBytes);
            }
        }
        finally
        {
            foreach (var capture in captures)
                capture.Dispose();
            foreach (var fixture in windows)
                fixture.Dispose();
        }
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
        var color = ReadCanvasPixel(session.Device, session.Context, session.CanvasTexture, x, y);
        Assert.InRange(color.Red, 155, 190);
        Assert.InRange(color.Green, 48, 80);
        Assert.InRange(color.Blue, 24, 57);
        Assert.Equal(255, color.Alpha);
    }

    private static (int Red, int Green, int Blue, int Alpha) ReadCanvasPixel(ID3D11Device device,
        ID3D11DeviceContext context, nint texture, int x, int y)
    {
        Marshal.AddRef(texture);
        using var composed = new ID3D11Texture2D(texture);
        using var staging = device.CreateTexture2D(Format.R8G8B8A8_UNorm, 1, 1,
            bindFlags: BindFlags.None, usage: ResourceUsage.Staging, cpuAccessFlags: CpuAccessFlags.Read);
        context.CopySubresourceRegion(staging, 0, 0, 0, 0, composed, 0, new Box(x, y, 0, x + 1, y + 1, 1));
        var pixel = context.Map(staging, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            return (Marshal.ReadByte(pixel.DataPointer, 0), Marshal.ReadByte(pixel.DataPointer, 1),
                Marshal.ReadByte(pixel.DataPointer, 2), Marshal.ReadByte(pixel.DataPointer, 3));
        }
        finally { context.Unmap(staging, 0); }
    }

    private sealed class TestWindow : IDisposable
    {
        private readonly Thread _thread;
        private readonly Dispatcher _dispatcher;
        private readonly Window _window;
        private DispatcherTimer? _timer;
        private bool _closed;
        public string Title { get; } = $"PureFusion VR generated color fixture {Guid.NewGuid():N}";

        public TestWindow(int? position = null)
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
                    if (position is { } index)
                    {
                        window.WindowStartupLocation = WindowStartupLocation.Manual;
                        window.Left = 35 + index * 140;
                        window.Top = 40 + index * 48;
                    }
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
