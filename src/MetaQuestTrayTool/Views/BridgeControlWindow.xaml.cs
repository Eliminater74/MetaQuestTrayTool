using System.Text;
using System.Windows;
using System.Windows.Threading;
using MetaQuestTrayTool.Bridge.Client;
using MetaQuestTrayTool.Bridge.Protocol;
using MetaQuestTrayTool.Services.Bridge;

namespace MetaQuestTrayTool.Views;

/// <summary>
/// The unelevated desktop client of the privileged bridge (SEC-010 Stage D). Everything it shows comes from the
/// backend's replies; a button never assumes its request worked. UI work stays on the dispatcher; every request is
/// awaited off the UI thread with the client's own timeouts.
/// </summary>
public partial class BridgeControlWindow : Window
{
    private readonly BridgeClient _client;
    private readonly DispatcherTimer _timer;
    private readonly CancellationTokenSource _closing = new();
    private TimeSpan _interval = BridgeReconnectPolicy.ConnectedInterval;
    private bool _busy;

    public BridgeControlWindow()
    {
        InitializeComponent();
        _client = new BridgeClient(BridgeClientMode.CreateOptions());
        _timer = new DispatcherTimer { Interval = _interval };
        _timer.Tick += async (_, _) => await RefreshAsync(manual: false);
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
            var status = await _client.QueryBackendStatusAsync(_closing.Token);
            StateText.Text = BridgeControlText.DescribeState(_client.State, _client.LastTrustReason, status.Status, status.Message);
            if (!status.IsSuccess)
            {
                BackendText.Text = string.Empty;
                CapabilityList.ItemsSource = null;
                ServiceText.Text = string.Empty;
                RuntimeText.Text = string.Empty;
                if (manual)
                {
                    Append($"Status: {status.Status} — {status.Message}");
                }

                Reschedule(succeeded: false);
                return;
            }

            BackendText.Text = BridgeControlText.DescribeBackend(status.Payload!);
            var capabilities = await _client.QueryCapabilitiesAsync(_closing.Token);
            CapabilityList.ItemsSource = capabilities.IsSuccess ? BridgeControlText.Rows(capabilities.Payload!) : null;
            var service = await _client.QueryServiceStatusAsync(_closing.Token);
            ServiceText.Text = service.IsSuccess ? BridgeControlText.DescribeService(service.Payload!) : $"OVRService status: {service.Status} — {service.Message}";
            var runtime = await _client.QueryRuntimeConfigurationAsync(_closing.Token);
            RuntimeText.Text = runtime.IsSuccess ? BridgeControlText.DescribeRuntime(runtime.Payload!) : $"Runtime configuration: {runtime.Status} — {runtime.Message}";
            if (manual)
            {
                Append($"Refreshed in {status.RoundTripMilliseconds} ms: {_client.LastTrustReason}.");
            }

            Reschedule(succeeded: true);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void Reschedule(bool succeeded)
    {
        _interval = BridgeReconnectPolicy.Next(_interval, succeeded);
        _timer.Interval = _interval;
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync(manual: true);

    private async void OpenXrMeta_Click(object sender, RoutedEventArgs e) => await SwitchOpenXrAsync(ApprovedSettingCatalog.OpenXrMeta);

    private async void OpenXrSteam_Click(object sender, RoutedEventArgs e) => await SwitchOpenXrAsync(ApprovedSettingCatalog.OpenXrSteamVr);

    private async Task SwitchOpenXrAsync(string value)
    {
        if (System.Windows.MessageBox.Show(this,
                $"Ask the tray to set the system OpenXR runtime to {value}?\n\nOpenXR games started afterwards use it. The tray refuses during a game profile, and during a live PCVR session unless {value} is the runtime that is rendering.",
                Title, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            Append("OpenXR change cancelled here; nothing was sent.");
            return;
        }

        await RunAsync($"OpenXR → {value}", async token =>
        {
            var result = await _client.ApplySettingAsync(ApprovedSetting.OpenXrActiveRuntime, value, confirmed: true, cancellationToken: token);
            return BridgeControlText.DescribeResult(result, result.Payload is { } p ? $"read back: {p.ReadBackValue}, verified: {p.Verified}" : null);
        });
    }

    private async void Restart_Click(object sender, RoutedEventArgs e)
    {
        if (System.Windows.MessageBox.Show(this,
                "Restart OVRService now?\n\nThis disconnects the headset and closes VR apps. The tray refuses if any VR session or game profile is active, and checks again right before restarting.",
                Title, MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
        {
            Append("OVRService restart cancelled here; nothing was sent.");
            return;
        }

        await RunAsync("Restart OVRService", async token =>
        {
            var result = await _client.RestartRuntimeServiceAsync(confirmed: true, cancellationToken: token);
            var detail = result.Payload is { } p ? $"restarted: {p.Restarted}, Link registry verified: {p.LinkRegistryVerified}, service now: {p.ServiceStatusAfter}" : null;
            var text = BridgeControlText.DescribeResult(result, detail);
            if (result.Status is BridgeStatus.Timeout or BridgeStatus.Cancelled)
            {
                var recall = await _client.QueryOperationResultAsync(result.RequestId, token);
                text += Environment.NewLine + "  Recorded outcome: " + (recall.Payload is { Known: true } r
                    ? $"{(r.Pending ? "still running" : r.Status?.ToString())}, executed: {r.Executed}. {r.Message}"
                    : "not known to the tray.");
            }

            return text;
        });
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
        foreach (var button in new[] { RefreshButton, OpenXrMetaButton, OpenXrSteamButton, RestartButton, SelfTestButton })
        {
            button.IsEnabled = !busy;
        }
    }

    private void Append(string line)
    {
        ResultsBox.AppendText($"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
        ResultsBox.ScrollToEnd();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
