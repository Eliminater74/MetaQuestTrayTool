#nullable enable
using Valve.VR;

namespace MetaQuestTrayTool.Overlay;

/// <summary>Optional, view-only OpenVR panel. The dashboard remains the owner of consent and controls.</summary>
internal sealed class OpenVrFloatingDesktop(CVROverlay overlay, ulong handle) : IDisposable
{
    private bool _shown;
    private int _scale;

    public bool WasHidden => _shown && !overlay.IsOverlayVisible(handle);

    public static OpenVrFloatingDesktop? TryCreate(CVROverlay overlay)
    {
        ulong handle = 0;
        if (overlay.CreateOverlay("metaquesttraytool.desktop", "PureFusion VR Desktop", ref handle) != EVROverlayError.None)
            return null;

        var pose = new HmdMatrix34_t { m0 = 1, m5 = 1, m10 = 1, m3 = .78f, m7 = .16f, m11 = -1.6f };
        if (overlay.SetOverlayFlag(handle, VROverlayFlags.VisibleInDashboard, true) == EVROverlayError.None
            && overlay.SetOverlayInputMethod(handle, VROverlayInputMethod.None) == EVROverlayError.None
            && overlay.SetOverlayTransformTrackedDeviceRelative(handle, OpenVR.k_unTrackedDeviceIndex_Hmd, ref pose) == EVROverlayError.None)
            return new(overlay, handle);

        overlay.DestroyOverlay(handle);
        return null;
    }

    public bool Submit(ref Texture_t texture, int scale)
    {
        if (scale != _scale && overlay.SetOverlayWidthInMeters(handle, .83f * scale / 100) != EVROverlayError.None)
            return false;
        _scale = scale;
        if (overlay.SetOverlayTexture(handle, ref texture) != EVROverlayError.None)
            return false;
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
