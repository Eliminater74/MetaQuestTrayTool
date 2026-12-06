#nullable enable
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using MetaQuestTrayTool.Bridge.Dashboard;
using Valve.VR;

namespace MetaQuestTrayTool.Overlay;

internal sealed partial class OpenVrDashboardSession : IDisposable
{
    private const string Key = "metaquesttraytool.performance";
    private static readonly uint EventSize = (uint)Marshal.SizeOf<VREvent_t>();
    private static readonly uint TimingSize = (uint)Marshal.SizeOf<Compositor_FrameTiming>();
    private static readonly uint StatsSize = (uint)Marshal.SizeOf<Compositor_CumulativeStats>();
    private static IntPtr _openVrLibrary;
    private static string? _lastAttachError;

    private readonly Process _server;
    private readonly CVRSystem _system;
    private readonly CVROverlay _overlay;
    private readonly ulong _main;
    private readonly ulong _thumbnail;
    private readonly DashboardSurface _surface = new();
    private readonly Action<byte[]> _submit;
    private readonly DesktopPlayer _desktop;
    private readonly string? _runtimeVersion;
    private readonly StringBuilder _sceneKey = new(128);
    private DashboardView _view = new();
    private Compositor_FrameTiming[]? _timings;
    private FrameTimingCollector? _forwarder;
    private bool _startsNewCapture = true;
    private long _statusDue;
    private long _timingDue;
    private long _textureRetryAt;
    private long _lastFreshFrame;
    private uint _frameIndex;
    private double _frameTime;
    private bool _overlayValid = true;
    private bool _inputAvailable;
    private bool _capturePaused;
    private Guid _desktopVisit;
    private bool _chromeChanged;
    private bool _desktopFramePending;
    private OpenVrFloatingDesktop? _floating;
    private (float X, float Y)? _lastDesktopPointer;
    private DesktopFramePacer _desktopPresentationPacer;

    static OpenVrDashboardSession()
    {
        NativeLibrary.SetDllImportResolver(typeof(OpenVR).Assembly,
            (name, _, _) => name == "openvr_api" ? _openVrLibrary : IntPtr.Zero);
    }

    private OpenVrDashboardSession(Process server, CVRSystem system, CVROverlay overlay, ulong main, ulong thumbnail)
    {
        _server = server;
        _system = system;
        _overlay = overlay;
        _main = main;
        _thumbnail = thumbnail;
        _submit = SubmitMain;
        _desktop = new(OpenDesktop, ClearDesktopTexture);
        _runtimeVersion = system.GetRuntimeVersion()?.Trim();
    }

    public static OpenVrDashboardSession? TryConnect()
    {
        var server = OverlayInteraction.FindRunningSteamVr();
        if (server is null)
            return null;

        var initialized = false;
        var attached = false;
        OpenVrDashboardSession? session = null;
        try
        {
            if (_openVrLibrary == IntPtr.Zero)
            {
                var path = OverlayInteraction.FindSteamVrApi(server);
                if (path is null || !NativeLibrary.TryLoad(path, out _openVrLibrary))
                    return ReportAttachFailure("SteamVR openvr_api.dll could not be loaded.");
            }

            // Background mode also refuses to start SteamVR if the checked process exits before Init.
            if (server.HasExited)
                return null;

            var error = EVRInitError.None;
            var system = OpenVR.Init(ref error, EVRApplicationType.VRApplication_Background);
            initialized = error == EVRInitError.None;
            if (!initialized || system is null || OpenVR.Overlay is not { } overlay)
                return ReportAttachFailure("OpenVR initialization / IVROverlay_027 failed: " + error);

            ulong main = 0;
            ulong thumbnail = 0;
            var created = overlay.CreateDashboardOverlay(Key, "PureFusion VR", ref main, ref thumbnail);
            if (created != EVROverlayError.None)
                return ReportAttachFailure("CreateDashboardOverlay failed: " + created);

            session = new OpenVrDashboardSession(server, system, overlay, main, thumbnail);
            session.ConfigureOverlay();
            attached = true;
            _lastAttachError = null;
            Console.Error.WriteLine("overlay: PureFusion VR tab registered with IVROverlay_027.");
            return session;
        }
        finally
        {
            if (!attached)
            {
                if (session is not null)
                    session.Dispose();
                else
                {
                    try
                    {
                        if (initialized)
                            OpenVR.Shutdown();
                    }
                    finally
                    {
                        server.Dispose();
                    }
                }
            }
        }
    }

