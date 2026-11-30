using System.IO.Pipes;
using System.Runtime.InteropServices;
using Valve.VR;

namespace MetaQuestTrayTool.Overlay;

internal static class Program
{
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);

    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibrary(string lpFileName);

    private static int Main()
    {
        try
        {
            using var single = new Mutex(true, @"Local\MetaQuestTrayTool.Overlay", out var ownsCompanion);
            if (!ownsCompanion)
            {
                Console.Error.WriteLine("overlay: another companion is already running. OpenVR was not initialized.");
                return 0;
            }

            var token = Console.In.ReadLine();
            if (string.IsNullOrWhiteSpace(token))
            {
                Console.Error.WriteLine("overlay: no token was supplied on stdin. OpenVR was not initialized.");
                return 0;
            }

            if (!OverlayInteraction.IsSteamVrRunning())
            {
                // VRApplication_Overlay may launch SteamVR. Telemetry and the dashboard overlay must not start or hold
                // SteamVR, so the companion only attaches to a runtime that is already running.
                Console.Error.WriteLine("overlay: SteamVR (vrserver) is not running. The companion does not start SteamVR. Start SteamVR first.");
                return 0;
            }

            var api = OverlayInteraction.FindSteamVrApi();
            if (api is null)
            {
                Console.Error.WriteLine("overlay: SteamVR openvr_api.dll was not found. The tray process was not asked to load it. Physical SteamVR acceptance was not performed.");
                return 0;
            }

            SetDllDirectory(Path.GetDirectoryName(api)!);
            if (LoadLibrary(api) == IntPtr.Zero)
            {
                Console.Error.WriteLine("overlay: LoadLibrary failed for " + api + ". OpenVR was not initialized. Win32 " + Marshal.GetLastWin32Error());
                return 0;
            }

            var error = EVRInitError.None;
            OpenVR.Init(ref error, EVRApplicationType.VRApplication_Overlay);
            if (error != EVRInitError.None)
            {
                Console.Error.WriteLine("overlay: OpenVR.Init failed: " + error + ". " + OpenVR.GetStringForHmdError(error) + " Physical SteamVR acceptance was not performed.");
                return 0;
            }

            ulong main = 0;
            ulong thumb = 0;
            var overlay = OpenVR.Overlay;
            if (overlay is null)
            {
                Console.Error.WriteLine("overlay: IVROverlay_027 was not available. OpenVR was shut down.");
                OpenVR.Shutdown();
                return 0;
            }

            var created = overlay.CreateDashboardOverlay("metaquesttraytool.performance", "Meta Quest performance", ref main, ref thumb);
            if (created != EVROverlayError.None)
            {
                Console.Error.WriteLine("overlay: CreateDashboardOverlay failed: " + created);
                OpenVR.Shutdown();
                return 0;
            }

            overlay.SetOverlayWidthInMeters(main, 1.4f);
            overlay.SetOverlayFlag(main, VROverlayFlags.VisibleInDashboard, true);
            var input = overlay.SetOverlayInputMethod(main, VROverlayInputMethod.Mouse);
            if (input != EVROverlayError.None)
            {
                Console.Error.WriteLine("overlay: SetOverlayInputMethod failed: " + input + ". Dashboard laser clicks were not enabled. Physical acceptance was not performed.");
            }
            var mode = OverlayDisplayMode.Compact;
            var quit = false;
            var collector = new FrameTimingCollector();
            var timings = new Compositor_FrameTiming[128];
            long sequence = 0;
            var reader = Task.Run(() =>
            {
                while (Console.In.ReadLine() is string line)
                {
                    if (line.Equals("quit", StringComparison.OrdinalIgnoreCase))
                    {
                        quit = true;
                        return;
                    }
                }

                quit = true;
            });
            _ = reader;
            Console.Error.WriteLine("overlay: dashboard overlay created with IVROverlay_027. Physical headset acceptance was not performed by this process.");
            while (!quit)
            {
                var snapshot = ReadSnapshot(token.Trim());
                if (mode == OverlayDisplayMode.Hidden)
                {
                    overlay.HideOverlay(main);
                }
                else
                {
                    var pixels = OverlaySurface.Render(snapshot, mode);
                    var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                    try
                    {
                        overlay.SetOverlayRaw(main, pinned.AddrOfPinnedObject(), OverlaySurface.Width, OverlaySurface.Height, 4);
                    }
                    finally
                    {
                        pinned.Free();
                    }

                    overlay.ShowOverlay(main);
                }

                for (var i = 0; i < 10 && !quit; i++)
                {
                    if (i % 5 == 0)
                    {
                        sequence = ForwardFrameTimings(token.Trim(), collector, timings, sequence);
                    }

                    var system = OpenVR.System;
                    if (system is not null)
                    {
                        var systemEvent = default(VREvent_t);
                        while (system.PollNextEvent(ref systemEvent, (uint)Marshal.SizeOf<VREvent_t>()))
                        {
                            if (systemEvent.eventType == (uint)EVREventType.VREvent_Quit)
                            {
                                system.AcknowledgeQuit_Exiting();
                                quit = true;
                                break;
                            }
                        }
                    }

                    var ev = default(VREvent_t);
                    while (!quit && overlay.PollNextOverlayEvent(main, ref ev, (uint)Marshal.SizeOf<VREvent_t>()))
                    {
                        if (ev.eventType != (uint)EVREventType.VREvent_MouseButtonDown)
                        {
                            continue;
                        }

                        var x = ev.data.mouse.x;
                        var y = ev.data.mouse.y;
                        if (OverlayInteraction.IsBenchmarkStop(x, y))
                        {
                            ReadSnapshot(token.Trim(), "benchmark-stop");
                        }
                        else
                        {
                            mode = OverlayInteraction.NextMode(x, y, mode);
                        }
                    }

                    Thread.Sleep(100);
                }
            }

            overlay.DestroyOverlay(main);
            if (thumb != 0)
            {
                overlay.DestroyOverlay(thumb);
            }

            OpenVR.Shutdown();
            return 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or IOException or InvalidOperationException)
        {
            Console.Error.WriteLine("overlay: " + ex.GetType().Name + " " + ex.Message + " The tray was not terminated by this process.");
            try
            {
                OpenVR.Shutdown();
            }
            catch (Exception shutdown) when (shutdown is DllNotFoundException or EntryPointNotFoundException)
            {
            }

            return 0;
        }
    }

    /// <summary>
    /// TEL-008: reads the compositor's frame timing history (IVRCompositor::GetFrameTimings, openvr v2.5.1), keeps
    /// only frames not forwarded before, and sends them to the tray as "frames v1" lines over the authenticated
    /// pipe. Called every 500 ms, so a 128-entry window covers up to 256 Hz without losing frames.
    /// </summary>
    private static long ForwardFrameTimings(string token, FrameTimingCollector collector, Compositor_FrameTiming[] timings, long sequence)
    {
        var compositor = OpenVR.Compositor;
        if (compositor is null)
        {
            return sequence;
        }

        timings[0].m_nSize = (uint)Marshal.SizeOf<Compositor_FrameTiming>();
        var count = compositor.GetFrameTimings(timings);
        if (count == 0)
        {
            return sequence;
        }

        var window = new List<CompositorFrame>((int)Math.Min(count, (uint)timings.Length));
        for (var k = 0; k < count && k < timings.Length; k++)
        {
            var t = timings[k];
            window.Add(new CompositorFrame(
                t.m_nFrameIndex,
                t.m_flSystemTimeInSeconds,
                t.m_nNumFramePresents,
                t.m_nNumMisPresented,
                t.m_nNumDroppedFrames,
                t.m_nReprojectionFlags,
                t.m_flPreSubmitGpuMs,
                t.m_flPostSubmitGpuMs,
                t.m_flCompositorRenderGpuMs,
                t.m_flClientFrameIntervalMs));
        }

        var batch = collector.Accept(window);
        if (batch.Frames.Count == 0)
        {
            return sequence;
        }

        var hz = 0f;
        var system = OpenVR.System;
        if (system is not null)
        {
            var propertyError = ETrackedPropertyError.TrackedProp_Success;
            var value = system.GetFloatTrackedDeviceProperty(OpenVR.k_unTrackedDeviceIndex_Hmd, ETrackedDeviceProperty.Prop_DisplayFrequency_Float, ref propertyError);
            hz = propertyError == ETrackedPropertyError.TrackedProp_Success ? value : 0f;
        }

        foreach (var line in FrameTimingWire.Encode(sequence, batch, hz))
        {
            ReadSnapshot(token, line);
            sequence++;
        }

        return sequence;
    }

    private static readonly OverlayPipeBackoff PipeBackoff = new();
    private static readonly string ExpectedTray = OverlayPipeClient.ExpectedTrayPath(AppContext.BaseDirectory);
    private static OverlayPipeOutcome? _lastReportedProblem;

    /// <summary>
    /// SEC-012: sends one authenticated command only after the endpoint is verified as this session's tray
    /// (<see cref="OverlayPipeClient"/>). Failures back off (1 s doubling to 30 s) and are reported once per kind on
    /// stderr, which the tray reads; neither the token nor the command is ever written there.
    /// </summary>
    private static string ReadSnapshot(string token, string command = "snapshot")
    {
        if (!PipeBackoff.MayTry)
        {
            return "pipe-waiting";
        }

        OverlayPipeResult result;
        try
        {
            result = OverlayPipeClient.Send(OverlayInteraction.PipeName, token, command, ExpectedTray, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2));
        }
        catch (ArgumentException)
        {
            return "pipe-unavailable";
        }

        PipeBackoff.Record(result.Outcome);
        if (result.Outcome != OverlayPipeOutcome.Ok && result.Outcome != _lastReportedProblem)
        {
            Console.Error.WriteLine("overlay: " + result.Outcome + ": " + result.Detail);
        }

        _lastReportedProblem = result.Outcome == OverlayPipeOutcome.Ok ? null : result.Outcome;
        return result.Outcome switch
        {
            OverlayPipeOutcome.Ok => result.Reply.Length == 0 ? "no-sample" : result.Reply,
            OverlayPipeOutcome.Untrusted => "pipe-untrusted",
            _ => "pipe-unavailable"
        };
    }
}
