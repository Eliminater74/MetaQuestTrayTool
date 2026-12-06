using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Services.Recovery;

namespace MetaQuestTrayTool.Recovery;

public partial class RecoveryWindow : Window
{
    private readonly RecoveryStore _store = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MetaQuestTrayTool", "recovery"));
    private readonly CancellationToken _hostLifetime;
    private CancellationTokenSource? _work;
    private RecoveryDiagnosticReport? _report;
    private bool _closing;

#if DEBUG
    private static string LabRoot
    {
        get
        {
            var isolated = Environment.GetEnvironmentVariable("METAQUESTTRAYTOOL_DATA_DIR");
            var data = string.IsNullOrWhiteSpace(isolated)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MetaQuestTrayTool")
                : RecoveryFiles.LocalPath(isolated);
            return Path.Combine(data, "rec001-rehearsals");
        }
    }
    private RecoveryRecord? _lastRehearsal;
#endif

    internal RecoveryWindow(CancellationToken hostLifetime)
    {
        _hostLifetime = hostLifetime;
        InitializeComponent();
#if DEBUG
        LabControls.Visibility = Visibility.Visible;
        LabRestore.Visibility = Visibility.Visible;
        LabSuccess.Click += async (_, _) => await RehearseAsync(Rec001RehearsalScenario.Success);
        LabFailure.Click += async (_, _) => await RehearseAsync(Rec001RehearsalScenario.UpdaterFailed);
        LabRestore.Click += async (_, _) => await RestoreRehearsalAsync();
#endif
        var issue = RecoveryRegistry.Daybreak;
        Issue.Text = $"{issue.Id} · {issue.Title}\n{issue.Description}";
        Results.Text = "Choose Check for Update Problems to read recent service logs.";
        Guidance.Text = "If Link currently fails to update, close the PCVR session, then use Meta’s official Horizon Link setup and repair guidance.";
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e) => await CheckAsync(integrity: false, readLogs: false);
    private async void Check_Click(object sender, RoutedEventArgs e) => await CheckAsync(integrity: false, readLogs: true);
    private async void Integrity_Click(object sender, RoutedEventArgs e) => await CheckAsync(integrity: true, readLogs: true);

    private Task CheckAsync(bool integrity, bool readLogs) => RunAsync(async token =>
    {
        var report = await Task.Run(() =>
            RecoveryDiagnostics.CheckAsync(RecoveryDiagnosticSources.FromWindows(), integrity, DateTimeOffset.UtcNow, token, readLogs), token);
        _report = report;
        Installed.Text = report.InstalledVersion ?? (report.InstallationFound ? "Version unknown" : "Installation not discovered");
        Staged.Text = $"{report.StagedVersion ?? "Target not observed"}\n{ChannelLabel(report.Channel)}";
        WindowsVersion.Text = report.WindowsDisplay;
        Summary.Text = report.UpdateStatus;
        ShowUpdateState(report.State);
        if (readLogs)
        {
            Results.Text = report.Render();
            Issue.Text = $"{RecoveryRegistry.Daybreak.Id} · {RecoveryRegistry.Daybreak.Title}\n{RecoveryDiagnosticReport.DescribeMatch(report.Compatibility)}";
            if (report.Eligibility is { } eligibility)
                RepairEligibility.Text = $"Live REC-001 repair unavailable. {Rec001Provider.Describe(eligibility)}";
            Guidance.Text = report.State switch
            {
                RecoveryUpdateState.HistoricalResolved or RecoveryUpdateState.Healthy =>
                    "Keep the report for reference if the problem returns.",
                RecoveryUpdateState.UpdatePending => "Let the current update finish, then run the check again.",
                _ => "If Link still fails to update, end your PCVR session before following Meta’s repair guidance. You can include the diagnostic report when contacting Meta support."
            };
        }
        await RefreshHistoryAsync(token);
        Status.Text = readLogs ? "Diagnostic check finished." : string.Empty;
    });