    private static OpenVrDashboardSession? ReportAttachFailure(string message)
    {
        if (_lastAttachError != message)
            Console.Error.WriteLine("overlay: " + message);
        _lastAttachError = message;
        return null;
    }

    private void ConfigureOverlay()
    {
        var scale = new HmdVector2_t { v0 = DashboardLayout.Width, v1 = DashboardLayout.Height };
        var mouseScale = _overlay.SetOverlayMouseScale(_main, ref scale);
        var input = _overlay.SetOverlayInputMethod(_main, VROverlayInputMethod.Mouse);
        _inputAvailable = mouseScale == EVROverlayError.None && input == EVROverlayError.None;
        if (!_inputAvailable)
            Console.Error.WriteLine($"overlay: dashboard input unavailable (scale {mouseScale}, input {input}).");

        _overlay.SetOverlayWidthInMeters(_main, 1.65f);
        _overlay.SetOverlayFlag(_main, VROverlayFlags.SendVRDiscreteScrollEvents, true);
        _overlay.SetOverlayFlag(_main, VROverlayFlags.MultiCursor, true);
        if (_thumbnail != 0)
        {
            var result = Submit(_thumbnail, DashboardSurface.CreateThumbnail(), 64, 64);
            if (result != EVROverlayError.None)
                Console.Error.WriteLine("overlay: thumbnail submission failed: " + result);
        }
    }

    public bool Tick(DashboardState state, DashboardPipePump pipe, long now)
    {
        if (!_overlayValid || _server.HasExited || !PollSystem(state))
            return false;

        var wasActive = state.Active;
        state.SetActive(_overlay.IsDashboardVisible() && _overlay.IsActiveDashboardOverlay(_main));
        if (wasActive && !state.Active)
        {
            _overlay.ClearOverlayTexture(_main);
            _surface.Dispose();
            _view = new();
        }

        if (!wasActive && state.Active)
            _statusDue = now;

        if (now >= _statusDue)
        {
            var applications = OpenVR.Applications;
            var scene = applications?.GetSceneApplicationState();
            var (game, sceneState) = ReadSteamScene(applications, scene);
            pipe.SetScene(game, sceneState);
            if (state.Active)
                RefreshStatus(scene);
            _statusDue = now + (state.Active ? 1000 : 2000);
        }

        var host = pipe.Latest;
        state.SetLibrary(host?.Library);
        if (pipe.TakeLibraryFeedback() is { } feedback)
            state.SetLibraryFeedback(feedback);
        SyncDesktopControl(state, pipe);
        PollOverlay(state, pipe, now);
        UpdateDesktop(state, pipe, now);
        SyncDesktopControl(state, pipe);
        if (state.TakeDesktopKeyboard())
            _desktopInput.Submit(new(DesktopActionKind.BeginText));
        if (_desktopInput.TakeKeyboardReady())
            StartDesktopKeyboard();

        var showTimings = state.Active && state.Page == DashboardPage.Performance;
        UpdateTimings(pipe, now, showTimings, host?.CaptureDesktopFrames == true);
        if (state.Active)
        {
            if (_view.Host != host)
                _view = _view with { Host = host };
            if (now >= _textureRetryAt)
            {
                state.SetBenchmark(state.Page == DashboardPage.QuickSettings ? host?.BenchmarkId : null);
                RenderDashboard(state, now);
            }
        }

        return _overlayValid;
    }

