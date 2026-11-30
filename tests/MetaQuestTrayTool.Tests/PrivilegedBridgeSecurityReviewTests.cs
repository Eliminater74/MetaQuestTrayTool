using System.IO;
using MetaQuestTrayTool.Bridge.Client;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;
using MetaQuestTrayTool.Services.Bridge;
using Microsoft.Win32;

namespace MetaQuestTrayTool.Tests;

/// <summary>Regression tests for the findings fixed during the SEC-010 security self-review.</summary>
public class PrivilegedBridgeSecurityReviewTests
{
    /// <summary>
    /// Finding B-1 (High, fixed; generalized by SEC-011): the tray resolved SteamVR's OpenXR JSON from
    /// HKCU\Software\Valve\Steam when HKLM AvailableRuntimes did not list it, then wrote that path to machine-wide HKLM
    /// ActiveRuntime. Every caller, the bridge included, now goes through the same trust policy: a runtime found only
    /// through user-changeable settings is registered only when its files are protected.
    /// </summary>
    [Fact]
    public void BridgeOpenXrSwitchesNeverRegisterAPlantedRuntime()
    {
        var env = new FakeRuntimeEnvironment();
        const string planted = @"C:\Users\Person\AppData\Local\Temp\x\steamapps\common\SteamVR\steamxr_win64.json";
        env.Runtime(planted, @"bin\vrclient_x64.dll", FakeRuntimeEnvironment.UserWritable());
        env.SteamUserPath = @"C:\Users\Person\AppData\Local\Temp\x";
        var service = new OpenXrRuntimeService(env);

        Assert.Equal(RuntimeManifestSource.UserConfigured, Assert.Single(service.EnumerateCandidates(OpenXrRuntimeKind.SteamVr, RegistryView.Registry64), c => c.Path == planted).Source);
        Assert.Equal(ProfileStepStatus.Failed, service.SetResult(OpenXrRuntimeKind.SteamVr).Status);
        Assert.Empty(env.Writes);
    }

    [Fact]
    public void TheBridgeBackendUsesTheSharedOpenXrPolicy()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MetaQuestTrayTool.sln")))
        {
            dir = dir.Parent;
        }

        var source = File.ReadAllText(Path.Combine(dir!.FullName, "src", "MetaQuestTrayTool", "Services", "Bridge", "AppBridgeBackendServices.cs"));
        Assert.Contains("_app.OpenXr.SetWithOutcome(target)", source);
        Assert.Contains("_app.OpenXr.IsAvailable(OpenXrRuntimeKind.SteamVr)", source);
        Assert.DoesNotContain("OpenXr.Set(", source);
    }

    /// <summary>Finding B-2 (Medium, fixed): a same-user client could restart OVRService back to back, dropping the headset each time.</summary>
    [Fact]
    public void BridgeRestartsAreRateLimited()
    {
        var now = DateTimeOffset.UtcNow;
        var tray = new FakeBridgeBackendServices();
        var backend = new PrivilegedBridgeBackend(tray, () => now);
        var confirmed = new RestartRuntimeServiceRequest { Confirmed = true };

        Assert.Equal(BridgeStatus.Success, backend.RestartRuntimeService(confirmed).Status);
        now += TimeSpan.FromSeconds(10);
        var second = backend.RestartRuntimeService(confirmed);
        Assert.Equal(BridgeStatus.Busy, second.Status);
        Assert.Contains("wait 50 s", second.Message);
        Assert.Equal(1, tray.RestartCalls);

        now += PrivilegedBridgeBackend.RestartCooldown;
        Assert.Equal(BridgeStatus.Success, backend.RestartRuntimeService(confirmed).Status);
        Assert.Equal(2, tray.RestartCalls);
    }

    [Fact]
    public void ARefusedRestartDoesNotStartTheCooldown()
    {
        var now = DateTimeOffset.UtcNow;
        var tray = new FakeBridgeBackendServices { Assessment = new(OvrServiceRestartAvailability.BlockedActiveSession, "A VR session is active.") };
        var backend = new PrivilegedBridgeBackend(tray, () => now);

        Assert.Equal(BridgeStatus.BlockedActivePcvr, backend.RestartRuntimeService(new RestartRuntimeServiceRequest { Confirmed = true }).Status);
        tray.Assessment = new(OvrServiceRestartAvailability.Allowed, "ok");
        Assert.Equal(BridgeStatus.Success, backend.RestartRuntimeService(new RestartRuntimeServiceRequest { Confirmed = true }).Status);
    }

    /// <summary>
    /// Finding B-3 (Medium, fixed): a same-user process squatting the pipe name looks like an unelevated backend; the
    /// default client now refuses to send it any change, so it can neither see the request nor fake its success.
    /// </summary>
    [UnelevatedFact]
    public async Task ByDefaultChangesAreNeverSentToAnEndpointThatIsNotProvablyElevated()
    {
        var tray = new FakeBridgeBackendServices();
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe, requireElevated: true);

        var restart = await client.RestartRuntimeServiceAsync(confirmed: true);
        var openXr = await client.ApplySettingAsync(ApprovedSetting.OpenXrActiveRuntime, "SteamVR", confirmed: true);
        var read = await client.QueryBackendStatusAsync();

        Assert.Equal(BridgeStatus.AdministratorRequired, restart.Status);
        Assert.Equal(BridgeStatus.AdministratorRequired, openXr.Status);
        Assert.Contains("not sent", restart.Message);
        Assert.False(server.Journal.TryGet(restart.RequestId, out _), "the backend never received the change");
        Assert.Equal(0, tray.RestartCalls);
        Assert.Equal(0, tray.SwitchCalls);
        Assert.True(read.IsSuccess, "reads still work against an unelevated backend");
        Assert.Equal(BridgeConnectionState.AuthorizationRequired, client.State);
    }

    [ElevatedFact]
    public async Task AnElevatedBackendIsVerifiedAndAcceptsConfirmedChangesFromADefaultClient()
    {
        var tray = new FakeBridgeBackendServices();
        var (server, _, pipe) = BridgeTestSupport.StartServer(tray);
        await using var _s = server;
        var client = BridgeTestSupport.Client(pipe, requireElevated: true);

        var restart = await client.RestartRuntimeServiceAsync(confirmed: true);

        Assert.Equal(BridgeEndpointTrust.ElevatedBackend, restart.Trust);
        Assert.Equal(BridgeStatus.Success, restart.Status);
        Assert.Equal(1, tray.RestartCalls);
    }

    [Fact]
    public void TheProductionClientRequiresAnElevatedBackendForChanges() =>
        Assert.True(BridgeClientMode.CreateOptions().RequireElevatedBackendForChanges);
}