    private async Task RefreshHistoryAsync(CancellationToken token, Guid? focus = null)
    {
        var entries = await Task.Run(() => ReadHistory(token), token);
#if DEBUG
        _lastRehearsal = entries.FirstOrDefault(item => item.RecoveryId == RecoveryRegistry.DaybreakRehearsal.Id);
#endif
        var previous = focus ?? SelectedRecord?.Id;
        var rows = entries.Count == 0
            ? new[] { new HistoryRow("No recovery procedures have been recorded.", null) }
            : entries.Select(entry => new HistoryRow(entry.State == RecoveryState.Unreadable
                ? $"Unreadable journal · reference {entry.Id.ToString("N")[..8]}"
                : FormatHistory(entry), entry)).ToArray();
        History.ItemsSource = rows;
        History.SelectedItem = rows.FirstOrDefault(row => row.Record?.Id == previous)
            ?? rows.FirstOrDefault(row => row.Record?.CanRestore == true) ?? rows[0];
        ShowHistorySelection();
    }

    private RecoveryRecord? SelectedRecord => (History.SelectedItem as HistoryRow)?.Record;

    private void History_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowHistorySelection();

    private void ShowHistorySelection()
    {
        var entry = SelectedRecord;
        BackupStatus.Text = entry?.RestoreStatus switch
        {
            RecoveryRestoreStatus.Ready => "Backup verified. Authorize restoration to replace the temporary rehearsal file with the original.",
            RecoveryRestoreStatus.OriginalIntact => "Backup verified. The original is already present. A fresh authorization can close the journal.",
            RecoveryRestoreStatus.BackupUnavailable => "The backup is missing, unreadable or failed verification. Restoration is unavailable.",
            RecoveryRestoreStatus.ActiveFileUnavailable => "The active file is missing, read-only or inaccessible. Restoration is unavailable.",
            RecoveryRestoreStatus.ActiveFileChanged => "The active file has changed. It is preserved for review.",
            RecoveryRestoreStatus.UpdatedFilePreserved => "The updated fixture is already in place. The backup is retained and cannot replace it.",
            RecoveryRestoreStatus.InsufficientSpace => "The fixture drive has insufficient free space to stage a verified copy.",
            _ => entry?.State switch
            {
                RecoveryState.Unreadable => "The journal failed validation. Existing files and backups were kept.",
                RecoveryState.UpdateVerified => "The updated fixture was verified. Its original backup is retained.",
                RecoveryState.Restored => "The original fixture was verified after restoration. The backup is retained.",
                RecoveryState.UpdateNeedsReview => "The update outcome needs review. Active files and backups were kept.",
                _ => "No restorable backup for this entry. Meta file restoration is unavailable."
            }
        };
#if DEBUG
        LabRestore.IsEnabled = _work is null && !_closing && !_hostLifetime.IsCancellationRequested
            && entry?.RecoveryId == RecoveryRegistry.DaybreakRehearsal.Id && entry.CanRestore;
#endif
    }

    private static string ChannelLabel(MetaUpdateChannel channel) => channel switch
    {
        MetaUpdateChannel.PublicTest => "Public Test Channel (PTC)",
        MetaUpdateChannel.Production => "Production channel",
        MetaUpdateChannel.UpdatesDisabled => "Updates disabled",
        _ => "Update channel unknown"
    };