    private bool PollSystem(DashboardState state)
    {
        var ev = default(VREvent_t);
        for (var i = 0; i < 64 && _system.PollNextEvent(ref ev, EventSize); i++)
        {
            if (ev.eventType == (uint)EVREventType.VREvent_Quit)
            {
                _system.AcknowledgeQuit_Exiting();
                return false;
            }

            if (ev.eventType == (uint)EVREventType.VREvent_TrackedDeviceDeactivated)
            {
                state.Apply(new(DashboardInputKind.Disconnect, 0, ev.trackedDeviceIndex));
                CancelDesktopControl();
            }
            else if ((EVREventType)ev.eventType is EVREventType.VREvent_Compositor_DisplayDisconnected
                     or EVREventType.VREvent_Compositor_DisplayReconnected or EVREventType.VREvent_Compositor_DisplayModeNotSupported)
                _desktop.Stop(DesktopCaptureState.GraphicsChanged);
        }

        return true;
    }

    private void PollOverlay(DashboardState state, DashboardPipePump pipe, long now)
    {
        var ev = default(VREvent_t);
        var acceptInput = state.Active;
        DashboardLibraryCommand? libraryAction = null;
        for (var i = 0; i < 64 && _overlay.PollNextOverlayEvent(_main, ref ev, EventSize); i++)
        {
            var type = (EVREventType)ev.eventType;
            if (type is EVREventType.VREvent_OverlayHidden or EVREventType.VREvent_DashboardDeactivated)
            {
                acceptInput = false;
                libraryAction = null;
                CancelDesktopControl();
                if (state.Active)
                {
                    state.SetActive(false);
                    _surface.Dispose();
                    _overlay.ClearOverlayTexture(_main);
                }
            }
            else if (type == EVREventType.VREvent_ImageFailed && state.Active)
            {
                _desktop.Stop(DesktopCaptureState.Failed);
                _surface.Invalidate();
                _textureRetryAt = now + 500;
            }
            else if (type == EVREventType.VREvent_OverlayGamepadFocusLost)
            {
                state.Apply(new(DashboardInputKind.Reset, 0, 0));
                if (_openKeyboard == 0)
                    CancelDesktopControl();
            }
            else if (acceptInput && type is EVREventType.VREvent_KeyboardDone or EVREventType.VREvent_KeyboardClosed)
                DispatchDesktopKeyboard(ev);
            else if (_inputAvailable && acceptInput && OpenVrDashboardInput.TryTranslate(ev, out var input))
            {
                RouteDesktopInput(state, input);
                if (state.Apply(input) && state.BenchmarkId is { } run)
                    pipe.CancelBenchmark(run);
                libraryAction = state.Library.TakeCommand() ?? libraryAction;
            }
        }
        if (libraryAction is not null && state.Page == DashboardPage.GameLibrary && _overlay.IsActiveDashboardOverlay(_main)
            && !pipe.QueueLibraryCommand(libraryAction))
            state.SetLibraryFeedback("Wait for the tray to update, then try again.");
    }

    private (DashboardSteamScene? Game, DashboardSteamSceneState State) ReadSteamScene(CVRApplications? applications, EVRSceneApplicationState? scene)
    {
        if (applications is null)
            return (null, DashboardSteamSceneState.Offline);
        if (scene == EVRSceneApplicationState.None)
            return (null, DashboardSteamSceneState.Idle);
        if (scene != EVRSceneApplicationState.Running)
            return (null, DashboardSteamSceneState.Uncertain);

        var pid = applications.GetCurrentSceneProcessId();
        if (pid == 0)
            return (null, DashboardSteamSceneState.Uncertain);
        _sceneKey.Clear();
        if (applications.GetApplicationKeyByProcessId(pid, _sceneKey, (uint)_sceneKey.Capacity) != EVRApplicationError.None
            || applications.GetCurrentSceneProcessId() != pid)
            return (null, DashboardSteamSceneState.Uncertain);
        var key = _sceneKey.ToString();
        if (key == "openvr.tool.steamvr_environments")
            return (null, DashboardSteamSceneState.Idle);
        return DashboardWire.ReadSteamScene(pid, key) is { } game
            ? (game, DashboardSteamSceneState.Game) : (null, DashboardSteamSceneState.Uncertain);
    }

