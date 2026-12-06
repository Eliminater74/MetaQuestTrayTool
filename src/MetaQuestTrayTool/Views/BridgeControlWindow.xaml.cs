using System.Text;
using System.Windows;
using System.Windows.Threading;
using MetaQuestTrayTool.Bridge.Client;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Services.Bridge;

namespace MetaQuestTrayTool.Views;

/// <summary>
/// The unelevated desktop client of the privileged bridge (SEC-010). It uses the same runtime-independent API a VR
/// menu will (<see cref="BridgeStatusMonitor"/>, <see cref="BridgeSnapshot"/>): buttons are enabled only for what the
/// tray reports it would accept now, with the tray's reason shown otherwise, and results are shown as the tray
/// verified them. UI work stays on the dispatcher; requests run off the UI thread with the client's timeouts.
/// </summary>
public partial class BridgeControlWindow : Window
{
    private readonly BridgeClient _client;
    private readonly BridgeStatusMonitor _monitor;
    private readonly DispatcherTimer _timer;
    private readonly CancellationTokenSource _closing = new();
    private readonly Dictionary<string, (System.Windows.Controls.Button Button, string Purpose)> _controls;
    private bool _busy;

    public BridgeControlWindow()
    {
        InitializeComponent();
        _client = new BridgeClient(BridgeClientMode.CreateOptions());
        _monitor = new BridgeStatusMonitor(_client);
        _controls = new Dictionary<string, (System.Windows.Controls.Button, string)>(StringComparer.Ordinal)
        {
            [BridgeControlText.OpenXrMeta] = (OpenXrMetaButton, "Set the system OpenXR runtime to Meta and read it back."),
            [BridgeControlText.OpenXrSteamVr] = (OpenXrSteamButton, "Set the system OpenXR runtime to SteamVR and read it back."),
            [BridgeControlText.ServiceStart] = (StartServiceButton, "Start OVRService and read its status back."),
            [BridgeControlText.ServiceStop] = (StopServiceButton, "Stop OVRService (asks first; refused during a VR session or game profile)."),
            [BridgeControlText.ServiceRestart] = (RestartButton, "Restart OVRService (asks first; refused during a VR session or game profile)."),
            [BridgeControlText.StartupAutomatic] = (StartupAutomaticButton, "Make OVRService start with Windows (asks first)."),
            [BridgeControlText.StartupManual] = (StartupManualButton, "Make OVRService start only on demand (asks first)."),
            [BridgeControlText.PreventDashOn] = (PreventDashOnButton, "Block Oculus Dash so SteamVR starts on Meta Link (asks first)."),
            [BridgeControlText.PreventDashOff] = (PreventDashOffButton, "Let Meta launch Oculus Dash again (asks first).")
        };
        _timer = new DispatcherTimer { Interval = BridgeReconnectPolicy.ConnectedInterval };
        _timer.Tick += async (_, _) =>
        {
            if (MetaQuestTrayTool.Bridge.Security.InstallerActivity.UpgradeInProgress)
                Close();
            else
                await RefreshAsync(manual: false);
        };
        Loaded += async (_, _) =>
        {
            ClientText.Text = BridgeControlText.DescribeClient(_client.Self, Environment.ProcessId);
            await RefreshAsync(manual: true);
            _timer.Start();
        };
        Closed += (_, _) =>
        {
            _timer.Stop();
            _closing.Cancel();
        };
    }

