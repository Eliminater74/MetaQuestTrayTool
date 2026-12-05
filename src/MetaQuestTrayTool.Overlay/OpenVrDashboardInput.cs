using Valve.VR;

namespace MetaQuestTrayTool.Overlay;

/// <summary>Translates only events addressed to this overlay. SteamVR owns routing and laser bindings.</summary>
public static class OpenVrDashboardInput
{
    public static bool TryTranslate(VREvent_t ev, out DashboardInput input)
    {
        var device = ev.trackedDeviceIndex;
        input = default;
        switch ((EVREventType)ev.eventType)
        {
            case EVREventType.VREvent_MouseMove:
            case EVREventType.VREvent_MouseButtonDown:
            case EVREventType.VREvent_MouseButtonUp:
                var mouse = ev.data.mouse;
                var kind = (EVREventType)ev.eventType switch
                {
                    EVREventType.VREvent_MouseButtonDown => DashboardInputKind.Down,
                    EVREventType.VREvent_MouseButtonUp => DashboardInputKind.Up,
                    _ => DashboardInputKind.Move
                };
                if (kind != DashboardInputKind.Move && mouse.button != (uint)EVRMouseButton.Left)
                    return false;

                input = new(kind, mouse.cursorIndex, device, mouse.x, DashboardLayout.Height - mouse.y);
                return true;
            case EVREventType.VREvent_FocusLeave:
                input = new(device == OpenVR.k_unTrackedDeviceIndexInvalid ? DashboardInputKind.Reset : DashboardInputKind.Leave, 0, device);
                return true;
            case EVREventType.VREvent_TrackedDeviceDeactivated:
                input = new(DashboardInputKind.Disconnect, 0, device);
                return true;
            case EVREventType.VREvent_ScrollDiscrete:
                input = new(DashboardInputKind.Scroll, ev.data.scroll.cursorIndex, device, Scroll: ev.data.scroll.ydelta);
                return true;
            default:
                return false;
        }
    }
}