    private void RefreshStatus(EVRSceneApplicationState? state)
    {
        var connected = _system.IsTrackedDeviceConnected(OpenVR.k_unTrackedDeviceIndex_Hmd);
        var scene = state switch
        {
            EVRSceneApplicationState.Running => "Scene active",
            EVRSceneApplicationState.Starting => "Scene starting",
            EVRSceneApplicationState.Waiting => "Waiting for scene",
            EVRSceneApplicationState.Quitting => "Scene closing",
            EVRSceneApplicationState.None => "No active scene",
            _ => null
        };
        _view = _view with
        {
            HeadsetConnected = connected,
            Headset = connected ? ReadHeadsetString(ETrackedDeviceProperty.Prop_ModelNumber_String) : null,
            HeadsetDriver = connected ? ReadHeadsetString(ETrackedDeviceProperty.Prop_DriverVersion_String) : null,
            Scene = scene,
            RuntimeVersion = _runtimeVersion,
            InputAvailable = _inputAvailable,
            ControllerStatus = Hand(ETrackedControllerRole.LeftHand, "L") + " / " + Hand(ETrackedControllerRole.RightHand, "R")
        };
    }

    private string Hand(ETrackedControllerRole role, string label)
    {
        var device = _system.GetTrackedDeviceIndexForControllerRole(role);
        return label + (device != OpenVR.k_unTrackedDeviceIndexInvalid && _system.IsTrackedDeviceConnected(device)
            ? " connected" : " unavailable");
    }

    private string? ReadHeadsetString(ETrackedDeviceProperty property)
    {
        var text = new StringBuilder(128);
        var error = ETrackedPropertyError.TrackedProp_Success;
        _system.GetStringTrackedDeviceProperty(OpenVR.k_unTrackedDeviceIndex_Hmd, property, text, (uint)text.Capacity, ref error);
        return error == ETrackedPropertyError.TrackedProp_Success && text.Length > 0 ? text.ToString() : null;
    }

    private void UpdateTimings(DashboardPipePump pipe, long now, bool show, bool forward)
    {
        if (!forward)
            _capturePaused = _forwarder is not null;
        if (!show)
            ClearLocalTimings();
        if (!show && !forward)
        {
            _timings = null;
            _timingDue = 0;
            return;
        }
        if (now < _timingDue)
            return;

        _timingDue = now + 500;
        var compositor = OpenVR.Compositor;
        if (compositor is null)
        {
            ClearLocalTimings();
            return;
        }

        _timings ??= new Compositor_FrameTiming[128];
        _timings[0].m_nSize = TimingSize;
        var count = (int)Math.Min(compositor.GetFrameTimings(_timings), (uint)_timings.Length);
        if (count == 0)
        {
            ClearLocalTimings();
            return;
        }

        if (show)
            ReadLocalTimings(compositor, _timings[count - 1], now);
        if (forward)
            ForwardTimings(pipe, count);
    }

    private void ReadLocalTimings(CVRCompositor compositor, Compositor_FrameTiming newest, long now)
    {
        var pid = OpenVR.Applications?.GetCurrentSceneProcessId() ?? 0;
        if (pid == 0 || newest.m_nFrameIndex == 0)
        {
            ClearLocalTimings();
            return;
        }

        if (newest.m_nFrameIndex != _frameIndex || newest.m_flSystemTimeInSeconds != _frameTime)
        {
            _frameIndex = newest.m_nFrameIndex;
            _frameTime = newest.m_flSystemTimeInSeconds;
            _lastFreshFrame = now;
        }

        var fresh = now - _lastFreshFrame < 2000 && double.IsFinite(_frameTime);
        var stats = default(Compositor_CumulativeStats);
        compositor.GetCumulativeStats(ref stats, StatsSize);
        _view = _view with
        {
            FrameInterval = fresh && float.IsFinite(newest.m_flClientFrameIntervalMs) && newest.m_flClientFrameIntervalMs > 0
                ? Math.Round(newest.m_flClientFrameIntervalMs, 1) : null,
            CompositorGpu = fresh && float.IsFinite(newest.m_flCompositorRenderGpuMs) && newest.m_flCompositorRenderGpuMs >= 0
                ? Math.Round(newest.m_flCompositorRenderGpuMs, 1) : null,
            Dropped = stats.m_nPid == pid ? stats.m_nNumDroppedFrames : null,
            Reprojected = stats.m_nPid == pid ? stats.m_nNumReprojectedFrames : null
        };
    }

