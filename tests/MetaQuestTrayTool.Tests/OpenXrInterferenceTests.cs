using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>Phase 4 OpenXR interference (OXR-005): when the automatic OpenXR switch may run. Pure decision; no registry.</summary>
public class OpenXrInterferenceTests
{
    private static PcvrSessionState Session(VrConnectionKind kind, bool active = true, bool metaStreaming = false, bool steamVr = false, bool vd = false) =>
        PcvrSessionState.From(new VrConnectionStatus
        {
            Kind = kind,
            Summary = "test",
            SessionActive = active,
            MetaLinkStreaming = metaStreaming,
            SteamVrRunning = steamVr,
            VirtualDesktopRunning = vd
        });

    public static TheoryData<string, PcvrSessionState, OpenXrRuntimeKind, bool> OpenXrCases => new()
    {
        { "no session, Meta", PcvrSessionState.Idle, OpenXrRuntimeKind.Meta, true },
        { "no session, SteamVR", PcvrSessionState.Idle, OpenXrRuntimeKind.SteamVr, true },
        { "Steam Link, Meta (the charging-cable case)", Session(VrConnectionKind.SteamLinkOrSteamVr, steamVr: true), OpenXrRuntimeKind.Meta, false },
        { "Steam Link, SteamVR", Session(VrConnectionKind.SteamLinkOrSteamVr, steamVr: true), OpenXrRuntimeKind.SteamVr, true },
        { "SteamVR over Air Link, Meta", Session(VrConnectionKind.MetaAirLink, metaStreaming: true, steamVr: true), OpenXrRuntimeKind.Meta, false },
        { "SteamVR over Air Link, SteamVR", Session(VrConnectionKind.MetaAirLink, metaStreaming: true, steamVr: true), OpenXrRuntimeKind.SteamVr, true },
        { "Meta runtime over wired Link, Meta", Session(VrConnectionKind.MetaWiredLink, metaStreaming: true), OpenXrRuntimeKind.Meta, true },
        { "Meta runtime over wired Link, SteamVR", Session(VrConnectionKind.MetaWiredLink, metaStreaming: true), OpenXrRuntimeKind.SteamVr, false },
        { "Virtual Desktop, SteamVR", Session(VrConnectionKind.VirtualDesktop, vd: true), OpenXrRuntimeKind.SteamVr, false },
        { "Virtual Desktop with SteamVR, SteamVR", Session(VrConnectionKind.VirtualDesktop, steamVr: true, vd: true), OpenXrRuntimeKind.SteamVr, true }
    };

    /// <summary>
    /// Phase 4 (OXR-005): the global baseline's automatic "apply preferred OpenXR runtime" (startup, ADB connect) must
    /// not move OpenXR away from the runtime that is rendering a live session.
    /// </summary>
    [Theory]
    [MemberData(nameof(OpenXrCases))]
    public void AutomaticOpenXrSwitch_FollowsTheRenderingRuntimeDuringALiveSession(
        string name,
        PcvrSessionState session,
        OpenXrRuntimeKind target,
        bool allowed)
    {
        var result = OpenXrRuntimeService.AutomaticSwitchAllowed(session, target, out var reason);

        Assert.False(string.IsNullOrWhiteSpace(name));
        Assert.Equal(allowed, result);
        Assert.Equal(allowed, string.IsNullOrEmpty(reason));
    }
}
