using System.Diagnostics;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Optionally ends overlay / RGB / OSD processes when a PCVR session connects.
/// Only names in the user's list are considered, and each match must pass <see cref="OverlayClosePolicy"/>:
/// same Windows session, not this app, not under the Windows directory or this app's folder, and not a VR
/// runtime, streaming provider, or Windows shell process. A list that came from an imported backup is not
/// used until the user approves it or edits it.
/// </summary>
public sealed class OverlayCloseService
{
    private readonly App _app;

    public OverlayCloseService(App app) => _app = app;

    public string CloseConfiguredOverlays(string reason = "Link connect", bool force = false)
    {
        var settings = _app.Settings.Current;
        if (!force && !settings.CloseOverlaysOnLinkConnect)
        {
            return string.Empty;
        }

        if (settings.OverlayCloseRequiresReview && (settings.OverlayCloseProcesses?.Count ?? 0) > 0)
        {
            var held = "The overlay close list came from an imported backup and was not used. Approve it on the Advanced page (Review imported commands) or edit it on Game Settings.";
            _app.Log.Info(held);
            return force ? held : string.Empty;
        }

        var targets = (settings.OverlayCloseProcesses ?? [])
            .Select(ProfileService.NormalizeProcessName)
            .Where(name => name.Length > 0 && !OverlayClosePolicy.NeverClose.Contains(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (targets.Count == 0)
        {
            return string.Empty;
        }

        var sessionId = ProcessIdentity.CurrentSessionId;
        var selfId = Environment.ProcessId;
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var appDirectory = AppContext.BaseDirectory;
        var closed = new List<string>();
        var forced = new List<string>();
        var skipped = new List<string>();
        foreach (var name in targets)
        {
            try
            {
                foreach (var process in Process.GetProcessesByName(name))
                {
                    using (process)
                    {
                        var candidate = new ProcessCandidate(name, process.Id, SafeSessionId(process), ProcessIdentity.TryGetImagePath(process));
                        if (!OverlayClosePolicy.MayClose(candidate, sessionId, selfId, windows, appDirectory, out var why))
                        {
                            skipped.Add(name + " (" + why + ")");
                            continue;
                        }

                        try
                        {
                            process.CloseMainWindow();
                            if (!process.WaitForExit(1500))
                            {
                                process.Kill(entireProcessTree: false);
                                forced.Add(name);
                            }

                            closed.Add(name);
                        }
                        catch
                        {
                            try
                            {
                                process.Kill(entireProcessTree: false);
                                forced.Add(name);
                                closed.Add(name);
                            }
                            catch
                            {
                                // Access denied / already exiting
                            }
                        }
                    }
                }
            }
            catch
            {
                // ignore per-name failures
            }
        }

        if (skipped.Count > 0)
        {
            _app.Log.Info("Overlay close left these running: " + string.Join(", ", skipped.Distinct(StringComparer.OrdinalIgnoreCase)) + ".");
        }

        if (closed.Count == 0)
        {
            return string.Empty;
        }

        var unique = closed.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var forcedUnique = forced.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var forcedSummary = forcedUnique.Count == 0
            ? string.Empty
            : $" Forced termination was required for: {string.Join(", ", forcedUnique)}; child processes were left running.";
        var summary = $"Closed overlays on {reason}: {string.Join(", ", unique)}.{forcedSummary}";
        SessionFlightRecorder.Mutation("overlay", "CloseConfiguredOverlays", summary, nameof(OverlayCloseService));
        _app.Log.Info(summary);
        return summary;
    }

    private static int SafeSessionId(Process process)
    {
        try
        {
            return process.SessionId;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return -1;
        }
    }
}