    private void ClearLocalTimings()
    {
        if (_view.FrameInterval is not null || _view.CompositorGpu is not null || _view.Dropped is not null || _view.Reprojected is not null)
            _view = _view with { FrameInterval = null, CompositorGpu = null, Dropped = null, Reprojected = null };
    }

    private void ForwardTimings(DashboardPipePump pipe, int count)
    {
        var window = new CompositorFrame[count];
        for (var i = 0; i < count; i++)
        {
            var frame = _timings![i];
            window[i] = new(frame.m_nFrameIndex, frame.m_flSystemTimeInSeconds, frame.m_nNumFramePresents,
                frame.m_nNumMisPresented, frame.m_nNumDroppedFrames, frame.m_nReprojectionFlags, frame.m_flPreSubmitGpuMs,
                frame.m_flPostSubmitGpuMs, frame.m_flCompositorRenderGpuMs, frame.m_flClientFrameIntervalMs);
        }

        _forwarder ??= new FrameTimingCollector();
        var batch = _forwarder.Accept(window);
        if (batch.Frames.Count == 0)
            return;

        var propertyError = ETrackedPropertyError.TrackedProp_Success;
        var hz = _system.GetFloatTrackedDeviceProperty(OpenVR.k_unTrackedDeviceIndex_Hmd,
            ETrackedDeviceProperty.Prop_DisplayFrequency_Float, ref propertyError);
        // Retain the collector watermark across deliberate pauses so the next OpenVR window cannot replay frames.
        if (_capturePaused)
            batch = batch with { MissedFrames = 0 };
        if (pipe.Forward(batch, propertyError == ETrackedPropertyError.TrackedProp_Success ? hz : 0, _startsNewCapture))
        {
            _startsNewCapture = false;
            _capturePaused = false;
        }
    }

