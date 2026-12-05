using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using MetaQuestTrayTool.Services.Recovery;

namespace MetaQuestTrayTool.Recovery;

public partial class RecoveryWindow : Window
{
    private readonly RecoveryStore _store = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MetaQuestTrayTool", "recovery"));
    private CancellationTokenSource? _work;
    private RecoveryDiagnosticReport? _report;
    private bool _closing;

    public RecoveryWindow()
    {
        InitializeComponent();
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
        Summary.Text = $"Meta Horizon Link  {report.InstalledVersion ?? "Unknown"}    ·    Staged  {report.StagedVersion ?? "Unknown"}\n"
            + $"{report.WindowsDisplay}\nUpdate channel  {report.Channel}    ·    {report.UpdateStatus}";
        if (readLogs)
        {
            Results.Text = report.Render();
            Issue.Text = $"{RecoveryRegistry.Daybreak.Id} · {RecoveryRegistry.Daybreak.Title}\n{RecoveryDiagnosticReport.DescribeMatch(report.Compatibility)}";
            Guidance.Text = report.Compatibility == RecoveryMatch.HistoricalEvidence
                ? "If Link is working now, keep the report for reference. Use Meta’s repair guidance if the failure returns."
                : "If Link currently fails to update, close the PCVR session and follow Meta’s Horizon Link setup and repair guidance. Include the diagnostic report if you contact Meta support.";
        }
        await RefreshHistoryAsync(token);
        Status.Text = readLogs ? "Diagnostic check finished." : string.Empty;
    });

    private async Task RefreshHistoryAsync(CancellationToken token)
    {
        var entries = await Task.Run(() => _store.ReadHistory(token), token);
        BackupStatus.Text = entries.Any(entry => entry.State == RecoveryState.Unreadable)
            ? "An unreadable journal cannot authorize restoration. Existing files and backups were kept."
            : "Meta file restoration requires an approved recovery and a verified backup.";
        History.ItemsSource = entries.Count == 0
            ? new[] { new HistoryRow("No recovery procedures have been recorded.") }
            : entries.Select(entry => new HistoryRow(entry.State == RecoveryState.Unreadable
                ? $"Unreadable journal · reference {entry.Id.ToString("N")[..8]}"
                : $"{entry.UpdatedAtUtc.ToLocalTime():g}  ·  {entry.RecoveryId}  ·  {StateLabel(entry.State)}")).ToArray();
    }

    private static string StateLabel(RecoveryState state) => state switch
    {
        RecoveryState.VendorGuidanceOpened => "Opened Meta support guidance",
        RecoveryState.BackupVerified => "Backup verified when captured",
        RecoveryState.Interrupted => "Interrupted · a fresh authorization is required",
        RecoveryState.BackupPreparing => "Creating backup",
        RecoveryState.RestorePending => "Restoration pending",
        RecoveryState.Failed => "Operation failed · see journal status",
        RecoveryState.Cancelled => "Operation canceled",
        RecoveryState.Unreadable => "Journal unreadable",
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
                    await writer.WriteAsync(report.Render().AsMemory(), token);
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

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (_work is not null || _closing)
            return;

        using var work = new CancellationTokenSource();
        _work = work;
        work.CancelAfter(TimeSpan.FromSeconds(30));
        Check.IsEnabled = Integrity.IsEnabled = Export.IsEnabled = Vendor.IsEnabled = false;
        Cancel.IsEnabled = true;
        Status.Text = "Working…";
        try { await action(work.Token); }
        catch (OperationCanceledException) { Status.Text = "Operation cancelled or timed out."; }
        catch (Exception ex) when (RecoveryFiles.IsFileError(ex) || ex is InvalidOperationException)
        {
            Status.Text = $"Operation unavailable ({ex.GetType().Name}).";
        }
        finally
        {
            _work = null;
            Check.IsEnabled = Integrity.IsEnabled = Vendor.IsEnabled = true;
            Export.IsEnabled = _report is not null;
            Cancel.IsEnabled = false;
            if (_closing)
                _ = Dispatcher.BeginInvoke(new Action(Close));
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => _work?.Cancel();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _closing = true;
        if (_work is null)
            return;
        e.Cancel = true;
        _work.Cancel();
    }

    private sealed record HistoryRow(string Display);
}
