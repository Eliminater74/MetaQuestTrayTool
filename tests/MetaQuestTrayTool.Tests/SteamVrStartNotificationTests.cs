using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// Phase 4 runtime finding of 2026-11-28 (HELPER-001, NOTE-001): "Started SteamVR. helper send failed (The operation has
/// timed out.); started unelevated. started via Explorer token (unelevated). Will restart OVRService when SteamVR
/// exits." was shown as an error although SteamVR started, repeated itself, and mentioned an OVRService restart that
/// did not apply. These tests run the production wording through the production notification classifier.
/// </summary>
public class SteamVrStartNotificationTests
{
    private static NoticeSeverity SeverityOf(string title, string message) =>
        DesktopNotificationCenter.Classify(title, message).Severity;

    [Theory]
    [InlineData(HelperSendOutcome.NotDelivered, true)]
    [InlineData(HelperSendOutcome.RejectedByHelper, true)]
    [InlineData(HelperSendOutcome.Unconfirmed, false)]
    [InlineData(HelperSendOutcome.Ok, false)]
    public void FallbackRunsOnlyWhenTheHelperProvablyStartedNothing(HelperSendOutcome outcome, bool fallback)
    {
        Assert.Equal(fallback, SessionHelperClient.FallbackIsSafe(outcome));
    }

    [Theory]
    [InlineData(HelperSendOutcome.NotDelivered)]
    [InlineData(HelperSendOutcome.RejectedByHelper)]
    [InlineData(HelperSendOutcome.Unconfirmed)]
    public void HelperWarnings_UseNoErrorWords(HelperSendOutcome outcome)
    {
        var warning = SessionHelperClient.WarningFor(outcome);

        Assert.False(string.IsNullOrWhiteSpace(warning));
        Assert.DoesNotMatch("(?i)fail|error|could not|unable|denied", warning);
    }

    /// <summary>The exact November 28 case: helper connect timed out, Explorer-token start worked, Steam Link (no Meta stream).</summary>
    [Fact]
    public void FallbackStart_IsASuccessWithAWarning_WithoutRepeatsOrAnInapplicableOvrSentence()
    {
        var launch = new HelperLaunchResult(
            Started: true,
            Confirmed: true,
            UsedFallback: true,
            Warning: SessionHelperClient.WarningFor(HelperSendOutcome.NotDelivered),
            Detail: "as the normal user via the Explorer token (started via Explorer token (unelevated)). Session helper: no connection to the session helper within 2s");

        var summary = SteamVrStartSummary.Compose(
            SteamVrStartSummary.StartLine(launch),
            preventDashBlocked: true,
            OpenXrPreparation.AlreadySteamVr,
            openXrProblem: null,
            ovrRestartApplies: false);

        Assert.Equal(NoticeSeverity.Warning, SeverityOf("Dash → SteamVR", summary));
        Assert.StartsWith("Started SteamVR as the normal user. Warning:", summary, StringComparison.Ordinal);
        Assert.Contains("Dash is blocked (PreventDashLaunch); OpenXR is SteamVR.", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("OVRService", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("timed out", summary, StringComparison.OrdinalIgnoreCase);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(summary, "Started SteamVR"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(summary, "unelevated|normal user"));
    }

    [Fact]
    public void HelperStart_IsNotAWarningOrError()
    {
        var launch = new HelperLaunchResult(true, true, false, null, "as the normal user via the session helper.");

        var summary = SteamVrStartSummary.Compose(SteamVrStartSummary.StartLine(launch), true, OpenXrPreparation.SwitchedToSteamVr, null, ovrRestartApplies: true);

        Assert.True(SeverityOf("Dash → SteamVR", summary) is NoticeSeverity.Information or NoticeSeverity.Success);
        Assert.Contains("OpenXR switched to SteamVR", summary, StringComparison.Ordinal);
        Assert.Contains("while Meta Link is still streaming restarts OVRService", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void UnconfirmedStart_IsAWarningAndSaysNoSecondStartWasMade()
    {
        var launch = new HelperLaunchResult(true, false, false, SessionHelperClient.WarningFor(HelperSendOutcome.Unconfirmed), "start requested");

        var line = SteamVrStartSummary.StartLine(launch);

        Assert.StartsWith("SteamVR start requested. Warning:", line, StringComparison.Ordinal);
        Assert.Contains("no second start was made", line, StringComparison.Ordinal);
        Assert.Equal(NoticeSeverity.Warning, SeverityOf("SteamVR", line));
    }

    [Fact]
    public void RealFailure_StaysAnError()
    {
        var launch = new HelperLaunchResult(false, false, true, null, "session helper: no connection; direct start: Explorer token unavailable");

        Assert.Equal(NoticeSeverity.Error, SeverityOf("SteamVR", SteamVrStartSummary.StartLine(launch)));
    }

    [Fact]
    public void OpenXrProblem_IsReported()
    {
        var summary = SteamVrStartSummary.Compose("Started SteamVR as the normal user.", false, OpenXrPreparation.Problem,
            "Could not set OpenXR: access denied.", ovrRestartApplies: false);

        Assert.Contains("Could not set OpenXR", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("Dash is blocked", summary, StringComparison.Ordinal);
    }

    [Fact]
    public void DescribeKeepsRawDetailOutOfTheWarning()
    {
        var launch = new HelperLaunchResult(true, true, true, "the session helper did not accept the request in time", "raw: ERR CreateProcess failed 5");

        Assert.Equal("raw: ERR CreateProcess failed 5 Warning: the session helper did not accept the request in time.", launch.Describe());
        Assert.DoesNotContain("failed", SteamVrStartSummary.StartLine(launch), StringComparison.Ordinal);
    }

    [Fact]
    public void HelperServesSeveralClientsAtOnce()
    {
        // A slow launch must not block a PING: the pipe allows several instances (was 1).
        Assert.True(SessionHelperHost.MaxPipeInstances >= 2);
        Assert.True(SessionHelperClient.LaunchReplyTimeout >= TimeSpan.FromSeconds(5));
    }
}
