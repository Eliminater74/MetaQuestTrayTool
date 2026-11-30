using System.Windows.Threading;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Models;
using Microsoft.Win32;

namespace MetaQuestTrayTool.Services.Bridge;

/// <summary>
/// The bridge backend's view of the running tray. Everything goes through the tray's existing services and guards:
/// the same OVRService restart guard and read-back as Global defaults, the same OpenXR switch and HKLM read-back as
/// the tray menu, the same Link registry reader as the Quest Link page. Settings are changed on the UI thread, where
/// every other settings writer runs, so the bridge adds no competing writer.
/// </summary>
internal sealed class AppBridgeBackendServices : IBridgeBackendServices
{
    private static readonly TimeSpan UiTimeout = TimeSpan.FromSeconds(10);
    private readonly App _app;
    private readonly BridgeTokenIdentity _self;

    public AppBridgeBackendServices(App app, BridgeTokenIdentity self)
    {
        _app = app;
        _self = self;
    }

    public string ProductVersion => AppInfo.Version;
    public bool BackendElevated => _self.Elevated;
    public string BackendIntegrityLevel => _self.IntegrityLevel;
    public int BackendSessionId => _self.SessionId;
    public int BackendProcessId => Environment.ProcessId;
    public bool ChangesAllowed => _app.Settings.Current.Bridge.AllowChanges && !_app.IsShuttingDown;
    public bool ObserveOnly => _app.Automation.ObserveOnly;
    public bool PersonalProfileActive => _app.IsGameProfileActive;
    public string? PersonalProfileName => _app.ActiveProfileName;
    public string UpdateChannel => ReleaseChannels.DisplayName(_app.Settings.Current.Tray.SelectedUpdateChannel);

    public BridgeSessionFacts ReadSession()
    {
        var caps = _app.LinkConnection.GetCapabilities();
        return new BridgeSessionFacts(caps.SessionActive, caps.SessionActive ? GlobalPresetApplier.DescribeSession(caps.Kind) : "none");
    }

    public BridgeServiceFacts ReadService()
    {
        _app.Oculus.Refresh(force: true);
        return new BridgeServiceFacts(
            _app.Oculus.ServiceExists,
            _app.Oculus.ServiceStatus,
            _app.Oculus.DescribeBootStartMode(),
            _app.Oculus.IsMutationInProgress);
    }

    public OvrServiceRestartAssessment AssessRestart() => _app.AssessOvrServiceRestart();

    public OvrServiceRestartOutcome RestartRuntimeService(string reason) => _app.RestartOvrServiceAndVerifyGlobals(reason);

    public BridgeOpenXrFacts ReadOpenXr()
    {
        var x64 = _app.OpenXr.ReadRuntimeView(RegistryView.Registry64);
        var x86 = _app.OpenXr.ReadRuntimeView(RegistryView.Registry32);
        return new BridgeOpenXrFacts(
            x64.Kind,
            x86.Kind,
            !string.IsNullOrWhiteSpace(x86.Path),
            _app.OpenXr.IsAvailableFromAdministratorSources(OpenXrRuntimeKind.Meta),
            _app.OpenXr.IsAvailableFromAdministratorSources(OpenXrRuntimeKind.SteamVr),
            _app.Settings.Current.OpenXr.PreferredRuntime);
    }

    public bool OpenXrSwitchAllowedNow(OpenXrRuntimeKind target, out string reason)
    {
        var session = PcvrSessionState.From(_app.LinkConnection.Probe(includeEnumHmd: false));
        return OpenXrRuntimeService.AutomaticSwitchAllowed(session, target, out reason);
    }

    /// <summary>The tray menu's explicit switch: save the preference (UI thread), write HKLM, read it back.</summary>
    public ProfileStepResult SwitchOpenXr(OpenXrRuntimeKind target, string source)
    {
        _app.Dispatcher.Invoke(() =>
        {
            _app.Settings.Current.OpenXr.PreferredRuntime = target;
            _app.Settings.Save();
        }, DispatcherPriority.Normal, CancellationToken.None, UiTimeout);
        // Administrator-controlled runtime sources only: see OpenXrRuntimeService.IsAvailableFromAdministratorSources.
        var result = _app.OpenXr.SetResult(target, includeUserConfiguredPaths: false);
        SessionFlightRecorder.Mutation("bridge", "OpenXrActiveRuntime", $"target={target} status={result.Status}", source);
        _app.Log.Info($"OpenXR switched through the privileged bridge ({source}): {result.Summary}");
        _app.Dispatcher.BeginInvoke(() => _app.RefreshTrayUi());
        return result;
    }

    public bool TryDescribeStoredLink(out string description)
    {
        if (_app.Link.TryReadStored(out var stored))
        {
            description = stored.Describe();
            return true;
        }

        description = string.Empty;
        return false;
    }
}