    private void SubmitMain(byte[] pixels)
    {
        if (_floating is null && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362) && _desktop.Session is WindowsDesktopSession desktop
            && _desktop.Report.State == DesktopCaptureState.Viewing)
        {
            desktop.UploadChrome(pixels);
            _chromeChanged = true;
            return;
        }
        var result = Submit(_main, pixels, DashboardLayout.Width, DashboardLayout.Height);
        _chromeChanged = _floating is not null;
        if (result != EVROverlayError.None)
        {
            _overlayValid = false;
            Console.Error.WriteLine("overlay: dashboard texture submission failed: " + result);
        }
    }

    private IDesktopWindowSession OpenDesktop(DesktopWindowKey window, DesktopPreset preset)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362))
            throw new DesktopCaptureException(DesktopCaptureState.Unsupported);
        var adapter = -1;
        _system.GetDXGIOutputInfo(ref adapter);
        return WindowsDesktopSession.Open(window, preset, adapter);
    }

    private void ClearDesktopTexture()
    {
        CancelDesktopControl();
        _floating?.Dispose();
        _floating = null;
        _overlay.ClearOverlayTexture(_main);
        _surface.Invalidate();
        _lastDesktopPointer = null;
        _chromeChanged = false;
        _desktopFramePending = false;
        _desktopPresentationPacer = default;
    }

    private void UpdateDesktop(DashboardState state, DashboardPipePump pipe, long now)
    {
        var stop = state.TakeDesktopStop();
        if (state.TakeDesktopLeave())
        {
            _desktopVisit = Guid.Empty;
            _desktop.Stop(DesktopCaptureState.Stopped);
        }
        if (!state.Active || state.Page != DashboardPage.Desktop)
        {
            _desktopVisit = Guid.Empty;
            _desktop.Tick(false, null, now);
            state.SetDesktop(default, false);
            pipe.SetDemand(state.Demand, state.Library.Query);
            return;
        }
        if (_desktopVisit == Guid.Empty)
            _desktopVisit = Guid.NewGuid();

        if (stop)
            _desktop.Stop(DesktopCaptureState.Stopped);
        if (_floating?.WasHidden == true)
            _desktop.Stop(DesktopCaptureState.Stopped);
        var lease = pipe.ViewingLease;
        var ready = lease?.IsCurrent(_desktopVisit, Environment.TickCount64) == true;
        if (!ready)
            _desktop.Stop(DesktopCaptureState.Disconnected);
        else if (!stop)
            _desktop.Tick(true, lease!.Grant, now);

        state.SetDesktop(_desktop.Report, ready);
        pipe.SetDemand(DashboardDemand.Desktop, desktop: new(_desktopVisit, _desktop.Report));
    }

    private void RenderDashboard(DashboardState state, long now)
    {
        try
        {
            UpdateFloating(state);
            _surface.Draw(state, _view, _submit);
            if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 18362) || _desktop.Session is not WindowsDesktopSession desktop
                || _desktop.Report.State != DesktopCaptureState.Viewing)
                return;

            var pointer = _floating is null ? state.DesktopHover : null;
            _desktopFramePending |= _desktop.FreshFrame;
            if (now < _desktopPresentationPacer.Due || !_desktopFramePending && !_chromeChanged && _lastDesktopPointer == pointer)
                return;

            var marker = pointer is { } hit ? new DesktopPoint((int)hit.X, (int)hit.Y) : (DesktopPoint?)null;
            var image = _floating is null ? state.DesktopImage
                : DesktopGeometry.Fit(new(0, 0, DashboardLayout.Width, DashboardLayout.Height), state.DesktopWidth, state.DesktopHeight, 1);
            var handle = desktop.Compose(image, marker, _floating is not null);
            if (handle == 0)
                throw new DesktopCaptureException(DesktopCaptureState.Failed);
            var texture = new Texture_t { handle = handle, eType = ETextureType.DirectX, eColorSpace = EColorSpace.Gamma };
            if (_floating is { } floating)
            {
                if (!floating.Submit(ref texture, state.DesktopScale))
                {
                    state.RejectDesktopFloat();
                    ClearDesktopTexture();
                    return;
                }
            }
            else if (_overlay.SetOverlayTexture(_main, ref texture) != EVROverlayError.None)
                throw new DesktopCaptureException(DesktopCaptureState.Failed);
            _lastDesktopPointer = pointer;
            _desktopPresentationPacer.Advance(now, desktop.FramesPerSecond);
            _chromeChanged = false;
            _desktopFramePending = false;
        }
        catch (Exception ex) when (_desktop.Session is not null && DesktopGraphicsError.Classify(ex) is { } reason)
        {
            _desktop.Stop(reason);
        }
    }

    private void UpdateFloating(DashboardState state)
    {
        if (state.DesktopFloating && state.DesktopStatus == DesktopCaptureState.Viewing)
        {
            if (_floating is not null)
                return;
            ClearDesktopTexture();
            _floating = OpenVrFloatingDesktop.TryCreate(_overlay);
            if (_floating is null)
                state.RejectDesktopFloat();
        }
        else if (_floating is not null)
            ClearDesktopTexture();
    }

    private EVROverlayError Submit(ulong handle, byte[] pixels, uint width, uint height)
    {
        var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            return _overlay.SetOverlayRaw(handle, pinned.AddrOfPinnedObject(), width, height, 4);
        }
        finally
        {
            pinned.Free();
        }
    }

    public void Dispose()
    {
        CancelDesktopControl();
        _desktopInput.Dispose();
        _desktop.Dispose();
        _surface.Dispose();
        try
        {
            _overlay.DestroyOverlay(_main);
            if (_thumbnail != 0)
                _overlay.DestroyOverlay(_thumbnail);
        }
        finally
        {
            try
            {
                OpenVR.Shutdown();
            }
            finally
            {
                _server.Dispose();
            }
        }
    }
}
