#nullable enable
using MetaQuestTrayTool.Bridge.Dashboard;
using Valve.VR;

namespace MetaQuestTrayTool.Overlay;

/// <summary>A floating OpenVR panel. Only the workspace's selected authorized panel enables mouse events.</summary>
internal sealed class OpenVrFloatingDesktop(CVROverlay overlay, ulong handle) : IDisposable
{
    private bool _shown;
    private bool _blank;
    private bool _input;
    private DesktopPlacement? _placement;
    private HmdMatrix34_t? _standingAnchor;
    private TrackedDevicePose_t[]? _standingPose;
    private static readonly uint EventBytes = (uint)System.Runtime.InteropServices.Marshal.SizeOf<VREvent_t>();

    public ulong Handle => handle;
    public bool WasHidden => _shown && !_blank && !overlay.IsOverlayVisible(handle);

    public static OpenVrFloatingDesktop? TryCreate(CVROverlay overlay, Guid panel)
    {
        ulong handle = 0;
        if (overlay.CreateOverlay("metaquesttraytool.desktop." + panel.ToString("N"),
                "PureFusion VR Desktop", ref handle) != EVROverlayError.None)
            return null;

        var scale = new HmdVector2_t { v0 = DashboardLayout.Width, v1 = DashboardLayout.Height };
        if (overlay.SetOverlayFlag(handle, VROverlayFlags.VisibleInDashboard, true) == EVROverlayError.None
            && overlay.SetOverlayFlag(handle, VROverlayFlags.SendVRDiscreteScrollEvents, true) == EVROverlayError.None
            && overlay.SetOverlayMouseScale(handle, ref scale) == EVROverlayError.None
            && overlay.SetOverlayInputMethod(handle, VROverlayInputMethod.None) == EVROverlayError.None)
            return new(overlay, handle);

        overlay.DestroyOverlay(handle);
        return null;
    }

    public bool Place(CVRSystem system, DesktopPlacement placement)
    {
        if (_placement == placement)
            return true;
        if (!placement.IsValid)
            return false;

        SetInput(false);
        var pose = Pose(placement);
        EVROverlayError result;
        if (placement.Mode == DesktopPlacementMode.Standing)
        {
            if (_standingAnchor is null)
            {
                _standingPose ??= new TrackedDevicePose_t[1];
                system.GetDeviceToAbsoluteTrackingPose(ETrackingUniverseOrigin.TrackingUniverseStanding, 0, _standingPose);
                if (!_standingPose[0].bPoseIsValid)
                    return false;
                _standingAnchor = _standingPose[0].mDeviceToAbsoluteTracking;
            }
            pose = ToStanding(_standingAnchor.Value, pose);
            result = overlay.SetOverlayTransformAbsolute(handle, ETrackingUniverseOrigin.TrackingUniverseStanding, ref pose);
        }
        else
        {
            _standingAnchor = null;
            result = overlay.SetOverlayTransformTrackedDeviceRelative(handle, OpenVR.k_unTrackedDeviceIndex_Hmd, ref pose);
        }
        if (result != EVROverlayError.None || overlay.SetOverlayWidthInMeters(handle, placement.Width / 100f) != EVROverlayError.None
            || overlay.SetOverlayTexelAspect(handle,
                placement.Width * (float)DashboardLayout.Height / (placement.Height * DashboardLayout.Width)) != EVROverlayError.None)
            return false;

        _placement = placement;
        return true;
    }

    public bool SetInput(bool allow)
    {
        if (_input == allow)
            return _input;
        if (!allow)
        {
            _input = false;
            overlay.SetOverlayInputMethod(handle, VROverlayInputMethod.None);
        }
        if (DrainEvents() && allow)
            _input = overlay.SetOverlayInputMethod(handle, VROverlayInputMethod.Mouse) == EVROverlayError.None;
        return _input;
    }

    private bool DrainEvents()
    {
        var pending = default(VREvent_t);
        for (var i = 0; i < 64; i++)
            if (!overlay.PollNextOverlayEvent(handle, ref pending, EventBytes))
                return true;
        // Another tick can drain the rest. Do not enable input while events from the old scope remain.
        return false;
    }

    public bool ReadEvent(ref VREvent_t value) =>
        _input && overlay.PollNextOverlayEvent(handle, ref value, EventBytes);

    public void Clear()
    {
        _blank = true;
        overlay.ClearOverlayTexture(handle);
    }

    public static DesktopRect Fit(int sourceWidth, int sourceHeight, DesktopPlacement placement)
    {
        if (!DesktopReport.FitsSource(sourceWidth, sourceHeight) || !placement.IsValid)
            return default;
        var scale = Math.Min((double)placement.Width / sourceWidth, (double)placement.Height / sourceHeight);
        var width = scale * sourceWidth * DashboardLayout.Width / placement.Width;
        var height = scale * sourceHeight * DashboardLayout.Height / placement.Height;
        return new((DashboardLayout.Width - width) / 2, (DashboardLayout.Height - height) / 2, width, height);
    }

    private static HmdMatrix34_t Pose(DesktopPlacement placement)
    {
        var (sy, cy) = MathF.SinCos(MathF.PI * placement.Yaw / 180f);
        var (sp, cp) = MathF.SinCos(MathF.PI * placement.Pitch / 180f);
        return new()
        {
            m0 = cy, m1 = sy * sp, m2 = sy * cp, m3 = placement.X / 100f,
            m4 = 0, m5 = cp, m6 = -sp, m7 = placement.Y / 100f,
            m8 = -sy, m9 = cy * sp, m10 = cy * cp, m11 = -placement.Distance / 100f
        };
    }

    private static HmdMatrix34_t ToStanding(HmdMatrix34_t head, HmdMatrix34_t relative) => new()
    {
        m0 = head.m0 * relative.m0 + head.m1 * relative.m4 + head.m2 * relative.m8,
        m1 = head.m0 * relative.m1 + head.m1 * relative.m5 + head.m2 * relative.m9,
        m2 = head.m0 * relative.m2 + head.m1 * relative.m6 + head.m2 * relative.m10,
        m3 = head.m0 * relative.m3 + head.m1 * relative.m7 + head.m2 * relative.m11 + head.m3,
        m4 = head.m4 * relative.m0 + head.m5 * relative.m4 + head.m6 * relative.m8,
        m5 = head.m4 * relative.m1 + head.m5 * relative.m5 + head.m6 * relative.m9,
        m6 = head.m4 * relative.m2 + head.m5 * relative.m6 + head.m6 * relative.m10,
        m7 = head.m4 * relative.m3 + head.m5 * relative.m7 + head.m6 * relative.m11 + head.m7,
        m8 = head.m8 * relative.m0 + head.m9 * relative.m4 + head.m10 * relative.m8,
        m9 = head.m8 * relative.m1 + head.m9 * relative.m5 + head.m10 * relative.m9,
        m10 = head.m8 * relative.m2 + head.m9 * relative.m6 + head.m10 * relative.m10,
        m11 = head.m8 * relative.m3 + head.m9 * relative.m7 + head.m10 * relative.m11 + head.m11
    };

    public bool Submit(ref Texture_t texture)
    {
        if (overlay.SetOverlayTexture(handle, ref texture) != EVROverlayError.None)
            return false;
        _blank = false;
        if (!_shown)
            _shown = overlay.ShowOverlay(handle) == EVROverlayError.None;
        return _shown;
    }

    public void Dispose()
    {
        overlay.HideOverlay(handle);
        overlay.ClearOverlayTexture(handle);
        overlay.DestroyOverlay(handle);
    }
}