    private void ShowUpdateState(RecoveryUpdateState state)
    {
        (UpdateState.Text, UpdateState.Foreground) = state switch
        {
            RecoveryUpdateState.Healthy => ("Healthy in sampled checks", Brushes.PaleGreen),
            RecoveryUpdateState.HistoricalResolved => ("Earlier update failure resolved", Brushes.PaleGreen),
            RecoveryUpdateState.KnownFailure => ("REC-001 update failure detected", Brushes.LightSalmon),
            RecoveryUpdateState.FailureRecorded => ("Update failure recorded", Brushes.LightSalmon),
            RecoveryUpdateState.UnsupportedConfiguration => ("Unsupported REC-001 configuration", Brushes.Gold),
            RecoveryUpdateState.UpdatePending => ("Update retry in progress", Brushes.Gold),
            RecoveryUpdateState.UpdateTargetObserved => ("Update target observed", Brushes.Gold),
            RecoveryUpdateState.NoFailureObserved => ("No failure found in sampled logs", Brushes.LightGray),
            RecoveryUpdateState.Unknown => ("Update status unknown", Brushes.LightGray),
            _ => ("Update status unchecked", Brushes.LightGray)
        };
    }

    private IReadOnlyList<RecoveryRecord> ReadHistory(CancellationToken token)
    {
        var entries = _store.ReadHistory(token);
#if DEBUG
        if (Directory.Exists(LabRoot))
        {
            using var root = RecoveryFiles.PinDirectory(LabRoot);
            var rehearsalEntries = new List<RecoveryRecord>();
            foreach (var folder in Directory.EnumerateFileSystemEntries(LabRoot).Take(Rec001Rehearsal.HistoryLimit))
            {
                token.ThrowIfCancellationRequested();
                if (Guid.TryParseExact(Path.GetFileName(folder), "N", out var id) && id != Guid.Empty)
                    rehearsalEntries.AddRange(new Rec001Rehearsal(LabRoot, id).ReadHistory(token));
            }
            return entries.Concat(rehearsalEntries).OrderByDescending(item => item.UpdatedAtUtc).ToArray();
        }
#endif
        return entries;
    }

    private static string FormatHistory(RecoveryRecord entry) =>
        $"{entry.UpdatedAtUtc.ToLocalTime():g}  ·  {entry.RecoveryId}  ·  {StateLabel(entry.State)}"
        + (entry.UpdaterExitCode is { } code ? $"  ·  Simulated exit {code}" : "");

    private static string StateLabel(RecoveryState state) => state switch
    {
        RecoveryState.VendorGuidanceOpened => "Opened Meta support guidance",
        RecoveryState.BackupVerified => "Backup verified when captured",
        RecoveryState.Interrupted => "Interrupted · review backup and active file",
        RecoveryState.BackupPreparing => "Creating backup",
        RecoveryState.RestorePending => "Restoration pending",
        RecoveryState.Failed => "Operation failed · see journal status",
        RecoveryState.Cancelled => "Operation canceled",
        RecoveryState.Unreadable => "Journal unreadable",
        RecoveryState.UpdateApplying => "Staging the temporary rehearsal artifact",
        RecoveryState.UpdateRunning => "Simulated updater running",
        RecoveryState.UpdateVerified => "Simulated update verified. Temporary artifact removed",
        RecoveryState.UpdateNeedsRestore => "Restoration required · temporary fixture remains",
        RecoveryState.UpdateNeedsReview => "Verification failed. Active fixture preserved",
        RecoveryState.Restored => "Original fixture verified after restoration",
        _ => state.ToString()
    };

    private async void Vendor_Click(object sender, RoutedEventArgs e) => await RunAsync(async token =>
    {
        token.ThrowIfCancellationRequested();
        using var browser = Process.Start(new ProcessStartInfo(RecoveryRegistry.MetaSupportUrl) { UseShellExecute = true });
        try { await Task.Run(_store.RecordVendorGuidanceOpened, token); }
        catch (Exception ex) when (RecoveryFiles.IsFileError(ex) || ex is InvalidOperationException)
        {
            Status.Text = "Meta guidance opened. The local recovery history could not be updated.";
            return;
        }
        await RefreshHistoryAsync(token);
        Status.Text = "Opened official Meta guidance.";
    });

    private void Disclaimer_Click(object sender, RoutedEventArgs e) => RecoveryConsentDialog.ShowFor(this, RecoveryRegistry.Daybreak);