    private async Task RefreshAsync(bool manual)
    {
        if (_busy)
        {
            return;
        }

        SetBusy(true);
        try
        {
            var snapshot = await _monitor.RefreshAsync(_closing.Token);
            Show(snapshot);
            if (manual)
            {
                Append(snapshot.Connected
                    ? $"Refreshed: {_client.LastTrustReason}."
                    : $"Status: {snapshot.State} — {snapshot.Problem}");
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void Show(BridgeSnapshot snapshot)
    {
        _timer.Interval = _monitor.Interval;
        StateText.Text = BridgeControlText.DescribeState(snapshot.State, snapshot.TrustReason, snapshot.Status is null ? BridgeStatus.BackendUnavailable : BridgeStatus.Success, snapshot.Problem);
        BackendText.Text = snapshot.Status is { } status ? BridgeControlText.DescribeBackend(status) : string.Empty;
        CapabilityList.ItemsSource = snapshot.Capabilities is { } capabilities ? BridgeControlText.Rows(capabilities) : null;
        ServiceText.Text = snapshot.Service is { } service ? BridgeControlText.DescribeService(service) : string.Empty;
        RuntimeText.Text = snapshot.Runtime is { } runtime ? BridgeControlText.DescribeRuntime(runtime) : string.Empty;
        ApplyAvailability(snapshot);
    }

    /// <summary>Enables each control from the snapshot and lists the tray's reasons for the ones it would refuse.</summary>
    private void ApplyAvailability(BridgeSnapshot? snapshot)
    {
        var availability = snapshot is null ? [] : BridgeControlText.Availability(snapshot);
        foreach (var (key, (button, purpose)) in _controls)
        {
            var (allowed, reason) = availability.TryGetValue(key, out var state) ? state : (false, "Not connected to the tray.");
            button.IsEnabled = allowed && !_busy;
            button.ToolTip = allowed
                ? purpose + (string.IsNullOrWhiteSpace(reason) ? string.Empty : " " + reason)
                : purpose + " Unavailable: " + reason;
        }

        RestrictionsText.Text = BridgeControlText.DescribeRestrictions(availability);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync(manual: true);

    private async void OpenXrMeta_Click(object sender, RoutedEventArgs e) => await ApplySettingAsync(ApprovedSetting.OpenXrActiveRuntime, ApprovedSettingCatalog.OpenXrMeta,
        "Set the system OpenXR runtime to Meta?\n\nOpenXR games started afterwards use it. The tray refuses during a game profile, and during a live PCVR session unless Meta is rendering.");

    private async void OpenXrSteam_Click(object sender, RoutedEventArgs e) => await ApplySettingAsync(ApprovedSetting.OpenXrActiveRuntime, ApprovedSettingCatalog.OpenXrSteamVr,
        "Set the system OpenXR runtime to SteamVR?\n\nOpenXR games started afterwards use it. The tray refuses during a game profile, and during a live PCVR session unless SteamVR is rendering.");

    private async void StartupAutomatic_Click(object sender, RoutedEventArgs e) => await ApplySettingAsync(ApprovedSetting.OvrServiceStartup, ApprovedSettingCatalog.StartupAutomatic,
        "Make OVRService start automatically with Windows (Meta's default)?\n\nThe running service is not touched.");

    private async void StartupManual_Click(object sender, RoutedEventArgs e) => await ApplySettingAsync(ApprovedSetting.OvrServiceStartup, ApprovedSettingCatalog.StartupManual,
        "Make OVRService start only on demand?\n\nIt will not start when you sign in; start it (or Meta Horizon Link) before Quest Link. The tray re-applies Manual if Meta resets it. The running service is not touched.");

    private async void PreventDashOn_Click(object sender, RoutedEventArgs e) => await ApplySettingAsync(ApprovedSetting.PreventDashLaunch, ApprovedSettingCatalog.On,
        "Turn PreventDashLaunch on?\n\nMeta will not launch Oculus Dash on Link; the tray starts SteamVR instead (right away if Meta Link is connected). If you chose NO_UPDATES on the desktop, CoreChannel is set to it as well. OVRService is not restarted.");

    private async void PreventDashOff_Click(object sender, RoutedEventArgs e) => await ApplySettingAsync(ApprovedSetting.PreventDashLaunch, ApprovedSettingCatalog.Off,
        "Turn PreventDashLaunch off?\n\nMeta may launch Oculus Dash on Link again. OVRService is not restarted.");

    private async Task ApplySettingAsync(ApprovedSetting setting, string value, string question)
    {
        if (!Confirm(question))
        {
            Append($"{setting} → {value} cancelled here; nothing was sent.");
            return;
        }

        await RunAsync($"{setting} → {value}", async token =>
        {
            var result = await _client.ApplySettingAsync(setting, value, confirmed: true, cancellationToken: token);
            return BridgeControlText.DescribeResult(result, result.Payload is { } p ? $"read back: {p.ReadBackValue}, verified: {p.Verified}" : null);
        });
    }

    private async void StartService_Click(object sender, RoutedEventArgs e) => await RunAsync("Start OVRService", async token =>
    {
        var result = await _client.StartRuntimeServiceAsync(cancellationToken: token);
        return BridgeControlText.DescribeResult(result, result.Payload is { } p ? $"{p.StatusBefore} → {p.StatusAfter}" : null);
    });

    private async void StopService_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Stop OVRService now?\n\nThis disconnects the headset and closes VR apps. The tray refuses if any VR session or game profile is active, and checks again right before stopping.", MessageBoxImage.Warning))
        {
            Append("OVRService stop cancelled here; nothing was sent.");
            return;
        }

        await RunAsync("Stop OVRService", async token =>
        {
            var result = await _client.StopRuntimeServiceAsync(confirmed: true, cancellationToken: token);
            return await WithRecordedOutcome(BridgeControlText.DescribeResult(result, result.Payload is { } p ? $"{p.StatusBefore} → {p.StatusAfter}" : null), result.Status, result.RequestId, token);
        });
    }

    private async void Restart_Click(object sender, RoutedEventArgs e)
    {
        if (!Confirm("Restart OVRService now?\n\nThis disconnects the headset and closes VR apps. The tray refuses if any VR session or game profile is active, and checks again right before restarting.", MessageBoxImage.Warning))
        {
            Append("OVRService restart cancelled here; nothing was sent.");
            return;
        }

        await RunAsync("Restart OVRService", async token =>
        {
            var result = await _client.RestartRuntimeServiceAsync(confirmed: true, cancellationToken: token);
            var detail = result.Payload is { } p ? $"restarted: {p.Restarted}, Link registry verified: {p.LinkRegistryVerified}, service now: {p.ServiceStatusAfter}" : null;
            return await WithRecordedOutcome(BridgeControlText.DescribeResult(result, detail), result.Status, result.RequestId, token);
        });
    }

    /// <summary>After a timeout or cancellation, asks the tray what actually happened instead of assuming.</summary>
    private async Task<string> WithRecordedOutcome(string text, BridgeStatus status, Guid requestId, CancellationToken token)
    {
        if (status is not (BridgeStatus.Timeout or BridgeStatus.Cancelled))
        {
            return text;
        }

        var recall = await _client.QueryOperationResultAsync(requestId, token);
        return text + Environment.NewLine + "  Recorded outcome: " + (recall.Payload is { Known: true } r
            ? $"{(r.Pending ? "still running" : r.Status?.ToString())}, executed: {r.Executed}. {r.Message}"
            : "not known to the tray.");
    }

    private async void SelfTest_Click(object sender, RoutedEventArgs e) => await RunAsync("Rejection self-test", async token =>
    {
        var results = await BridgeSelfTest.RunAsync(_client, token);
        var text = new StringBuilder();
        text.Append($"{results.Count(r => r.Passed)} of {results.Count} refusals as expected:");
        foreach (var probe in results)
        {
            text.AppendLine().Append($"  {(probe.Passed ? "PASS" : "FAIL")} {probe.Name}: {probe.Actual} (expected {probe.Expected})");
        }

        return text.ToString();
    });

    private bool Confirm(string question, MessageBoxImage image = MessageBoxImage.Question) =>
        System.Windows.MessageBox.Show(this, question, Title, MessageBoxButton.OKCancel, image) == MessageBoxResult.OK;

    private async Task RunAsync(string name, Func<CancellationToken, Task<string>> action)
    {
        if (_busy)
        {
            Append(name + ": another request is still running.");
            return;
        }

        SetBusy(true);
        try
        {
            Append(name + ": sent…");
            Append(await action(_closing.Token));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            SetBusy(false);
        }

        await RefreshAsync(manual: false);
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        RefreshButton.IsEnabled = !busy;
        SelfTestButton.IsEnabled = !busy;
        ApplyAvailability(_monitor.Current);
    }

    private void Append(string line)
    {
        ResultsBox.AppendText($"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
        ResultsBox.ScrollToEnd();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
