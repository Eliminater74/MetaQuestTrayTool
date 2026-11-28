using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services.Diagnostics;

namespace MetaQuestTrayTool.Tests;

/// <summary>Phase 4 (PERSIST-001): what stays in effect with the tray closed, for "shaky visuals" reports.</summary>
public class PersistentOverrideReportTests
{
    private static PersistentOverrideInputs Inputs(
        bool linkKey = true,
        LinkSettings? link = null,
        Dictionary<string, string>? owned = null,
        bool corrupt = false) =>
        new(linkKey, link ?? new LinkSettings(), owned ?? new Dictionary<string, string>(), corrupt, true, null, "OpenXR: SteamVR");

    [Fact]
    public void Report_SaysItDoesNotProveACause()
    {
        var text = PersistentOverrideReport.Build(Inputs());

        Assert.Contains("It does not prove a cause", text, StringComparison.Ordinal);
        Assert.Contains("Oculus Debug Tool settings", text, StringComparison.Ordinal);
        Assert.Contains("PreventDashLaunch: set", text, StringComparison.Ordinal);
    }

    [Fact]
    public void MissingLinkKey_MeansMetaDefaults()
    {
        Assert.Equal(["No Link registry key: Meta uses its own defaults."], PersistentOverrideReport.LinkFindings(Inputs(linkKey: false)));
    }

    [Fact]
    public void DefaultLinkValues_ReportNoEncoderOverrides()
    {
        Assert.Equal(["No encoder overrides stored (Meta defaults)."], PersistentOverrideReport.LinkFindings(Inputs()));
    }

    [Fact]
    public void StabilityRelevantLinkOverrides_AreEachExplained()
    {
        var link = new LinkSettings
        {
            BitrateMbps = 900,
            EncodeDynamicBitrate = EncodeDynamicBitrateMode.Disabled,
            EncodeResolutionWidth = 4128,
            MobileAsw = MobileAswMode.Enabled,
            SlicedEncoding = SlicedEncodingMode.Disabled
        };

        var lines = PersistentOverrideReport.LinkFindings(Inputs(link: link));

        Assert.Contains(lines, line => line.StartsWith("Fixed bitrate 900 Mbps", StringComparison.Ordinal) && line.Contains("judder", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("Dynamic bitrate disabled", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("Encode width 4128", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("Mobile ASW forced", StringComparison.Ordinal) && line.Contains("wobble", StringComparison.Ordinal));
        Assert.Contains(lines, line => line.StartsWith("Sliced encoding off", StringComparison.Ordinal));
    }

    [Fact]
    public void LookOnlyOverrides_AreMarkedAsNotAffectingStability()
    {
        var link = new LinkSettings { Sharpening = LinkSharpeningMode.Quality, DistortionCurvature = DistortionCurvature.High };

        var line = Assert.Single(PersistentOverrideReport.LinkFindings(Inputs(link: link)));

        Assert.Contains("not its stability", line, StringComparison.Ordinal);
    }

    [Fact]
    public void OwnedHeadsetProperties_AreListedWithEffectsAndHowToClearThem()
    {
        var owned = new Dictionary<string, string>
        {
            ["debug.oculus.refreshRate"] = "120",
            ["debug.oculus.gpuLevel"] = "4"
        };

        var lines = PersistentOverrideReport.HeadsetFindings(Inputs(owned: owned));

        Assert.Equal("debug.oculus.gpuLevel = 4 — a pinned level overrides Horizon OS's own scaling; a low level can cause dropped frames.", lines[0]);
        Assert.StartsWith("debug.oculus.refreshRate = 120 — a panel rate different", lines[1], StringComparison.Ordinal);
        Assert.Contains("Reset live ADB overrides", lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void NoTrackedProperties_AndCorruptJournal_AreReported()
    {
        Assert.Equal(["None tracked."], PersistentOverrideReport.HeadsetFindings(Inputs()));
        Assert.Contains("reboot the headset", Assert.Single(PersistentOverrideReport.HeadsetFindings(Inputs(corrupt: true))), StringComparison.Ordinal);
    }
}