    private async void Project_Click(object sender, RoutedEventArgs e) => await RunAsync(token =>
    {
        token.ThrowIfCancellationRequested();
        using var browser = Process.Start(new ProcessStartInfo(RecoveryRegistry.ProjectUrl) { UseShellExecute = true });
        Status.Text = "Opened the MetaQuestTrayTool project.";
        return Task.CompletedTask;
    });

#if DEBUG
    private async Task RestoreRehearsalAsync()
    {
        if (SelectedRecord is not { CanRestore: true } entry || entry.RecoveryId != RecoveryRegistry.DaybreakRehearsal.Id
            || _work is not null || _closing || _hostLifetime.IsCancellationRequested)
            return;
        var id = entry.Id;
        var consent = RecoveryConsentDialog.ShowFor(this, RecoveryRegistry.DaybreakRehearsal, id, RecoveryConsentPurpose.Restore,
            entry.RestoreStatus == RecoveryRestoreStatus.OriginalIntact
                ? "Verify the existing original fixture and close this journal."
                : "Verify the backup and replace the temporary fixture with the original.");
        if (consent is not null)
            await RunAsync(async token =>
            {
                ShowLabStatus(RecoveryState.RestorePending);
                var result = await Task.Run(() => new Rec001Rehearsal(LabRoot, id).RestoreAsync(consent, token), token);
                await RefreshHistoryAsync(token, id);
                ShowLabStatus(result.State);
                Status.Text = FormatHistory(result);
            }, id);
    }

    private Task RehearseAsync(Rec001RehearsalScenario scenario)
    {
        if (_work is not null || _hostLifetime.IsCancellationRequested)
            return Task.CompletedTask;
        var id = Guid.NewGuid();
        var consent = RecoveryConsentDialog.ShowFor(this, RecoveryRegistry.DaybreakRehearsal, id, operation: scenario ==
            Rec001RehearsalScenario.Success
            ? "Back up the synthetic original and simulate a successful updater. Verify the updated fixture."
            : "Back up the synthetic original and simulate a failed updater. A verified backup can restore the temporary fixture.");
        return consent is null ? Task.CompletedTask : RunAsync(async token =>
        {
            var progress = new Progress<RecoveryState>(ShowLabStatus);
            var result = await Task.Run(() => new Rec001Rehearsal(LabRoot, id).RunAsync(consent, scenario, token, progress), token);
            await RefreshHistoryAsync(token, id);
            ShowLabStatus(result.State);
            Status.Text = FormatHistory(result);
        }, id);
    }

    private void ShowLabStatus(RecoveryState state)
    {
        LabStatus.Text = StateLabel(state);
        LabStatus.Foreground = state switch
        {
            RecoveryState.UpdateVerified or RecoveryState.Restored => Brushes.PaleGreen,
            RecoveryState.UpdateNeedsRestore or RecoveryState.Interrupted => Brushes.Gold,
            RecoveryState.Failed or RecoveryState.UpdateNeedsReview => Brushes.LightSalmon,
            _ => (Brush)FindResource("Accent")
        };
    }
#endif

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_report is not { } report)
            return;
        var dialog = new SaveFileDialog
        {
            FileName = "Meta-Link-Diagnostic-Report.txt",
            Filter = "Text report (*.txt)|*.txt",
            AddExtension = true,
            DefaultExt = ".txt",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true)
            return;
        var text = report.Render();
#if DEBUG
        if (_lastRehearsal is { } last)
            text += $"\nLocal synthetic rehearsal: {StateLabel(last.State)}"
                + (last.UpdaterExitCode is { } code ? $" (simulated exit {code})\n" : "\n");
#endif
        await RunAsync(async token =>
        {
            var directory = Path.GetDirectoryName(dialog.FileName)!;
            var temporary = Path.Combine(directory, $".mqt-report-{Guid.NewGuid():N}.tmp");
            var written = false;
            try
            {
                await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, true))
                {
                    written = true;
                    await using var writer = new StreamWriter(output);
                    await writer.WriteAsync(text.AsMemory(), token);
                }
                token.ThrowIfCancellationRequested();
                File.Move(temporary, dialog.FileName, overwrite: true);
                written = false;
            }
            finally
            {
                if (written)
                    File.Delete(temporary);
            }
            Status.Text = "Diagnostic report exported.";
        });
    }

    private async Task RunAsync(Func<CancellationToken, Task> action, Guid? refreshOperationOnFailure = null)
    {
        if (_work is not null || _closing || _hostLifetime.IsCancellationRequested)
            return;

        using var recoveryWork = InstallerActivity.TryBeginRecoveryWork();
        if (recoveryWork is null)
        {
            Status.Text = "Wait for Meta Quest Tray Tool Setup to finish.";
            return;
        }

        using var work = CancellationTokenSource.CreateLinkedTokenSource(_hostLifetime);
        _work = work;
        work.CancelAfter(TimeSpan.FromSeconds(30));
        Check.IsEnabled = Integrity.IsEnabled = Export.IsEnabled = Vendor.IsEnabled = Project.IsEnabled = false;
        LabSuccess.IsEnabled = LabFailure.IsEnabled = LabRestore.IsEnabled = false;
        Cancel.IsEnabled = true;
        ProgressBar.Visibility = Visibility.Visible;
        Status.Text = "Working…";
        try { await action(work.Token); }
        catch (OperationCanceledException)
        {
            Status.Text = "Operation cancelled or timed out.";
            await RefreshAfterFailureAsync(refreshOperationOnFailure, RecoveryState.Cancelled);
        }
        catch (Exception ex) when (RecoveryFiles.IsFileError(ex) || ex is InvalidOperationException)
        {
            Status.Text = RecoveryFiles.Win32Code(ex) switch
            {
                5 => "Access denied. Check the selected file or folder and try again.",
                32 or 33 => "A file is in use. Close the program using it and try again.",
                39 or 112 => "Insufficient disk space to complete the operation.",
                _ => "The operation could not be completed. Run the check again or review the recovery history."
            };
            await RefreshAfterFailureAsync(refreshOperationOnFailure, RecoveryState.Failed);
        }
        finally
        {
            _work = null;
            var available = !_closing && !_hostLifetime.IsCancellationRequested;
            Check.IsEnabled = Integrity.IsEnabled = Vendor.IsEnabled = Project.IsEnabled = available;
#if DEBUG
            LabSuccess.IsEnabled = LabFailure.IsEnabled = available;
#endif
            ShowHistorySelection();
            Export.IsEnabled = available && _report is { Eligibility: not null };
            Cancel.IsEnabled = false;
            ProgressBar.Visibility = Visibility.Hidden;
            if (_closing)
                _ = Dispatcher.BeginInvoke(new Action(Close));
        }
    }

    private async Task RefreshAfterFailureAsync(Guid? operation, RecoveryState state)
    {
        if (operation is not { } id || _closing || _hostLifetime.IsCancellationRequested)
            return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_hostLifetime);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            await RefreshHistoryAsync(timeout.Token, id);
#if DEBUG
            ShowLabStatus(SelectedRecord is { } entry && entry.Id == id ? entry.State : state);
#endif
        }
        catch (Exception ex) when (RecoveryFiles.IsFileError(ex) || ex is OperationCanceledException)
        {
            Status.Text += " History could not be refreshed.";
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        Cancel.IsEnabled = false;
        Status.Text = "Cancelling…";
        _work?.Cancel();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _closing = true;
        if (_work is null)
            return;
        e.Cancel = true;
        _work.Cancel();
    }

    private sealed record HistoryRow(string Display, RecoveryRecord? Record);
}
